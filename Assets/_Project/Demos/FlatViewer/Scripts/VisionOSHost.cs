using CardboardXR.Demos;
using System.Collections.Generic;
using CardboardXR.Demos.Video;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Persistent visionOS runtime shell: initializes uncompressed PCM UI sounds, global
    /// environment dome (4K Poly Haven + custom looping MP4 video environments), thermal governor,
    /// Scenes picker, and Control Center — wired directly into the main CardboardXR toolbar
    /// ("Scenes" and "Controls" buttons built by StereoBuilder). No separate floating dock.
    /// </summary>
    public class VisionOSHost : MonoBehaviour
    {
        static VisionOSHost s_Instance;

        GlobalEnvironment m_Env;
        ThermalGovernor m_Thermal;
        LocalVideoPicker m_Picker;
        TouchScreenKeyboard m_UrlKeyboard;

        M3Button m_ToolbarScenesBtn;
        M3Button m_ToolbarControlsBtn;
        float m_NextBindAttempt;

        RectTransform m_ScenesPanel;
        TMP_Text m_SceneName;
        TMP_Text m_SceneAmbience;
        TMP_Text m_VideoStatusText;
        M3Slider m_SceneImmersion;
        TMP_Text m_SceneImmersionVal;
        M3Slider m_SceneAmbVol;
        M3Button m_SceneAmbBtn;
        M3Button m_SceneFxBtn;
        TMP_Text m_SceneFxStatus;
        M3Button m_SceneClearVideoBtn;
        int m_CustomEnvIndex;

        RectTransform m_CcPanel;
        TMP_Text m_CcEnvName;
        TMP_Text m_CcThermal;
        M3Slider m_CcImmersion;
        M3Slider m_CcDim;
        M3Slider m_CcVolume;
        M3Slider m_CcBrightness;
        M3Button m_CcHandsBtn;
        M3Button m_CcAmbBtn;
        M3Button m_CcFxBtn;
        M3Button m_CcScaleBtn;
        M3Button m_CcSpatialBtn;
        M3Button m_CcSwapLrBtn;
        BlinkClickBridge m_Blink;
        M3Button m_CcBlinkBtn;
        M3Button m_CcBlinkCornerBtn;
        M3Button m_CcBlinkCalibBtn;
        TMP_Text m_CcBlinkStatus;
        bool m_HasSavedModalMono;
        bool m_SavedModalMono;
        float m_RenderScale = 1.0f;
        const string k_PrefRenderScale = "VisionOS.RenderScale";

        public static VisionOSHost Instance => s_Instance;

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
            m_Picker = gameObject.AddComponent<LocalVideoPicker>();
            m_Blink = gameObject.AddComponent<BlinkClickBridge>();
            m_Blink.DoubleBlink += OnDoubleBlink;
            m_Blink.StateChanged += RefreshBlinkUi;

            m_Env.Changed += RefreshUi;
            m_Thermal.LevelChanged += OnThermalChanged;
            SettingsPanelHub.OpenRequested += OpenControlCenter;

            BuildScenesPanel();
            m_RenderScale = Mathf.Clamp(PlayerPrefs.GetFloat(k_PrefRenderScale, 1.0f), 1.0f, 1.5f);
            BuildControlCenter();
            BindToolbarButtons();
            ApplyRenderScale(m_RenderScale, save: false);
            RefreshUi();
        }

        void OnDestroy()
        {
            if (m_Env != null) m_Env.Changed -= RefreshUi;
            if (m_Thermal != null) m_Thermal.LevelChanged -= OnThermalChanged;
            if (m_Blink != null)
            {
                m_Blink.DoubleBlink -= OnDoubleBlink;
                m_Blink.StateChanged -= RefreshBlinkUi;
            }
            SettingsPanelHub.OpenRequested -= OpenControlCenter;
            UnbindToolbarButtons();
            if (m_UrlKeyboard != null)
            {
                m_UrlKeyboard.active = false;
                m_UrlKeyboard = null;
            }
            if (s_Instance == this)
                s_Instance = null;
        }

        void Update()
        {
            if (m_ToolbarScenesBtn == null || m_ToolbarControlsBtn == null)
            {
                if (Time.unscaledTime >= m_NextBindAttempt)
                {
                    m_NextBindAttempt = Time.unscaledTime + 0.5f;
                    BindToolbarButtons();
                }
            }
            PollUrlKeyboard();
        }

        void OnThermalChanged(ThermalLevel level) => RefreshUi();

        void BindToolbarButtons()
        {
            var panelGo = GameObject.Find("Gaze Panel");
            if (panelGo == null)
                return;

            if (m_ToolbarScenesBtn == null)
            {
                var t = panelGo.transform.Find("Scenes");
                if (t != null && t.TryGetComponent<M3Button>(out var btn))
                {
                    m_ToolbarScenesBtn = btn;
                    m_ToolbarScenesBtn.Button.onClick.AddListener(ToggleScenesPanel);
                }
            }
            if (m_ToolbarControlsBtn == null)
            {
                var t = panelGo.transform.Find("Controls");
                if (t != null && t.TryGetComponent<M3Button>(out var btn))
                {
                    m_ToolbarControlsBtn = btn;
                    m_ToolbarControlsBtn.Button.onClick.AddListener(ToggleControlCenter);
                }
            }
            RefreshBlinkUi();
            SyncToolbarSelected();
        }

        void RefreshBlinkUi()
        {
            if (m_Blink == null)
                return;
            if (m_CcBlinkBtn != null)
            {
                m_CcBlinkBtn.Text = m_Blink.IsEnabled ? "Blink On" : "Blink Off";
                m_CcBlinkBtn.Selected = m_Blink.IsEnabled;
            }
            if (m_CcBlinkCornerBtn != null)
                m_CcBlinkCornerBtn.Text = $"Eye: {BlinkClickBridge.CornerShortLabel(m_Blink.Corner)}";
            if (m_CcBlinkStatus != null)
                m_CcBlinkStatus.text = m_Blink.Status;
        }

        void OnDoubleBlink()
        {
            var gaze = CoreServices.Instance != null ? CoreServices.Instance.Gaze : null;
            if (gaze == null)
                return;
            var route = PinchRouter.Begin(PinchSource.Camera, gaze, false);
            PinchRouter.End();
            if (route != PinchRoute.Ignored)
                UiSoundBank.PlaySelect();
        }

        void UnbindToolbarButtons()
        {
            if (m_ToolbarScenesBtn != null && m_ToolbarScenesBtn.Button != null)
                m_ToolbarScenesBtn.Button.onClick.RemoveListener(ToggleScenesPanel);
            if (m_ToolbarControlsBtn != null && m_ToolbarControlsBtn.Button != null)
                m_ToolbarControlsBtn.Button.onClick.RemoveListener(ToggleControlCenter);
        }

        void SyncToolbarSelected()
        {
            if (m_ToolbarScenesBtn != null)
                m_ToolbarScenesBtn.Selected = m_ScenesPanel != null && m_ScenesPanel.gameObject.activeSelf;
            if (m_ToolbarControlsBtn != null)
                m_ToolbarControlsBtn.Selected = m_CcPanel != null && m_CcPanel.gameObject.activeSelf;
        }

        public static void ToggleScenesStatic() => s_Instance?.ToggleScenesPanel();
        public static void ToggleControlsStatic() => s_Instance?.ToggleControlCenter();

        public void CloseAllPanels()
        {
            if (m_ScenesPanel != null) m_ScenesPanel.gameObject.SetActive(false);
            if (m_CcPanel != null) m_CcPanel.gameObject.SetActive(false);
            SyncToolbarSelected();
        }

        void CloseAppLibraryIfOpen()
        {
            var lib = FindFirstObjectByType<AppLibrary>();
            if (lib != null && lib.IsShown)
                lib.Show(false);
        }

        void OpenControlCenter()
        {
            if (m_CcPanel == null)
                return;
            if (m_CcPanel.gameObject.activeSelf)
            {
                PlacePanelAhead(m_CcPanel, 1.65f);
                RefreshUi();
                return;
            }
            UiSoundBank.PlayOpen();
            m_ScenesPanel.gameObject.SetActive(false);
            CloseAppLibraryIfOpen();
            PlacePanelAhead(m_CcPanel, 1.65f);
            m_CcPanel.gameObject.SetActive(true);
            RefreshUi();
            SyncToolbarSelected();
        }

        void ToggleScenesPanel()
        {
            bool show = !m_ScenesPanel.gameObject.activeSelf;
            if (show)
            {
                UiSoundBank.PlayOpen();
                m_CcPanel.gameObject.SetActive(false);
                CloseAppLibraryIfOpen();
                PlacePanelAhead(m_ScenesPanel, 1.70f);
                m_ScenesPanel.gameObject.SetActive(true);
                RefreshUi();
            }
            else
            {
                UiSoundBank.PlayClose();
                m_ScenesPanel.gameObject.SetActive(false);
            }
            SyncToolbarSelected();
        }

        void ToggleControlCenter()
        {
            bool show = !m_CcPanel.gameObject.activeSelf;
            if (show)
            {
                UiSoundBank.PlayOpen();
                m_ScenesPanel.gameObject.SetActive(false);
                CloseAppLibraryIfOpen();
                PlacePanelAhead(m_CcPanel, 1.65f);
                m_CcPanel.gameObject.SetActive(true);
                RefreshUi();
            }
            else
            {
                UiSoundBank.PlayClose();
                m_CcPanel.gameObject.SetActive(false);
            }
            SyncToolbarSelected();
        }

        void PlacePanelAhead(RectTransform panel, float distance)
        {
            var head = CoreServices.Instance != null ? CoreServices.Instance.Head : null;
            if (head == null)
                return;
            var pos = head.position + head.forward * distance;
            panel.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up));
        }

        void EnterModalMono()
        {
            var rig = CoreServices.Instance != null ? CoreServices.Instance.Rig : null;
            if (rig == null || m_HasSavedModalMono)
                return;
            m_SavedModalMono = rig.IsMono;
            m_HasSavedModalMono = true;
            if (!rig.IsMono)
                rig.SetMono(true);
        }

        void ExitModalMono()
        {
            var rig = CoreServices.Instance != null ? CoreServices.Instance.Rig : null;
            if (!m_HasSavedModalMono)
                return;
            m_HasSavedModalMono = false;
            if (rig != null && rig.IsMono != m_SavedModalMono)
                rig.SetMono(m_SavedModalMono);
        }

        void CycleRenderScale()
        {
            float next = m_RenderScale < 1.15f ? 1.25f : (m_RenderScale < 1.4f ? 1.5f : 1.0f);
            ApplyRenderScale(next, save: true);
            RefreshUi();
        }

        void ApplyRenderScale(float scale, bool save)
        {
            m_RenderScale = Mathf.Clamp(scale, 1.0f, 1.5f);
            if (save)
            {
                PlayerPrefs.SetFloat(k_PrefRenderScale, m_RenderScale);
                PlayerPrefs.Save();
            }
            var rig = CoreServices.Instance != null ? CoreServices.Instance.Rig : null;
            if (rig == null)
                return;
            var field = rig.GetType().GetField("m_RenderScale", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field != null)
            {
                float cur = (float)field.GetValue(rig);
                if (Mathf.Abs(cur - m_RenderScale) > 0.01f)
                {
                    field.SetValue(rig, m_RenderScale);
                    var rebuild = rig.GetType().GetMethod("Rebuild", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    rebuild?.Invoke(rig, null);
                }
            }
        }

        void PickCustomVideoEnvironment()
        {
            if (m_Picker == null)
                return;
            EnterModalMono();
            m_Picker.Pick(path =>
            {
                ExitModalMono();
                if (string.IsNullOrEmpty(path))
                    return;
                string target = path;
                try
                {
                    var dir = GlobalEnvironment.CustomEnvironmentsDirectory;
                    System.IO.Directory.CreateDirectory(dir);
                    var dest = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(path));
                    if (!string.Equals(System.IO.Path.GetFullPath(path), System.IO.Path.GetFullPath(dest), System.StringComparison.OrdinalIgnoreCase)
                        && System.IO.File.Exists(path))
                    {
                        System.IO.File.Copy(path, dest, overwrite: true);
                        target = dest;
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[VisionOSHost] Could not copy MP4 to Environments folder: {ex.Message}");
                }
                m_Env.LoadVideoEnvironment(target);
            });
        }

        void CycleFolderVideoEnvironment()
        {
            List<string> files = GlobalEnvironment.ScanCustomVideoEnvironments();
            if (files.Count == 0)
            {
                if (m_VideoStatusText != null)
                    m_VideoStatusText.text = "Drop MP4s in Files → CardboardXR → Environments";
                return;
            }
            m_CustomEnvIndex %= files.Count;
            string picked = files[m_CustomEnvIndex];
            m_CustomEnvIndex = (m_CustomEnvIndex + 1) % files.Count;
            m_Env.LoadVideoEnvironment(picked);
        }

        void OpenUrlPrompt()
        {
            if (m_UrlKeyboard != null)
                m_UrlKeyboard.active = false;
            EnterModalMono();
            m_UrlKeyboard = TouchScreenKeyboard.Open(
                "https://",
                TouchScreenKeyboardType.URL,
                autocorrection: false,
                multiline: false,
                secure: false,
                alert: false,
                textPlaceholder: "Paste direct .mp4 / .m3u8 URL");
        }

        void PollUrlKeyboard()
        {
            if (m_UrlKeyboard == null)
                return;
            if (m_UrlKeyboard.status == TouchScreenKeyboard.Status.Done)
            {
                var url = m_UrlKeyboard.text?.Trim();
                m_UrlKeyboard = null;
                ExitModalMono();
                if (!string.IsNullOrEmpty(url) && url != "https://")
                    m_Env.LoadVideoEnvironment(url);
            }
            else if (m_UrlKeyboard.status == TouchScreenKeyboard.Status.Canceled
                     || m_UrlKeyboard.status == TouchScreenKeyboard.Status.LostFocus)
            {
                m_UrlKeyboard = null;
                ExitModalMono();
            }
        }

        void BuildScenesPanel()
        {
            m_ScenesPanel = WorldUi.Panel("Scenes Picker", transform, new Vector2(560f, 560f), 1.70f);
            M3.Icon("MountainIcon", m_ScenesPanel, "terrain", 24f, new Vector2(-240f, 238f), M3Theme.Primary);
            M3.Text("Title", m_ScenesPanel, "Scenes & Ambience", M3Theme.Type.TitleLarge, new Vector2(-46f, 238f), new Vector2(320f, 32f), alignment: TextAlignmentOptions.Left);
            M3.IconButton("Close", m_ScenesPanel, "close", M3Button.Variant.Text, new Vector2(246f, 238f), () =>
            {
                UiSoundBank.PlayClose();
                m_ScenesPanel.gameObject.SetActive(false);
                SyncToolbarSelected();
            });

            // Environment carousel row
            M3.IconButton("PrevEnv", m_ScenesPanel, "chevron_left", M3Button.Variant.Tonal, new Vector2(-226f, 174f), () => m_Env.CycleBackground(-1));
            m_SceneName = M3.Text("EnvName", m_ScenesPanel, "Ocean", M3Theme.Type.TitleMedium, new Vector2(0f, 184f), new Vector2(360f, 26f));
            m_SceneAmbience = M3.Text("EnvAmb", m_ScenesPanel, "Ocean Waves", M3Theme.Type.BodyMedium, new Vector2(0f, 158f), new Vector2(360f, 22f), M3Theme.OnSurfaceVariant);
            M3.IconButton("NextEnv", m_ScenesPanel, "chevron_right", M3Button.Variant.Tonal, new Vector2(226f, 174f), () => m_Env.CycleBackground(1));

            // Immersion dial (Passthrough <-> Full World)
            M3.Text("ImmLbl", m_ScenesPanel, "Immerse", M3Theme.Type.BodyMedium, new Vector2(-222f, 106f), new Vector2(82f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_SceneImmersion = M3.Slider("ImmSlider", m_ScenesPanel, new Vector2(0f, 106f), 340f);
            m_SceneImmersion.Clicked += v => m_Env.SetImmersion(v);
            m_SceneImmersionVal = M3.Text("ImmVal", m_ScenesPanel, "100%", M3Theme.Type.BodyMedium, new Vector2(222f, 106f), new Vector2(82f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);

            // Sound toggle + Ambience Volume slider
            m_SceneAmbBtn = M3.Button("AmbToggle", m_ScenesPanel, "Sound On", M3Button.Variant.Tonal, new Vector2(-176f, 42f), () => m_Env.SetAmbienceEnabled(!m_Env.AmbienceEnabled), "volume_up", 160f);
            m_SceneAmbVol = M3.Slider("AmbVolSlider", m_ScenesPanel, new Vector2(96f, 42f), 320f);
            m_SceneAmbVol.Clicked += v => m_Env.SetAmbienceVolume(v);

            // Live MP4 Video Environments section
            M3.Text("LiveHdr", m_ScenesPanel, "Live Video Environment (MP4)", M3Theme.Type.LabelLarge, new Vector2(0f, -14f), new Vector2(512f, 22f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            M3.Button("PickMp4", m_ScenesPanel, "Pick MP4", M3Button.Variant.Tonal, new Vector2(-190f, -58f), PickCustomVideoEnvironment, "video_file", 124f);
            M3.Button("UrlMp4", m_ScenesPanel, "URL", M3Button.Variant.Tonal, new Vector2(-62f, -58f), OpenUrlPrompt, "link", 112f);
            M3.Button("FolderMp4", m_ScenesPanel, "Folder", M3Button.Variant.Outlined, new Vector2(62f, -58f), CycleFolderVideoEnvironment, "folder_open", 116f);
            m_SceneClearVideoBtn = M3.Button("ClearMp4", m_ScenesPanel, "Static", M3Button.Variant.Text, new Vector2(190f, -58f), () => m_Env.ClearVideoEnvironment(), width: 112f);
            m_VideoStatusText = M3.Text("VideoStatus", m_ScenesPanel, "Add looping .mp4 scenes from Files or URL", M3Theme.Type.BodyMedium, new Vector2(0f, -102f), new Vector2(512f, 24f), M3Theme.OnSurfaceVariant);

            // 4 Hero Scene quick buttons
            M3.Button("QuickOcean", m_ScenesPanel, "Ocean", M3Button.Variant.Text, new Vector2(-208f, -158f), () => m_Env.ApplyBackground(FlatBackground.Ocean), width: 96f);
            M3.Button("QuickForest", m_ScenesPanel, "Forest", M3Button.Variant.Text, new Vector2(-104f, -158f), () => m_Env.ApplyBackground(FlatBackground.Rainforest), width: 96f);
            M3.Button("QuickSunset", m_ScenesPanel, "Sunset", M3Button.Variant.Text, new Vector2(0f, -158f), () => m_Env.ApplyBackground(FlatBackground.Sunset), width: 96f);
            M3.Button("QuickHall", m_ScenesPanel, "Cinema", M3Button.Variant.Text, new Vector2(104f, -158f), () => m_Env.ApplyBackground(FlatBackground.FilmHall), width: 96f);
            M3.Button("QuickNight", m_ScenesPanel, "Night", M3Button.Variant.Text, new Vector2(208f, -158f), () => m_Env.ApplyBackground(FlatBackground.NightSky), width: 96f);

            // Live Effects (Zen 3DoF) toggle: pauses AR camera, LiDAR & hand AI for cool 60fps shaders + particles.
            m_SceneFxBtn = M3.Button("LiveFxToggle", m_ScenesPanel, "Effects Off", M3Button.Variant.Tonal, new Vector2(-168f, -224f), () => m_Env.SetEffectsEnabled(!m_Env.EffectsEnabled), "bolt", 172f);
            m_SceneFxStatus = M3.Text("FxStatus", m_ScenesPanel, "Static 4K + 6DoF/Hands", M3Theme.Type.BodyMedium, new Vector2(92f, -224f), new Vector2(320f, 26f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);

            WindowGrabBar.AttachToPanel(m_ScenesPanel, 1.70f);
            m_ScenesPanel.gameObject.SetActive(false);
        }

        void BuildControlCenter()
        {
            m_CcPanel = WorldUi.Panel("Control Center", transform, new Vector2(560f, 584f), 1.65f);
            M3.Icon("TuneIcon", m_CcPanel, "tune", 24f, new Vector2(-240f, 254f), M3Theme.Primary);
            M3.Text("Title", m_CcPanel, "Control Center", M3Theme.Type.TitleLarge, new Vector2(-80f, 254f), new Vector2(260f, 32f), alignment: TextAlignmentOptions.Left);
            m_CcThermal = M3.Text("Thermal", m_CcPanel, "Cool", M3Theme.Type.BodyMedium, new Vector2(146f, 254f), new Vector2(110f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);
            M3.IconButton("Close", m_CcPanel, "close", M3Button.Variant.Text, new Vector2(246f, 254f), () =>
            {
                UiSoundBank.PlayClose();
                m_CcPanel.gameObject.SetActive(false);
                SyncToolbarSelected();
            });

            // Quick actions row
            M3.Button("Recenter", m_CcPanel, "Recenter", M3Button.Variant.Tonal, new Vector2(-192f, 190f), () =>
            {
                var flatScreen = FindFirstObjectByType<FlatScreen>();
                var head = CoreServices.Instance != null ? CoreServices.Instance.Head : null;
                if (flatScreen != null) flatScreen.ResetPosition(head);
                m_Env?.RecenterProjectionOrigin();
                PlacePanelAhead(m_CcPanel, 1.65f);
            }, "center_focus_strong", 130f);
            m_CcHandsBtn = M3.Button("Hands", m_CcPanel, "Hands", M3Button.Variant.Tonal, new Vector2(-56f, 190f), () =>
            {
                CoreServices.Instance?.ToggleHands();
                RefreshUi();
            }, width: 114f);
            m_CcAmbBtn = M3.Button("Amb", m_CcPanel, "Sound", M3Button.Variant.Tonal, new Vector2(68f, 190f), () => m_Env.SetAmbienceEnabled(!m_Env.AmbienceEnabled), width: 114f);
            m_CcFxBtn = M3.Button("Fx", m_CcPanel, "Effects", M3Button.Variant.Tonal, new Vector2(192f, 190f), () => m_Env.SetEffectsEnabled(!m_Env.EffectsEnabled), width: 118f);

            // Scene row
            M3.IconButton("PrevBg", m_CcPanel, "chevron_left", M3Button.Variant.Tonal, new Vector2(-224f, 126f), () => m_Env.CycleBackground(-1));
            m_CcEnvName = M3.Text("BgName", m_CcPanel, "Ocean", M3Theme.Type.TitleMedium, new Vector2(0f, 126f), new Vector2(360f, 28f));
            M3.IconButton("NextBg", m_CcPanel, "chevron_right", M3Button.Variant.Tonal, new Vector2(224f, 126f), () => m_Env.CycleBackground(1));

            // Audio & sharpness row: Render Scale, Spatial 3D Audio, Swap L/R
            m_CcScaleBtn = M3.Button("Scale", m_CcPanel, "Scale 1.0x", M3Button.Variant.Tonal, new Vector2(-176f, 66f), CycleRenderScale, width: 162f);
            m_CcSpatialBtn = M3.Button("Spatial", m_CcPanel, "Spatial On", M3Button.Variant.Tonal, new Vector2(0f, 66f), () => { UiSoundBank.SpatialAudio = !UiSoundBank.SpatialAudio; RefreshUi(); }, width: 162f);
            m_CcSwapLrBtn = M3.Button("SwapLR", m_CcPanel, "L/R Normal", M3Button.Variant.Tonal, new Vector2(176f, 66f), () => { UiSoundBank.SwapAudioLR = !UiSoundBank.SwapAudioLR; RefreshUi(); }, width: 162f);

            // Sliders: Immersion, Dim, Volume, Brightness
            M3.Text("ImmLbl", m_CcPanel, "Immerse", M3Theme.Type.BodyMedium, new Vector2(-216f, 2f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcImmersion = M3.Slider("CcImm", m_CcPanel, new Vector2(38f, 2f), 392f);
            m_CcImmersion.Clicked += v => m_Env.SetImmersion(v);

            M3.Text("DimLbl", m_CcPanel, "Dim", M3Theme.Type.BodyMedium, new Vector2(-216f, -58f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcDim = M3.Slider("CcDim", m_CcPanel, new Vector2(38f, -58f), 392f);
            m_CcDim.Clicked += v => m_Env.SetDim(v);

            M3.Text("VolLbl", m_CcPanel, "Volume", M3Theme.Type.BodyMedium, new Vector2(-216f, -118f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcVolume = M3.Slider("CcVol", m_CcPanel, new Vector2(38f, -118f), 392f);
            m_CcVolume.Clicked += v => UiSoundBank.MasterVolume = v;

            M3.Text("BrtLbl", m_CcPanel, "Bright", M3Theme.Type.BodyMedium, new Vector2(-216f, -178f), new Vector2(88f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_CcBrightness = M3.Slider("CcBrt", m_CcPanel, new Vector2(38f, -178f), 392f);
            m_CcBrightness.Clicked += v => m_Env.SetBrightness(Mathf.Lerp(0.35f, 1.0f, v));

            // Eye double-blink click row (front camera through Cardboard lens corner)
            m_CcBlinkBtn = M3.Button("BlinkToggle", m_CcPanel, "Blink Off", M3Button.Variant.Tonal, new Vector2(-172f, -242f), () => { m_Blink?.Toggle(); RefreshBlinkUi(); }, "visibility", 156f);
            m_CcBlinkCornerBtn = M3.Button("BlinkCorner", m_CcPanel, "Eye: TR", M3Button.Variant.Tonal, new Vector2(-24f, -242f), () => { m_Blink?.CycleCorner(); RefreshBlinkUi(); }, width: 116f);
            m_CcBlinkCalibBtn = M3.Button("BlinkCalib", m_CcPanel, "Calib", M3Button.Variant.Tonal, new Vector2(96f, -242f), () => { m_Blink?.Calibrate(); RefreshBlinkUi(); }, width: 100f);
            m_CcBlinkStatus = M3.Text("BlinkStatus", m_CcPanel, "Off", M3Theme.Type.BodyMedium, new Vector2(212f, -242f), new Vector2(96f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);

            WindowGrabBar.AttachToPanel(m_CcPanel, 1.65f);
            m_CcPanel.gameObject.SetActive(false);
        }

        void RefreshUi()
        {
            if (m_Env == null)
                return;
            var label = m_Env.CurrentSceneLabel;
            if (m_SceneName != null) m_SceneName.text = label;
            if (m_SceneAmbience != null) m_SceneAmbience.text = GlobalEnvironment.AmbienceLabel(m_Env.Background);
            if (m_SceneImmersion != null && Mathf.Abs(m_SceneImmersion.Value - m_Env.Immersion) > 0.001f)
                m_SceneImmersion.Value = m_Env.Immersion;
            if (m_SceneImmersionVal != null) m_SceneImmersionVal.text = $"{Mathf.RoundToInt(m_Env.Immersion * 100f)}%";
            if (m_SceneAmbVol != null && Mathf.Abs(m_SceneAmbVol.Value - m_Env.AmbienceVolume) > 0.001f)
                m_SceneAmbVol.Value = m_Env.AmbienceVolume;
            if (m_SceneAmbBtn != null)
            {
                m_SceneAmbBtn.Text = m_Env.AmbienceEnabled ? "Sound On" : "Sound Off";
                m_SceneAmbBtn.Selected = m_Env.AmbienceEnabled;
            }
            if (m_SceneFxBtn != null)
            {
                m_SceneFxBtn.Text = m_Env.EffectsEnabled ? "Effects On" : "Effects Off";
                m_SceneFxBtn.Selected = m_Env.EffectsEnabled;
            }
            if (m_SceneFxStatus != null)
            {
                m_SceneFxStatus.text = m_Env.EffectsEnabled
                    ? $"Zen 3DoF — {GlobalEnvironment.EffectsLabel(m_Env.Background)}"
                    : "Static 4K + 6DoF/Hands";
            }
            if (m_SceneClearVideoBtn != null)
                m_SceneClearVideoBtn.gameObject.SetActive(m_Env.IsVideoEnvironmentActive);
            if (m_VideoStatusText != null)
            {
                m_VideoStatusText.text = !string.IsNullOrEmpty(m_Env.VideoStatus)
                    ? m_Env.VideoStatus
                    : "Add looping .mp4 scenes from Files or URL";
            }

            if (m_CcEnvName != null) m_CcEnvName.text = label;
            if (m_CcScaleBtn != null)
            {
                m_CcScaleBtn.Text = $"Scale {m_RenderScale:0.##}x";
                m_CcScaleBtn.Selected = m_RenderScale > 1.05f;
            }
            if (m_CcSpatialBtn != null)
            {
                bool sp = UiSoundBank.SpatialAudio;
                m_CcSpatialBtn.Text = sp ? "Spatial On" : "Stereo";
                m_CcSpatialBtn.Selected = sp;
            }
            if (m_CcSwapLrBtn != null)
            {
                bool sw = UiSoundBank.SwapAudioLR;
                m_CcSwapLrBtn.Text = sw ? "L/R Swapped" : "L/R Normal";
                m_CcSwapLrBtn.Selected = sw;
            }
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
            if (m_CcFxBtn != null)
                m_CcFxBtn.Selected = m_Env.EffectsEnabled;
            SyncToolbarSelected();
        }
    }
}
