using System;
using System.Runtime.InteropServices;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Demos.PcVr
{
    /// <summary>
    /// VR floating-tab Settings app matching 3D Viewer, AirPaint, and 6DoF VR Headset
    /// using WorldUi.Panel and Material 3 frosted-glass M3 controls.
    /// Displays live thermal tier, CPU load %, and GPU memory/load %, and configures camera (1x + LiDAR vs 0.5x),
    /// refresh rate, resolution, hand thermal policy, viewer layout presets, and VR view offsets.
    /// </summary>
    public class Settings : Demo
    {
        const float k_GlassOpacity = 0.72f;
        const float k_TelemetryInterval = 1.0f;

        static readonly int[] k_RefreshOptions = { 60, 90, 120 };
        static readonly int[,] k_ResolutionOptions = { { 1280, 640 }, { 1600, 800 }, { 1920, 960 }, { 2560, 1280 } };
        static readonly int[] k_HandRates = { -1, 60, 30, 20, 15, 10 };
        static readonly ViewerLayoutPreset[] k_Layouts =
        {
            ViewerLayoutPreset.GoogleCardboardV1,
            ViewerLayoutPreset.GoogleCardboardV2,
            ViewerLayoutPreset.WideFovViewer,
            ViewerLayoutPreset.FlatUnwarped
        };

        CoreServices m_Core;
        RectTransform m_Panel;
        TMP_Text m_TelemetryText;
        M3Button m_CameraButton;
        M3Button m_RefreshButton;
        M3Button m_ResolutionButton;
        M3Button m_PerfButton;
        M3Button m_LayoutButton;
        M3Button m_IpdButton;
        M3Button m_ViewButton;
        HandCameraModeSelector m_CameraSelector;
        float m_NextTelemetry;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int CardboardXR_ThermalState();
        [DllImport("__Internal")] static extern int CardboardXR_ScreenMaximumFramesPerSecond();
        [DllImport("__Internal")] static extern float CardboardXR_CpuLoadPercent();
        [DllImport("__Internal")] static extern float CardboardXR_GpuAllocatedMB();
        [DllImport("__Internal")] static extern float CardboardXR_GpuWorkingSetMB();
#else
        static int CardboardXR_ThermalState() => 0;
        static int CardboardXR_ScreenMaximumFramesPerSecond() => 60;
        static float CardboardXR_CpuLoadPercent() => 0f;
        static float CardboardXR_GpuAllocatedMB() => 0f;
        static float CardboardXR_GpuWorkingSetMB() => 0f;
#endif

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            EnsureCameraSelector();
            BuildPanel();
            m_NextTelemetry = 0f;
            RefreshTelemetryAndLabels();
        }

        public override void OnDemoExit(CoreServices core)
        {
            if (m_Panel != null)
            {
                Destroy(m_Panel.gameObject);
                m_Panel = null;
            }
            m_TelemetryText = null;
        }

        void Update()
        {
            if (m_Panel == null || Time.unscaledTime < m_NextTelemetry)
                return;
            m_NextTelemetry = Time.unscaledTime + k_TelemetryInterval;
            RefreshTelemetryAndLabels();
        }

        void EnsureCameraSelector()
        {
            if (m_CameraSelector == null)
            {
                m_CameraSelector = FindFirstObjectByType<HandCameraModeSelector>();
                if (m_CameraSelector == null)
                    m_CameraSelector = gameObject.AddComponent<HandCameraModeSelector>();
            }
            var tracker = m_Core != null && m_Core.HandTracker != null
                ? m_Core.HandTracker
                : FindFirstObjectByType<HandTracker>();
            var occ = FindFirstObjectByType<AROcclusionManager>();
            m_CameraSelector.BindDependencies(tracker, occ);
        }

        void BuildPanel()
        {
            var glass = M3Theme.WithAlpha(M3Theme.SurfaceContainer, k_GlassOpacity);
            m_Panel = WorldUi.Panel("Settings Panel", transform, new Vector2(468f, 348f), M3Theme.k_PanelDistance, glass);
            WorldUi.PlaceInFront(m_Panel, m_Core.Head, M3Theme.k_PanelDistance, -10f);

            M3.Text("SettingsTitle", m_Panel, "Settings",
                M3Theme.Type.TitleMedium, new Vector2(-24f, 126f), new Vector2(372f, 30f), M3Theme.OnSurface);
            M3.IconButton("ClosePanel", m_Panel, "close", M3Button.Variant.Text,
                new Vector2(198f, 126f), () => { if (m_Panel != null) m_Panel.gameObject.SetActive(false); });

            m_TelemetryText = M3.Text("Telemetry", m_Panel, "Temp: Nominal  •  CPU: --  •  GPU: --",
                M3Theme.Type.BodyMedium, new Vector2(0f, 84f), new Vector2(428f, 30f), M3Theme.OnSurfaceVariant);

            m_CameraButton = M3.Button("CameraMode", m_Panel, FormatCameraLabel(), M3Button.Variant.Tonal,
                new Vector2(-138f, 20f), ToggleCamera, width: 128f);

            m_RefreshButton = M3.Button("RefreshRate", m_Panel, FormatRefreshLabel(), M3Button.Variant.Tonal,
                new Vector2(0f, 20f), CycleRefreshRate, width: 128f);

            m_ResolutionButton = M3.Button("Resolution", m_Panel, FormatResolutionLabel(), M3Button.Variant.Tonal,
                new Vector2(138f, 20f), CycleResolution, width: 128f);

            m_PerfButton = M3.Button("PerfMode", m_Panel, FormatHandRateLabel(), M3Button.Variant.Outlined,
                new Vector2(-138f, -48f), CycleHandRate, width: 128f);

            m_LayoutButton = M3.Button("ViewerLayout", m_Panel, FormatLayoutLabel(), M3Button.Variant.Outlined,
                new Vector2(0f, -48f), CycleLayout, width: 128f);

            m_IpdButton = M3.Button("IpdStep", m_Panel, FormatIpdLabel(), M3Button.Variant.Outlined,
                new Vector2(138f, -48f), CycleIpd, width: 128f);

            m_ViewButton = M3.Button("ViewScale", m_Panel, FormatViewLabel(), M3Button.Variant.Outlined,
                new Vector2(-138f, -116f), CycleViewScale, width: 128f);

            M3.Button("CopyPcJson", m_Panel, "Copy PC JSON", M3Button.Variant.Outlined,
                new Vector2(0f, -116f), CopyPcConfig, width: 128f);

            M3.Button("ResetDefaults", m_Panel, "Reset", M3Button.Variant.Outlined,
                new Vector2(138f, -116f), ResetAll, width: 128f);
        }

        void ToggleCamera()
        {
            EnsureCameraSelector();
            m_CameraSelector.ToggleMode();
            RefreshTelemetryAndLabels();
        }

        void CycleRefreshRate()
        {
            var d = SettingsStore.Current;
            int maxHz = Mathf.Max(60, CardboardXR_ScreenMaximumFramesPerSecond());
            int idx = Array.IndexOf(k_RefreshOptions, d.targetRefreshHz);
            int next = k_RefreshOptions[(idx + 1) % k_RefreshOptions.Length];
            d.targetRefreshHz = Mathf.Min(next, maxHz);
            Application.targetFrameRate = d.targetRefreshHz;
            SettingsStore.Save();
            RefreshTelemetryAndLabels();
        }

        void CycleResolution()
        {
            var d = SettingsStore.Current;
            int count = k_ResolutionOptions.GetLength(0);
            int current = 0;
            for (int i = 0; i < count; i++)
            {
                if (d.streamWidth == k_ResolutionOptions[i, 0] && d.streamHeight == k_ResolutionOptions[i, 1])
                {
                    current = i;
                    break;
                }
            }
            int next = (current + 1) % count;
            d.streamWidth = k_ResolutionOptions[next, 0];
            d.streamHeight = k_ResolutionOptions[next, 1];
            SettingsStore.Save();
            RefreshTelemetryAndLabels();
        }

        void CycleHandRate()
        {
            var d = SettingsStore.Current;
            int idx = Array.IndexOf(k_HandRates, d.handTrackHz);
            d.handTrackHz = k_HandRates[(idx + 1) % k_HandRates.Length];
            if (m_Core != null && m_Core.HandTracker != null)
                m_Core.HandTracker.SetTrackHz(d.handTrackHz);
            SettingsStore.Save();
            RefreshTelemetryAndLabels();
        }

        void CycleLayout()
        {
            var d = SettingsStore.Current;
            int idx = Array.IndexOf(k_Layouts, (ViewerLayoutPreset)d.viewerLayout);
            var preset = k_Layouts[(idx + 1) % k_Layouts.Length];
            d.viewerLayout = (int)preset;
            switch (preset)
            {
                case ViewerLayoutPreset.GoogleCardboardV1:
                    d.ipdMm = 60.0f; d.distortionK1 = 0.441f; d.distortionK2 = 0.156f; d.viewScale = 1.0f;
                    break;
                case ViewerLayoutPreset.GoogleCardboardV2:
                    d.ipdMm = 64.0f; d.distortionK1 = 0.340f; d.distortionK2 = 0.550f; d.viewScale = 1.0f;
                    break;
                case ViewerLayoutPreset.WideFovViewer:
                    d.ipdMm = 63.0f; d.distortionK1 = 0.140f; d.distortionK2 = 0.050f; d.viewScale = 1.08f;
                    break;
                case ViewerLayoutPreset.FlatUnwarped:
                    d.ipdMm = 63.0f; d.distortionK1 = 0.0f; d.distortionK2 = 0.0f; d.viewScale = 1.0f;
                    break;
            }
            SettingsStore.Save();
            RefreshTelemetryAndLabels();
        }

        void CycleIpd()
        {
            var d = SettingsStore.Current;
            d.ipdMm = d.ipdMm >= 74.0f ? 56.0f : (d.ipdMm + 2.0f);
            SettingsStore.Save();
            RefreshTelemetryAndLabels();
        }

        void CycleViewScale()
        {
            var d = SettingsStore.Current;
            d.viewScale = d.viewScale >= 1.20f ? 0.85f : (d.viewScale + 0.05f);
            SettingsStore.Save();
            RefreshTelemetryAndLabels();
        }

        void CopyPcConfig()
        {
            var d = SettingsStore.Current;
            GUIUtility.systemCopyBuffer =
                "{\n" +
                "  \"driver_cardboardxr_hmd\": {\n" +
                $"    \"displayWidth\": {d.streamWidth},\n" +
                $"    \"displayHeight\": {d.streamHeight},\n" +
                $"    \"displayHz\": {d.targetRefreshHz},\n" +
                $"    \"videoBitrateMbps\": {d.streamBitrateMbps},\n" +
                $"    \"userIpdMeters\": {d.ipdMm * 0.001f:F4},\n" +
                $"    \"distortionK1\": {d.distortionK1:F3},\n" +
                $"    \"distortionK2\": {d.distortionK2:F3}\n" +
                "  }\n" +
                "}";
            if (m_TelemetryText != null)
                m_TelemetryText.text = "Copied default.vrsettings JSON";
        }

        void ResetAll()
        {
            SettingsStore.ResetDefaults();
            EnsureCameraSelector();
            m_CameraSelector.SetMode(HandCameraMode.Wide1xWithLiDAR);
            Application.targetFrameRate = SettingsStore.Current.targetRefreshHz;
            if (m_Core != null && m_Core.HandTracker != null)
                m_Core.HandTracker.SetTrackHz(SettingsStore.Current.handTrackHz);
            RefreshTelemetryAndLabels();
        }

        void RefreshTelemetryAndLabels()
        {
            if (m_TelemetryText != null)
            {
                string thermal = CardboardXR_ThermalState() switch
                {
                    1 => "Fair",
                    2 => "Serious",
                    3 => "Critical",
                    _ => "Nominal"
                };
                float cpu = CardboardXR_CpuLoadPercent();
                float gpuMb = CardboardXR_GpuAllocatedMB();
                float gpuMax = CardboardXR_GpuWorkingSetMB();
                string cpuStr = cpu >= 0f ? $"{cpu:F0}%" : "N/A";
                string gpuStr = (gpuMb >= 0f && gpuMax > 1f)
                    ? $"{Mathf.Clamp((gpuMb / gpuMax) * 100f, 0f, 100f):F0}% ({gpuMb:F0} MB)"
                    : (gpuMb >= 0f ? $"{gpuMb:F0} MB" : "N/A");
                string camStatus = m_CameraSelector != null ? m_CameraSelector.GetCameraStatus() : "1x + LiDAR";
                m_TelemetryText.text = $"Temp: {thermal}  •  CPU: {cpuStr}  •  GPU: {gpuStr}  •  {camStatus}";
            }
            if (m_CameraButton != null)
            {
                m_CameraButton.Text = FormatCameraLabel();
                m_CameraButton.Selected = SettingsStore.Current.cameraMode == (int)HandCameraMode.UltraWide05xNoLiDAR;
            }
            if (m_RefreshButton != null)
                m_RefreshButton.Text = FormatRefreshLabel();
            if (m_ResolutionButton != null)
                m_ResolutionButton.Text = FormatResolutionLabel();
            if (m_PerfButton != null)
                m_PerfButton.Text = FormatHandRateLabel();
            if (m_LayoutButton != null)
                m_LayoutButton.Text = FormatLayoutLabel();
            if (m_IpdButton != null)
                m_IpdButton.Text = FormatIpdLabel();
            if (m_ViewButton != null)
                m_ViewButton.Text = FormatViewLabel();
        }

        static string FormatCameraLabel() =>
            SettingsStore.Current.cameraMode == (int)HandCameraMode.UltraWide05xNoLiDAR
                ? "Cam: 0.5x UW"
                : "Cam: 1x+LiDAR";

        static string FormatRefreshLabel() => $"Hz: {SettingsStore.Current.targetRefreshHz}";

        static string FormatResolutionLabel() =>
            $"{SettingsStore.Current.streamWidth}x{SettingsStore.Current.streamHeight}";

        static string FormatHandRateLabel() =>
            SettingsStore.Current.handTrackHz < 0 ? "Hands: Auto" : $"Hands: {SettingsStore.Current.handTrackHz} Hz";

        static string FormatLayoutLabel() => (ViewerLayoutPreset)SettingsStore.Current.viewerLayout switch
        {
            ViewerLayoutPreset.GoogleCardboardV1 => "Cardboard v1",
            ViewerLayoutPreset.GoogleCardboardV2 => "Cardboard v2",
            ViewerLayoutPreset.WideFovViewer => "Wide-FOV",
            _ => "Flat View"
        };

        static string FormatIpdLabel() => $"IPD: {SettingsStore.Current.ipdMm:F0} mm";

        static string FormatViewLabel() => $"Zoom: {SettingsStore.Current.viewScale:F2}x";
    }
}
