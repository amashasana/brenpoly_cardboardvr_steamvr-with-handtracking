using System;
using System.Net;
using System.Runtime.InteropServices;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos.Prefs
{
    /// <summary>
    /// Liquid Glass Preferences app: phone hardware monitor (CPU, GPU, Celsius temperature, battery, display Hz),
    /// Light/Dark theme switcher, PCVR streaming settings, and Cardboard viewer optics/resolution.
    /// </summary>
    public class PrefsDemo : Demo
    {
        public const string k_PrefIp = "PcVr_Ip";
        public const string k_PrefPort = "PcVr_Port";
        public const string k_PrefHands = "PcVr_Hands";
        public const string k_PrefVideo = "PcVr_Video";
        public const string k_PrefHandHz = "PcVr_HandHz";
        public const string k_PrefFramed = "PcVr_Framed";
        public const string k_PrefSmooth = "PcVr_Smooth";

        public const string k_DefaultIp = "192.168.8.137";
        public const int k_DefaultPort = 9946;

        const float k_TelemetryInterval = 0.75f;
        const float k_DarkGlassOpacity = 0.72f;
        const float k_LightGlassOpacity = 0.82f;

        static readonly int[] k_RefreshOptions = { 60, 90, 120 };
        static readonly int[,] k_ResolutionOptions = { { 1280, 640 }, { 1600, 800 }, { 1920, 960 }, { 2560, 1280 } };
        static readonly int[] k_HandRates = { 60, -1, 30, 20 }; // 60=60Hz, -1=Auto(Thermal)
        static readonly ViewerLayoutPreset[] k_Layouts =
        {
            ViewerLayoutPreset.GoogleCardboardV1,
            ViewerLayoutPreset.GoogleCardboardV2,
            ViewerLayoutPreset.WideFovViewer,
            ViewerLayoutPreset.FlatUnwarped
        };

        CoreServices m_Core;
        HandCameraModeSelector m_CameraSelector;
        TouchScreenKeyboard m_Keyboard;

        RectTransform m_Panel;
        Image m_PanelImage;
        Image m_InfoCard;
        TMP_Text m_TitleIcon;
        TMP_Text m_TitleText;
        TMP_Text m_InfoPrimary;
        TMP_Text m_InfoSecondary;

        M3Button[] m_TabButtons;
        RectTransform[] m_TabGroups;
        int m_ActiveTab;

        // Tab 0: Monitor & Theme
        M3Button m_ThemeButton;
        M3Button m_CameraButton;
        M3Button m_RefreshButton;

        // Tab 1: PCVR
        M3Button m_EditIpButton;
        M3Button m_HandsButton;
        M3Button m_VideoButton;
        M3Button m_HandRateButton;
        M3Button m_FormatButton;
        M3Button m_SmoothButton;

        // Tab 2: Viewer
        M3Button m_LayoutButton;
        M3Button m_IpdButton;
        M3Button m_ZoomButton;
        M3Button m_ResolutionButton;

        float m_NextTelemetry;
        float m_ToastUntil;
        string m_ToastMessage = "";
        bool m_PanelHiddenByUser;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int CardboardXR_ThermalState();
        [DllImport("__Internal")] static extern int CardboardXR_ScreenMaximumFramesPerSecond();
        [DllImport("__Internal")] static extern float CardboardXR_CpuLoadPercent();
        [DllImport("__Internal")] static extern float CardboardXR_GpuAllocatedMB();
        [DllImport("__Internal")] static extern float CardboardXR_GpuWorkingSetMB();
        [DllImport("__Internal")] static extern float CardboardXR_BatteryLevelPercent();
        [DllImport("__Internal")] static extern int CardboardXR_BatteryState();
        [DllImport("__Internal")] static extern float CardboardXR_EstimatedTempCelsius();
#else
        static int CardboardXR_ThermalState() => 0;
        static int CardboardXR_ScreenMaximumFramesPerSecond() => 60;
        static float CardboardXR_CpuLoadPercent() => 12.4f;
        static float CardboardXR_GpuAllocatedMB() => 96.0f;
        static float CardboardXR_GpuWorkingSetMB() => 1024.0f;
        static float CardboardXR_BatteryLevelPercent() => 85.0f;
        static int CardboardXR_BatteryState() => 1;
        static float CardboardXR_EstimatedTempCelsius() => 31.8f;
#endif

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            m_PanelHiddenByUser = false;
            M3Theme.SetDarkMode(SettingsStore.Current.darkMode, persist: true);
            EnsureCameraSelector();
            BuildPanel();
            M3Theme.ThemeChanged += ApplyThemeColors;
            if (m_Core != null && m_Core.Settings != null)
                m_Core.Settings.OpenChanged += OnSettingsOpenChanged;
            m_NextTelemetry = 0f;
            RefreshUi();
        }

        public override void OnDemoExit(CoreServices core)
        {
            M3Theme.ThemeChanged -= ApplyThemeColors;
            if (m_Core != null && m_Core.Settings != null)
                m_Core.Settings.OpenChanged -= OnSettingsOpenChanged;
            m_Keyboard = null;
            if (m_Panel != null)
            {
                Destroy(m_Panel.gameObject);
                m_Panel = null;
            }
            m_PanelImage = null;
            m_InfoCard = null;
            m_Core = null;
        }

        void OnDestroy()
        {
            M3Theme.ThemeChanged -= ApplyThemeColors;
            if (m_Core != null && m_Core.Settings != null)
                m_Core.Settings.OpenChanged -= OnSettingsOpenChanged;
        }

        void Update()
        {
            PollKeyboard();
            if (m_Panel == null || Time.unscaledTime < m_NextTelemetry)
                return;
            m_NextTelemetry = Time.unscaledTime + k_TelemetryInterval;
            RefreshUi();
        }

        void EnsureCameraSelector()
        {
            if (m_CameraSelector == null)
            {
                m_CameraSelector = FindAnyObjectByType<HandCameraModeSelector>();
                if (m_CameraSelector == null)
                    m_CameraSelector = gameObject.AddComponent<HandCameraModeSelector>();
            }
            var tracker = m_Core != null && m_Core.HandTracker != null
                ? m_Core.HandTracker
                : FindAnyObjectByType<HandTracker>();
            m_CameraSelector.BindDependencies(tracker);
        }

        void BuildPanel()
        {
            m_Panel = WorldUi.Panel("Prefs Panel", transform, new Vector2(560f, 404f), M3Theme.k_PanelDistance, GlassColor());
            m_PanelImage = m_Panel.GetComponent<Image>();
            if (m_Core != null && m_Core.Head != null)
                WorldUi.PlaceInFront(m_Panel, m_Core.Head, M3Theme.k_PanelDistance, -8f);

            m_TitleIcon = M3.Icon("TitleIcon", m_Panel, "handyman", 24f, new Vector2(-232f, 162f), M3Theme.Primary);
            m_TitleText = M3.Text("Title", m_Panel, "Prefs",
                M3Theme.Type.TitleLarge, new Vector2(-148f, 162f), new Vector2(132f, 32f),
                M3Theme.OnSurface, TextAlignmentOptions.Left);
            M3.IconButton("ClosePanel", m_Panel, "close", M3Button.Variant.Text,
                new Vector2(232f, 162f), HidePanel);

            m_TabButtons = M3.Segments("PrefsTabs", m_Panel, new[] { "Monitor", "PCVR", "Viewer" },
                new Vector2(0f, 94f), 164f, SelectTab);

            m_InfoCard = M3.Surface("InfoCard", m_Panel, new Vector2(0f, 20f), new Vector2(504f, 66f),
                CardColor(), M3Theme.k_ShapeLarge);
            m_InfoPrimary = M3.Text("InfoPrimary", m_InfoCard.rectTransform, "",
                M3Theme.Type.BodyLarge, new Vector2(0f, 13f), new Vector2(476f, 24f), M3Theme.OnSurface);
            m_InfoSecondary = M3.Text("InfoSecondary", m_InfoCard.rectTransform, "",
                M3Theme.Type.BodyMedium, new Vector2(0f, -13f), new Vector2(476f, 22f), M3Theme.OnSurfaceVariant);

            m_TabGroups = new RectTransform[3];

            // Tab 0: Monitor & Theme (3x 162dp buttons on Row 1, 2x 246dp buttons on Row 2)
            var monitorGroup = WorldUi.CreateGroup("TabMonitor", m_Panel);
            m_ThemeButton = M3.Button("ThemeToggle", monitorGroup, FormatThemeLabel(), M3Button.Variant.Tonal,
                new Vector2(-171f, -58f), ToggleTheme, icon: M3Theme.IsDarkMode ? "dark_mode" : "light_mode", width: 162f);
            m_CameraButton = M3.Button("CameraMode", monitorGroup, FormatCameraLabel(), M3Button.Variant.Tonal,
                new Vector2(0f, -58f), ToggleCamera, width: 162f);
            m_RefreshButton = M3.Button("RefreshRate", monitorGroup, FormatRefreshLabel(), M3Button.Variant.Tonal,
                new Vector2(171f, -58f), CycleRefreshRate, width: 162f);

            M3.Button("CopyPcJson", monitorGroup, "Copy PC JSON", M3Button.Variant.Outlined,
                new Vector2(-129f, -126f), CopyPcConfig, width: 246f);
            M3.Button("ResetDefaults", monitorGroup, "Reset Defaults", M3Button.Variant.Outlined,
                new Vector2(129f, -126f), ResetAll, width: 246f);
            m_TabGroups[0] = monitorGroup;

            // Tab 1: PCVR (3x 162dp buttons per row)
            var pcvrGroup = WorldUi.CreateGroup("TabPcvr", m_Panel);
            m_EditIpButton = M3.Button("EditIp", pcvrGroup, "Edit IP", M3Button.Variant.Tonal,
                new Vector2(-171f, -58f), OpenIpKeyboard, width: 162f);
            m_HandsButton = M3.Button("HandsToggle", pcvrGroup, FormatHandsLabel(), M3Button.Variant.Tonal,
                new Vector2(0f, -58f), ToggleHands, width: 162f);
            m_VideoButton = M3.Button("VideoToggle", pcvrGroup, FormatVideoLabel(), M3Button.Variant.Tonal,
                new Vector2(171f, -58f), ToggleVideo, width: 162f);

            m_HandRateButton = M3.Button("HandRate", pcvrGroup, FormatHandRateLabel(), M3Button.Variant.Outlined,
                new Vector2(-171f, -126f), CycleHandRate, width: 162f);
            m_FormatButton = M3.Button("PacketFormat", pcvrGroup, FormatPacketLabel(), M3Button.Variant.Outlined,
                new Vector2(0f, -126f), TogglePacketFormat, width: 162f);
            m_SmoothButton = M3.Button("HeadSmooth", pcvrGroup, FormatSmoothLabel(), M3Button.Variant.Outlined,
                new Vector2(171f, -126f), ToggleSmooth, width: 162f);
            m_TabGroups[1] = pcvrGroup;

            // Tab 2: Viewer (2x 246dp buttons per row)
            var viewerGroup = WorldUi.CreateGroup("TabViewer", m_Panel);
            m_LayoutButton = M3.Button("ViewerLayout", viewerGroup, FormatLayoutLabel(), M3Button.Variant.Tonal,
                new Vector2(-129f, -58f), CycleLayout, width: 246f);
            m_IpdButton = M3.Button("IpdStep", viewerGroup, FormatIpdLabel(), M3Button.Variant.Tonal,
                new Vector2(129f, -58f), CycleIpd, width: 246f);
            m_ZoomButton = M3.Button("ViewScale", viewerGroup, FormatViewLabel(), M3Button.Variant.Outlined,
                new Vector2(-129f, -126f), CycleViewScale, width: 246f);
            m_ResolutionButton = M3.Button("Resolution", viewerGroup, FormatResolutionLabel(), M3Button.Variant.Outlined,
                new Vector2(129f, -126f), CycleResolution, width: 246f);
            m_TabGroups[2] = viewerGroup;

            SelectTab(0);
        }

        void SelectTab(int index)
        {
            m_ActiveTab = Mathf.Clamp(index, 0, m_TabGroups.Length - 1);
            for (int i = 0; i < m_TabButtons.Length; i++)
                m_TabButtons[i].Selected = i == m_ActiveTab;
            for (int i = 0; i < m_TabGroups.Length; i++)
                m_TabGroups[i].gameObject.SetActive(i == m_ActiveTab);
            RefreshUi();
        }

        void ApplyThemeColors()
        {
            if (m_PanelImage != null)
                m_PanelImage.color = GlassColor();
            if (m_InfoCard != null)
                m_InfoCard.color = CardColor();
            if (m_TitleIcon != null)
                m_TitleIcon.color = M3Theme.Primary;
            if (m_TitleText != null)
                m_TitleText.color = M3Theme.OnSurface;
            if (m_InfoPrimary != null)
                m_InfoPrimary.color = M3Theme.OnSurface;
            if (m_InfoSecondary != null)
                m_InfoSecondary.color = M3Theme.OnSurfaceVariant;
        }

        static Color GlassColor() => M3Theme.WithAlpha(M3Theme.SurfaceContainer,
            M3Theme.IsDarkMode ? k_DarkGlassOpacity : k_LightGlassOpacity);

        static Color CardColor() => M3Theme.WithAlpha(M3Theme.SurfaceContainerHigh,
            M3Theme.IsDarkMode ? 0.78f : 0.90f);

        void ToggleTheme()
        {
            bool nextDark = !M3Theme.IsDarkMode;
            SettingsStore.Current.darkMode = nextDark;
            SettingsStore.Save();
            M3Theme.SetDarkMode(nextDark, persist: true);
            RefreshUi();
        }

        void ToggleCamera()
        {
            EnsureCameraSelector();
            m_CameraSelector.ToggleMode();
            RefreshUi();
        }

        void CycleRefreshRate()
        {
            var d = SettingsStore.Current;
            int maxHz = Mathf.Max(60, CardboardXR_ScreenMaximumFramesPerSecond());
            if (maxHz < 90)
            {
                d.targetRefreshHz = 60;
                Application.targetFrameRate = 60;
                DisplayRefreshRate.Request(60);
                SettingsStore.Save();
                ShowToast($"Display max refresh rate is {maxHz} Hz");
                RefreshUi();
                return;
            }
            int idx = Array.IndexOf(k_RefreshOptions, d.targetRefreshHz);
            int next = k_RefreshOptions[(idx + 1) % k_RefreshOptions.Length];
            if (next > maxHz)
                next = k_RefreshOptions[0];
            d.targetRefreshHz = next;
            Application.targetFrameRate = d.targetRefreshHz;
            DisplayRefreshRate.Request(d.targetRefreshHz);
            SettingsStore.Save();
            RefreshUi();
        }

        void OpenIpKeyboard()
        {
            var ip = PlayerPrefs.GetString(k_PrefIp, k_DefaultIp);
            var port = PlayerPrefs.GetInt(k_PrefPort, k_DefaultPort);
            if (!TouchScreenKeyboard.isSupported)
            {
                ShowToast($"Endpoint: {ip}:{port} (Touch keyboard mobile-only)");
                return;
            }
            m_Keyboard = TouchScreenKeyboard.Open($"{ip}:{port}", TouchScreenKeyboardType.NumbersAndPunctuation,
                autocorrection: false, multiline: false, secure: false, alert: false,
                textPlaceholder: $"{k_DefaultIp}:{k_DefaultPort}");
        }

        void PollKeyboard()
        {
            if (m_Keyboard == null)
                return;
            if (m_Keyboard.status == TouchScreenKeyboard.Status.Done)
            {
                var input = m_Keyboard.text;
                m_Keyboard = null;
                var currentPort = PlayerPrefs.GetInt(k_PrefPort, k_DefaultPort);
                if (TryParseHostPort(input, currentPort, out var ip, out var port, out var error))
                {
                    PlayerPrefs.SetString(k_PrefIp, ip);
                    PlayerPrefs.SetInt(k_PrefPort, port);
                    PlayerPrefs.Save();
                    ShowToast($"Saved PC endpoint {ip}:{port}");
                }
                else
                {
                    ShowToast(error);
                }
                RefreshUi();
            }
            else if (m_Keyboard.status == TouchScreenKeyboard.Status.Canceled ||
                     m_Keyboard.status == TouchScreenKeyboard.Status.LostFocus)
            {
                m_Keyboard = null;
            }
        }

        void ToggleHands()
        {
            bool next = PlayerPrefs.GetInt(k_PrefHands, 0) == 0;
            PlayerPrefs.SetInt(k_PrefHands, next ? 1 : 0);
            PlayerPrefs.Save();
            RefreshUi();
        }

        void ToggleVideo()
        {
            bool next = PlayerPrefs.GetInt(k_PrefVideo, 1) == 0;
            PlayerPrefs.SetInt(k_PrefVideo, next ? 1 : 0);
            PlayerPrefs.Save();
            RefreshUi();
        }

        void CycleHandRate()
        {
            int idx = Mathf.Clamp(PlayerPrefs.GetInt(k_PrefHandHz, 0), 0, k_HandRates.Length - 1);
            idx = (idx + 1) % k_HandRates.Length;
            PlayerPrefs.SetInt(k_PrefHandHz, idx);
            PlayerPrefs.Save();
            int rate = k_HandRates[idx];
            SettingsStore.Current.handTrackHz = rate;
            SettingsStore.Save();
            if (m_Core?.HandTracker != null)
                m_Core.HandTracker.SetTrackHz(rate == 60 ? 0 : rate);
            RefreshUi();
        }

        void TogglePacketFormat()
        {
            bool next = PlayerPrefs.GetInt(k_PrefFramed, 0) == 0;
            PlayerPrefs.SetInt(k_PrefFramed, next ? 1 : 0);
            PlayerPrefs.Save();
            RefreshUi();
        }

        void ToggleSmooth()
        {
            bool next = PlayerPrefs.GetInt(k_PrefSmooth, 1) == 0;
            PlayerPrefs.SetInt(k_PrefSmooth, next ? 1 : 0);
            PlayerPrefs.Save();
            RefreshUi();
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
            PlayerPrefs.SetFloat("cbxr_ipd_mm", d.ipdMm);
            PlayerPrefs.Save();
            SettingsStore.Save();
            ApplyViewerToRig();
            RefreshUi();
        }

        void CycleIpd()
        {
            var d = SettingsStore.Current;
            d.ipdMm = d.ipdMm >= 73.5f ? 56.0f : Mathf.Round(d.ipdMm + 2.0f);
            PlayerPrefs.SetFloat("cbxr_ipd_mm", d.ipdMm);
            PlayerPrefs.Save();
            SettingsStore.Save();
            ApplyViewerToRig();
            RefreshUi();
        }

        void CycleViewScale()
        {
            var d = SettingsStore.Current;
            d.viewScale = d.viewScale >= 1.195f ? 0.85f : Mathf.Round((d.viewScale + 0.05f) * 20f) / 20f;
            SettingsStore.Save();
            ApplyViewerToRig();
            RefreshUi();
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
            RefreshUi();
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
            ShowToast("Copied default.vrsettings JSON to clipboard");
        }

        void ResetAll()
        {
            SettingsStore.ResetDefaults();
            M3Theme.SetDarkMode(SettingsStore.Current.darkMode, persist: true);
            PlayerPrefs.SetString(k_PrefIp, k_DefaultIp);
            PlayerPrefs.SetInt(k_PrefPort, k_DefaultPort);
            PlayerPrefs.SetInt(k_PrefHands, 0);
            PlayerPrefs.SetInt(k_PrefVideo, 1);
            PlayerPrefs.SetInt(k_PrefHandHz, 0);
            PlayerPrefs.SetInt(k_PrefFramed, 0);
            PlayerPrefs.SetInt(k_PrefSmooth, 1);
            PlayerPrefs.SetFloat("cbxr_ipd_mm", SettingsStore.Current.ipdMm);
            PlayerPrefs.Save();

            EnsureCameraSelector();
            m_CameraSelector.SetMode(HandCameraMode.Wide1xWithLiDAR);
            Application.targetFrameRate = SettingsStore.Current.targetRefreshHz;
            DisplayRefreshRate.Request(SettingsStore.Current.targetRefreshHz);
            if (m_Core?.HandTracker != null)
                m_Core.HandTracker.SetTrackHz(0);
            ApplyViewerToRig();
            ShowToast("All preferences reset to defaults");
            RefreshUi();
        }

        void ApplyViewerToRig()
        {
            var rig = FindAnyObjectByType<StereoRig>();
            if (rig != null)
                rig.Viewer = BuildViewerParams(SettingsStore.Current);
        }

        public static ViewerParams BuildViewerParams(SettingsData d)
        {
            var preset = (ViewerLayoutPreset)d.viewerLayout;
            float baseFov = preset switch
            {
                ViewerLayoutPreset.GoogleCardboardV1 => 40f,
                ViewerLayoutPreset.GoogleCardboardV2 => 45f,
                ViewerLayoutPreset.WideFovViewer => 50f,
                _ => 42f,
            };
            float scaledFov = Mathf.Clamp(baseFov / Mathf.Clamp(d.viewScale, 0.80f, 1.25f), 25f, 65f);
            return new ViewerParams
            {
                vendor = "CardboardXR",
                model = FormatLayoutName(preset),
                screenToLensDistance = preset == ViewerLayoutPreset.GoogleCardboardV1 ? 0.042f : 0.039f,
                interLensDistance = d.ipdMm * 0.001f,
                leftEyeFieldOfViewAngles = new[] { scaledFov, scaledFov, scaledFov, scaledFov },
                verticalAlignment = ViewerParams.VerticalAlignment.Bottom,
                trayToLensDistance = 0.035f,
                distortionCoefficients = new[] { d.distortionK1, d.distortionK2 },
                primaryButton = ViewerParams.ButtonType.Touch,
            };
        }

        void ShowToast(string message)
        {
            m_ToastMessage = message;
            m_ToastUntil = Time.unscaledTime + 3.0f;
            if (m_InfoPrimary != null)
                m_InfoPrimary.text = message;
        }

        void RefreshUi()
        {
            bool showingToast = Time.unscaledTime < m_ToastUntil && !string.IsNullOrEmpty(m_ToastMessage);

            if (m_InfoPrimary != null && m_InfoSecondary != null)
            {
                if (m_ActiveTab == 0)
                {
                    // Sample CPU load first so EstimatedTempCelsius reads the current tick's CPU offset.
                    float cpu = CardboardXR_CpuLoadPercent();
                    float tempC = CardboardXR_EstimatedTempCelsius();
                    string thermal = FormatThermalTier(CardboardXR_ThermalState());
                    float gpuMb = CardboardXR_GpuAllocatedMB();
                    float gpuMax = CardboardXR_GpuWorkingSetMB();
                    string cpuStr = cpu >= 0f ? $"{cpu:F0}%" : "N/A";
                    string gpuStr = (gpuMb >= 0f && gpuMax > 1f)
                        ? $"{Mathf.Clamp((gpuMb / gpuMax) * 100f, 0f, 100f):F0}% ({gpuMb:F0} MB)"
                        : (gpuMb >= 0f ? $"{gpuMb:F0} MB" : "N/A");

                    if (!showingToast)
                        m_InfoPrimary.text = $"{tempC:F1} °C ({thermal})  •  CPU: {cpuStr}  •  GPU: {gpuStr}";

                    int maxHz = Mathf.Max(60, CardboardXR_ScreenMaximumFramesPerSecond());
                    float bat = CardboardXR_BatteryLevelPercent();
                    string batState = FormatBatteryState(CardboardXR_BatteryState());
                    string batStr = bat >= 0f ? $"{bat:F0}% ({batState})" : "N/A";
                    m_InfoSecondary.text = $"Display: {SettingsStore.Current.targetRefreshHz}/{maxHz} Hz  •  Battery: {batStr}";
                }
                else if (m_ActiveTab == 1)
                {
                    var ip = PlayerPrefs.GetString(k_PrefIp, k_DefaultIp);
                    var port = PlayerPrefs.GetInt(k_PrefPort, k_DefaultPort);
                    if (!showingToast)
                        m_InfoPrimary.text = $"PC Endpoint: {ip}:{port}";
                    bool handsOn = PlayerPrefs.GetInt(k_PrefHands, 0) != 0;
                    bool videoOn = PlayerPrefs.GetInt(k_PrefVideo, 1) != 0;
                    m_InfoSecondary.text = $"Hands: {(handsOn ? "On" : "Off")}  •  Video: {(videoOn ? "On" : "Off")}  •  {FormatPacketLabel()}";
                }
                else
                {
                    var d = SettingsStore.Current;
                    if (!showingToast)
                        m_InfoPrimary.text = $"{FormatLayoutName((ViewerLayoutPreset)d.viewerLayout)}  •  IPD: {d.ipdMm:F0} mm";
                    m_InfoSecondary.text = $"Zoom: {d.viewScale:F2}x  •  Stream: {d.streamWidth}x{d.streamHeight}  •  K1 {d.distortionK1:F2}";
                }
            }

            if (m_ThemeButton != null)
            {
                m_ThemeButton.Text = FormatThemeLabel();
                m_ThemeButton.Icon = M3Theme.IsDarkMode ? "dark_mode" : "light_mode";
                m_ThemeButton.Selected = !M3Theme.IsDarkMode;
            }
            if (m_CameraButton != null)
            {
                m_CameraButton.Text = FormatCameraLabel();
                m_CameraButton.Selected = SettingsStore.Current.cameraMode == (int)HandCameraMode.UltraWide05xNoLiDAR;
            }
            if (m_RefreshButton != null)
                m_RefreshButton.Text = FormatRefreshLabel();

            if (m_HandsButton != null)
            {
                bool hands = PlayerPrefs.GetInt(k_PrefHands, 0) != 0;
                m_HandsButton.Text = FormatHandsLabel();
                m_HandsButton.Selected = hands;
            }
            if (m_VideoButton != null)
            {
                bool video = PlayerPrefs.GetInt(k_PrefVideo, 1) != 0;
                m_VideoButton.Text = FormatVideoLabel();
                m_VideoButton.Selected = video;
            }
            if (m_HandRateButton != null)
                m_HandRateButton.Text = FormatHandRateLabel();
            if (m_FormatButton != null)
            {
                bool framed = PlayerPrefs.GetInt(k_PrefFramed, 0) != 0;
                m_FormatButton.Text = FormatPacketLabel();
                m_FormatButton.Selected = framed;
            }
            if (m_SmoothButton != null)
            {
                bool smooth = PlayerPrefs.GetInt(k_PrefSmooth, 1) != 0;
                m_SmoothButton.Text = FormatSmoothLabel();
                m_SmoothButton.Selected = smooth;
            }

            if (m_LayoutButton != null)
                m_LayoutButton.Text = FormatLayoutLabel();
            if (m_IpdButton != null)
                m_IpdButton.Text = FormatIpdLabel();
            if (m_ZoomButton != null)
                m_ZoomButton.Text = FormatViewLabel();
            if (m_ResolutionButton != null)
                m_ResolutionButton.Text = FormatResolutionLabel();
        }

        void HidePanel()
        {
            m_PanelHiddenByUser = true;
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(false);
        }

        void OnSettingsOpenChanged(bool open)
        {
            if (open)
                m_PanelHiddenByUser = false;
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(!open && !m_PanelHiddenByUser);
        }

        public static bool TryParseHostPort(string input, int defaultPort, out string ip, out int port, out string error)
        {
            ip = "";
            port = defaultPort;
            error = "";
            if (string.IsNullOrWhiteSpace(input))
            {
                error = "IP cannot be empty";
                return false;
            }
            var trimmed = input.Trim();
            var colon = trimmed.LastIndexOf(':');
            if (colon > 0 && int.TryParse(trimmed.Substring(colon + 1), out var parsedPort))
            {
                if (parsedPort < 1024 || parsedPort > 65535)
                {
                    error = "Port must be 1024-65535";
                    return false;
                }
                ip = trimmed.Substring(0, colon).Trim();
                port = parsedPort;
            }
            else
            {
                ip = trimmed;
            }
            if (!IPAddress.TryParse(ip, out _))
            {
                error = $"Invalid IP address: {ip}";
                return false;
            }
            return true;
        }

        public static string FormatThermalTier(int tier) => tier switch
        {
            1 => "Fair",
            2 => "Serious",
            3 => "Critical",
            _ => "Nominal"
        };

        public static string FormatBatteryState(int state) => state switch
        {
            2 => "Charging",
            3 => "Full",
            1 => "Battery",
            _ => "Unknown"
        };

        static string FormatThemeLabel() => M3Theme.IsDarkMode ? "Dark Mode" : "Light Mode";

        static string FormatCameraLabel() =>
            SettingsStore.Current.cameraMode == (int)HandCameraMode.UltraWide05xNoLiDAR
                ? "Cam: 0.5x UW"
                : "Cam: 1x+LiDAR";

        static string FormatRefreshLabel() => $"Hz: {SettingsStore.Current.targetRefreshHz}";

        static string FormatHandsLabel() => PlayerPrefs.GetInt(k_PrefHands, 0) != 0 ? "Hands: On" : "Hands: Off";

        static string FormatVideoLabel() => PlayerPrefs.GetInt(k_PrefVideo, 1) != 0 ? "Video: On" : "Video: Off";

        static string FormatHandRateLabel()
        {
            int idx = Mathf.Clamp(PlayerPrefs.GetInt(k_PrefHandHz, 0), 0, k_HandRates.Length - 1);
            return k_HandRates[idx] switch
            {
                < 0 => "Rate: Auto",
                _ => $"Rate: {k_HandRates[idx]} Hz"
            };
        }

        static string FormatPacketLabel() => PlayerPrefs.GetInt(k_PrefFramed, 0) != 0 ? "Sequenced UDP" : "Raw UDP";

        static string FormatSmoothLabel() => PlayerPrefs.GetInt(k_PrefSmooth, 1) != 0 ? "Smooth: On" : "Smooth: Off";

        static string FormatLayoutName(ViewerLayoutPreset preset) => preset switch
        {
            ViewerLayoutPreset.GoogleCardboardV1 => "Cardboard v1",
            ViewerLayoutPreset.GoogleCardboardV2 => "Cardboard v2",
            ViewerLayoutPreset.WideFovViewer => "Wide-FOV",
            _ => "Flat View"
        };

        static string FormatLayoutLabel() => $"Layout: {FormatLayoutName((ViewerLayoutPreset)SettingsStore.Current.viewerLayout)}";

        static string FormatIpdLabel() => $"IPD: {SettingsStore.Current.ipdMm:F0} mm";

        static string FormatViewLabel() => $"Zoom: {SettingsStore.Current.viewScale:F2}x";

        static string FormatResolutionLabel() => $"Res: {SettingsStore.Current.streamWidth}x{SettingsStore.Current.streamHeight}";
    }
}
