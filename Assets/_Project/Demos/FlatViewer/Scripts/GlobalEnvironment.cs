using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Persistent global 4K Poly Haven environment dome with live ambience audio (rain, ocean waves,
    /// wind, fireplace, night crickets), subtle rain weather overlay, slow sky drift, Immersion dial
    /// (Passthrough to Full World fade), Dimming, and Brightness — shared across Home and every app.
    /// </summary>
    public class GlobalEnvironment : MonoBehaviour
    {
        public const string k_PrefBackground = "FlatViewer.GlobalBg";
        public const string k_PrefDim = "FlatViewer.GlobalDim";
        public const string k_PrefImmersion = "FlatViewer.GlobalImmersion";
        public const string k_PrefBrightness = "FlatViewer.GlobalBrightness";
        public const string k_PrefAmbience = "FlatViewer.GlobalAmbience";
        public const float k_DomeRadius = 22f;
        public const float k_SkyDriftDegPerSec = 0.28f;

        static readonly int k_BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int k_BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int k_CullId = Shader.PropertyToID("_Cull");

        static GlobalEnvironment s_Instance;

        GameObject m_Dome;
        Mesh m_DomeMesh;
        Material m_DomeMaterial;
        Texture2D m_LoadedTexture;
        AudioSource m_AmbienceSource;
        AudioClip m_LoadedAmbience;
        ParticleSystem m_RainSystem;
        Material m_RainMaterial;

        FlatBackground m_Background = FlatBackground.Cinema;
        float m_Dim;
        float m_Immersion = 1.0f;
        float m_Brightness = 1.0f;
        bool m_AmbienceEnabled = true;
        bool m_RainEnabled = true;
        float m_DomeYaw;
        bool m_PrefsLoaded;

        public static GlobalEnvironment Instance => s_Instance;
        public FlatBackground Background => m_Background;
        public float Dim => m_Dim;
        public float Immersion => m_Immersion;
        public float Brightness => m_Brightness;
        public bool AmbienceEnabled => m_AmbienceEnabled;
        public bool RainEnabled => m_RainEnabled;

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
            m_AmbienceSource.volume = 0.28f;
            m_AmbienceSource.ignoreListenerPause = true;

            BuildRainParticles();

            if (ThermalGovernor.Instance != null)
                ThermalGovernor.Instance.LevelChanged += OnThermalChanged;

            LoadPrefs();
            ApplyBackground(m_Background, syncPassthrough: false);
        }

        void OnDestroy()
        {
            if (ThermalGovernor.Instance != null)
                ThermalGovernor.Instance.LevelChanged -= OnThermalChanged;
            if (m_DomeMaterial != null) Destroy(m_DomeMaterial);
            if (m_RainMaterial != null) Destroy(m_RainMaterial);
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
                if (m_Dome != null && m_Dome.activeSelf && m_Background != FlatBackground.Void && m_Background != FlatBackground.Passthrough)
                {
                    m_DomeYaw = (m_DomeYaw + k_SkyDriftDegPerSec * Time.unscaledDeltaTime) % 360f;
                    m_Dome.transform.rotation = Quaternion.Euler(0f, m_DomeYaw, 0f);
                }
            }
        }

        void OnThermalChanged(ThermalLevel level) => UpdateRainEmission();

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
            PlayerPrefs.Save();
        }

        public void ApplyBackground(FlatBackground bg, bool syncPassthrough = true)
        {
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
                    if (nextTex != m_LoadedTexture)
                    {
                        m_LoadedTexture = nextTex;
                        SetDomeTexture(m_LoadedTexture);
                    }
                    ApplyTint();
                }
            }

            ApplyAmbience(bg);
            UpdateRainEmission();
            SavePrefs();
            Changed?.Invoke();
        }

        public void CycleBackground(int delta = 1) =>
            ApplyBackground(FlatScreen.StepBackground(m_Background, delta), syncPassthrough: true);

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
                m_Dome.SetActive(m_Background != FlatBackground.Passthrough && m_Immersion > 0.02f);
            if (CoreServices.Instance != null && CoreServices.Instance.Passthrough != null && m_Background != FlatBackground.Passthrough)
                CoreServices.Instance.Passthrough.Choose(m_Immersion < 0.98f);
            ApplyTint();
            UpdateRainEmission();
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

        public void SetRainEnabled(bool enabled)
        {
            m_RainEnabled = enabled;
            UpdateRainEmission();
            Changed?.Invoke();
        }

        void ApplyTint()
        {
            if (m_DomeMaterial == null || m_Background == FlatBackground.Passthrough)
                return;
            if (m_Background == FlatBackground.Void)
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
                m_AmbienceSource.Stop();
                return;
            }
            if (m_LoadedAmbience != clip || !m_AmbienceSource.isPlaying)
            {
                m_LoadedAmbience = clip;
                m_AmbienceSource.clip = clip;
                m_AmbienceSource.Play();
            }
        }

        void BuildRainParticles()
        {
            var go = new GameObject("Live Rain Streaks");
            go.transform.SetParent(transform, false);
            m_RainSystem = go.AddComponent<ParticleSystem>();
            var main = m_RainSystem.main;
            main.playOnAwake = false;
            main.loop = true;
            main.startLifetime = 1.1f;
            main.startSpeed = 12f;
            main.startSize = 0.025f;
            main.startColor = new Color(0.82f, 0.90f, 1.0f, 0.35f);
            main.maxParticles = 240;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var shape = m_RainSystem.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.position = new Vector3(0f, 6f, 0f);
            shape.scale = new Vector3(14f, 0.5f, 14f);
            shape.rotation = new Vector3(90f, 0f, 0f);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.lengthScale = 6f;
            var unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            if (unlit != null)
                m_RainMaterial = new Material(unlit) { color = new Color(0.85f, 0.92f, 1f, 0.32f) };
                rend.sharedMaterial = m_RainMaterial;
            m_RainSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void UpdateRainEmission()
        {
            if (m_RainSystem == null)
                return;
            bool shouldRain = m_RainEnabled && m_Background == FlatBackground.AlpineLake && m_Immersion > 0.25f;
            float mult = ThermalGovernor.Instance != null ? ThermalGovernor.Instance.ParticleMultiplier : 1f;
            if (!shouldRain || mult <= 0.01f)
            {
                m_RainSystem.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                return;
            }
            var em = m_RainSystem.emission;
            em.rateOverTime = 110f * mult;
            if (!m_RainSystem.isPlaying)
                m_RainSystem.Play();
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
