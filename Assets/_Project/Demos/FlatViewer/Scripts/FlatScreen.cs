using System;
using CardboardXR.Demos.Video;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

namespace CardboardXR.Demos.FlatViewer
{
    public enum FlatBackground
    {
        Void = 0,
        Ocean = 1,
        Rainforest = 2,
        Sunset = 3,
        FilmHall = 4,
        NightSky = 5,
        Passthrough = 6,
    }

    /// <summary>
    /// Floating circular-arc cinema screen with adjustable curvature (Flat to Full Wrap around the
    /// viewer's head), resize up to 5.0x, gaze-driven move, optional stereo SBS/TB support, and
    /// 7 selectable environments backed by seamless 4096x2048 equirectangular panoramas.
    /// </summary>
    public enum Flat3DMode
    {
        Auto = 0,
        Mono2D = 1,
        HalfSBS = 2,
        FullSBS = 3,
        HalfTB = 4,
        FullTB = 5,
    }

    public class FlatScreen : MonoBehaviour
    {
        public const int k_BackgroundCount = 7;
        public const float k_DefaultDistance = 3.5f;
        public const float k_MinDistance = 1.8f;
        public const float k_MaxDistance = 12.0f;
        public const string k_PrefDistance = "FlatViewer.Distance";
        public const float k_DefaultHeightMeters = 1.65f;
        public const float k_MinScale = 0.5f;
        public const float k_MaxScale = 5.0f;
        public const float k_DefaultCurvature = 0.25f;
        public const float k_CurvatureStep = 0.25f;
        public const float k_MaxWrapAngleDeg = 150f;
        public const float k_FrameOffset = 0.025f;
        public const float k_DomeRadius = 18f;
        public const string k_PrefBackground = "FlatViewer.GlobalBg";
        public const string k_PrefDim = "FlatViewer.GlobalDim";
        public const float k_OneHandScalePerPixel = 0.0045f;
        const int k_ArcSegments = 36;

        static readonly int k_BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int k_BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int k_CullId = Shader.PropertyToID("_Cull");

        [SerializeField] Material m_ScreenMaterial;
        [SerializeField] Texture2D m_OceanTex;
        [SerializeField] Texture2D m_RainforestTex;
        [SerializeField] Texture2D m_SunsetTex;
        [SerializeField] Texture2D m_FilmHallTex;
        [SerializeField] Texture2D m_NightSkyTex;

        readonly GameObject[] m_Eyes = new GameObject[2];
        readonly Material[] m_EyeMaterials = new Material[2];
        GameObject m_ScreenRoot;
        AudioSource m_ScreenAudio;
        GameObject m_Frame;
        Mesh m_ScreenMesh;
        Mesh m_FrameMesh;
        MeshCollider m_ScreenCollider;
        GameObject m_Dome;
        Mesh m_DomeMesh;
        Material m_DomeMaterial;
        Texture2D m_ProceduralFallbackTex;
        GameObject m_ClickBackdrop;
        GameObject m_GrabBar;
        Material m_GrabBarMat;
        GameObject m_ScaleHandle;
        Material m_ScaleHandleMat;
        bool m_GrabHovered;
        bool m_ScaleHovered;
        bool m_ScaleDragging;
        bool m_PrefsLoaded;

        float m_Aspect = 16f / 9f;
        float m_Scale = 1.0f;
        float m_Distance = k_DefaultDistance;
        Flat3DMode m_3DMode = Flat3DMode.Auto;
        bool m_Swap3DEyes;
        Texture m_CurrentTexture;
        VideoFormat m_CurrentFormat;
        float m_Curvature = k_DefaultCurvature;
        float m_EnvironmentDim;
        float m_YawDeg;
        float m_PitchDeg;
        bool m_Moving;
        FlatBackground m_Background = FlatBackground.Ocean;

        public event Action ScreenClicked;
        public event Action<bool> GrabBarToggled;
        public event Action<float> ScaleChanged;

        public float Scale => m_Scale;
        public float Curvature => m_Curvature;
        public float EnvironmentDim => GlobalEnvironment.Instance != null ? GlobalEnvironment.Instance.Dim : m_EnvironmentDim;
        public AudioSource ScreenAudioSource => m_ScreenAudio;
        float m_MoveStartedAt;
        public bool IsMoving => m_Moving;
        public bool IsHandleHovered => m_GrabHovered || m_ScaleHovered;
        public float MoveElapsedSeconds => m_Moving ? Time.unscaledTime - m_MoveStartedAt : 0f;
        public FlatBackground Background => GlobalEnvironment.Instance != null ? GlobalEnvironment.Instance.Background : m_Background;

