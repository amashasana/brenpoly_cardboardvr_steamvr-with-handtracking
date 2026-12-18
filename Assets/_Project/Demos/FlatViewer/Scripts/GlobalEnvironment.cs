using System;
using System.Collections.Generic;
using System.IO;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Persistent global environment dome for the 4 hero scenes (Ocean, Rainforest, Sunset, Film Hall)
    /// plus Void, Passthrough, and optional custom looping MP4 video environments.
    /// When Live Effects (Zen 3DoF Mode) is enabled, AR camera feed, LiDAR/plane scanning, 6DoF,
    /// and MediaPipe hand tracking are cleanly paused and restored on exit — freeing A14 GPU headroom
    /// for custom animated sky/water/mist shaders, per-scene particles, and window raindrops.
    /// </summary>
    public class GlobalEnvironment : MonoBehaviour
    {
        public const string k_PrefBackground = "FlatViewer.GlobalBg";
        public const string k_PrefDim = "FlatViewer.GlobalDim";
        public const string k_PrefImmersion = "FlatViewer.GlobalImmersion";
        public const string k_PrefBrightness = "FlatViewer.GlobalBrightness";
        public const string k_PrefAmbience = "FlatViewer.GlobalAmbience";
        public const string k_PrefAmbienceVol = "FlatViewer.GlobalAmbienceVol";
        public const string k_PrefEffects = "FlatViewer.GlobalEffects";
        public const string k_PrefVideoPath = "FlatViewer.GlobalVideoPath";
        public const float k_DomeRadius = 22f;
        public const float k_SkyDriftDegPerSec = 0.18f;
        public const float k_DefaultAmbienceVolume = 0.45f;
        public const string k_CustomEnvFolder = "Environments";

        static readonly int k_BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int k_BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int k_SceneModeId = Shader.PropertyToID("_SceneMode");
        static readonly int k_EffectIntensityId = Shader.PropertyToID("_EffectIntensity");
        static readonly int k_CullId = Shader.PropertyToID("_Cull");
        static readonly int k_ScatDirId = Shader.PropertyToID("_ScatDir");
        static readonly int k_UseCrispLodId = Shader.PropertyToID("_UseCrispLod");
        static readonly int k_OpacityId = Shader.PropertyToID("_Opacity");
        static readonly int k_ScreenLightPosId = Shader.PropertyToID("_ScreenLightPos");
        static readonly int k_ScreenLightColorId = Shader.PropertyToID("_ScreenLightColor");
        static readonly int k_ScreenLightIntensityId = Shader.PropertyToID("_ScreenLightIntensity");
        static readonly int k_RayColorId = Shader.PropertyToID("_RayColor");
        static readonly int k_RayIntensityId = Shader.PropertyToID("_Intensity");
        static readonly string[] k_VideoExtensions = { ".mp4", ".mov", ".m4v" };

        static GlobalEnvironment s_Instance;

        GameObject m_Dome;
        Mesh m_DomeMesh;
        GameObject m_FloorOverlay;
        Mesh m_FloorMesh;
        GameObject m_SilhouetteOverlay;
        Mesh m_CinemaSilhouette;
        Mesh m_ForestSilhouette;
        Mesh m_NightSilhouette;
        Mesh m_SunsetSilhouette;
        Mesh m_OceanSilhouette;
        MeshFilter m_SilhouetteFilter;
        GameObject m_RaysOverlay;
        MeshFilter m_RaysFilter;
        Material m_RaysMat;
        Mesh m_CinemaRays;
        Mesh m_ForestRays;
        Mesh m_NightRays;
        Mesh m_SunsetRays;
        Mesh m_OceanRays;
        Material m_FloorMat;
        MeshFilter m_DomeFilter;
        bool m_OriginAnchored;
        float m_NextScreenLightSample;
        Color m_ScreenBounceColor = new Color(0.95f, 0.88f, 0.78f, 1f);
        float m_ScreenBounceIntensity;
        Material m_DomeMaterial;
        Texture2D m_LoadedTexture;
        AudioSource m_AmbienceSource;
        AudioClip m_LoadedAmbience;

        // Per-scene lightweight particle systems (active only when EffectsEnabled == true)
        ParticleSystem m_RainStreaks;
        ParticleSystem m_ForestMist;
        ParticleSystem m_SunsetMotes;
        ParticleSystem m_HallDust;
        Material m_ParticleMatSoft;
        Material m_ParticleMatRain;

        // Saved Core state so disabling Live Effects cleanly restores 6DoF / Passthrough / Hands / AR.
        bool m_HasSavedCore;
        bool m_PendingZenApply;
        CoreState m_SavedCoreState;
        bool m_SavedPinchEnabled;
        bool m_SavedDisableScanning;

        VideoPlayer m_VideoPlayer;
        RenderTexture m_VideoRT;
        string m_VideoPathOrUrl;
        string m_VideoLabel;
        bool m_VideoActive;
        bool m_VideoPausedForMedia;
        string m_VideoStatus = "";

        FlatBackground m_Background = FlatBackground.Ocean;
        float m_Dim;
        float m_Immersion = 1.0f;
        float m_Brightness = 1.0f;
        bool m_AmbienceEnabled = true;
        float m_AmbienceVolume = k_DefaultAmbienceVolume;
        bool m_EffectsEnabled;
        float m_DomeYaw;
        bool m_PrefsLoaded;

        public static GlobalEnvironment Instance => s_Instance;
        public FlatBackground Background => m_Background;
        public float Dim => m_Dim;
        public float Immersion => m_Immersion;
        public float Brightness => m_Brightness;
        public bool AmbienceEnabled => m_AmbienceEnabled;
        public float AmbienceVolume => m_AmbienceVolume;
        public bool EffectsEnabled => m_EffectsEnabled;
        public bool IsVideoEnvironmentActive => m_VideoActive;
        public string VideoEnvironmentLabel => m_VideoLabel;
        public string VideoStatus => m_VideoStatus;
        public string CurrentSceneLabel => m_VideoActive && !string.IsNullOrEmpty(m_VideoLabel)
            ? $"Live: {m_VideoLabel}"
            : FlatScreen.BackgroundLabel(m_Background);

        public static string CustomEnvironmentsDirectory =>
            Path.Combine(Application.persistentDataPath, k_CustomEnvFolder);

        public event Action Changed;

        public static GlobalEnvironment Ensure()
        {
            if (s_Instance != null)
                return s_Instance;
            var go = new GameObject("[VisionOS] GlobalEnvironment");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<GlobalEnvironment>();
            return s_Instance;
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

            var liveShader = Resources.Load<Shader>("VisionOS/Shaders/LiveEnvironmentDome")
                             ?? Shader.Find("CardboardXR/LiveEnvironmentDome")
                             ?? Shader.Find("Universal Render Pipeline/Unlit")
                             ?? Shader.Find("Unlit/Texture");
            if (liveShader != null)
            {
                m_DomeMesh = BuildInwardSphere(k_DomeRadius, 28, 56);
                m_FloorMesh = ProjectedSceneBuilder.BuildSmoothGroundedFloor(20f, -1.65f, 4, 48);
                var ovShader = Resources.Load<Shader>("VisionOS/Shaders/ProjectedEffectsOverlay")
                               ?? Shader.Find("CardboardXR/ProjectedEffectsOverlay");
                if (ovShader != null)
                {
                    m_FloorOverlay = new GameObject("Transparent Effects Floor");
                    m_FloorOverlay.transform.SetParent(transform, false);
                    m_FloorOverlay.AddComponent<MeshFilter>().sharedMesh = m_FloorMesh;
                    m_FloorMat = new Material(ovShader) { name = "Transparent Effects Floor Mat" };
                    var fRend = m_FloorOverlay.AddComponent<MeshRenderer>();
                    fRend.sharedMaterial = m_FloorMat;
                    fRend.shadowCastingMode = ShadowCastingMode.Off;
                    fRend.receiveShadows = false;
                    m_FloorOverlay.SetActive(false);

                    m_CinemaSilhouette = ProjectedSceneBuilder.BuildSilhouetteShell(FlatBackground.FilmHall);
                    m_ForestSilhouette = ProjectedSceneBuilder.BuildSilhouetteShell(FlatBackground.Rainforest);
                    m_NightSilhouette = ProjectedSceneBuilder.BuildSilhouetteShell(FlatBackground.NightSky);
                    m_SunsetSilhouette = ProjectedSceneBuilder.BuildSilhouetteShell(FlatBackground.Sunset);
                    m_OceanSilhouette = ProjectedSceneBuilder.BuildSilhouetteShell(FlatBackground.Ocean);
                    m_SilhouetteOverlay = new GameObject("Transparent Silhouette Shell");
                    m_SilhouetteOverlay.transform.SetParent(transform, false);
                    m_SilhouetteFilter = m_SilhouetteOverlay.AddComponent<MeshFilter>();
                    var sRend = m_SilhouetteOverlay.AddComponent<MeshRenderer>();
                    sRend.sharedMaterial = m_FloorMat;
                    sRend.shadowCastingMode = ShadowCastingMode.Off;
                    sRend.receiveShadows = false;
                    m_SilhouetteOverlay.SetActive(false);
                }
                var rayShader = Resources.Load<Shader>("VisionOS/Shaders/VolumetricLightRay")
                                ?? Shader.Find("CardboardXR/VolumetricLightRay");
                if (rayShader != null)
                {
                    m_CinemaRays = ProjectedSceneBuilder.BuildVolumetricLightRays(FlatBackground.FilmHall);
                    m_ForestRays = ProjectedSceneBuilder.BuildVolumetricLightRays(FlatBackground.Rainforest);
                    m_NightRays = ProjectedSceneBuilder.BuildVolumetricLightRays(FlatBackground.NightSky);
                    m_SunsetRays = ProjectedSceneBuilder.BuildVolumetricLightRays(FlatBackground.Sunset);
                    m_OceanRays = ProjectedSceneBuilder.BuildVolumetricLightRays(FlatBackground.Ocean);
                    m_RaysOverlay = new GameObject("Volumetric Light Rays");
                    m_RaysOverlay.transform.SetParent(transform, false);
                    m_RaysFilter = m_RaysOverlay.AddComponent<MeshFilter>();
                    m_RaysMat = new Material(rayShader) { name = "Volumetric Light Rays Mat" };
                    var rRend = m_RaysOverlay.AddComponent<MeshRenderer>();
                    rRend.sharedMaterial = m_RaysMat;
                    rRend.shadowCastingMode = ShadowCastingMode.Off;
                    rRend.receiveShadows = false;
                    m_RaysOverlay.SetActive(false);
                }
                m_Dome = new GameObject("Global Environment Dome");
                m_Dome.transform.SetParent(transform, false);
                m_DomeFilter = m_Dome.AddComponent<MeshFilter>();
                m_DomeFilter.sharedMesh = m_DomeMesh;
                m_DomeMaterial = new Material(liveShader) { name = "Global Environment Dome Mat" };
                if (m_DomeMaterial.HasProperty(k_CullId))
                    m_DomeMaterial.SetInt(k_CullId, (int)CullMode.Off);
                var rend = m_Dome.AddComponent<MeshRenderer>();
                rend.sharedMaterial = m_DomeMaterial;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            m_AmbienceSource = gameObject.AddComponent<AudioSource>();
            m_AmbienceSource.playOnAwake = false;
            m_AmbienceSource.loop = true;
            m_AmbienceSource.spatialBlend = 0f;
            m_AmbienceSource.volume = m_AmbienceVolume;
            m_AmbienceSource.mute = false;
            m_AmbienceSource.priority = 16;
            m_AmbienceSource.ignoreListenerPause = true;
            m_AmbienceSource.bypassEffects = true;
            m_AmbienceSource.bypassListenerEffects = true;
            m_AmbienceSource.bypassReverbZones = true;

            BuildParticles();
            EnsureVideoPlayer();
            EnsureCustomFolder();
            LoadPrefs();

            if (m_EffectsEnabled)
                EnterZen3DofMode();

            if (!string.IsNullOrEmpty(m_VideoPathOrUrl) && (IsHttpUrl(m_VideoPathOrUrl) || File.Exists(m_VideoPathOrUrl)))
                LoadVideoEnvironment(m_VideoPathOrUrl, null, persist: false);
            else
                ApplyBackground(m_Background, syncPassthrough: false);
        }

        void BuildParticles()
        {
            var particleShader = Resources.Load<Shader>("VisionOS/Shaders/SoftParticle")
                                 ?? Shader.Find("CardboardXR/SoftParticle")
                                 ?? Shader.Find("Sprites/Default")
                                 ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (particleShader == null)
                return;

            m_ParticleMatSoft = new Material(particleShader) { color = new Color(1f, 1f, 1f, 0.30f) };
            m_ParticleMatRain = new Material(particleShader) { color = new Color(0.84f, 0.92f, 1f, 0.38f) };

            m_RainStreaks = CreateParticleLayer(
                "Rainforest Rain", maxParticles: 260, lifetime: 0.95f, speed: 10.5f, size: 0.022f,
                color: new Color(0.82f, 0.92f, 1.0f, 0.38f),
                boxPos: new Vector3(0f, 5.5f, 1.5f), boxSize: new Vector3(12f, 0.5f, 12f),
                rot: new Vector3(90f, 0f, 8f), mat: m_ParticleMatRain, stretch: true);

            m_ForestMist = CreateParticleLayer(
                "Rainforest Mist", maxParticles: 36, lifetime: 5.5f, speed: 0.22f, size: 0.65f,
                color: new Color(0.76f, 0.88f, 0.82f, 0.09f),
                boxPos: new Vector3(0f, 0.4f, 3.5f), boxSize: new Vector3(14f, 2.2f, 10f),
                rot: Vector3.zero, mat: m_ParticleMatSoft, stretch: false);

            m_SunsetMotes = CreateParticleLayer(
                "Sunset Golden Motes", maxParticles: 64, lifetime: 4.8f, speed: 0.14f, size: 0.042f,
                color: new Color(1.0f, 0.72f, 0.38f, 0.42f),
                boxPos: new Vector3(0f, 0.8f, 2.2f), boxSize: new Vector3(9f, 3.8f, 9f),
                rot: new Vector3(-90f, 0f, 0f), mat: m_ParticleMatSoft, stretch: false);

            m_HallDust = CreateParticleLayer(
                "Film Hall Projector Dust", maxParticles: 70, lifetime: 6.0f, speed: 0.09f, size: 0.028f,
                color: new Color(1.0f, 0.90f, 0.72f, 0.34f),
                boxPos: new Vector3(0f, 1.4f, 2.4f), boxSize: new Vector3(7f, 3.4f, 7f),
                rot: Vector3.zero, mat: m_ParticleMatSoft, stretch: false);
        }

        ParticleSystem CreateParticleLayer(string name, int maxParticles, float lifetime, float speed, float size,
            Color color, Vector3 boxPos, Vector3 boxSize, Vector3 rot, Material mat, bool stretch)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = maxParticles;
            main.startLifetime = lifetime;
            main.startSpeed = speed;
            main.startSize = size;
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.position = boxPos;
            shape.scale = boxSize;
            shape.rotation = rot;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            if (stretch)
            {
                rend.renderMode = ParticleSystemRenderMode.Stretch;
                rend.lengthScale = 5.5f;
            }
            else
            {
                rend.renderMode = ParticleSystemRenderMode.Billboard;
            }

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return ps;
        }

        void UpdateSceneParticles()
        {
            bool active = m_EffectsEnabled && !m_VideoActive && m_Immersion > 0.15f;
            SetParticleActive(m_RainStreaks, active && m_Background == FlatBackground.Rainforest, 145f);
            SetParticleActive(m_ForestMist, active && m_Background == FlatBackground.Rainforest, 6f);
            SetParticleActive(m_SunsetMotes, active && m_Background == FlatBackground.Sunset, 12f);
            SetParticleActive(m_HallDust, active && m_Background == FlatBackground.FilmHall, 11f);
        }

        static void SetParticleActive(ParticleSystem ps, bool on, float rate)
        {
            if (ps == null)
                return;
            var em = ps.emission;
            em.rateOverTime = on ? rate : 0f;
            if (on)
            {
                if (!ps.isPlaying)
                    ps.Play();
            }
            else if (ps.isPlaying)
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        void EnsureVideoPlayer()
        {
            if (m_VideoPlayer != null)
                return;
            m_VideoPlayer = gameObject.AddComponent<VideoPlayer>();
            m_VideoPlayer.playOnAwake = false;
            m_VideoPlayer.isLooping = true;
            m_VideoPlayer.source = VideoSource.Url;
            m_VideoPlayer.renderMode = VideoRenderMode.RenderTexture;
            m_VideoPlayer.audioOutputMode = VideoAudioOutputMode.None;
            m_VideoPlayer.skipOnDrop = true;
            m_VideoPlayer.prepareCompleted += OnVideoPrepared;
            m_VideoPlayer.errorReceived += OnVideoError;
        }

        void EnsureCustomFolder()
        {
            try
            {
                var dir = CustomEnvironmentsDirectory;
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GlobalEnvironment] Could not create Environments folder: {ex.Message}");
            }
        }

        void OnDestroy()
        {
            if (m_EffectsEnabled)
                RestoreCoreState();
            VirtualEnvironment.SetAllHidden(CoreServices.Instance != null && CoreServices.Instance.Passthrough != null && CoreServices.Instance.Passthrough.IsOn);
            if (m_VideoPlayer != null)
            {
                m_VideoPlayer.prepareCompleted -= OnVideoPrepared;
                m_VideoPlayer.errorReceived -= OnVideoError;
                m_VideoPlayer.Stop();
            }
            ReleaseVideoRT();
            if (m_DomeMaterial != null) Destroy(m_DomeMaterial);
            if (m_ParticleMatSoft != null) Destroy(m_ParticleMatSoft);
            if (m_ParticleMatRain != null) Destroy(m_ParticleMatRain);
            if (m_DomeMesh != null) Destroy(m_DomeMesh);
            if (m_FloorMat != null) Destroy(m_FloorMat);
            if (m_FloorMesh != null) Destroy(m_FloorMesh);
            if (m_CinemaSilhouette != null) Destroy(m_CinemaSilhouette);
            if (m_ForestSilhouette != null) Destroy(m_ForestSilhouette);
            if (m_NightSilhouette != null) Destroy(m_NightSilhouette);
            if (m_SunsetSilhouette != null) Destroy(m_SunsetSilhouette);
            if (m_OceanSilhouette != null) Destroy(m_OceanSilhouette);
            if (m_RaysMat != null) Destroy(m_RaysMat);
            if (m_CinemaRays != null) Destroy(m_CinemaRays);
            if (m_ForestRays != null) Destroy(m_ForestRays);
            if (m_NightRays != null) Destroy(m_NightRays);
            if (m_SunsetRays != null) Destroy(m_SunsetRays);
            if (m_OceanRays != null) Destroy(m_OceanRays);
            if (s_Instance == this)
                s_Instance = null;
        }

        void LateUpdate()
        {
            var core = CoreServices.Instance;
            if (m_PendingZenApply && m_EffectsEnabled && core != null)
            {
                EnterZen3DofMode();
                ApplyShaderState();
                UpdateSceneParticles();
                Changed?.Invoke();
            }
            if (core != null && core.Head != null)
            {
                if (!m_OriginAnchored || m_VideoActive || m_Background == FlatBackground.Void)
                {
                    transform.position = core.Head.position;
                    m_OriginAnchored = true;
                }
                if (m_DomeMaterial != null)
                {
                    if (m_DomeMaterial.HasProperty(k_ScatDirId))
                    {
                        Vector3 sunDir = Quaternion.Euler(0f, m_DomeYaw, 0f) * SunDirFor(m_Background);
                        m_DomeMaterial.SetVector(k_ScatDirId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
                    }
                    UpdateScreenBounceLight(core.Head);
                }
                if (m_Dome != null && m_Dome.activeSelf && !m_VideoActive
                    && m_Background != FlatBackground.Void && m_Background != FlatBackground.Passthrough)
                {
                    if (m_Background == FlatBackground.FilmHall || m_Background == FlatBackground.Rainforest)
                    {
                        m_DomeYaw = 0f;
                        m_Dome.transform.rotation = Quaternion.identity;
                    }
                    else
                    {
                        if (!m_EffectsEnabled)
                            m_DomeYaw = (m_DomeYaw + k_SkyDriftDegPerSec * Time.unscaledDeltaTime) % 360f;
                        m_Dome.transform.rotation = Quaternion.Euler(0f, m_DomeYaw, 0f);
                    }
                    if (m_RaysOverlay != null)
                        m_RaysOverlay.transform.rotation = m_Dome.transform.rotation;
                    if (m_SilhouetteOverlay != null)
                        m_SilhouetteOverlay.transform.rotation = m_Dome.transform.rotation;
                }
                else if (m_Dome != null && m_VideoActive)
                {
                    m_Dome.transform.rotation = Quaternion.identity;
                }
            }
        }

        public void SetEffectsEnabled(bool enabled)
        {
            if (m_EffectsEnabled == enabled)
                return;
            m_EffectsEnabled = enabled;
            if (enabled)
                EnterZen3DofMode();
            else
                RestoreCoreState();
            ApplyShaderState();
            UpdateSceneParticles();
            SavePrefs();
            Changed?.Invoke();
        }

        void EnterZen3DofMode()
        {
            var core = CoreServices.Instance;
            if (core == null)
            {
                m_PendingZenApply = true;
                return;
            }
            m_PendingZenApply = false;
            if (!m_HasSavedCore)
            {
                m_SavedCoreState = core.State;
                m_SavedPinchEnabled = core.PinchInput != null && core.PinchInput.enabled;
                m_SavedDisableScanning = core.Boundary != null && core.Boundary.DisableScanning;
                m_HasSavedCore = true;
            }
            // Shut down AR camera feed, LiDAR plane scanning, 6DoF tracking, and MediaPipe hand AI.
            core.Apply(new CoreState(false, false, false));
            if (core.PinchInput != null)
                core.PinchInput.enabled = false;
            if (core.Boundary != null)
                core.Boundary.DisableScanning = true;
            m_Immersion = 1.0f;
            if (m_Background == FlatBackground.Passthrough)
                ApplyBackground(FlatBackground.Ocean, syncPassthrough: false);
            else if (m_Dome != null)
                m_Dome.SetActive(true);
            VirtualEnvironment.SetAllHidden(true);
        }

        void RestoreCoreState()
        {
            var core = CoreServices.Instance;
            if (core == null || !m_HasSavedCore)
                return;
            core.Apply(m_SavedCoreState);
            if (core.PinchInput != null)
                core.PinchInput.enabled = m_SavedPinchEnabled;
            if (core.Boundary != null)
                core.Boundary.DisableScanning = m_SavedDisableScanning;
            m_HasSavedCore = false;
        }

        public void LoadPrefs()
        {
            if (PlayerPrefs.HasKey(k_PrefBackground))
                m_Background = FlatScreen.ClampBackgroundIndex(PlayerPrefs.GetInt(k_PrefBackground, (int)FlatBackground.Ocean));
            if (PlayerPrefs.HasKey(k_PrefDim))
                m_Dim = Mathf.Clamp01(PlayerPrefs.GetFloat(k_PrefDim, 0f));
            if (PlayerPrefs.HasKey(k_PrefImmersion))
                m_Immersion = Mathf.Clamp01(PlayerPrefs.GetFloat(k_PrefImmersion, 1f));
            if (PlayerPrefs.HasKey(k_PrefBrightness))
                m_Brightness = Mathf.Clamp(PlayerPrefs.GetFloat(k_PrefBrightness, 1f), 0.35f, 1f);
            if (PlayerPrefs.HasKey(k_PrefAmbience))
                m_AmbienceEnabled = PlayerPrefs.GetInt(k_PrefAmbience, 1) != 0;
            if (PlayerPrefs.HasKey(k_PrefAmbienceVol))
                m_AmbienceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(k_PrefAmbienceVol, k_DefaultAmbienceVolume));
            if (PlayerPrefs.HasKey(k_PrefEffects))
                m_EffectsEnabled = PlayerPrefs.GetInt(k_PrefEffects, 0) != 0;
            if (PlayerPrefs.HasKey(k_PrefVideoPath))
                m_VideoPathOrUrl = PlayerPrefs.GetString(k_PrefVideoPath, "");
            if (m_AmbienceSource != null)
                m_AmbienceSource.volume = m_AmbienceVolume;
            m_PrefsLoaded = true;
        }

        void SavePrefs()
        {
            if (!m_PrefsLoaded)
                return;
            PlayerPrefs.SetInt(k_PrefBackground, (int)m_Background);
            PlayerPrefs.SetFloat(k_PrefDim, m_Dim);
            PlayerPrefs.SetFloat(k_PrefImmersion, m_Immersion);
            PlayerPrefs.SetFloat(k_PrefBrightness, m_Brightness);
            PlayerPrefs.SetInt(k_PrefAmbience, m_AmbienceEnabled ? 1 : 0);
            PlayerPrefs.SetFloat(k_PrefAmbienceVol, m_AmbienceVolume);
            PlayerPrefs.SetInt(k_PrefEffects, m_EffectsEnabled ? 1 : 0);
            PlayerPrefs.SetString(k_PrefVideoPath, m_VideoActive ? (m_VideoPathOrUrl ?? "") : "");
            PlayerPrefs.Save();
        }

        public void ApplyBackground(FlatBackground bg, bool syncPassthrough = true)
        {
            StopVideoInternal();
            m_Background = bg;
            m_OriginAnchored = false;

            if (bg == FlatBackground.Passthrough && m_EffectsEnabled)
            {
                m_EffectsEnabled = false;
                m_PendingZenApply = false;
                RestoreCoreState();
            }

            if (syncPassthrough && CoreServices.Instance != null && CoreServices.Instance.Passthrough != null && !m_EffectsEnabled)
            {
                bool wantPassthrough = bg == FlatBackground.Passthrough || m_Immersion < 0.05f;
                CoreServices.Instance.Passthrough.Choose(wantPassthrough);
            }

            if (m_Dome != null && m_DomeMaterial != null)
            {
                bool showDome = bg != FlatBackground.Passthrough && m_Immersion > 0.02f;
                m_Dome.SetActive(showDome);
                if (showDome)
                    VirtualEnvironment.SetAllHidden(true);
                else if (bg == FlatBackground.Passthrough && (CoreServices.Instance == null || CoreServices.Instance.Passthrough == null || !CoreServices.Instance.Passthrough.IsOn))
                    VirtualEnvironment.SetAllHidden(false);
                if (bg == FlatBackground.Void)
                {
                    SetDomeTexture(null);
                    SetDomeColor(new Color(0.01f, 0.01f, 0.02f, m_Immersion));
                }
                else if (showDome)
                {
                    var resourcePath = ResourcePathFor(bg);
                    var nextTex = string.IsNullOrEmpty(resourcePath) ? null : Resources.Load<Texture2D>(resourcePath);
                    if (nextTex != m_LoadedTexture || m_DomeMaterial.mainTexture != nextTex)
                    {
                        m_LoadedTexture = nextTex;
                        SetDomeTexture(m_LoadedTexture);
                    }
                    ApplyTint();
                }
            }

            ApplyShaderState();
            UpdateSceneParticles();
            ApplyAmbience(bg);
            SavePrefs();
            Changed?.Invoke();
        }

        void ApplyShaderState()
        {
            if (m_DomeMaterial == null)
                return;
            bool isStaticHero = !m_VideoActive && m_Background != FlatBackground.Void && m_Background != FlatBackground.Passthrough;
            float mode = m_VideoActive ? 0f : SceneModeFor(m_Background);
            float fx = m_EffectsEnabled && !m_VideoActive ? 1f : 0f;

            if (m_DomeFilter != null && m_DomeFilter.sharedMesh != m_DomeMesh)
                m_DomeFilter.sharedMesh = m_DomeMesh;
            if (m_DomeMaterial.HasProperty(k_UseCrispLodId))
                m_DomeMaterial.SetFloat(k_UseCrispLodId, isStaticHero ? 1f : 0f);
            if (m_DomeMaterial.HasProperty(k_SceneModeId))
                m_DomeMaterial.SetFloat(k_SceneModeId, mode);
            if (m_DomeMaterial.HasProperty(k_EffectIntensityId))
                m_DomeMaterial.SetFloat(k_EffectIntensityId, fx);
            if (m_DomeMaterial.HasProperty(k_ScatDirId))
            {
                Vector3 sunDir = Quaternion.Euler(0f, m_DomeYaw, 0f) * SunDirFor(m_Background);
                m_DomeMaterial.SetVector(k_ScatDirId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            }

            if (m_FloorOverlay != null && m_FloorMat != null)
            {
                bool showFloor = isStaticHero && m_EffectsEnabled && m_Immersion > 0.05f
                    && m_Background != FlatBackground.Void && m_Background != FlatBackground.Passthrough;
                m_FloorOverlay.SetActive(showFloor);
                if (m_SilhouetteOverlay != null && m_SilhouetteFilter != null)
                {
                    Mesh sil = m_Background switch
                    {
                        FlatBackground.FilmHall => m_CinemaSilhouette,
                        FlatBackground.Rainforest => m_ForestSilhouette,
                        FlatBackground.NightSky => m_NightSilhouette,
                        FlatBackground.Sunset => m_SunsetSilhouette,
                        FlatBackground.Ocean => m_OceanSilhouette,
                        _ => null,
                    };
                    if (sil != null && m_SilhouetteFilter.sharedMesh != sil)
                        m_SilhouetteFilter.sharedMesh = sil;
                    m_SilhouetteOverlay.SetActive(showFloor && sil != null);
                }
                if (m_FloorMat.HasProperty(k_SceneModeId))
                    m_FloorMat.SetFloat(k_SceneModeId, mode);
                if (m_FloorMat.HasProperty(k_EffectIntensityId))
                    m_FloorMat.SetFloat(k_EffectIntensityId, fx);
                if (m_FloorMat.HasProperty(k_OpacityId))
                    m_FloorMat.SetFloat(k_OpacityId, m_Immersion);
            }
            if (m_RaysOverlay != null && m_RaysFilter != null && m_RaysMat != null)
            {
                Mesh raysMesh = m_Background switch
                {
                    FlatBackground.FilmHall => m_CinemaRays,
                    FlatBackground.Rainforest => m_ForestRays,
                    FlatBackground.NightSky => m_NightRays,
                    FlatBackground.Sunset => m_SunsetRays,
                    FlatBackground.Ocean => m_OceanRays,
                    _ => null,
                };
                bool showRays = isStaticHero && m_EffectsEnabled && m_Immersion > 0.05f && raysMesh != null;
                if (raysMesh != null && m_RaysFilter.sharedMesh != raysMesh)
                    m_RaysFilter.sharedMesh = raysMesh;
                m_RaysOverlay.SetActive(showRays);
                if (showRays)
                {
                    Color rayColor;
                    float rayIntensity;
                    switch (m_Background)
                    {
                        case FlatBackground.Rainforest:
                            rayColor = new Color(1.00f, 0.96f, 0.74f, 1f);
                            rayIntensity = 0.62f;
                            break;
                        case FlatBackground.Ocean:
                            rayColor = new Color(1.00f, 0.91f, 0.70f, 1f);
                            rayIntensity = 0.28f;
                            break;
                        case FlatBackground.Sunset:
                            rayColor = new Color(1.00f, 0.60f, 0.30f, 1f);
                            rayIntensity = 0.32f;
                            break;
                        case FlatBackground.FilmHall:
                            rayColor = new Color(0.86f, 0.90f, 1.00f, 1f);
                            rayIntensity = 0.16f;
                            break;
                        case FlatBackground.NightSky:
                            rayColor = new Color(0.48f, 0.62f, 1.00f, 1f);
                            rayIntensity = 0.14f;
                            break;
                        default:
                            rayColor = Color.white;
                            rayIntensity = 0f;
                            break;
                    }
                    float dimScale = Mathf.Lerp(1.0f, 0.35f, Mathf.Clamp01(m_Dim));
                    var fs = FindFirstObjectByType<FlatScreen>();
                    float screenDist = fs != null ? fs.Distance : FlatScreen.k_DefaultDistance;
                    float distFade = Mathf.Lerp(1.0f, 0.35f, Mathf.InverseLerp(4.5f, FlatScreen.k_MaxDistance, screenDist));
                    if (m_RaysMat.HasProperty(k_RayColorId))
                        m_RaysMat.SetColor(k_RayColorId, rayColor);
                    if (m_RaysMat.HasProperty(k_RayIntensityId))
                        m_RaysMat.SetFloat(k_RayIntensityId, rayIntensity * dimScale * distFade);
                    if (m_RaysMat.HasProperty(k_OpacityId))
                        m_RaysMat.SetFloat(k_OpacityId, m_Immersion);
                }
            }
        }

        public void RecenterProjectionOrigin()
        {
            m_OriginAnchored = false;
        }

        public void RefreshRayFade()
        {
            ApplyShaderState();
        }

        void UpdateScreenBounceLight(Transform head)
        {
            bool wantLight = !m_VideoActive && m_EffectsEnabled && m_Background == FlatBackground.FilmHall;
            if (!wantLight)
            {
                if (m_ScreenBounceIntensity > 0.001f)
                {
                    m_ScreenBounceIntensity = 0f;
                    if (m_FloorMat != null && m_FloorMat.HasProperty(k_ScreenLightIntensityId))
                        m_FloorMat.SetFloat(k_ScreenLightIntensityId, 0f);
                }
                return;
            }

            Vector3 lightPos = transform.position + new Vector3(9.8f, 1.4f, -0.35f);
            float targetIntensity = 0.45f;
            if (Time.unscaledTime >= m_NextScreenLightSample)
            {
                m_NextScreenLightSample = Time.unscaledTime + 0.16f;
                // Gentle dynamic cinema glow pulse; blends subtly warmer/cooler when a movie is active.
                float s = Time.unscaledTime * 0.55f;
                float r = 0.88f + 0.12f * Mathf.Sin(s);
                float g = 0.80f + 0.10f * Mathf.Sin(s * 0.73f + 1.1f);
                float b = 0.72f + 0.14f * Mathf.Cos(s * 0.48f + 2.0f);
                m_ScreenBounceColor = new Color(r, g, b, 1f);
            }
            m_ScreenBounceIntensity = Mathf.Lerp(m_ScreenBounceIntensity, targetIntensity, Time.unscaledDeltaTime * 5f);
            if (m_FloorMat != null)
            {
                if (m_FloorMat.HasProperty(k_ScreenLightPosId))
                    m_FloorMat.SetVector(k_ScreenLightPosId, new Vector4(lightPos.x, lightPos.y, lightPos.z, 1f));
                if (m_FloorMat.HasProperty(k_ScreenLightColorId))
                    m_FloorMat.SetColor(k_ScreenLightColorId, m_ScreenBounceColor);
                if (m_FloorMat.HasProperty(k_ScreenLightIntensityId))
                    m_FloorMat.SetFloat(k_ScreenLightIntensityId, m_ScreenBounceIntensity);
            }
        }

        public void CycleBackground(int delta = 1) =>
            ApplyBackground(FlatScreen.StepBackground(m_Background, delta), syncPassthrough: true);

        public bool LoadVideoEnvironment(string pathOrUrl, string displayName = null, bool persist = true)
        {
            if (string.IsNullOrWhiteSpace(pathOrUrl))
            {
                m_VideoStatus = "Empty video path";
                Changed?.Invoke();
                return false;
            }
            string trimmed = pathOrUrl.Trim();
            if (!IsSupportedVideoSource(trimmed))
            {
                m_VideoStatus = "Use .mp4/.mov/.m4v or http(s) URL";
                Changed?.Invoke();
                return false;
            }

            EnsureVideoPlayer();
            m_VideoPathOrUrl = trimmed;
            m_VideoLabel = !string.IsNullOrEmpty(displayName) ? displayName : DeriveVideoLabel(trimmed);
            m_VideoActive = true;
            m_VideoStatus = "Loading...";

            if (m_Dome != null)
            {
                m_Dome.SetActive(m_Immersion > 0.02f);
                if (m_Immersion > 0.02f) VirtualEnvironment.SetAllHidden(true);
            }
            if (!m_EffectsEnabled && CoreServices.Instance != null && CoreServices.Instance.Passthrough != null && m_Immersion >= 0.05f)
                CoreServices.Instance.Passthrough.Choose(false);

            m_VideoPlayer.Stop();
            m_VideoPlayer.url = trimmed;
            m_VideoPlayer.Prepare();

            ApplyShaderState();
            UpdateSceneParticles();
            ApplyAmbience(m_Background);
            if (persist) SavePrefs();
            Changed?.Invoke();
            return true;
        }

        public void ClearVideoEnvironment()
        {
            StopVideoInternal();
            ApplyBackground(m_Background, syncPassthrough: true);
        }

        void StopVideoInternal()
        {
            m_VideoActive = false;
            m_VideoLabel = null;
            m_VideoStatus = "";
            if (m_VideoPlayer != null)
            {
                m_VideoPlayer.Stop();
                m_VideoPlayer.targetTexture = null;
            }
            ReleaseVideoRT();
        }

        void OnVideoPrepared(VideoPlayer vp)
        {
            if (!m_VideoActive)
                return;
            int w = Mathf.Clamp((int)vp.width, 640, 2048);
            int h = Mathf.Clamp((int)vp.height, 360, 1024);
            ReleaseVideoRT();
            m_VideoRT = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "GlobalEnvVideoRT" };
            m_VideoRT.Create();
            vp.targetTexture = m_VideoRT;
            SetDomeTexture(m_VideoRT);
            ApplyTint();
            if (!m_VideoPausedForMedia)
                vp.Play();
            m_VideoStatus = "Playing";
            Changed?.Invoke();
        }

        void OnVideoError(VideoPlayer vp, string message)
        {
            Debug.LogWarning($"[GlobalEnvironment] Video environment error: {message}");
            StopVideoInternal();
            ApplyBackground(m_Background, syncPassthrough: false);
            m_VideoStatus = "Video failed — reverted";
            Changed?.Invoke();
        }

        void ReleaseVideoRT()
        {
            if (m_VideoRT != null)
            {
                if (m_DomeMaterial != null && m_DomeMaterial.mainTexture == m_VideoRT)
                    SetDomeTexture(null);
                m_VideoRT.Release();
                Destroy(m_VideoRT);
                m_VideoRT = null;
            }
        }

        public void PauseVideoForForegroundMedia(bool pause)
        {
            m_VideoPausedForMedia = pause;
            if (!m_VideoActive || m_VideoPlayer == null || !m_VideoPlayer.isPrepared)
                return;
            if (pause && m_VideoPlayer.isPlaying)
                m_VideoPlayer.Pause();
            else if (!pause && !m_VideoPlayer.isPlaying)
                m_VideoPlayer.Play();
        }

        public static List<string> ScanCustomVideoEnvironments()
        {
            var results = new List<string>();
            try
            {
                var dir = CustomEnvironmentsDirectory;
                if (!Directory.Exists(dir))
                    return results;
                foreach (var file in Directory.GetFiles(dir))
                {
                    var ext = Path.GetExtension(file)?.ToLowerInvariant();
                    if (Array.IndexOf(k_VideoExtensions, ext) >= 0)
                        results.Add(file);
                }
                results.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GlobalEnvironment] Scan failed: {ex.Message}");
            }
            return results;
        }

        public static bool IsHttpUrl(string value) =>
            !string.IsNullOrEmpty(value) &&
            (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             value.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        public static bool IsSupportedVideoSource(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            string s = value.Trim();
            if (IsHttpUrl(s))
                return true;
            var ext = Path.GetExtension(s)?.ToLowerInvariant();
            return Array.IndexOf(k_VideoExtensions, ext) >= 0;
        }

        public static string DeriveVideoLabel(string pathOrUrl)
        {
            if (string.IsNullOrWhiteSpace(pathOrUrl))
                return "Custom Video";
            try
            {
                var name = Path.GetFileNameWithoutExtension(pathOrUrl.Split('?')[0]);
                return string.IsNullOrWhiteSpace(name) ? "Custom Video" : name;
            }
            catch
            {
                return "Custom Video";
            }
        }

        public void SetDim(float dim)
        {
            m_Dim = Mathf.Clamp01(dim);
            ApplyTint();
            ApplyShaderState();
            SavePrefs();
            Changed?.Invoke();
        }

        public void SetImmersion(float immersion)
        {
            m_Immersion = Mathf.Clamp01(immersion);
            if (m_Immersion < 0.98f && m_EffectsEnabled)
            {
                m_EffectsEnabled = false;
                m_PendingZenApply = false;
                RestoreCoreState();
            }
            bool immShowDome = (m_VideoActive || m_Background != FlatBackground.Passthrough) && m_Immersion > 0.02f;
            if (m_Dome != null)
                m_Dome.SetActive(immShowDome);
            if (immShowDome)
                VirtualEnvironment.SetAllHidden(true);
            if (!m_EffectsEnabled && CoreServices.Instance != null && CoreServices.Instance.Passthrough != null
                && (m_VideoActive || m_Background != FlatBackground.Passthrough))
                CoreServices.Instance.Passthrough.Choose(m_Immersion < 0.98f);
            ApplyTint();
            ApplyShaderState();
            UpdateSceneParticles();
            SavePrefs();
            Changed?.Invoke();
        }

        public void SetBrightness(float brightness)
        {
            m_Brightness = Mathf.Clamp(brightness, 0.35f, 1f);
            ApplyTint();
            SavePrefs();
            Changed?.Invoke();
        }

        public void SetAmbienceEnabled(bool enabled)
        {
            m_AmbienceEnabled = enabled;
            ApplyAmbience(m_Background);
            SavePrefs();
            Changed?.Invoke();
        }

        public void SetAmbienceVolume(float volume)
        {
            m_AmbienceVolume = Mathf.Clamp01(volume);
            if (m_AmbienceSource != null)
                m_AmbienceSource.volume = m_AmbienceVolume;
            SavePrefs();
            Changed?.Invoke();
        }

        void ApplyTint()
        {
            if (m_DomeMaterial == null || (!m_VideoActive && m_Background == FlatBackground.Passthrough))
                return;
            if (!m_VideoActive && m_Background == FlatBackground.Void)
            {
                SetDomeColor(new Color(0.01f, 0.01f, 0.02f, m_Immersion));
                return;
            }
            float b = ComputeSurfaceBrightness(m_Dim, m_Brightness);
            // True alpha blend into AR passthrough via LiveEnvironmentDome shader.
            SetDomeColor(new Color(b, b, b, m_Immersion));
        }

        void ApplyAmbience(FlatBackground bg)
        {
            if (m_AmbienceSource == null)
                return;
            UiSoundBank.EnsureAudioSession();
            UiSoundBank.EnsureAudioListener();

            var path = m_AmbienceEnabled ? AmbienceResourceFor(bg) : null;
            if (string.IsNullOrEmpty(path))
            {
                m_AmbienceSource.Stop();
                m_AmbienceSource.clip = null;
                m_LoadedAmbience = null;
                return;
            }
            var clip = Resources.Load<AudioClip>(path);
            if (clip == null)
            {
                Debug.LogWarning($"[GlobalEnvironment] Missing ambience clip: {path}");
                m_AmbienceSource.Stop();
                return;
            }
            m_AmbienceSource.volume = m_AmbienceVolume;
            if (m_LoadedAmbience != clip || !m_AmbienceSource.isPlaying)
            {
                m_LoadedAmbience = clip;
                m_AmbienceSource.clip = clip;
                m_AmbienceSource.Play();
            }
        }

        void SetDomeTexture(Texture tex)
        {
            m_DomeMaterial.mainTexture = tex;
            if (m_DomeMaterial.HasProperty(k_BaseMapId))
                m_DomeMaterial.SetTexture(k_BaseMapId, tex);
        }

        void SetDomeColor(Color c)
        {
            m_DomeMaterial.color = c;
            if (m_DomeMaterial.HasProperty(k_BaseColorId))
                m_DomeMaterial.SetColor(k_BaseColorId, c);
        }

        public static float ComputeSurfaceBrightness(float dim, float brightness) =>
            Mathf.Lerp(1.0f, 0.08f, Mathf.Clamp01(dim)) * Mathf.Clamp(brightness, 0.35f, 1f);

        /// <summary>Exact unit light/sun direction measured from each 4K Poly Haven HDRI panorama.</summary>
        public static Vector3 SunDirFor(FlatBackground bg) => bg switch
        {
            // Visually verified directly against each 4K Poly Haven panorama's equirectangular angle grid:
            FlatBackground.Ocean => new Vector3(0.573f, 0.044f, 0.818f),      // sun disc: az +35°, el +2.5°
            FlatBackground.Rainforest => new Vector3(0.518f, 0.848f, 0.110f), // canopy sky opening: az +78°, el +58°
            FlatBackground.Sunset => new Vector3(0.864f, 0.070f, 0.499f),     // setting sun core: az +60°, el +4.0°
            FlatBackground.FilmHall => new Vector3(0.990f, 0.139f, -0.035f),  // movie screen center: az +92°, el +8°
            FlatBackground.NightSky => new Vector3(0.338f, 0.883f, 0.326f),   // Milky Way core: az +46°, el +62°
            _ => new Vector3(0.0f, 0.22f, 0.97f),
        };

        public static float SceneModeFor(FlatBackground bg) => bg switch
        {
            FlatBackground.Ocean => 1f,
            FlatBackground.Rainforest => 2f,
            FlatBackground.Sunset => 3f,
            FlatBackground.FilmHall => 4f,
            FlatBackground.NightSky => 5f,
            _ => 0f,
        };

        public static string ResourcePathFor(FlatBackground bg) => bg switch
        {
            FlatBackground.Ocean => "VisionOS/Environments/env_ocean",
            FlatBackground.Rainforest => "VisionOS/Environments/env_rainforest",
            FlatBackground.Sunset => "VisionOS/Environments/env_sunset",
            FlatBackground.FilmHall => "VisionOS/Environments/env_filmhall",
            FlatBackground.NightSky => "VisionOS/Environments/env_nightsky",
            _ => null,
        };

        public static string AmbienceResourceFor(FlatBackground bg) => bg switch
        {
            FlatBackground.Ocean => "VisionOS/Audio/amb_sea",
            FlatBackground.Rainforest => "VisionOS/Audio/amb_rain",
            FlatBackground.Sunset => "VisionOS/Audio/amb_wind",
            FlatBackground.FilmHall => "VisionOS/Audio/amb_fireplace",
            FlatBackground.NightSky => "VisionOS/Audio/amb_night",
            _ => null,
        };

        public static string AmbienceLabel(FlatBackground bg) => bg switch
        {
            FlatBackground.Ocean => "Ocean Waves",
            FlatBackground.Rainforest => "Rain + Mist",
            FlatBackground.Sunset => "Warm Breeze",
            FlatBackground.FilmHall => "Cinema Hall",
            FlatBackground.NightSky => "Night Breeze",
            _ => "Silent",
        };

        public static string EffectsLabel(FlatBackground bg) => bg switch
        {
            FlatBackground.Ocean => "Clouds & coastal scattering",
            FlatBackground.Rainforest => "Volumetric fog, rain & shafts",
            FlatBackground.Sunset => "Mie glow, refraction & motes",
            FlatBackground.FilmHall => "Projector cone & dust motes",
            FlatBackground.NightSky => "Star twinkle, airglow & mist",
            _ => "No active weather effects",
        };

        static Mesh BuildInwardSphere(float radius, int rings, int segments)
        {
            var mesh = new Mesh { name = "Global Environment Sphere" };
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
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = a + 1;
                    tris[ti++] = a + 1; tris[ti++] = b; tris[ti++] = b + 1;
                }
            }
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
