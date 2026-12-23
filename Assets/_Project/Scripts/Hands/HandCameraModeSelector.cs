using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Hands
{
    public enum HandCameraMode
    {
        Wide1xWithLiDAR = 0,
        UltraWide05xNoLiDAR = 1
    }

    /// <summary>
    /// Switches hand-tracking input between 1x Wide + LiDAR depth and 0.5x Ultra Wide
    /// (dedicated AVCaptureSession, no LiDAR) by pausing ARSession while 0.5x is active and restoring it on exit.
    /// </summary>
    public sealed class HandCameraModeSelector : MonoBehaviour
    {
        [SerializeField] HandTracker m_HandTracker;
        [SerializeField] AROcclusionManager m_OcclusionManager;
        [SerializeField] ARSession m_ArSession;

        HandCameraMode m_ActiveMode = HandCameraMode.Wide1xWithLiDAR;
        bool m_UltraWideSupported;
        readonly byte[] m_StatusBytes = new byte[128];

        public HandCameraMode ActiveMode => m_ActiveMode;
        public bool IsUltraWideSupported => m_UltraWideSupported;
        public event Action<HandCameraMode> ModeChanged;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int CardboardXR_UltraWideSupported();
        [DllImport("__Internal")] static extern int CardboardXR_UltraWideStart();
        [DllImport("__Internal")] static extern void CardboardXR_UltraWideStop();
        [DllImport("__Internal")] static extern int CardboardXR_UltraWideGetStatus(byte[] outBuf, int cap);
        [DllImport("__Internal")]
        static extern int CardboardXR_UltraWideCopyLatestBGRA(
            byte[] dst, int dstCapacityBytes,
            out int outWidth, out int outHeight,
            out float outFx, out float outFy, out float outCx, out float outCy,
            out long outPtsNs,
            out ulong outSeq);
#else
        static int CardboardXR_UltraWideSupported() => 0;
        static int CardboardXR_UltraWideStart() => 0;
        static void CardboardXR_UltraWideStop() { }
        static int CardboardXR_UltraWideGetStatus(byte[] outBuf, int cap) => 0;
        static int CardboardXR_UltraWideCopyLatestBGRA(
            byte[] dst, int dstCapacityBytes,
            out int outWidth, out int outHeight,
            out float outFx, out float outFy, out float outCx, out float outCy,
            out long outPtsNs,
            out ulong outSeq)
        {
            outWidth = 0; outHeight = 0; outFx = 0f; outFy = 0f; outCx = 0f; outCy = 0f; outPtsNs = 0; outSeq = 0;
            return 0;
        }
#endif

        public string GetCameraStatus()
        {
            if (m_ActiveMode == HandCameraMode.Wide1xWithLiDAR)
                return "1x + LiDAR";
            int n = CardboardXR_UltraWideGetStatus(m_StatusBytes, m_StatusBytes.Length);
            return n > 0 ? Encoding.UTF8.GetString(m_StatusBytes, 0, n) : "0.5x pending";
        }

        public void BindDependencies(HandTracker tracker)
        {
            if (m_OcclusionManager == null)
                m_OcclusionManager = FindAnyObjectByType<AROcclusionManager>();
            BindDependencies(tracker, m_OcclusionManager);
        }

        public void BindDependencies(HandTracker tracker, AROcclusionManager occlusion)
        {
            if (tracker != null) m_HandTracker = tracker;
            if (occlusion != null) m_OcclusionManager = occlusion;
            if (m_HandTracker != null) m_HandTracker.SetCameraModeSelector(this);
        }

        void Awake()
        {
            m_UltraWideSupported = CardboardXR_UltraWideSupported() != 0;
            if (m_HandTracker == null)
                m_HandTracker = FindAnyObjectByType<HandTracker>();
            if (m_OcclusionManager == null)
                m_OcclusionManager = FindAnyObjectByType<AROcclusionManager>();
            var saved = (HandCameraMode)SettingsStore.Current.cameraMode;
            ApplyMode(saved == HandCameraMode.UltraWide05xNoLiDAR && m_UltraWideSupported
                ? HandCameraMode.UltraWide05xNoLiDAR
                : HandCameraMode.Wide1xWithLiDAR, persist: false);
        }

        void OnDestroy()
        {
            CardboardXR_UltraWideStop();
        }

        public HandCameraMode SetMode(HandCameraMode mode)
        {
            if (mode == HandCameraMode.UltraWide05xNoLiDAR && !m_UltraWideSupported)
                mode = HandCameraMode.Wide1xWithLiDAR;
            return ApplyMode(mode, persist: true);
        }

        public HandCameraMode ToggleMode()
        {
            return SetMode(m_ActiveMode == HandCameraMode.Wide1xWithLiDAR
                ? HandCameraMode.UltraWide05xNoLiDAR
                : HandCameraMode.Wide1xWithLiDAR);
        }

        public bool TryCopyLatestUltraWideFrame(
            byte[] dst,
            out int width, out int height,
            out float fx, out float fy, out float cx, out float cy,
            out long ptsNs,
            out ulong seq)
        {
            if (m_ActiveMode != HandCameraMode.UltraWide05xNoLiDAR || dst == null || dst.Length == 0)
            {
                width = 0; height = 0; fx = 0f; fy = 0f; cx = 0f; cy = 0f; ptsNs = 0; seq = 0;
                return false;
            }
            return CardboardXR_UltraWideCopyLatestBGRA(
                dst, dst.Length, out width, out height, out fx, out fy, out cx, out cy, out ptsNs, out seq) > 0;
        }

        HandCameraMode ApplyMode(HandCameraMode mode, bool persist)
        {
            if (m_ArSession == null)
                m_ArSession = FindAnyObjectByType<ARSession>();
            bool useUltraWide = (mode == HandCameraMode.UltraWide05xNoLiDAR) && m_UltraWideSupported;
            if (useUltraWide)
            {
                // Release ARSession's exclusive rear-camera lock before opening the 0.5x Ultra Wide sensor.
                if (m_ArSession != null)
                    m_ArSession.enabled = false;
                if (CardboardXR_UltraWideStart() == 0)
                {
                    if (m_ArSession != null)
                        m_ArSession.enabled = true;
                    useUltraWide = false;
                    mode = HandCameraMode.Wide1xWithLiDAR;
                }
            }
            else
            {
                CardboardXR_UltraWideStop();
                if (m_ArSession != null)
                    m_ArSession.enabled = true;
            }

            m_ActiveMode = mode;
            if (persist)
            {
                SettingsStore.Current.cameraMode = (int)mode;
                SettingsStore.Save();
            }

            if (m_OcclusionManager != null)
            {
                m_OcclusionManager.requestedEnvironmentDepthMode =
                    useUltraWide ? EnvironmentDepthMode.Disabled : EnvironmentDepthMode.Fastest;
                m_OcclusionManager.requestedHumanDepthMode =
                    useUltraWide ? HumanSegmentationDepthMode.Disabled : HumanSegmentationDepthMode.Fastest;
            }

            if (m_HandTracker == null)
                m_HandTracker = FindAnyObjectByType<HandTracker>();
            if (m_HandTracker != null)
            {
                m_HandTracker.SetCameraModeSelector(this);
                m_HandTracker.SuppressDepth = useUltraWide;
            }

            ModeChanged?.Invoke(m_ActiveMode);
            return m_ActiveMode;
        }
    }
}