        void Awake()
        {
            var unlit = m_ScreenMaterial != null ? m_ScreenMaterial.shader
                : (Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture"));
            if (unlit == null)
            {
                Debug.LogError("[FlatViewer] Unlit shader not found. Assign m_ScreenMaterial via FlatViewerSetup.");
                return;
            }

            m_ScreenRoot = new GameObject("Flat Screen Root");
            m_ScreenRoot.transform.SetParent(transform, false);

            // Spatial AudioSource anchored to the floating screen so sound moves naturally with it.
            m_ScreenAudio = m_ScreenRoot.AddComponent<AudioSource>();
            m_ScreenAudio.playOnAwake = false;
            m_ScreenAudio.loop = false;
            m_ScreenAudio.spatialBlend = UiSoundBank.SpatialAudio ? 1.0f : 0.0f;
            m_ScreenAudio.rolloffMode = AudioRolloffMode.Linear;
            m_ScreenAudio.minDistance = 1.0f;
            m_ScreenAudio.maxDistance = 24.0f;
            m_ScreenAudio.dopplerLevel = 0f;

            // Curved dark bezel placed radially behind the video surface.
            m_Frame = new GameObject("Screen Frame");
            m_Frame.transform.SetParent(m_ScreenRoot.transform, false);
            m_Frame.AddComponent<MeshFilter>();
            var frameRend = m_Frame.AddComponent<MeshRenderer>();
            var frameMat = new Material(unlit) { name = "Flat Screen Frame" };
            SetMaterialColor(frameMat, new Color(0.05f, 0.05f, 0.07f, 1f));
            SetDoubleSided(frameMat);
            frameRend.sharedMaterial = frameMat;
            frameRend.shadowCastingMode = ShadowCastingMode.Off;
            frameRend.receiveShadows = false;

            for (int eye = 0; eye < 2; eye++)
            {
                var go = new GameObject(eye == 0 ? "Left Eye Screen" : "Right Eye Screen");
                go.transform.SetParent(m_ScreenRoot.transform, false);
                go.AddComponent<MeshFilter>();
                var rend = go.AddComponent<MeshRenderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                m_EyeMaterials[eye] = new Material(unlit) { name = $"Flat Video {go.name}" };
                SetDoubleSided(m_EyeMaterials[eye]);
                rend.sharedMaterial = m_EyeMaterials[eye];
                if (eye == 0)
                {
                    m_ScreenCollider = go.AddComponent<MeshCollider>();
                    go.AddComponent<ClickRelay>().Clicked += () => ScreenClicked?.Invoke();
                }
                go.SetActive(false);
                m_Eyes[eye] = go;
            }

            // Full inward dome for selectable equirectangular environments.
            m_DomeMesh = BuildInwardSphere(k_DomeRadius, 32, 64);
            m_Dome = new GameObject("Background Dome");
            m_Dome.transform.SetParent(transform, false);
            m_Dome.AddComponent<MeshFilter>().sharedMesh = m_DomeMesh;
            m_DomeMaterial = new Material(unlit) { name = "Flat Background Dome" };
            SetDoubleSided(m_DomeMaterial);
            var domeRend = m_Dome.AddComponent<MeshRenderer>();
            domeRend.sharedMaterial = m_DomeMaterial;
            domeRend.shadowCastingMode = ShadowCastingMode.Off;
            domeRend.receiveShadows = false;

            // Invisible click surface behind everything so pinching the sky toggles controls too.
            m_ClickBackdrop = new GameObject("Backdrop Click Surface");
            m_ClickBackdrop.transform.SetParent(transform, false);
            m_ClickBackdrop.AddComponent<MeshCollider>().sharedMesh = m_DomeMesh;
            m_ClickBackdrop.AddComponent<ClickRelay>().Clicked += () => ScreenClicked?.Invoke();
            m_ClickBackdrop.SetActive(false);

            // visionOS-style floating Grab Bar below the screen (tap toggles gaze-follow Move mode).
            m_GrabBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_GrabBar.name = "Screen Grab Bar";
            m_GrabBar.transform.SetParent(m_ScreenRoot.transform, false);
            var grabRend = m_GrabBar.GetComponent<Renderer>();
            m_GrabBarMat = new Material(unlit) { name = "Flat Grab Bar" };
            SetMaterialColor(m_GrabBarMat, GrabBarColor(false, false));
            SetDoubleSided(m_GrabBarMat);
            grabRend.sharedMaterial = m_GrabBarMat;
            grabRend.shadowCastingMode = ShadowCastingMode.Off;
            grabRend.receiveShadows = false;
            var grabRelay = m_GrabBar.AddComponent<GrabBarRelay>();
            grabRelay.Clicked += () =>
            {
                SetMoving(!m_Moving);
                GrabBarToggled?.Invoke(m_Moving);
            };
            grabRelay.HoverChanged += hovered =>
            {
                m_GrabHovered = hovered;
                RefreshHandleColors();
            };

            // One-hand pinch-to-scale handle positioned to the right of the Grab Bar.
            m_ScaleHandle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_ScaleHandle.name = "One-Hand Scale Handle";
            m_ScaleHandle.transform.SetParent(m_ScreenRoot.transform, false);
            var scaleRend = m_ScaleHandle.GetComponent<Renderer>();
            m_ScaleHandleMat = new Material(unlit) { name = "Flat Scale Handle" };
            SetMaterialColor(m_ScaleHandleMat, ScaleHandleColor(false, false));
            SetDoubleSided(m_ScaleHandleMat);
            scaleRend.sharedMaterial = m_ScaleHandleMat;
            scaleRend.shadowCastingMode = ShadowCastingMode.Off;
            scaleRend.receiveShadows = false;
            var scaleRelay = m_ScaleHandle.AddComponent<OneHandScaleRelay>();
            scaleRelay.Init(this);
            scaleRelay.HoverChanged += hovered =>
            {
                m_ScaleHovered = hovered;
                RefreshHandleColors();
            };
            scaleRelay.DragStateChanged += dragging =>
            {
                m_ScaleDragging = dragging;
                RefreshHandleColors();
            };

            LoadEnvironmentPrefs();
            ApplyBackground(m_Background);
            RebuildScreenGeometry();
        }

        void OnDestroy()
        {
            foreach (var mat in m_EyeMaterials)
            {
                if (mat != null) Destroy(mat);
            }
            if (m_DomeMaterial != null) Destroy(m_DomeMaterial);
            if (m_ProceduralFallbackTex != null) Destroy(m_ProceduralFallbackTex);
            if (m_DomeMesh != null) Destroy(m_DomeMesh);
            if (m_ScreenMesh != null) Destroy(m_ScreenMesh);
            if (m_FrameMesh != null) Destroy(m_FrameMesh);
            if (m_GrabBarMat != null) Destroy(m_GrabBarMat);
            if (m_ScaleHandleMat != null) Destroy(m_ScaleHandleMat);
            if (m_Frame != null)
            {
                var r = m_Frame.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null) Destroy(r.sharedMaterial);
            }
        }

