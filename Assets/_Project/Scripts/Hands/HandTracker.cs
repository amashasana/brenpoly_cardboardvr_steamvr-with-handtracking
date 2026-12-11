using System;
using System.Collections.Generic;
using System.Diagnostics;
using CardboardXR.Stereo;
using Unity.Collections;
using Unity.InferenceEngine;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Debug = UnityEngine.Debug;

namespace CardboardXR.Hands
{
    // Tracks one hand in ARCore's camera images with MediaPipe's BlazeHand models on the CPU, in
    // 6DoF. As in MediaPipe, the palm detector only runs while no hand is tracked; after that, each
    // image's landmarks give the next image's hand region. Results take a few frames to come back
    // and rendering never waits for them. The 21 joints are placed in 3D (see HandGeometry) with the
    // camera pose ARCore had for their image, and into the world through this XR Origin, which
    // RoomBoundary keeps at HeadPoseFusion's session-to-world pose. Put it on the XR Origin.
    // The joints and the hand's depth are smoothed with One Euro filters, and every frame the joints
    // are moved on by the palm's speed for the time since their image (see PredictJoints), which makes up
    // for most of the camera's and the models' delay and keeps them moving between results. It runs
    // before HandSubsystemFeed and HandInteractorRig, which use them, and XRI's interaction manager
    // (−105), which uses the rig's poses. To keep the phone cool, the models don't run on every
    // image: while no hand is tracked the palm detector runs at most every m_SearchInterval, since
    // most of the time there's no hand to find. While one is, m_TrackInterval can hold the landmarker
    // back too, with prediction filling in between; by default it runs on every image, since at 10 a
    // second tracking felt laggy. Tracking pauses while RoomBoundary scans for surfaces, which
    // leaves the CPU to ARCore's plane finding; the hand isn't needed then. Logs [Hands]. The
    // "handAxes" launch option (1 to 8) overrides how the camera image's axes lie on the screen.
    [DefaultExecutionOrder(-120)]
    public class HandTracker : MonoBehaviour
    {
        const int k_LandmarkerSize = 224;
        // The models' outputs, by name: the detector's boxes and scores, and the landmarker's
        // landmarks in crop pixels, hand presence, handedness and landmarks in meters. Found by name
        // because ONNX and LiteRT (.tflite) imports can list them in different orders; the index is
        // the ONNX order, used if the name isn't there.
        static readonly (string name, int index) k_BoxesOutput = ("Identity", 0);
        static readonly (string name, int index) k_ScoresOutput = ("Identity_1", 1);
        static readonly (string name, int index) k_LandmarksOutput = ("Identity", 0);
        static readonly (string name, int index) k_PresenceOutput = ("Identity_1", 1);
        static readonly (string name, int index) k_HandednessOutput = ("Identity_2", 2);
        static readonly (string name, int index) k_MetricOutput = ("Identity_3", 3);
        const int k_PoseHistory = 30;
        // An image and a pose belong together if their timestamps are this close.
        const long k_PoseMatchNs = 1_000_000;
        const float k_StatusSeconds = 5f;
        // A fit closer than this, in meters, is wrong: the hand would fill the image.
        const float k_MinHandDistance = 0.05f;
        // Consecutive results whose distances differ by more than this ratio are logged.
        const float k_JumpRatio = 1.3f;
        // The palm's size in 3D (see HandGeometry.PalmSize) for a typical adult hand, in meters, and
        // the range the user's can be learned within.
        const float k_TypicalPalmSize = 0.055f;
        const float k_MinPalmSize = 0.04f;
        const float k_MaxPalmSize = 0.075f;
        // How much of each well-fitting shape's palm size goes into the learned size.
        const float k_PalmSizeRate = 0.02f;
        // Measured depth teaches the palm size only from this far out, in meters. Against a ruler,
        // the iPhone 15 Pro's LiDAR read 30 cm at 30 cm but 16.7 cm at 15 cm.
        const float k_MinCalibrationDepth = 0.25f;
        // And only within arm's reach: the first test's first "hand" was 1.1 m away, a false detection.
        const float k_MaxCalibrationDepth = 0.7f;
        // A hand the palm detector first finds farther than this from the camera, in meters, isn't
        // taken: in testing it kept finding "hands" 0.9 to 1.7 m away. Only when
        // first found, though. Distance alone can't tell them from the real hand, which at full
        // stretch, the phone held at the chest, was measured 1.03 m away. What does is how they
        // arrive: a stray appears far away, and the real hand gets there by being followed outward.
        const float k_MaxReach = 0.8f;
        // A depth sensor sees the hand's skin; the fit places its joints, about this far inside.
        const float k_SkinToJoints = 0.01f;
        // Shapes that miss their landmarks by more than this, in pixels, are replaced by the last good
        // one; by less than k_GoodFitError they teach the palm size from the model's own estimates
        // (measured depth has its own, k_CalibrationFitError). The model's shape collapses when the
        // hand is edge-on or pinching.
        const float k_MaxFitError = 25f;
        const float k_GoodFitError = 10f;
        // Measured depth teaches the palm size from fits closer than this, in pixels: looser than
        // k_GoodFitError, which left it untaught. Holding still at 30 cm, one hand fitted at 7-10 px
        // and calibrated in 5 s; the same hold angled differently fitted at 12-13 px, so only 12
        // results qualified and the palm stayed 11% off. Those rougher fits still agreed closely
        // (1.14-1.18x) and implied a palm within 5% of the finer ones'.
        const float k_CalibrationFitError = 15f;
        // Poses up to this far apart can be interpolated between, for an image with no pose of its own.
        const long k_MaxPoseGapNs = 100_000_000;
        // One Euro filter settings: the cutoff in Hz when still, and how much it rises per m/s.
        const float k_JointMinCutoff = 1.5f;
        const float k_JointBeta = 8f;
        const float k_DepthMinCutoff = 1f;
        const float k_DepthBeta = 4f;
        // The joints are moved on by this share of their speed times the time since their image, for
        // up to k_MaxPredictionSeconds; less than all of it, so they don't overshoot when the hand stops.
        const float k_PredictionGain = 0.8f;
        const float k_MaxPredictionSeconds = 0.15f;
        // Results further apart than this, in seconds, don't give a speed.
        const double k_MaxSpeedGapSeconds = 0.2;
        // How much of each new speed goes into the smoothed one.
        const float k_SpeedBlend = 0.5f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] ArPoseSource m_PoseSource;
        [SerializeField] ARCameraManager m_CameraManager;
        [Tooltip("Environment depth, measured at the palm to learn the hand's real size. Only turned on " +
                 "where the depth comes from a sensor.")]
        [SerializeField] AROcclusionManager m_Occlusion;
        [Tooltip("Optional: tracking pauses while it scans for surfaces.")]
        [SerializeField] RoomBoundary m_Room;
        [SerializeField] ModelAsset m_Detector;
        [SerializeField] ModelAsset m_Landmarker;
        [Tooltip("Camera images are scaled down to at most this width for the models.")]
        [SerializeField] int m_MaxImageWidth = 640;
        [Tooltip("While no hand is tracked, the palm detector runs at most this often, in seconds.")]
        [SerializeField] float m_SearchInterval = 0.5f;
        [Tooltip("While a hand is tracked, the landmarker runs at most this often, in seconds; 0 runs it on every image.")]
        [SerializeField] float m_TrackInterval;
        [SerializeField, Range(0f, 1f)] float m_MinPalmScore = 0.5f;
        [SerializeField, Range(0f, 1f)] float m_MinHandPresence = 0.5f;

        public bool IsTracking { get; private set; }

        // The 21 joints' world positions, in MediaPipe's order, while IsTracking.
        public Vector3[] Joints { get; } = new Vector3[HandGeometry.JointCount];

        // The palm's distance ahead of the camera, in meters, while IsTracking.
        public float HandDistance { get; private set; }

        // How far apart the