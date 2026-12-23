using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using CardboardXR.Hands;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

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
        M3Button m_SharpenButton;
        HandCameraModeSelector m_CameraSelector;
        float m_NextTelemetry;
        float m_CopyToastUntil;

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
            var glass = M3Theme.WithAlpha(M3Theme.SurfaceContainer, k_GlassOpacity);
            m_Panel = WorldUi.Panel("Settings Panel", transform, new Vector2(468f, 412f), M3Theme.k_PanelDistance, glass);
            WorldUi.PlaceInFront(m_Panel, m_Core.Head, M3Theme.k_PanelDistance, -10f);

            M3.Text("SettingsTitle", m_Panel, "Settings",
                M3Theme.Type.TitleMedium, new Vector2(-24f, 158f), new Vector2(372f, 30f), M3Theme.OnSurface);
            M3.IconButton("ClosePanel", m_Panel, "close", M3Button.Variant.Text,
                new Vector2(198f, 158f), () => { if (m_Panel != null) m_Panel.gameObject.SetActive(false); });

            m_TelemetryText = M3.Text("Telemetry", m_Panel, "Temp: Nominal  •  CPU: --  •  GPU: --",
                M3Theme.Type.BodyMedium, new Vector2(0f, 114f), new Vector2(428f, 30f), M3Theme.OnSurfaceVariant);

            m_CameraButton = M3.Button("CameraMode", m_Panel, FormatCameraLabel(), M3Button.Variant.Tonal,
                new Vector2(-138f, 52f), ToggleCamera, width: 128f);

            m_RefreshButton = M3.Button("RefreshRate", m_Panel, FormatRefreshLabel(), M3Button.Variant.Tonal,
                new Vector2(0f, 52f), CycleRefreshRate, width: 128f);

            m_ResolutionButton = M3.Button("Resolution", m_Panel, FormatResolutionLabel(), M3Button.Variant.Tonal,
                new Vector2(138f, 52f), CycleResolution, width: 128f);

            m_PerfButton = M3.Button("PerfMode", m_Panel, FormatHandRateLabel(), M3Button.Variant.Outlined,
                new Vector2(-138f, -16f), CycleHandRate, width: 128f);

            m_LayoutButton = M3.Button("ViewerLayout", m_Panel, FormatLayoutLabel(), M3Button.Variant.Outlined,
                new Vector2(0f, -16f), CycleLayout, width: 128f);

            m_IpdButton = M3.Button("IpdStep", m_Panel, FormatIpdLabel(), M3Button.Variant.Outlined,
                new Vector2(138f, -16f), CycleIpd, width: 128f);

            m_ViewButton = M3.Button("ViewScale", m_Panel, FormatViewLabel(), M3Button.Variant.Outlined,
                new Vector2(-138f, -84f), CycleViewScale, width: 128f);

            M3.Button("CopyPcJson", m_Panel, "Copy PC JSON", M3Button.Variant.Outlined,
                new Vector2(0f, -84f), CopyPcConfig, width: 128f);

            M3.Button("ResetDefaults", m_Panel, "Reset", M3Button.Variant.Outlined,
                new Vector2(138f, -84f), ResetAll, width: 128f);

            m_SharpenButton = M3.Button("SharpenMode", m_Panel, FormatSharpenLabel(), M3Button.Variant.Tonal,
                new Vector2(0f, -152f), CycleSharpen, width: 200f);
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
            m_CopyToastUntil = Time.unscaledTime + 3.0f;
            if (m_TelemetryText != null)
                m_TelemetryText.text = "Copied default.vrsettings JSON";
        }

        void CycleSharpen()
        {
            var enhancer = FindAnyObjectByType<VideoEnhancerController>();
            if (enhancer == null)
            {
                var host = new GameObject("CardboardXR_VideoEnhancer");
                DontDestroyOnLoad(host);
                enhancer = host.AddComponent<VideoEnhancerController>();
            }
            enhancer.CyclePreset();
            RefreshTelemetryAndLabels();
        }

        void ResetAll()
        {
            SettingsStore.ResetDefaults();
            EnsureCameraSelector();
            m_CameraSelector.SetMode(HandCameraMode.Wide1xWithLiDAR);
            Application.targetFrameRate = SettingsStore.Current.targetRefreshHz;
            if (m_Core != null && m_Core.HandTracker != null)
                m_Core.HandTracker.SetTrackHz(SettingsStore.Current.handTrackHz);
            var enhancer = FindAnyObjectByType<VideoEnhancerController>();
            if (enhancer != null)
                enhancer.ApplyPreset(VideoEnhancePreset.X1);
            RefreshTelemetryAndLabels();
        }

        void RefreshTelemetryAndLabels()
        {
            if (m_TelemetryText != null && Time.unscaledTime >= m_CopyToastUntil)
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
            if (m_SharpenButton != null)
                m_SharpenButton.Text = FormatSharpenLabel();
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

        static string FormatSharpenLabel()
        {
            var enhancer = FindAnyObjectByType<VideoEnhancerController>();
            return enhancer != null ? VideoEnhancerController.FormatLabel(enhancer.Preset) : "Sharpen: 1x";
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void InstallFloatingTabEntry()
        {
            Application.targetFrameRate = SettingsStore.Current.targetRefreshHz;
            if (FindAnyObjectByType<SettingsTabInstaller>() != null)
                return;
            var host = new GameObject("CardboardXR_SettingsTabInstaller");
            DontDestroyOnLoad(host);
            if (FindAnyObjectByType<HandCameraModeSelector>() == null)
                host.AddComponent<HandCameraModeSelector>();
            if (FindAnyObjectByType<VideoEnhancerController>() == null)
                host.AddComponent<VideoEnhancerController>();
            host.AddComponent<SettingsTabInstaller>();
        }

        sealed class SettingsTabInstaller : MonoBehaviour
        {
            const BindingFlags kFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            bool m_Installed;
            Settings m_ActiveInstance;
            CoreServices m_CachedCore;

            IEnumerator Start()
            {
                for (int attempt = 0; attempt < 40 && !m_Installed; attempt++)
                {
                    TryInjectTab();
                    if (!m_Installed)
                        yield return new WaitForSecondsRealtime(0.25f);
                }
            }

            void TryInjectTab()
            {
                var allButtons = FindObjectsByType<M3Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                M3Button template = null;
                float bestArea = -1f;
                foreach (var btn in allButtons)
                {
                    if (btn == null)
                        continue;
                    string label = btn.Text ?? string.Empty;
                    if (string.Equals(label.Trim(), "Settings", StringComparison.OrdinalIgnoreCase))
                    {
                        m_Installed = true;
                        return;
                    }
                    // Target the 6DoF VR Headset app tile specifically (largest matching tile, never a bar chip).
                    if (label.IndexOf("6DoF", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var rt = btn.transform as RectTransform;
                        float area = rt != null ? Mathf.Abs(rt.rect.width * rt.rect.height) : 1f;
                        if (area > bestArea)
                        {
                            bestArea = area;
                            template = btn;
                        }
                    }
                }
                if (template == null || template.transform.parent == null)
                    return;

                var parent = template.transform.parent;
                var cloneObj = Instantiate(template.gameObject, parent);
                cloneObj.name = "SettingsAppTile";
                cloneObj.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);

                var cloneRt = cloneObj.transform as RectTransform;
                var tplRt = template.transform as RectTransform;
                if (cloneRt != null && tplRt != null && parent.GetComponent("LayoutGroup") == null)
                {
                    float maxX = tplRt.anchoredPosition.x;
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var childRt = parent.GetChild(i) as RectTransform;
                        if (childRt != null && childRt != cloneRt && childRt.anchoredPosition.x > maxX)
                            maxX = childRt.anchoredPosition.x;
                    }
                    float step = Mathf.Max(tplRt.rect.width + 12f, 120f);
                    cloneRt.anchoredPosition = new Vector2(maxX + step, tplRt.anchoredPosition.y);
                }

                var cloneBtn = cloneObj.GetComponent<M3Button>();
                if (cloneBtn != null)
                {
                    cloneBtn.Text = "Settings";
                    cloneBtn.Selected = false;
                    foreach (var f in cloneBtn.GetType().GetFields(kFlags))
                    {
                        if (f.FieldType == typeof(Action))
                        {
                            f.SetValue(cloneBtn, (Action)ToggleSettingsPanel);
                        }
                        else if (f.FieldType.Name.IndexOf("UnityEvent", StringComparison.Ordinal) >= 0)
                        {
                            var fresh = Activator.CreateInstance(f.FieldType);
                            if (fresh != null)
                            {
                                f.SetValue(cloneBtn, fresh);
                                foreach (var m in f.FieldType.GetMethods(kFlags))
                                {
                                    var ps = m.GetParameters();
                                    if (m.Name == "AddListener" && ps.Length == 1 && typeof(Delegate).IsAssignableFrom(ps[0].ParameterType))
                                    {
                                        var del = Delegate.CreateDelegate(ps[0].ParameterType, this, nameof(ToggleSettingsPanel), false);
                                        if (del != null)
                                        {
                                            m.Invoke(fresh, new object[] { del });
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                foreach (var tmp in cloneObj.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (!string.Equals(tmp.text.Trim(), "close", StringComparison.OrdinalIgnoreCase) &&
                        tmp.text.Trim().Length > 2)
                        tmp.text = "Settings";
                }

                // Rebind any UnityEvent onClick field on child components via reflection without requiring UnityEngine.UI import.
                foreach (var comp in cloneObj.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null)
                        continue;
                    var onClickProp = comp.GetType().GetProperty("onClick", kFlags);
                    if (onClickProp != null && onClickProp.CanRead)
                    {
                        var ev = onClickProp.GetValue(comp, null);
                        if (ev != null)
                        {
                            var evType = ev.GetType();
                            evType.GetMethod("RemoveAllListeners", Type.EmptyTypes)?.Invoke(ev, null);
                            if (onClickProp.CanWrite)
                            {
                                var fresh = Activator.CreateInstance(evType);
                                if (fresh != null)
                                {
                                    ev = fresh;
                                    onClickProp.SetValue(comp, ev, null);
                                }
                            }
                            foreach (var m in evType.GetMethods(kFlags))
                            {
                                var ps = m.GetParameters();
                                if (m.Name == "AddListener" && ps.Length == 1 && typeof(Delegate).IsAssignableFrom(ps[0].ParameterType))
                                {
                                    var del = Delegate.CreateDelegate(ps[0].ParameterType, this, nameof(ToggleSettingsPanel), false);
                                    if (del != null)
                                    {
                                        m.Invoke(ev, new object[] { del });
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }

                m_Installed = true;
            }

            CoreServices ResolveCoreServices()
            {
                if (m_CachedCore != null)
                    return m_CachedCore;
                foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (mb == null)
                        continue;
                    var t = mb.GetType();
                    foreach (var f in t.GetFields(kFlags))
                    {
                        if (f.FieldType == typeof(CoreServices))
                        {
                            var val = f.GetValue(mb) as CoreServices;
                            if (val != null)
                            {
                                m_CachedCore = val;
                                return val;
                            }
                        }
                    }
                    foreach (var p in t.GetProperties(kFlags))
                    {
                        if (p.PropertyType == typeof(CoreServices) && p.CanRead && p.GetIndexParameters().Length == 0)
                        {
                            var val = p.GetValue(mb, null) as CoreServices;
                            if (val != null)
                            {
                                m_CachedCore = val;
                                return val;
                            }
                        }
                    }
                }
                return null;
            }

            void ToggleSettingsPanel()
            {
                if (m_ActiveInstance != null && m_ActiveInstance.m_Panel != null)
                {
                    bool next = !m_ActiveInstance.m_Panel.gameObject.activeSelf;
                    m_ActiveInstance.m_Panel.gameObject.SetActive(next);
                    if (next)
                    {
                        if (m_ActiveInstance.m_Core != null && m_ActiveInstance.m_Core.Head != null)
                            WorldUi.PlaceInFront(m_ActiveInstance.m_Panel, m_ActiveInstance.m_Core.Head, M3Theme.k_PanelDistance, -10f);
                        m_ActiveInstance.RefreshTelemetryAndLabels();
                    }
                    return;
                }

                var core = ResolveCoreServices();
                if (core == null)
                    return;

                if (m_ActiveInstance == null)
                {
                    var panelHost = new GameObject("Settings");
                    DontDestroyOnLoad(panelHost);
                    m_ActiveInstance = panelHost.AddComponent<Settings>();
                }
                m_ActiveInstance.OnDemoEnter(core);
            }
        }
    }
}