        void LateUpdate()
        {
            var core = CoreServices.Instance;
            if (core == null || core.Head == null)
                return;

            // Yield the background dome to GlobalEnvironment when active so Live MP4 & Immersion work inside FlatViewer.
            if (m_Dome != null)
            {
                bool useLocalDome = GlobalEnvironment.Instance == null && m_Background != FlatBackground.Passthrough;
                if (m_Dome.activeSelf != useLocalDome)
                    m_Dome.SetActive(useLocalDome);
                if (useLocalDome)
                    m_Dome.transform.SetPositionAndRotation(core.Head.position, Quaternion.identity);
            }
            if (m_ScreenAudio != null)
            {
                float wantBlend = UiSoundBank.SpatialAudio ? 1.0f : 0.0f;
                if (Mathf.Abs(m_ScreenAudio.spatialBlend - wantBlend) > 0.01f)
                    m_ScreenAudio.spatialBlend = wantBlend;
            }
            if (m_ClickBackdrop != null)
                m_ClickBackdrop.transform.SetPositionAndRotation(core.Head.position, Quaternion.identity);

            if (m_Moving)
            {
                var fwd = core.Head.forward;
                m_YawDeg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                m_PitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg, -45f, 45f);
            }
            PlaceScreen(core.Head.position);
        }

        public Flat3DMode Mode3D => m_3DMode;
        public bool Swap3DEyes => m_Swap3DEyes;

        public static string Mode3DLabel(Flat3DMode mode) => mode switch
        {
            Flat3DMode.Mono2D => "2D",
            Flat3DMode.HalfSBS => "3D HSBS",
            Flat3DMode.FullSBS => "3D FSBS",
            Flat3DMode.HalfTB => "3D HTB",
            Flat3DMode.FullTB => "3D FTB",
            _ => "3D Auto",
        };

