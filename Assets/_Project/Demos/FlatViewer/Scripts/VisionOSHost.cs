using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Persistent visionOS runtime shell: initializes real CC0 UI sounds, global 4K environments
    /// with live rain/ocean/wind ambience, thermal governor, micro-apps, a floating Home bottom
    /// dock with the mountain-icon "Scenes" button, Scenes picker, and Floating Control Center.
    /// </summary>
    public class VisionOSHost : MonoBehaviour
    {
        const float k_DockDistance = 1.65f;
        const float k_DockPitchDeg = -25f;

        static VisionOSHost s_Instance;

        GlobalEnvironment m_Env;
        ThermalGovernor m_Thermal;
        MicroApps m_Apps;

        RectTransform m_Dock;
        RectTransform m_ScenesPanel;
        TMP_Text m_SceneName;
        TMP_Text m_SceneAmbience;
        M3Slider m_SceneImmersion;
        TMP_Text m_SceneImmersionVal;
        M3Button m_SceneAmbBtn;
        M3Button m_SceneRainBtn;

        RectTransform m_CcPanel;
        TMP_Text m_CcEnvName;
        TMP_Text m_CcThermal;
        M3Slider m_CcImmersion;
        M3Slider m_CcDim;
        M3Slider m_CcVolume;
        M3Slider m_CcBrightness;
        M3Button m_CcHandsBtn;
        M3Button m_CcAmbBtn;

        float m_DockYaw;
        bool m_HasDockYaw;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (s_Instance != null)
                return;
            var go = new GameObject("[VisionOS] Host");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<VisionOSHost>();
        }

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            DontDestroyOnLoad(gameObject);

            UiSoundBank.Ensure();
            m_Thermal = ThermalGovernor.Ensure();
            m_Env = GlobalEnvironment.Ensure();
            m_Apps = gameObject.AddComponent<MicroApps>();

            m_Env.Changed += RefreshUi;
            m_Thermal.LevelChanged += OnThermalChanged;
            SettingsPanelHub.OpenRequested += ToggleControlCenter;

            BuildDock();
            BuildScenesPanel();
            BuildControlCenter();
            RefreshUi();
        }

        void OnDestroy()
        {
            if (m_Env != null) m_Env.Changed -= RefreshUi;
            if (m_Thermal != null) m_Thermal.LevelChanged -= OnThermalChanged;
            SettingsPanelHub.OpenRequested -= ToggleControlCenter;
            if (s_Instance == this)
                s_Instance = null;
        }

        void OnThermalChanged(ThermalLevel level) => RefreshUi();

        void LateUpdate()
        {
            var core = CoreServices.Instance;
            if (core == null || core.Head == null || m_Dock == null)
                return;

            var flat = Vector3.ProjectOnPlane(core.Head.forward, Vector3.up);
            float headYaw = flat.sqrMagnitude > 1e-4f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : 0f;
            if (!m_HasDockYaw)
            {
                m_DockYaw = headYaw;
                m_HasDockYaw = true;
            }
            else if (Mathf.Abs(Mathf.DeltaAngle(m_DockYaw, headYaw)) > 36f)
            {
                m_DockYaw = Mathf.LerpAngle(m_DockYaw, headYaw, Time.unscaledDeltaTime * 3.5f);
            }

            var dir = Quaternion.Euler(-k_DockPitchDeg, m_DockYaw, 0f) * Vector3.forward;
            var pos = core.Head.position + dir * k_DockDistance;
            m_Dock.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, Vector3.up));
        }

        void BuildDock()
        {
            m_Dock = WorldUi.Panel("VisionOS Dock", transform, new Vector2(396f, 72f), k_DockDistance);
            M3.Button("Scenes", m_Dock, "Scenes", M3Button.Variant.Tonal, new Vector2(-124f, 0f), ToggleScenesPanel, "terrain", 124f);
            M3.Button("Controls", m_Dock, "Controls", M3Button.Variant.Tonal, new Vector2(4f, 0f), ToggleControlCenter, "tune", 124f);
            M3.Button("Apps", m_Dock, "Apps", M3Button.Variant.Outlined, new Vector2(128f, 0f), ToggleQuickAppsMenu, "notes", 108f);
        }

        void ToggleQuickAppsMenu()
        {
            ToggleControlCenter();
        }

        void ToggleScenesPanel()
        {
            bool show = !m_ScenesPanel.gameObject.activeSelf;
            if (show)
            {
                UiSoundBank.PlayOpen();
                m_CcPanel.gameObject.SetActive(false);
                PlacePanelAhead(m_ScenesPanel, 1.70f);
                m_ScenesPanel.gameObject.SetActive(true);
                RefreshUi();
            }
            else
            {
                UiSoundBank.PlayClose();
                m_ScenesPanel.gameObject.SetActive(false);
            }
        }

        void ToggleControlCenter()
        {
            bool show = !m_CcPanel.gameObject.activeSelf;
            if (show)
            {
                UiSoundBank.PlayOpen();
                m_ScenesPanel.gameObject.SetActive(false);
                PlacePanelAhead(m_CcPanel, 1.65f);
                m_CcPanel.gameObject.SetActive(true);
                RefreshUi();
            }
            else
            {
                UiSoundBank.PlayClose();
                m_CcPanel.gameObject.SetActive(false);
            }
        }

        void PlacePanelAhead(RectTransform panel, float distance)
        {
            var head = CoreServices.Instance != null ? CoreServices.Instance.Head : null;
            if (head == null)
                return;
            var pos = head.position + head.forward * distance;
            panel.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up));
        }

        void BuildScenesPanel()
        {
            m_ScenesPanel = WorldUi.Panel("Scenes Picker", transform, new Vector2(540f, 368f), 1.70f);
            M3.Icon("MountainIcon", m_ScenesPanel, "terrain", 24f, new Vector2(-230f, 134f), M3Theme.Primary);
            M3.Text("Title", m_ScenesPanel, "Scenes & Ambience", M3Theme.Type.TitleLarge, new Vector2(-40f, 134f), new Vector2(320f, 32f), alignment: TextAlignmentOptions.Left);
            M3.IconButton("Close", m_ScenesPanel, "close", M3Button.Variant.Text, new Vector2(236f, 134f), () =>
            {
                UiSoundBank.PlayClose();
                m_ScenesPanel.gameObject.SetActive(false);
            });

            // Environment carousel row
            M3.IconButton("PrevEnv", m_ScenesPanel, "chevron_left", M3Button.Variant.Tonal, new Vector2(-216f, 66f), () => m_Env.CycleBackground(-1));
            m_SceneName = M3.Text("EnvName", m_ScenesPanel, "Wooden Lounge", M3Theme.Type.TitleMedium, new Vector2(0f, 76f), new Vector2(340f, 26f));
            m_SceneAmbience = M3.Text("EnvAmb", m_ScenesPanel, "Fireplace", M3Theme.Type.BodyMedium, new Vector2(0f, 52f), new Vector2(340f, 22f), M3Theme.OnSurfaceVariant);
            M3.IconButton("NextEnv", m_ScenesPanel, "chevron_right", M3Button.Variant.Tonal, new Vector2(216f, 66f), () => m_Env.CycleBackground(1));

            // Immersion dial (Passthrough <-> Full 4K World)
            M3.Text("ImmLbl", m_ScenesPanel, "Immerse", M3Theme.Type.BodyMedium, new Vector2(-214f, -6f), new Vector2(82f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_SceneImmersion = M3.Slider("ImmSlider", m_ScenesPanel, new Vector2(0f, -6f), 320f);
            m_SceneImmersion.Clicked += v => m_Env.SetImmersion(v);
            m_SceneImmersionVal = M3.Text("ImmVal", m_ScenesPanel, "100%", M3Theme.Type.BodyMedium, new Vector2(214f, -6f), new Vector2(82f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);

            // Audio + Rain toggles
            m_SceneAmbBtn = M3.Button("AmbToggle", m_ScenesPanel, "Sound On", M3Button.Variant.Tonal, new Vector2(-118f, -84f), () => m_Env.SetAmbienceEnabled(!m_Env.AmbienceEnabled), width: 204f);
            m_SceneRainBtn = M3.Button("RainToggle", m_ScenesPanel, "Rain On", M3Button.Variant.Outlined, new Vector2(118f, -84f), () => m_Env.SetRainEnabled(!m_Env.RainEnabled), width: 204f);

            // Quick presets (Rainy Alpine, Ocean Sunset, Wooden Lounge)
            M3.Button("QuickLounge", m_ScenesPanel, "Lounge", M3Button.Variant.Text, new Vector2(-164f, -148f), () => m_Env.ApplyBackground(FlatBackground.Cinema), width: 132f);
            M3.Button("QuickRain", m_ScenesPanel, "Rainy", M3Button.Variant.Text, new Vector2(0f, -148f), () => m_Env.ApplyBackground(FlatBackground.AlpineLake), width: 132f);
            M3.Button("QuickOcean", m_ScenesPanel, "Ocean", M3Button.Variant.Text, new Vector2(164f, -148f), () => m_Env.ApplyBackground(FlatBackground.SunsetBeach), width: 132f);

            WindowGrabBar.AttachToPanel(m_ScenesPanel, 1.70f);
            m_ScenesPanel.gameObject.SetActive(false);
        }

        void BuildControlCenter()
        {
            m_CcPanel = WorldUi.Panel("Control Center", transform, new Vector2(560f, 512f), 1.65f);
            M3.Text("Title", m_CcPanel, "Control Center", M3Theme.Type.TitleLarge, new Vector2(-110f, 222f), new Vector2(260f, 32f), alignment: TextAlignmentOptions.Left);
            m_CcThermal = M3.Text("Thermal", m_CcPanel, "Cool", M3Theme.Type.BodyMedium, new Vector2(146f, 222f), new Vector2(110f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);
            M3.IconButton("Close", m_CcPanel, "close", M3Button.Variant.Text, new Vector2(246f, 222f), () =>
            {
                UiSoundBank.PlayClose();
                m_CcPanel.gameObject.SetActive(false);
            });

            // Quick actions row
            M3.Button("Recenter", m_CcPanel, "Recenter", M3Button.Variant.Tonal, new Vector2(-190f, 158f), () =>
            {
                var flatScreen = FindFirstObjectByType<FlatScreen>();
                var head = CoreServices.Instance != null ? CoreServices.Instance.Head : null;
                if (flatScreen != null) flatScreen.ResetPosition(head);
                PlacePanelAhead(m_CcPanel, 1.65f);
            }, "center_focus_strong", 140f);
            m_CcHandsBtn = M3.Button("Hands", m_CcPanel, "Hands", M3Button.Variant.Tonal, new Vector2(-28f, 158f), () =>
            {
                CoreServices.Instance?.ToggleHands();
                RefreshUi();
            }, "pan_tool", 140f);
            m_CcAmbBtn = M3.Button("Amb", m_CcPanel, "Sound", M3Button.Variant.Tonal, new Vector2(134f, 158f), () => m_Env.SetAmbienceEnabled(!m_Env.AmbienceEnabled), "volume_up", 140f);

            // Scene row
            M3.IconButton("PrevBg", m_CcPanel, "chevron_left", M3Button.Variant.Tonal, new Vector2(-224f, 92f), () => m_Env.CycleBackground(-1));
            m_CcEnvName = M3.Text("BgName", m_CcPanel, "Wooden Lounge", M3Theme.Type.TitleMedium, new Vector2(0f, 92f), new Vector2(360f, 28f));
            M3.IconButton("NextBg", m_CcPanel, "chevron_right", M3Button.Variant.Tonal, new Vector2(224f, 92f), () => m_Env.CycleBackground(1));

            // Sliders: Immersion, Dim, Volume, Brightness
            M3.Text("ImmLbl", m_CcPanel, "Immerse", M3Theme.Type.BodyMedium, new Vector2(-216f, 26f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcImmersion = M3.Slider("CcImm", m_CcPanel, new Vector2(38f, 26f), 392f);
            m_CcImmersion.Clicked += v => m_Env.SetImmersion(v);

            M3.Text("DimLbl", m_CcPanel, "Dim", M3Theme.Type.BodyMedium, new Vector2(-216f, -34f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcDim = M3.Slider("CcDim", m_CcPanel, new Vector2(38f, -34f), 392f);
            m_CcDim.Clicked += v => m_Env.SetDim(v);

            M3.Text("VolLbl", m_CcPanel, "Volume", M3Theme.Type.BodyMedium, new Vector2(-216f, -94f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcVolume = M3.Slider("CcVol", m_CcPanel, new Vector2(38f, -94f), 392f);
            m_CcVolume.Clicked += v => UiSoundBank.MasterVolume = v;

            M3.Text("BrtLbl", m_CcPanel, "Bright", M3Theme.Type.BodyMedium, new Vector2(-216f, -154f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcBrightness = M3.Slider("CcBrt", m_CcPanel, new Vector2(38f, -154f), 392f);
            m_CcBrightness.Clicked += v => m_Env.SetBrightness(Mathf.Lerp(0.35f, 1.0f, v));

            // Micro-Apps launcher row
            M3.Button("Notes", m_CcPanel, "Notes", M3Button.Variant.Outlined, new Vector2(-192f, -216f), () => m_Apps.Open(MicroAppKind.Notes, CoreServices.Instance?.Head), width: 118f);
            M3.Button("Clock", m_CcPanel, "Clock", M3Button.Variant.Outlined, new Vector2(-64f, -216f), () => m_Apps.Open(MicroAppKind.Clock, CoreServices.Instance?.Head), width: 118f);
            M3.Button("Photos", m_CcPanel, "Photos", M3Button.Variant.Outlined, new Vector2(64f, -216f), () => m_Apps.Open(MicroAppKind.Photos, CoreServices.Instance?.Head), width: 118f);
            M3.Button("Docs", m_CcPanel, "Docs", M3Button.Variant.Outlined, new Vector2(192f, -216f), () => m_Apps.Open(MicroAppKind.Docs, CoreServices.Instance?.Head), width: 118f);

            WindowGrabBar.AttachToPanel(m_CcPanel, 1.65f);
            m_CcPanel.gameObject.SetActive(false);
        }

        void RefreshUi()
        {
            if (m_Env == null)
                return;
            var label = FlatScreen.BackgroundLabel(m_Env.Background);
            if (m_SceneName != null) m_SceneName.text = label;
            if (m_SceneAmbience != null) m_SceneAmbience.text = GlobalEnvironment.AmbienceLabel(m_Env.Background);
            if (m_SceneImmersion != null && Mathf.Abs(m_SceneImmersion.Value - m_Env.Immersion) > 0.001f)
                m_SceneImmersion.Value = m_Env.Immersion;
            if (m_SceneImmersionVal != null) m_SceneImmersionVal.text = $"{Mathf.RoundToInt(m_Env.Immersion * 100f)}%";
            if (m_SceneAmbBtn != null)
            {
                m_SceneAmbBtn.Text = m_Env.AmbienceEnabled ? "Sound On" : "Sound Off";
                m_SceneAmbBtn.Selected = m_Env.AmbienceEnabled;
            }
            if (m_SceneRainBtn != null)
            {
                m_SceneRainBtn.Text = m_Env.RainEnabled ? "Rain On" : "Rain Off";
                m_SceneRainBtn.Selected = m_Env.RainEnabled;
            }

            if (m_CcEnvName != null) m_CcEnvName.text = label;
            if (m_CcThermal != null && m_Thermal != null) m_CcThermal.text = ThermalGovernor.StateLabel(m_Thermal.Level);
            if (m_CcImmersion != null && Mathf.Abs(m_CcImmersion.Value - m_Env.Immersion) > 0.001f)
                m_CcImmersion.Value = m_Env.Immersion;
            if (m_CcDim != null && Mathf.Abs(m_CcDim.Value - m_Env.Dim) > 0.001f)
                m_CcDim.Value = m_Env.Dim;
            if (m_CcVolume != null && Mathf.Abs(m_CcVolume.Value - UiSoundBank.MasterVolume) > 0.001f)
                m_CcVolume.Value = UiSoundBank.MasterVolume;
            if (m_CcBrightness != null)
            {
                float norm = Mathf.InverseLerp(0.35f, 1.0f, m_Env.Brightness);
                if (Mathf.Abs(m_CcBrightness.Value - norm) > 0.001f)
                    m_CcBrightness.Value = norm;
            }
            if (m_CcHandsBtn != null && CoreServices.Instance != null)
                m_CcHandsBtn.Selected = CoreServices.Instance.HandsEnabled;
            if (m_CcAmbBtn != null)
                m_CcAmbBtn.Selected = m_Env.AmbienceEnabled;
        }
    }
}
