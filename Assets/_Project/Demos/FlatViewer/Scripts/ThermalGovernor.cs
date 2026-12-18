using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    public enum ThermalLevel
    {
        Nominal = 0,
        Fair = 1,
        Serious = 2,
        Critical = 3,
    }

    /// <summary>
    /// Monitors iOS thermal state and automatically trims frame rate, weather particles,
    /// and texture mip limits so playback stays smooth without overheating.
    /// </summary>
    public class ThermalGovernor : MonoBehaviour
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int ThermalState_Get();
#endif

        const float k_PollInterval = 2.0f;

        static ThermalGovernor s_Instance;
        float m_NextPoll;
        ThermalLevel m_Level = ThermalLevel.Nominal;

        public static ThermalGovernor Instance => s_Instance;
        public ThermalLevel Level => m_Level;
        public float ParticleMultiplier => RecommendedParticleRate((int)m_Level);

        public event Action<ThermalLevel> LevelChanged;

        public static ThermalGovernor Ensure()
        {
            if (s_Instance != null)
                return s_Instance;
            var go = new GameObject("[VisionOS] ThermalGovernor");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<ThermalGovernor>();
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
            ApplyThermalLevel(ThermalLevel.Nominal, force: true);
        }

        void OnDestroy()
        {
            if (s_Instance == this)
                s_Instance = null;
        }

        void Update()
        {
            if (Time.unscaledTime < m_NextPoll)
                return;
            m_NextPoll = Time.unscaledTime + k_PollInterval;
            var sampled = (ThermalLevel)Mathf.Clamp(SampleRawState(), 0, 3);
            if (sampled != m_Level)
                ApplyThermalLevel(sampled, force: false);
        }

        void ApplyThermalLevel(ThermalLevel level, bool force)
        {
            if (!force && m_Level == level)
                return;
            m_Level = level;
            Application.targetFrameRate = RecommendedTargetFps((int)level);
            QualitySettings.globalTextureMipmapLimit = RecommendedMipmapLimit((int)level);
            LevelChanged?.Invoke(level);
        }

        static int SampleRawState()
        {
#if UNITY_IOS && !UNITY_EDITOR
            return ThermalState_Get();
#else
            return 0;
#endif
        }

        public static int RecommendedTargetFps(int thermalState) => thermalState switch
        {
            2 => 45,
            3 => 30,
            _ => 60,
        };

        public static float RecommendedParticleRate(int thermalState) => thermalState switch
        {
            1 => 0.8f,
            2 => 0.45f,
            3 => 0.0f,
            _ => 1.0f,
        };

        public static int RecommendedMipmapLimit(int thermalState) => thermalState >= 3 ? 1 : 0;

        public static string StateLabel(ThermalLevel level) => level switch
        {
            ThermalLevel.Fair => "Warm",
            ThermalLevel.Serious => "Throttling",
            ThermalLevel.Critical => "Cooling",
            _ => "Cool",
        };
    }
}