        public Flat3DMode Cycle3DMode()
        {
            m_3DMode = (Flat3DMode)(((int)m_3DMode + 1) % 6);
            if (m_CurrentTexture != null)
                Show(m_CurrentTexture, m_CurrentFormat);
            return m_3DMode;
        }

        public bool ToggleSwap3DEyes()
        {
            m_Swap3DEyes = !m_Swap3DEyes;
            if (m_CurrentTexture != null)
                Show(m_CurrentTexture, m_CurrentFormat);
            return m_Swap3DEyes;
        }

        public void Show(Texture texture, VideoFormat format)
        {
            m_CurrentTexture = texture;
            m_CurrentFormat = format;
            bool visible = texture != null;
            m_ScreenRoot.SetActive(visible);
            m_ClickBackdrop.SetActive(visible);

            StereoLayout effectiveLayout = m_3DMode switch
            {
                Flat3DMode.Mono2D => StereoLayout.Mono,
                Flat3DMode.HalfSBS => StereoLayout.SideBySide,
                Flat3DMode.FullSBS => StereoLayout.SideBySide,
                Flat3DMode.HalfTB => StereoLayout.TopBottom,
                Flat3DMode.FullTB => StereoLayout.TopBottom,
                _ => format.Layout,
            };
            bool isStereo = effectiveLayout != StereoLayout.Mono;
            bool halfPacked = m_3DMode == Flat3DMode.HalfSBS || m_3DMode == Flat3DMode.HalfTB;

            if (visible && texture.height > 0)
            {
                float rawAspect = (float)texture.width / texture.height;
                // Half-SBS and Half-TB pack both eyes inside a standard 16:9 frame;
                // only Full-SBS / Full-TB need aspect adjustment.
                if (!halfPacked)
                {
                    if (effectiveLayout == StereoLayout.SideBySide)
                        rawAspect *= 0.5f;
                    else if (effectiveLayout == StereoLayout.TopBottom)
                        rawAspect *= 2.0f;
                }
                m_Aspect = ClampAspect(rawAspect);
            }

            var effectiveFmt = new VideoFormat(format.Projection, effectiveLayout);
            for (int eye = 0; eye < 2; eye++)
            {
                bool showEye = visible && (eye == 0 || isStereo);
                m_Eyes[eye].SetActive(showEye);
                if (!showEye)
                    continue;
                m_Eyes[eye].layer = !isStereo ? 0
                    : (eye == 0 ? StereoRig.LeftEyeOnlyLayer : StereoRig.RightEyeOnlyLayer);
                int srcEye = (isStereo && m_Swap3DEyes) ? (1 - eye) : eye;
                var rect = effectiveFmt.EyeRect(srcEye);
                SetMaterialTexture(m_EyeMaterials[eye], texture);
                m_EyeMaterials[eye].mainTextureScale = rect.size;
                m_EyeMaterials[eye].mainTextureOffset = rect.position;
                if (m_EyeMaterials[eye].HasProperty(k_BaseMapId))
                {
                    m_EyeMaterials[eye].SetTextureScale(k_BaseMapId, rect.size);
                    m_EyeMaterials[eye].SetTextureOffset(k_BaseMapId, rect.position);
                }
            }
            RebuildScreenGeometry();
        }

        public void SetScale(float scale)
        {
            m_Scale = ClampScale(scale);
            RebuildScreenGeometry();
        }

        public void AdjustScale(float delta) => SetScale(m_Scale + delta);

        public float Distance => m_Distance;

        public static float ClampDistance(float distance) => Mathf.Clamp(distance, k_MinDistance, k_MaxDistance);

        public void SetDistance(float distance)
        {
            m_Distance = ClampDistance(distance);
            var core = CoreServices.Instance;
            if (core != null && core.Head != null)
                PlaceScreen(core.Head.position);
            RebuildScreenGeometry();
            SaveEnvironmentPrefs();
        }

        public void NudgeDistance(float delta) => SetDistance(m_Distance + delta);

        public void SetCurvature(float curvature)
        {
            m_Curvature = ClampCurvature(curvature);
            RebuildScreenGeometry();
        }

        public float CycleCurvature()
        {
            var next = NextCurvature(m_Curvature);
            SetCurvature(next);
            return next;
        }

