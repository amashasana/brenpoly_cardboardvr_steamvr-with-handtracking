using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CardboardXR.Demos.PcVr
{
    public enum VideoEnhancePreset
    {
        Off = 0,
        X1 = 1,
        X2 = 2,
        X3 = 3
    }

    /// <summary>
    /// Shared sharpening preset holder (Off / 1x / 2x / 3x) and iOS Bluetooth earbud AVRCP bridge.
    /// Actual 360 sharpening runs directly inside VideoDemo.cs via Graphics.Blit with no floating overlay.
    /// </summary>
    public sealed class VideoEnhancerController : MonoBehaviour
    {
        const string k_ShaderName = "CardboardXR/VideoUpscaleSharpen";
        static readonly int k_SharpnessId = Shader.PropertyToID("_Sharpness");
        static readonly int k_EdgeBoostId = Shader.PropertyToID("_EdgeBoost");
        static readonly int k_DenoiseId = Shader.PropertyToID("_Denoise");

        [SerializeField] VideoEnhancePreset m_Preset = VideoEnhancePreset.X1;

        static VideoEnhancePreset s_Preset = VideoEnhancePreset.X1;
        public static VideoEnhancePreset SharedPreset => s_Preset;
        public VideoEnhancePreset Preset => s_Preset;

        public static event Action<VideoEnhancePreset> PresetChanged;
        public static event Action<int> EarbudClick;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void CardboardXR_EarbudRemoteStart();
        [DllImport("__Internal")] static extern void CardboardXR_EarbudRemoteStop();
        [DllImport("__Internal")] static extern int CardboardXR_EarbudRemotePopClick();
#else
        static void CardboardXR_EarbudRemoteStart() { }
        static void CardboardXR_EarbudRemoteStop() { }
        static int CardboardXR_EarbudRemotePopClick() => 0;
#endif

        void Awake()
        {
            s_Preset = m_Preset;
            CardboardXR_EarbudRemoteStart();
        }

        void OnDestroy()
        {
            CardboardXR_EarbudRemoteStop();
        }

        void Update()
        {
            int click = CardboardXR_EarbudRemotePopClick();
            if (click != 0)
                EarbudClick?.Invoke(click);
        }

        public VideoEnhancePreset CyclePreset() => CycleSharedPreset();

        public void ApplyPreset(VideoEnhancePreset preset) => SetSharedPreset(preset);

        public static VideoEnhancePreset CycleSharedPreset()
        {
            var next = s_Preset switch
            {
                VideoEnhancePreset.Off => VideoEnhancePreset.X1,
                VideoEnhancePreset.X1 => VideoEnhancePreset.X2,
                VideoEnhancePreset.X2 => VideoEnhancePreset.X3,
                _ => VideoEnhancePreset.Off
            };
            SetSharedPreset(next);
            return next;
        }

        public static void SetSharedPreset(VideoEnhancePreset preset)
        {
            s_Preset = preset;
            PresetChanged?.Invoke(s_Preset);
        }

        public static Material CreateSharpenMaterial()
        {
            var shader = Shader.Find(k_ShaderName) ?? Resources.Load<Shader>("VideoUpscaleSharpen");
            if (shader == null)
                return null;
            return new Material(shader) { name = "CardboardXR_VideoUpscaleMat" };
        }

        public static void ApplyToMaterial(Material mat, VideoEnhancePreset preset)
        {
            if (mat == null)
                return;
            float sharpness = 0f;
            float edgeBoost = 0f;
            float denoise = 0f;
            switch (preset)
            {
                case VideoEnhancePreset.X1:
                    sharpness = 0.50f;
                    edgeBoost = 0.10f;
                    denoise = 0.08f;
                    break;
                case VideoEnhancePreset.X2:
                    sharpness = 0.80f;
                    edgeBoost = 0.24f;
                    denoise = 0.14f;
                    break;
                case VideoEnhancePreset.X3:
                    sharpness = 1.00f;
                    edgeBoost = 0.45f;
                    denoise = 0.20f;
                    break;
            }
            mat.SetFloat(k_SharpnessId, sharpness);
            mat.SetFloat(k_EdgeBoostId, edgeBoost);
            mat.SetFloat(k_DenoiseId, denoise);
        }

        public static string FormatLabel(VideoEnhancePreset preset) => preset switch
        {
            VideoEnhancePreset.X1 => "Sharpen: 1x",
            VideoEnhancePreset.X2 => "Sharpen: 2x",
            VideoEnhancePreset.X3 => "Sharpen: 3x",
            _ => "Sharpen: Off"
        };
    }
}
