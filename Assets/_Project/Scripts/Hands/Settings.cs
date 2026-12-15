using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Hands
{
    public enum ViewerLayoutPreset
    {
        GoogleCardboardV1 = 0,
        GoogleCardboardV2 = 1,
        WideFovViewer = 2,
        FlatUnwarped = 3
    }

    [Serializable]
    public sealed class SettingsData
    {
        public int cameraMode = (int)HandCameraMode.Wide1xWithLiDAR;
        public int targetRefreshHz = 60;
        public int streamWidth = 1280;
        public int streamHeight = 640;
        public int streamBitrateMbps = 6;
        public int handTrackHz = -1; // -1 = Auto Thermal, 0/60 = Max, or 30/20/15/10
        public int viewerLayout = (int)ViewerLayoutPreset.GoogleCardboardV2;
        public float ipdMm = 63.0f;
        public float verticalOffsetMm = 0.0f;
        public float viewScale = 1.0f;
        public float distortionK1 = 0.34f;
        public float distortionK2 = 0.55f;
        public float uiScale = 1.0f;
        public bool highContrast = false;
    }

    /// <summary>
    /// Self-registering floating Settings tab placed alongside the 6DoF VR Headset launcher.
    /// Persists all settings in Application.persistentDataPath/cardboardxr_settings.json (no PlayerPrefs).
    /// </summary>
    public sealed class Settings : MonoBehaviour
    {
        const string k_FileName = "cardboardxr_settings.json";

        static SettingsData s_Current;
        static Settings s_Instance;

        bool m_IsOpen;
        Vector2 m_Scroll;
        float m_NextStatusRefresh;
        float m_NextResolveTime;
        bool m_Dirty;
        float m_SaveAt;
        string m_ThermalLabel = "Nominal";
        int m_MaxDisplayHz = 60;
        string m_FeedbackNote = "";

        HandTracker m_HandTracker;
        AROcclusionManager m_Occlusion;
        HandCameraModeSelector m_CameraSelector;

        public static SettingsData Current
        {
            get
            {
                if (s_Current == null)
                    Load();
                return s_Current;
            }
        }

        public static event Action<SettingsData> Changed;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int CardboardXR_ThermalState();
        [DllImport("__Internal")] static extern int CardboardXR_ScreenMaximumFramesPerSecond();
#else
        static int CardboardXR_ThermalState() => 0;
        static int CardboardXR_ScreenMaximumFramesPerSecond() => 60;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (s_Instance != null)
                return;
            Load();
            var go = new GameObject("Settings");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<Settings>();
        }

        static string ConfigPath => Path.Combine(Application.persistentDataPath, k_FileName);

        public static void Load()
        {
            s_Current = new SettingsData();
            try
            {
                var path = ConfigPath;
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var loaded = JsonUtility.FromJson<SettingsData>(json);
                        if (loaded != null)
                            s_Current = loaded;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Settings] Failed to read {k_FileName}: {e.Message}");
            }
            ClampData(s_Current);
        }

        public static void Save()
        {
            ClampData(Current);
            try
            {
                File.WriteAllText(ConfigPath, JsonUtility.ToJson(s_Current, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Settings] Failed to write {k_FileName}: {e.Message}");
            }
            Changed?.Invoke(s_Current);
        }

        static void ClampData(SettingsData d)
        {
            d.cameraMode = Mathf.Clamp(d.cameraMode, 0, 1);
            d.targetRefreshHz = d.targetRefreshHz >= 120 ? 120 : (d.targetRefreshHz >= 90 ? 90 : 60);
            d.streamWidth = Mathf.Clamp(d.streamWidth, 640, 3840) & ~1;
            d.streamHeight = Mathf.Clamp(d.streamHeight, 480, 2160) & ~1;
            d.streamBitrateMbps = Mathf.Clamp(d.streamBitrateMbps, 2, 50);
            d.viewerLayout = Mathf.Clamp(d.viewerLayout, 0, 3);
            d.ipdMm = Mathf.Clamp(d.ipdMm, 55.0f, 75.0f);
            d.verticalOffsetMm = Mathf.Clamp(d.verticalOffsetMm, -10.0f, 10.0f);
            d.viewScale = Mathf.Clamp(d.viewScale, 0.80f, 1.25f);
            d.distortionK1 = Mathf.Clamp(d.distortionK1, 0.0f, 0.80f);
            d.distortionK2 = Mathf.Clamp(d.distortionK2, 0.0f, 0.80f);
            d.uiScale = Mathf.Clamp(d.uiScale, 1.0f, 1.4f);
        }

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            ResolveSceneObjects();
            ApplyAllRuntimeSettings();
        }

        void ResolveSceneObjects()
        {
            if (m_HandTracker == null)
                m_HandTracker = FindFirstObjectByType<HandTracker>();
            if (m_Occlusion == null)
                m_Occlusion = FindFirstObjectByType<AROcclusionManager>();
            if (m_CameraSelector == null)
            {
                m_CameraSelector = FindFirstObjectByType<HandCameraModeSelector>();
                if (m_CameraSelector == null)
                    m_CameraSelector = gameObject.AddComponent<HandCameraModeSelector>();
            }
            m_CameraSelector.BindDependencies(m_HandTracker, m_Occlusion);
        }

        void ApplyAllRuntimeSettings()
        {
            var d = Current;
            m_MaxDisplayHz = Mathf.Max(60, CardboardXR_ScreenMaximumFramesPerSecond());
            var clampedHz = Mathf.Min(d.targetRefreshHz, m_MaxDisplayHz);
            Application.targetFrameRate = clampedHz;
            if (m_HandTracker != null)
                m_HandTracker.SetTrackHz(d.handTrackHz);
            if (m_CameraSelector != null)
                m_CameraSelector.SetMode((HandCameraMode)d.cameraMode);
        }

        public void SelectViewerLayout(ViewerLayoutPreset preset)
        {
            var d = Current;
            d.viewerLayout = (int)preset;
            switch (preset)
            {
                case ViewerLayoutPreset.GoogleCardboardV1:
                    d.ipdMm = 60.0f;
                    d.distortionK1 = 0.441f;
                    d.distortionK2 = 0.156f;
                    d.viewScale = 1.0f;
                    break;
                case ViewerLayoutPreset.GoogleCardboardV2:
                    d.ipdMm = 64.0f;
                    d.distortionK1 = 0.340f;
                    d.distortionK2 = 0.550f;
                    d.viewScale = 1.0f;
                    break;
                case ViewerLayoutPreset.WideFovViewer:
                    d.ipdMm = 63.0f;
                    d.distortionK1 = 0.140f;
                    d.distortionK2 = 0.050f;
                    d.viewScale = 1.08f;
                    break;
                case ViewerLayoutPreset.FlatUnwarped:
                    d.ipdMm = 63.0f;
                    d.distortionK1 = 0.0f;
                    d.distortionK2 = 0.0f;
                    d.viewScale = 1.0f;
                    break;
            }
            Save();
        }

        public string BuildPcVrSettingsSnippet()
        {
            var d = Current;
            return "{\n" +
                   $"  \"driver_cardboardxr_hmd\": {{\n" +
                   $"    \"displayWidth\": {d.streamWidth},\n" +
                   $"    \"displayHeight\": {d.streamHeight},\n" +
                   $"    \"displayHz\": {d.targetRefreshHz},\n" +
                   $"    \"videoBitrateMbps\": {d.streamBitrateMbps},\n" +
                   $"    \"userIpdMeters\": {d.ipdMm * 0.001f:F4},\n" +
                   $"    \"distortionK1\": {d.distortionK1:F3},\n" +
                   $"    \"distortionK2\": {d.distortionK2:F3}\n" +
                   "  }\n" +
                   "}";
        }

        void Update()
        {
            if (m_Dirty && Time.unscaledTime >= m_SaveAt)
            {
                m_Dirty = false;
                Save();
            }
            if (Time.unscaledTime < m_NextStatusRefresh)
                return;
            m_NextStatusRefresh = Time.unscaledTime + 1.5f;
            int thermal = CardboardXR_ThermalState();
            m_ThermalLabel = thermal switch
            {
                1 => "Fair",
                2 => "Serious (throttling recommended)",
                3 => "Critical (cool down)",
                _ => "Nominal"
            };
            m_MaxDisplayHz = Mathf.Max(60, CardboardXR_ScreenMaximumFramesPerSecond());
        }

        void OnGUI()
        {
            if ((m_HandTracker == null || m_Occlusion == null) && Time.unscaledTime >= m_NextResolveTime)
            {
                m_NextResolveTime = Time.unscaledTime + 2.0f;
                ResolveSceneObjects();
            }
            var d = Current;
            Rect safe = Screen.safeArea;
            float scale = d.uiScale;
            int baseFont = Mathf.RoundToInt(14f * scale);

            var prevBg = GUI.backgroundColor;
            var prevContent = GUI.contentColor;
            GUI.backgroundColor = d.highContrast ? Color.black : new Color(0.10f, 0.12f, 0.16f, 0.92f);
            GUI.contentColor = Color.white;

            GUIStyle btnStyle = new GUIStyle(GUI.skin.button) { fontSize = baseFont };
            GUIStyle lblStyle = new GUIStyle(GUI.skin.label) { fontSize = baseFont, wordWrap = true };
            GUIStyle hdrStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(15f * scale),
                fontStyle = FontStyle.Bold
            };

            // Floating "Settings" tab button anchored cleanly inside safe area beside the demo tab bar.
            float tabW = 112f * scale;
            float tabH = 40f * scale;
            Rect tabRect = new Rect(safe.xMax - tabW - 14f, safe.y + 12f, tabW, tabH);
            if (GUI.Button(tabRect, m_IsOpen ? "Close Settings" : "Settings", btnStyle))
            {
                m_IsOpen = !m_IsOpen;
                m_FeedbackNote = "";
            }

            if (!m_IsOpen)
            {
                GUI.backgroundColor = prevBg;
                GUI.contentColor = prevContent;
                return;
            }

            float panelW = Mathf.Min(safe.width - 24f, 540f * scale);
            float panelH = Mathf.Min(safe.height - tabH - 36f, 640f * scale);
            Rect panel = new Rect(safe.x + (safe.width - panelW) * 0.5f, tabRect.yMax + 8f, panelW, panelH);
            GUI.Box(panel, "");

            GUILayout.BeginArea(new Rect(panel.x + 14f, panel.y + 12f, panel.width - 28f, panel.height - 24f));
            m_Scroll = GUILayout.BeginScrollView(m_Scroll);

            GUILayout.Label("Settings", hdrStyle);
            GUILayout.Space(6f);

            // 1. Camera Selection
            GUILayout.Label("Camera (Hand Tracking)", hdrStyle);
            bool uwSupported = m_CameraSelector != null && m_CameraSelector.IsUltraWideSupported;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(d.cameraMode == 0 ? "[Active] 1x Wide + LiDAR" : "1x Wide + LiDAR", btnStyle, GUILayout.Height(36f * scale)))
            {
                m_CameraSelector?.SetMode(HandCameraMode.Wide1xWithLiDAR);
            }
            GUI.enabled = uwSupported;
            string uwText = uwSupported
                ? (d.cameraMode == 1 ? "[Active] 0.5x Ultra Wide" : "0.5x Ultra Wide (No LiDAR)")
                : "0.5x Ultra Wide (N/A)";
            if (GUILayout.Button(uwText, btnStyle, GUILayout.Height(36f * scale)))
            {
                m_CameraSelector?.SetMode(HandCameraMode.UltraWide05xNoLiDAR);
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(8f);

            // 2. Refresh Rate & Resolution
            GUILayout.Label($"Refresh Rate & PC Stream Preset (Display max {m_MaxDisplayHz} Hz)", hdrStyle);
            GUILayout.BeginHorizontal();
            foreach (int hz in new[] { 60, 90, 120 })
            {
                GUI.enabled = hz <= m_MaxDisplayHz;
                if (GUILayout.Button(d.targetRefreshHz == hz ? $"[{hz} Hz]" : $"{hz} Hz", btnStyle, GUILayout.Height(34f * scale)))
                {
                    d.targetRefreshHz = hz;
                    Application.targetFrameRate = hz;
                    Save();
                }
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            int[,] resPresets = { { 1280, 640 }, { 1600, 800 }, { 1920, 960 }, { 2560, 1280 } };
            for (int i = 0; i < resPresets.GetLength(0); i++)
            {
                int rw = resPresets[i, 0];
                int rh = resPresets[i, 1];
                bool selected = d.streamWidth == rw && d.streamHeight == rh;
                if (GUILayout.Button(selected ? $"[{rw}x{rh}]" : $"{rw}x{rh}", btnStyle, GUILayout.Height(32f * scale)))
                {
                    d.streamWidth = rw;
                    d.streamHeight = rh;
                    Save();
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            foreach (int mbps in new[] { 6, 10, 14, 20 })
            {
                if (GUILayout.Button(d.streamBitrateMbps == mbps ? $"[{mbps} Mbps]" : $"{mbps} Mbps", btnStyle, GUILayout.Height(32f * scale)))
                {
                    d.streamBitrateMbps = mbps;
                    Save();
                }
            }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Copy default.vrsettings JSON for PC", btnStyle, GUILayout.Height(32f * scale)))
            {
                GUIUtility.systemCopyBuffer = BuildPcVrSettingsSnippet();
                m_FeedbackNote = "Copied default.vrsettings snippet.";
            }
            GUILayout.Space(8f);

            // 3. Temperature & Performance
            GUILayout.Label($"Temperature & Performance (Device: {m_ThermalLabel})", hdrStyle);
            GUILayout.BeginHorizontal();
            int[] handRates = { -1, 60, 30, 20, 15, 10 };
            string[] handLabels = { "Auto", "60 Hz", "30 Hz", "20 Hz", "15 Hz", "10 Hz" };
            for (int i = 0; i < handRates.Length; i++)
            {
                bool active = d.handTrackHz == handRates[i];
                if (GUILayout.Button(active ? $"[{handLabels[i]}]" : handLabels[i], btnStyle, GUILayout.Height(32f * scale)))
                {
                    d.handTrackHz = handRates[i];
                    if (m_HandTracker != null)
                        m_HandTracker.SetTrackHz(d.handTrackHz);
                    Save();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(8f);

            // 4. Viewer Layouts (Google Cardboard v1/v2, Wide-FOV, Flat)
            GUILayout.Label("Viewer Layout Preset", hdrStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(d.viewerLayout == 0 ? "[Cardboard v1]" : "Cardboard v1", btnStyle, GUILayout.Height(34f * scale)))
                SelectViewerLayout(ViewerLayoutPreset.GoogleCardboardV1);
            if (GUILayout.Button(d.viewerLayout == 1 ? "[Cardboard v2]" : "Cardboard v2", btnStyle, GUILayout.Height(34f * scale)))
                SelectViewerLayout(ViewerLayoutPreset.GoogleCardboardV2);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(d.viewerLayout == 2 ? "[Wide-FOV]" : "Wide-FOV", btnStyle, GUILayout.Height(34f * scale)))
                SelectViewerLayout(ViewerLayoutPreset.WideFovViewer);
            if (GUILayout.Button(d.viewerLayout == 3 ? "[Flat / Unwarped]" : "Flat / Unwarped", btnStyle, GUILayout.Height(34f * scale)))
                SelectViewerLayout(ViewerLayoutPreset.FlatUnwarped);
            GUILayout.EndHorizontal();
            GUILayout.Space(8f);

            // 5. VR View Adjustments
            GUILayout.Label("VR View Adjustments", hdrStyle);
            float newIpd = LabeledSlider($"IPD: {d.ipdMm:F1} mm", d.ipdMm, 55.0f, 75.0f, lblStyle);
            float newVert = LabeledSlider($"Vertical Offset: {d.verticalOffsetMm:F1} mm", d.verticalOffsetMm, -10.0f, 10.0f, lblStyle);
            float newScale = LabeledSlider($"View Scale: {d.viewScale:F2}x", d.viewScale, 0.80f, 1.25f, lblStyle);
            float newK1 = LabeledSlider($"Distortion k1: {d.distortionK1:F3}", d.distortionK1, 0.0f, 0.80f, lblStyle);
            float newK2 = LabeledSlider($"Distortion k2: {d.distortionK2:F3}", d.distortionK2, 0.0f, 0.80f, lblStyle);
            if (!Mathf.Approximately(newIpd, d.ipdMm) ||
                !Mathf.Approximately(newVert, d.verticalOffsetMm) ||
                !Mathf.Approximately(newScale, d.viewScale) ||
                !Mathf.Approximately(newK1, d.distortionK1) ||
                !Mathf.Approximately(newK2, d.distortionK2))
            {
                d.ipdMm = newIpd;
                d.verticalOffsetMm = newVert;
                d.viewScale = newScale;
                d.distortionK1 = newK1;
                d.distortionK2 = newK2;
                m_Dirty = true;
                m_SaveAt = Time.unscaledTime + 0.35f;
            }
            GUILayout.Space(6f);

            // 6. Accessibility & Reset
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(d.highContrast ? "Contrast: High" : "Contrast: Standard", btnStyle, GUILayout.Height(34f * scale)))
            {
                d.highContrast = !d.highContrast;
                Save();
            }
            if (GUILayout.Button($"Text Scale: {d.uiScale:F1}x", btnStyle, GUILayout.Height(34f * scale)))
            {
                d.uiScale = d.uiScale >= 1.35f ? 1.0f : (d.uiScale + 0.2f);
                Save();
            }
            if (GUILayout.Button("Reset Defaults", btnStyle, GUILayout.Height(34f * scale)))
            {
                s_Current = new SettingsData();
                ApplyAllRuntimeSettings();
                Save();
                m_FeedbackNote = "Defaults restored.";
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(m_FeedbackNote))
                GUILayout.Label(m_FeedbackNote, lblStyle);

            GUILayout.EndScrollView();
            GUILayout.EndArea();

            GUI.backgroundColor = prevBg;
            GUI.contentColor = prevContent;
        }

        static float LabeledSlider(string label, float value, float min, float max, GUIStyle style)
        {
            GUILayout.Label(label, style);
            return GUILayout.HorizontalSlider(value, min, max);
        }
    }
}