        public void SetEnvironmentDim(float dim)
        {
            m_EnvironmentDim = ClampDim(dim);
            if (GlobalEnvironment.Instance != null)
            {
                GlobalEnvironment.Instance.SetDim(m_EnvironmentDim);
                if (m_Dome != null) m_Dome.SetActive(false);
                return;
            }
            ApplyDomeTint();
            SaveEnvironmentPrefs();
        }

        public void LoadEnvironmentPrefs()
        {
            if (PlayerPrefs.HasKey(k_PrefBackground))
                m_Background = ClampBackgroundIndex(PlayerPrefs.GetInt(k_PrefBackground, (int)FlatBackground.Ocean));
            if (PlayerPrefs.HasKey(k_PrefDim))
                m_EnvironmentDim = ClampDim(PlayerPrefs.GetFloat(k_PrefDim, 0f));
            if (PlayerPrefs.HasKey(k_PrefDistance))
                m_Distance = ClampDistance(PlayerPrefs.GetFloat(k_PrefDistance, k_DefaultDistance));
            m_PrefsLoaded = true;
        }

        public void SaveEnvironmentPrefs()
        {
            if (!m_PrefsLoaded)
                return;
            PlayerPrefs.SetInt(k_PrefBackground, (int)m_Background);
            PlayerPrefs.SetFloat(k_PrefDim, m_EnvironmentDim);
            PlayerPrefs.SetFloat(k_PrefDistance, m_Distance);
            PlayerPrefs.Save();
        }

        void ApplyDomeTint()
        {
            if (m_DomeMaterial == null || m_Background == FlatBackground.Passthrough || m_Background == FlatBackground.Void)
                return;
            SetMaterialColor(m_DomeMaterial, EnvironmentTint(m_EnvironmentDim));
        }

        public void SetMoving(bool moving)
        {
            m_Moving = moving;
            if (moving)
                m_MoveStartedAt = Time.unscaledTime;
            RefreshHandleColors();
        }

        void RefreshHandleColors()
        {
            SetMaterialColor(m_GrabBarMat, GrabBarColor(m_GrabHovered, m_Moving));
            SetMaterialColor(m_ScaleHandleMat, ScaleHandleColor(m_ScaleHovered, m_ScaleDragging));
        }

        public void ResetPosition(Transform head)
        {
            m_Moving = false;
            m_Scale = 1.0f;
            m_Curvature = k_DefaultCurvature;
            if (head != null)
            {
                var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                m_YawDeg = flat.sqrMagnitude > 1e-4f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : 0f;
            }
            else
            {
                m_YawDeg = 0f;
            }
            m_PitchDeg = 0f;
            RebuildScreenGeometry();
        }

        public FlatBackground CycleBackground(int direction = 1)
        {
            var next = StepBackground(m_Background, direction);
            ApplyBackground(next);
            return next;
        }

        public void ApplyBackground(FlatBackground bg)
        {
            m_Background = bg;
            if (GlobalEnvironment.Instance != null)
            {
                if (m_Dome != null) m_Dome.SetActive(false);
                GlobalEnvironment.Instance.ApplyBackground(bg, syncPassthrough: false);
                return;
            }
            if (m_Dome == null || m_DomeMaterial == null)
                return;

            if (m_ProceduralFallbackTex != null)
            {
                Destroy(m_ProceduralFallbackTex);
                m_ProceduralFallbackTex = null;
            }

            if (bg == FlatBackground.Passthrough)
            {
                m_Dome.SetActive(false);
                SetMaterialTexture(m_DomeMaterial, null);
                SaveEnvironmentPrefs();
                return;
            }

            m_Dome.SetActive(true);
            if (bg == FlatBackground.Void)
            {
                SetMaterialTexture(m_DomeMaterial, null);
                SetMaterialColor(m_DomeMaterial, new Color(0.01f, 0.01f, 0.02f, 1f));
                SaveEnvironmentPrefs();
                return;
            }

            Texture2D tex = GetBundledTexture(bg);
            if (tex == null)
            {
                m_ProceduralFallbackTex = GenerateFallbackGradient(bg);
                tex = m_ProceduralFallbackTex;
            }
            SetMaterialTexture(m_DomeMaterial, tex);
            SetMaterialColor(m_DomeMaterial, EnvironmentTint(m_EnvironmentDim));
            SaveEnvironmentPrefs();
        }

        Texture2D GetBundledTexture(FlatBackground bg) => bg switch
        {
            FlatBackground.Ocean => m_OceanTex,
            FlatBackground.Rainforest => m_RainforestTex,
            FlatBackground.Sunset => m_SunsetTex,
            FlatBackground.FilmHall => m_FilmHallTex,
            FlatBackground.NightSky => m_NightSkyTex,
            _ => null,
        };

