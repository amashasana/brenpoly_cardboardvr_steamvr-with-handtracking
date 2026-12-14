using System;
using System.Runtime.InteropServices;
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
    /// Startup choice (styled alongside the room-scan notice) and persisted settings switch
    /// between 1x Wide + LiDAR depth and 0.5x Ultra Wide (AVCaptureMultiCamSession, no LiDAR)
    /// while keeping ARKit 1x world tracking intact for 6DoF head pose.
    /// </summary>
    public sealed class HandCameraModeSelector : MonoBehaviour
    {
        const string k_PrefKey = "CardboardXR.HandCameraMode";

        [SerializeField] HandTracker m_HandTracker;
        [SerializeField] AROcclusionManager m_OcclusionManager;
        [SerializeField] bool m_PromptOnEveryLaunch = true;

        bool m_PromptVisible;
        HandCameraMode m_ActiveMode = HandCameraMode.Wide1xWithLiDAR;
        bool m_UltraWideSupported;

        public HandCameraMode ActiveMode => m_ActiveMode;
        public bool IsUltraWideSupported => m_UltraWideSupported;
        public event Action<HandCameraMode> ModeChanged;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int CardboardXR_UltraWideSupported();
        [DllImport("__Internal")] static extern int CardboardXR_UltraWideStart();
        [DllImport("__Internal")] static extern void CardboardXR_UltraWideStop();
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

        void Awake()
        {
            m_UltraWideSupported = CardboardXR_UltraWideSupported() != 0;
            int saved = PlayerPrefs.GetInt(k_PrefKey, (int)HandCameraMode.Wide1xWithLiDAR);
            m_ActiveMode = (saved == (int)HandCameraMode.UltraWide05xNoLiDAR && m_UltraWideSupported)
                ? HandCameraMode.UltraWide05xNoLiDAR
                : HandCameraMode.Wide1xWithLiDAR;
            m_PromptVisible = m_PromptOnEveryLaunch || !PlayerPrefs.HasKey(k_PrefKey);
            ApplyMode(m_ActiveMode, persist: false);
        }

        void OnDestroy()
        {
            CardboardXR_UltraWideStop();
        }

        public void SetMode(HandCameraMode mode)
        {
            if (mode == HandCameraMode.UltraWide05xNoLiDAR && !m_UltraWideSupported)
                mode = HandCameraMode.Wide1xWithLiDAR;
            ApplyMode(mode, persist: true);
            m_PromptVisible = false;
        }

        public void ToggleMode()
        {
            SetMode(m_ActiveMode == HandCameraMode.Wide1xWithLiDAR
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

        void ApplyMode(HandCameraMode mode, bool persist)
        {
            bool useUltraWide = (mode == HandCameraMode.UltraWide05xNoLiDAR) && m_UltraWideSupported;
            if (useUltraWide)
            {
                if (CardboardXR_UltraWideStart() == 0)
                {
                    useUltraWide = false;
                    mode = HandCameraMode.Wide1xWithLiDAR;
                }
            }
            else
            {
                CardboardXR_UltraWideStop();
            }
            m_ActiveMode = mode;
            if (persist)
            {
                PlayerPrefs.SetInt(k_PrefKey, (int)mode);
                PlayerPrefs.Save();
            }

            if (m_OcclusionManager != null)
            {
                m_OcclusionManager.requestedEnvironmentDepthMode =
                    useUltraWide ? EnvironmentDepthMode.Disabled : EnvironmentDepthMode.Fastest;
                m_OcclusionManager.requestedHumanDepthMode =
                    useUltraWide ? HumanSegmentationDepthMode.Disabled : HumanSegmentationDepthMode.Fastest;
            }

            if (m_HandTracker != null)
                m_HandTracker.SuppressDepth = useUltraWide;

            ModeChanged?.Invoke(m_ActiveMode);
        }

        void OnGUI()
        {
            if (!m_PromptVisible) return;

            float w = Mathf.Min(Screen.width * 0.86f, 520f);
            float h = 220f;
            Rect safe = Screen.safeArea;
            Rect card = new Rect(safe.x + (safe.width - w) * 0.5f, safe.y + (safe.height - h) * 0.5f, w, h);
            GUI.Box(card, "Hand Tracking Camera");

            GUI.Label(new Rect(card.x + 18f, card.y + 34f, card.width - 36f, 52f),
                "Choose camera lens for hand tracking (head tracking always uses 1x ARKit):");

            if (GUI.Button(new Rect(card.x + 18f, card.y + 96f, card.width - 36f, 44f),
                "1x Wide + LiDAR (Best depth & lowest heat)"))
            {
                SetMode(HandCameraMode.Wide1xWithLiDAR);
            }

            GUI.enabled = m_UltraWideSupported;
            string uwLabel = m_UltraWideSupported
                ? "0.5x Ultra Wide — No LiDAR (Wider hand reach)"
                : "0.5x Ultra Wide (Unavailable on this device)";
            if (GUI.Button(new Rect(card.x + 18f, card.y + 150f, card.width - 36f, 44f), uwLabel))
            {
                SetMode(HandCameraMode.UltraWide05xNoLiDAR);
            }
            GUI.enabled = true;
        }
    }
}
