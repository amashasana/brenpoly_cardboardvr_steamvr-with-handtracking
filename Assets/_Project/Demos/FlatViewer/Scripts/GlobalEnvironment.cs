using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Persistent global environment dome supporting both 4K Poly Haven panoramas and user-supplied
    /// looping MP4 video environments, with ambient audio loops (rain, ocean waves, wind, fireplace,
    /// night crickets), Immersion dial (Passthrough to Full World fade), Dimming, and Brightness.
    /// Particle rain/ocean visual overlays are intentionally omitted per user preference.
    /// </summary>
    public class GlobalEnvironment : MonoBehaviour
    {
        public const string k_PrefBackground = "FlatViewer.GlobalBg";
        public const string k_PrefDim = "FlatViewer.GlobalDim";
        public const string k_PrefImmersion = "FlatViewer.GlobalImmersion";
        public const string k_PrefBrightness = "FlatViewer.GlobalBrightness";
        public const string k_PrefAmbience = "FlatViewer.GlobalAmbience";
        public const string k_PrefAmbienceVol = "FlatViewer.GlobalAmbienceVol";
        public const string k_PrefVideoPath = "FlatViewer.GlobalVideoPath";
        public const float k_DomeRadius = 22f;
        public const float k_SkyDriftDegPerSec = 0.28f;
        public const float k_DefaultAmbienceVolume = 0.42f;
        public const string k_CustomEnvFolder = "Environments";

        static readonly int k_BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int k_BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int k_CullId = Shader.PropertyToID("_Cull");
        static readonly string[] k_VideoExtensions = { ".mp4", ".mov", ".m4v" };

        static GlobalEnvironment s_Instance;

        GameObject m_Dome;
        Mesh m_DomeMesh;
        Material m_DomeMaterial;
        Texture2D m_LoadedTexture;
        AudioSource m_AmbienceSource;
        AudioClip m_LoadedAmbience;

        VideoPlayer m_VideoPlayer;
        RenderTexture m_VideoRT;
        string m_VideoPathOrUrl;
        string m_VideoLabel;
        bool m_VideoActive;
        bool m_VideoPausedForMedia;
        string m_VideoStatus = "";

        FlatBackground m_Background = FlatBackground.Cinema;
        float m_Dim;
        float m_Immersion = 1.0f;
        float m_Brightness = 1.0f;
        bool m_AmbienceEnabled = true;
        float m_AmbienceVolume = k_DefaultAmbienceVolume;
        float m_DomeYaw;
        bool m_PrefsLoaded;

        public static GlobalEnvironment Instance => s_Instance;
        public FlatBackground Background => m_Background;
        public float Dim => m_Dim;
        public float Immersion => m_Immersion;
        public float Brightness => m_Brightness;
        public bool AmbienceEnabled => m_AmbienceEnabled;
        public float AmbienceVolume => m_AmbienceVolume;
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

            var unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            if (unlit != null)
            {
                m_DomeMesh = BuildInwardSphere(k_DomeRadius, 28, 56);
                m_Dome = new GameObject("Global Environment Dome");
                m_Dome.transform.SetParent(transform, false);
                m_Dome.AddComponent<MeshFilter>().sharedMesh = m_DomeMesh;
                m_DomeMaterial = new Material(unlit) { name = "Global Environment Dome Mat" };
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

            EnsureVideoPlayer();
            EnsureCustomFolder();
            LoadPrefs();

            if (!string.IsNullOrEmpty(m_VideoPathOrUrl) && (IsHttpUrl(m_VideoPathOrUrl) || File.Exists(m_VideoPathOrUrl)))
                LoadVideoEnvironment(m_VideoPathOrUrl, null, persist: false);
            else
                ApplyBackground(m_Background, syncPassthrough: false);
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
            m_VideoPlayer.audioOutputMode = VideoAudioOutputMode.None; // Keep dedicated ambient audio loops clean.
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
            if (m_VideoPlayer != null)
            {
                m_VideoPlayer.prepareCompleted -= OnVideoPrepared;
                m_VideoPlayer.errorReceived -= OnVideoError;
                m_VideoPlayer.Stop();
            }
            ReleaseVideoRT();
            if (m_DomeMaterial != null) Destroy(m_DomeMaterial);
            if (m_DomeMesh != null) Destroy(m_DomeMesh);
            if (s_Instance == this)
                s_Instance = null;
        }

        void LateUpdate()
        {
            var core = CoreServices.Instance;
            if (core != null && core.Head != null)
            {
                transform.position = core.Head.position;
                if (m_Dome != null && m_Dome.activeSelf && !m_VideoActive
                    && m_Background != FlatBackground.Void && m_Background != FlatBackground.Passthrough)
                {
                    m_DomeYaw = (m_DomeYaw + k_SkyDriftDegPerSec * Time.unscaledDeltaTime) % 360f;
                    m_Dome.transform.rotation = Quaternion.Euler(0f, m_DomeYaw, 0f);
                }
                else if (m_Dome != null && m_VideoActive)
                {
                    m_Dome.transform.rotation = Quaternion.identity;
                }
            }
        }

        public void LoadPrefs()
        {
            if (PlayerPrefs.HasKey(k_PrefBackground))
                m_Background = FlatScreen.ClampBackgroundIndex(PlayerPrefs.GetInt(k_PrefBackground, (int)FlatBackground.Cinema));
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
            PlayerPrefs.SetString(k_PrefVideoPath, m_VideoActive ? (m_VideoPathOrUrl ?? "") : "");
            PlayerPrefs.Save();
        }

        public void ApplyBackground(FlatBackground bg, bool syncPassthrough = true)
        {
            StopVideoInternal();
            m_Background = bg;

            if (syncPassthrough && CoreServices.Instance != null && CoreServices.Instance.Passthrough != null)
            {
                bool wantPassthrough = bg == FlatBackground.Passthrough || m_Immersion < 0.05f;
                CoreServices.Instance.Passthrough.Choose(wantPassthrough);
            }

            if (m_Dome != null && m_DomeMaterial != null)
            {
                bool showDome = bg != FlatBackground.Passthrough && m_Immersion > 0.02f;
                m_Dome.SetActive(showDome);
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

            ApplyAmbience(bg);
            SavePrefs();
            Changed?.Invoke();
        }

        public void CycleBackground(int delta = 1) =>
            ApplyBackground(FlatScreen.StepBackground(m_Background, delta), syncPassthrough: true);

        /// <summary>Loads a looping MP4/MOV/M4V file or http(s) stream onto the global environment dome.</summary>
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
                m_Dome.SetActive(m_Immersion > 0.02f);
            if (CoreServices.Instance != null && CoreServices.Instance.Passthrough != null && m_Immersion >= 0.05f)
                CoreServices.Instance.Passthrough.Choose(false);

            m_VideoPlayer.Stop();
            m_VideoPlayer.url = trimmed;
            m_VideoPlayer.Prepare();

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

        /// <summary>Pauses the background MP4 dome while a foreground video app plays to prevent dual-4K decode stalls.</summary>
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
            SavePrefs();
            Changed?.Invoke();
        }

        public void SetImmersion(float immersion)
        {
            m_Immersion = Mathf.Clamp01(immersion);
            if (m_Dome != null)
                m_Dome.SetActive((m_VideoActive || m_Background != FlatBackground.Passthrough) && m_Immersion > 0.02f);
            if (CoreServices.Instance != null && CoreServices.Instance.Passthrough != null
                && (m_VideoActive || m_Background != FlatBackground.Passthrough))
                CoreServices.Instance.Passthrough.Choose(m_Immersion < 0.98f);
            ApplyTint();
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
            float b = ComputeSurfaceBrightness(m_Dim, m_Brightness) * m_Immersion;
            SetDomeColor(new Color(b, b, b, 1f));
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

        public static string ResourcePathFor(FlatBackground bg) => bg switch
        {
            FlatBackground.Cinema => "VisionOS/Environments/env_cinema",
            FlatBackground.Aurora => "VisionOS/Environments/env_aurora",
            FlatBackground.AlpineLake => "VisionOS/Environments/env_alpine_lake",
            FlatBackground.DesertDusk => "VisionOS/Environments/env_desert_dusk",
            FlatBackground.SunsetBeach => "VisionOS/Environments/env_sunset_beach",
            FlatBackground.NightSky => "VisionOS/Environments/env_night_sky",
            FlatBackground.Cloudscape => "VisionOS/Environments/env_cloudscape",
            _ => null,
        };

        public static string AmbienceResourceFor(FlatBackground bg) => bg switch
        {
            FlatBackground.Cinema => "VisionOS/Audio/amb_fireplace",
            FlatBackground.Aurora => "VisionOS/Audio/amb_wind",
            FlatBackground.AlpineLake => "VisionOS/Audio/amb_rain",
            FlatBackground.DesertDusk => "VisionOS/Audio/amb_night",
            FlatBackground.SunsetBeach => "VisionOS/Audio/amb_sea",
            FlatBackground.NightSky => "VisionOS/Audio/amb_night",
            FlatBackground.Cloudscape => "VisionOS/Audio/amb_wind",
            _ => null,
        };

        public static string AmbienceLabel(FlatBackground bg) => bg switch
        {
            FlatBackground.Cinema => "Fireplace",
            FlatBackground.Aurora => "Breeze",
            FlatBackground.AlpineLake => "Rain + Wind",
            FlatBackground.DesertDusk => "Desert Night",
            FlatBackground.SunsetBeach => "Ocean Waves",
            FlatBackground.NightSky => "Calm Night",
            FlatBackground.Cloudscape => "High Wind",
            _ => "Silent",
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