        void PlaceScreen(Vector3 headPos)
        {
            if (m_ScreenRoot == null)
                return;
            var dir = DirectionFromAngles(m_YawDeg, m_PitchDeg);
            var pos = headPos + dir * m_Distance;
            m_ScreenRoot.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - headPos, Vector3.up));
        }

        void RebuildScreenGeometry()
        {
            if (m_ScreenRoot == null)
                return;

            float height = k_DefaultHeightMeters * m_Scale;
            float width = height * m_Aspect;
            float arcAngleRad = EffectiveArcAngleRad(width, m_Curvature, m_Distance);

            var oldScreen = m_ScreenMesh;
            var oldFrame = m_FrameMesh;

            m_ScreenMesh = BuildArcMesh("Curved Screen Mesh", width, height, arcAngleRad, k_ArcSegments, 0f);
            m_FrameMesh = BuildArcMesh("Curved Frame Mesh", width + 0.10f, height + 0.10f, arcAngleRad, k_ArcSegments, k_FrameOffset);

            for (int eye = 0; eye < 2; eye++)
            {
                if (m_Eyes[eye] != null)
                {
                    m_Eyes[eye].transform.localScale = Vector3.one;
                    m_Eyes[eye].GetComponent<MeshFilter>().sharedMesh = m_ScreenMesh;
                }
            }
            if (m_ScreenCollider != null)
                m_ScreenCollider.sharedMesh = m_ScreenMesh;
            if (m_Frame != null)
            {
                m_Frame.transform.localScale = Vector3.one;
                m_Frame.GetComponent<MeshFilter>().sharedMesh = m_FrameMesh;
            }

            float barY = -(height * 0.5f + 0.20f);
            float grabW = Mathf.Clamp(width * 0.28f, 0.55f, 1.40f);
            if (m_GrabBar != null)
            {
                m_GrabBar.transform.localPosition = new Vector3(-0.09f, barY, -0.02f);
                m_GrabBar.transform.localScale = new Vector3(grabW, 0.055f, 0.032f);
            }
            if (m_ScaleHandle != null)
            {
                m_ScaleHandle.transform.localPosition = new Vector3(grabW * 0.5f + 0.06f, barY, -0.02f);
                m_ScaleHandle.transform.localScale = new Vector3(0.14f, 0.055f, 0.032f);
            }

            if (oldScreen != null) Destroy(oldScreen);
            if (oldFrame != null) Destroy(oldFrame);
        }

        static void SetDoubleSided(Material mat)
        {
            if (mat != null && mat.HasProperty(k_CullId))
                mat.SetInt(k_CullId, (int)CullMode.Off);
        }

        static void SetMaterialColor(Material mat, Color color)
        {
            if (mat == null)
                return;
            mat.color = color;
            if (mat.HasProperty(k_BaseColorId))
                mat.SetColor(k_BaseColorId, color);
        }

        static void SetMaterialTexture(Material mat, Texture tex)
        {
            if (mat == null)
                return;
            mat.mainTexture = tex;
            if (mat.HasProperty(k_BaseMapId))
                mat.SetTexture(k_BaseMapId, tex);
        }

        public static float ClampScale(float scale) => Mathf.Clamp(scale, k_MinScale, k_MaxScale);

        public static float ClampAspect(float aspect) => Mathf.Clamp(aspect, 0.5f, 3.0f);

        public static float ClampCurvature(float curvature) => Mathf.Clamp01(curvature);

        public static float ClampDim(float dim) => Mathf.Clamp01(dim);

        public static Color EnvironmentTint(float dim)
        {
            float b = Mathf.Lerp(1.0f, 0.08f, ClampDim(dim));
            return new Color(b, b, b, 1f);
        }

        public static float NextCurvature(float current)
        {
            int step = Mathf.RoundToInt(ClampCurvature(current) / k_CurvatureStep);
            return ((step + 1) % 5) * k_CurvatureStep;
        }

        public static string CurvatureLabel(float curvature)
        {
            int pct = Mathf.RoundToInt(ClampCurvature(curvature) * 100f);
            if (pct <= 0) return "Flat";
            if (pct >= 100) return "Wrap";
            return $"Curve {pct}%";
        }

        // Caps arc angle so the curvature radius never drops below the viewer distance —
        // keeping the wrapped screen comfortably encircling the user's head without clipping inside it.
        public static float EffectiveArcAngleRad(float arcWidth, float curvature, float viewerDistance)
        {
            float requestedRad = ClampCurvature(curvature) * k_MaxWrapAngleDeg * Mathf.Deg2Rad;
            if (requestedRad <= 0.001f || viewerDistance <= 0.1f)
                return 0f;
            float maxHeadCenteredRad = arcWidth / viewerDistance;
            return Mathf.Min(requestedRad, maxHeadCenteredRad);
        }

        public static Vector3 DirectionFromAngles(float yawDeg, float pitchDeg) =>
            Quaternion.Euler(-pitchDeg, yawDeg, 0f) * Vector3.forward;

        public static FlatBackground StepBackground(FlatBackground current, int delta)
        {
            int idx = (((int)current + delta) % k_BackgroundCount + k_BackgroundCount) % k_BackgroundCount;
            return (FlatBackground)idx;
        }

        public static FlatBackground ClampBackgroundIndex(int index) =>
            index >= 0 && index < k_BackgroundCount ? (FlatBackground)index : FlatBackground.Ocean;

        public static float ComputeOneHandPinchScale(float startScale, Vector2 dragDeltaPx)
        {
            float delta = (dragDeltaPx.x + dragDeltaPx.y) * k_OneHandScalePerPixel;
            return ClampScale(startScale + delta);
        }

        static Color GrabBarColor(bool hovered, bool moving)
        {
            if (moving) return new Color(0.45f, 0.72f, 1.0f, 1f);
            return hovered ? new Color(1.0f, 1.0f, 1.0f, 1f) : new Color(0.76f, 0.80f, 0.86f, 1f);
        }

        static Color ScaleHandleColor(bool hovered, bool dragging)
        {
            if (dragging) return new Color(0.45f, 0.72f, 1.0f, 1f);
            return hovered ? new Color(0.95f, 0.97f, 1.0f, 1f) : new Color(0.64f, 0.69f, 0.76f, 1f);
        }

        public static FlatBackground NextBackground(FlatBackground current) => StepBackground(current, 1);

        public static string BackgroundLabel(FlatBackground bg) => bg switch
        {
            FlatBackground.Void => "Void",
            FlatBackground.Ocean => "Ocean",
            FlatBackground.Rainforest => "Rainforest",
            FlatBackground.Sunset => "Sunset",
            FlatBackground.FilmHall => "Cinema Hall",
            FlatBackground.NightSky => "Night Sky",
            FlatBackground.Passthrough => "Passthrough",
            _ => "Ocean",
        };

        static Texture2D GenerateFallbackGradient(FlatBackground bg)
        {
            Color top, mid, bot;
            bool stars = false;
            switch (bg)
            {
                case FlatBackground.Ocean:
                    top = new Color(0.14f, 0.32f, 0.52f); mid = new Color(0.36f, 0.56f, 0.68f); bot = new Color(0.04f, 0.16f, 0.24f); break;
                case FlatBackground.Rainforest:
                    top = new Color(0.06f, 0.14f, 0.10f); mid = new Color(0.12f, 0.24f, 0.16f); bot = new Color(0.04f, 0.09f, 0.06f); break;
                case FlatBackground.Sunset:
                    top = new Color(0.16f, 0.09f, 0.24f); mid = new Color(0.78f, 0.32f, 0.16f); bot = new Color(0.10f, 0.06f, 0.09f); break;
                case FlatBackground.FilmHall:
                    top = new Color(0.04f, 0.03f, 0.03f); mid = new Color(0.10f, 0.07f, 0.05f); bot = new Color(0.03f, 0.02f, 0.02f); break;
                default:
                    top = new Color(0.03f, 0.03f, 0.05f); mid = new Color(0.11f, 0.09f, 0.14f); bot = new Color(0.03f, 0.02f, 0.04f); break;
            }

            const int w = 256;
            const int h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = $"Fallback {bg}",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color[w * h];
            var rng = new System.Random(1337);
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                Color c = v >= 0.5f ? Color.Lerp(mid, top, (v - 0.5f) * 2f) : Color.Lerp(bot, mid, v * 2f);
                for (int x = 0; x < w; x++)
                {
                    var px = c;
                    if (stars && v > 0.48f && rng.NextDouble() > 0.992)
                        px = Color.Lerp(px, Color.white, 0.90f);
                    pixels[y * w + x] = px;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        // True circular cylindrical arc centered at (0, 0, -R) so edges wrap cleanly around the viewer (-Z).
        // radialOffset > 0 pushes the frame behind the screen along the outward cylinder normal.
        static Mesh BuildArcMesh(string name, float arcWidth, float height, float arcAngleRad, int segments, float radialOffset)
        {
            var mesh = new Mesh { name = name };
            var verts = new Vector3[(segments + 1) * 2];
            var uvs = new Vector2[verts.Length];
            var tris = new int[segments * 6];

            float halfH = height * 0.5f;
            bool flat = arcAngleRad <= 0.001f;
            float baseRadius = flat ? 0f : arcWidth / arcAngleRad;
            float r = flat ? 0f : baseRadius + radialOffset;

            for (int s = 0; s <= segments; s++)
            {
                float u = s / (float)segments;
                float x, z;
                if (flat)
                {
                    x = (u - 0.5f) * arcWidth;
                    z = radialOffset;
                }
                else
                {
                    float a = (u - 0.5f) * arcAngleRad;
                    x = r * Mathf.Sin(a);
                    z = (r * Mathf.Cos(a)) - baseRadius;
                }

                int bottomIdx = s * 2;
                int topIdx = bottomIdx + 1;
                verts[bottomIdx] = new Vector3(x, -halfH, z);
                verts[topIdx] = new Vector3(x, halfH, z);
                uvs[bottomIdx] = new Vector2(u, 0f);
                uvs[topIdx] = new Vector2(u, 1f);
            }

            int ti = 0;
            for (int s = 0; s < segments; s++)
            {
                int bl = s * 2;
                int tl = bl + 1;
                int br = bl + 2;
                int tr = bl + 3;
                // Clockwise from viewer looking along +Z (front-facing).
                tris[ti++] = bl;
                tris[ti++] = tl;
                tris[ti++] = br;
                tris[ti++] = br;
                tris[ti++] = tl;
                tris[ti++] = tr;
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }

        static Mesh BuildInwardSphere(float radius, int rings, int segments)
        {
            var mesh = new Mesh { name = "Flat Background Sphere" };
            var verts = new Vector3[(rings + 1) * (segments + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[rings * segments * 6];

            int vi = 0;
            for (int r = 0; r <= rings; r++)
            {
                float v = r / (float)rings;
                float lat = (v - 0.5f) * Mathf.PI;
                float cosLat = Mathf.Cos(lat);
                float sinLat = Mathf.Sin(lat);
                for (int s = 0; s <= segments; s++)
                {
                    float u = s / (float)segments;
                    float lon = u * Mathf.PI * 2f;
                    verts[vi] = new Vector3(cosLat * Mathf.Sin(lon), sinLat, cosLat * Mathf.Cos(lon)) * radius;
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }

            int ti = 0;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int a = r * (segments + 1) + s;
                    int b = a + segments + 1;
                    // Inward-facing winding order (clockwise from origin in Unity left-handed coords).
                    tris[ti++] = a;
                    tris[ti++] = b;
                    tris[ti++] = a + 1;
                    tris[ti++] = a + 1;
                    tris[ti++] = b;
                    tris[ti++] = b + 1;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }

        sealed class ClickRelay : MonoBehaviour, IPointerClickHandler
        {
            public event Action Clicked;
            public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke();
        }

        sealed class GrabBarRelay : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public event Action Clicked;
            public event Action<bool> HoverChanged;
            public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke();
            public void OnPointerEnter(PointerEventData eventData) => HoverChanged?.Invoke(true);
            public void OnPointerExit(PointerEventData eventData) => HoverChanged?.Invoke(false);
        }

        sealed class OneHandScaleRelay : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
        {
            FlatScreen m_Owner;
            Vector2 m_StartPos;
            float m_StartScale;

            public event Action<bool> HoverChanged;
            public event Action<bool> DragStateChanged;

            public void Init(FlatScreen owner) => m_Owner = owner;

            public void OnPointerEnter(PointerEventData eventData) => HoverChanged?.Invoke(true);
            public void OnPointerExit(PointerEventData eventData) => HoverChanged?.Invoke(false);

            public void OnPointerDown(PointerEventData eventData)
            {
                if (m_Owner == null) return;
                m_StartPos = eventData.position;
                m_StartScale = m_Owner.Scale;
                DragStateChanged?.Invoke(true);
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (m_Owner == null) return;
                float next = ComputeOneHandPinchScale(m_StartScale, eventData.position - m_StartPos);
                m_Owner.SetScale(next);
                m_Owner.ScaleChanged?.Invoke(next);
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                DragStateChanged?.Invoke(false);
            }
        }
    }
}
