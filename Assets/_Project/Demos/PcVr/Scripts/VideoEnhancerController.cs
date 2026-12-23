using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Video;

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
    /// Applies CardboardXR/VideoUpscaleSharpen (Off / 1x / 2x / 3x) safely to compatible VideoPlayer
    /// renderers, restores original materials when turned Off, displays live resolution/fps or decode
    /// errors on a floating 360-viewer bar, and bridges iOS Bluetooth earbud AVRCP taps.
    /// </summary>
    public sealed class VideoEnhancerController : MonoBehaviour
    {
        const string k_ShaderName = "CardboardXR/VideoUpscaleSharpen";
        static readonly int k_SharpnessId = Shader.PropertyToID("_Sharpness");
        static readonly int k_EdgeBoostId = Shader.PropertyToID("_EdgeBoost");
        static readonly int k_DenoiseId = Shader.PropertyToID("_Denoise");
        static readonly int k_CullModeId = Shader.PropertyToID("_CullMode");

        [SerializeField] VideoEnhancePreset m_Preset = VideoEnhancePreset.X1;
        [SerializeField] bool m_IsInsideOutSphere = true;
        [SerializeField] float m_RefreshScanSeconds = 1.0f;

        Shader m_Shader;
        Material m_SharedMaterial;
        readonly Dictionary<Renderer, Material> m_OriginalMaterials = new();
        RectTransform m_ViewerPanel;
        TMP_Text m_StatusText;
        M3Button m_SharpenButton;
        M3Button m_PlayPauseButton;
        VideoPlayer m_LastVideoPlayer;
        string m_LastVideoError = string.Empty;
        float m_NextScan;

        public VideoEnhancePreset Preset => m_Preset;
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
            m_Shader = Shader.Find(k_ShaderName) ?? Resources.Load<Shader>("VideoUpscaleSharpen");
            if (m_Shader != null)
            {
                m_SharedMaterial = new Material(m_Shader)
                {
                    name = "CardboardXR_VideoUpscaleMat"
                };
            }
            ApplyPreset(m_Preset);
            CardboardXR_EarbudRemoteStart();
        }

        void OnDestroy()
        {
            UnhookPlayerError();
            RestoreAllMaterials();
            CardboardXR_EarbudRemoteStop();
            if (m_ViewerPanel != null)
            {
                Destroy(m_ViewerPanel.gameObject);
                m_ViewerPanel = null;
            }
            if (m_SharedMaterial != null)
            {
                Destroy(m_SharedMaterial);
                m_SharedMaterial = null;
            }
        }

        void Update()
        {
            int click = CardboardXR_EarbudRemotePopClick();
            if (click != 0)
            {
                EarbudClick?.Invoke(click);
                HandleEarbudClick(click);
            }

            if (Time.unscaledTime < m_NextScan)
                return;
            m_NextScan = Time.unscaledTime + m_RefreshScanSeconds;
            TuneActiveVideoPlayers();
        }

        void HookPlayerError(VideoPlayer player)
        {
            if (m_LastVideoPlayer == player)
                return;
            UnhookPlayerError();
            m_LastVideoPlayer = player;
            m_LastVideoError = string.Empty;
            if (m_LastVideoPlayer != null)
                m_LastVideoPlayer.errorReceived += OnVideoError;
        }

        void UnhookPlayerError()
        {
            if (m_LastVideoPlayer != null)
            {
                m_LastVideoPlayer.errorReceived -= OnVideoError;
                m_LastVideoPlayer = null;
            }
        }

        void OnVideoError(VideoPlayer source, string message)
        {
            m_LastVideoError = string.IsNullOrWhiteSpace(message) ? "Decode failed" : message;
            Debug.LogWarning($"[Video4K] {m_LastVideoError}");
            UpdateViewerStatusText();
        }

        void HandleEarbudClick(int click)
        {
            if (click == 1 && m_LastVideoPlayer != null)
                TogglePlayPause();
            else if (click == 2)
                CyclePreset();
            else if (click == 3)
            {
                var prev = m_Preset == VideoEnhancePreset.Off ? VideoEnhancePreset.X3 : (VideoEnhancePreset)((int)m_Preset - 1);
                ApplyPreset(prev);
            }
        }

        void TogglePlayPause()
        {
            if (m_LastVideoPlayer == null)
                return;
            if (m_LastVideoPlayer.isPlaying)
                m_LastVideoPlayer.Pause();
            else
            {
                m_LastVideoError = string.Empty;
                m_LastVideoPlayer.Play();
            }
            if (m_PlayPauseButton != null)
                m_PlayPauseButton.Text = m_LastVideoPlayer.isPlaying ? "Pause" : "Play";
        }

        public VideoEnhancePreset CyclePreset()
        {
            var next = m_Preset switch
            {
                VideoEnhancePreset.Off => VideoEnhancePreset.X1,
                VideoEnhancePreset.X1 => VideoEnhancePreset.X2,
                VideoEnhancePreset.X2 => VideoEnhancePreset.X3,
                _ => VideoEnhancePreset.Off
            };
            ApplyPreset(next);
            return next;
        }

        public void ApplyPreset(VideoEnhancePreset preset)
        {
            m_Preset = preset;
            if (m_Preset == VideoEnhancePreset.Off)
                RestoreAllMaterials();

            if (m_SharedMaterial != null)
            {
                float sharpness = 0f;
                float edgeBoost = 0f;
                float denoise = 0f;
                switch (preset)
                {
                    case VideoEnhancePreset.X1:
                        sharpness = 0.45f;
                        edgeBoost = 0.08f;
                        denoise = 0.08f;
                        break;
                    case VideoEnhancePreset.X2:
                        sharpness = 0.75f;
                        edgeBoost = 0.20f;
                        denoise = 0.14f;
                        break;
                    case VideoEnhancePreset.X3:
                        sharpness = 1.00f;
                        edgeBoost = 0.40f;
                        denoise = 0.22f;
                        break;
                }
                m_SharedMaterial.SetFloat(k_SharpnessId, sharpness);
                m_SharedMaterial.SetFloat(k_EdgeBoostId, edgeBoost);
                m_SharedMaterial.SetFloat(k_DenoiseId, denoise);
                m_SharedMaterial.SetFloat(k_CullModeId, m_IsInsideOutSphere ? 1f : 2f);
            }
            if (m_SharpenButton != null)
            {
                m_SharpenButton.Text = FormatLabel(m_Preset);
                m_SharpenButton.Selected = m_Preset != VideoEnhancePreset.Off;
            }
            TuneActiveVideoPlayers();
        }

        public void ConfigureFor4K(VideoPlayer player)
        {
            if (player == null)
                return;
            player.skipOnDrop = true;
            player.waitForFirstFrame = true;

            if (player.targetTexture != null && player.targetTexture.filterMode != FilterMode.Bilinear)
            {
                player.targetTexture.filterMode = FilterMode.Bilinear;
                player.targetTexture.anisoLevel = 4;
            }
        }

        static bool IsSafeToReplaceMaterial(Renderer renderer)
        {
            if (renderer == null || renderer.sharedMaterial == null || renderer.sharedMaterial.shader == null)
                return false;
            string sName = renderer.sharedMaterial.shader.name;
            return sName == k_ShaderName ||
                   sName == "Unlit/Texture" ||
                   sName == "Universal Render Pipeline/Unlit" ||
                   sName == "Standard";
        }

        void RestoreAllMaterials()
        {
            foreach (var kv in m_OriginalMaterials)
            {
                if (kv.Key != null && kv.Value != null)
                    kv.Key.sharedMaterial = kv.Value;
            }
            m_OriginalMaterials.Clear();
        }

        void TuneActiveVideoPlayers()
        {
            var players = FindObjectsByType<VideoPlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            VideoPlayer activePlayer = null;
            foreach (var player in players)
            {
                if (player == null)
                    continue;
                ConfigureFor4K(player);
                if (player.isPlaying)
                    activePlayer = player;
                else if (player.gameObject.activeInHierarchy && (activePlayer == null || !activePlayer.isPlaying))
                    activePlayer = player;
                else if (activePlayer == null)
                    activePlayer = player;
                if (player.isPlaying && !string.IsNullOrEmpty(m_LastVideoError))
                    m_LastVideoError = string.Empty;

                if (m_SharedMaterial == null || m_Preset == VideoEnhancePreset.Off)
                    continue;

                if (player.texture != null && m_SharedMaterial.mainTexture != player.texture)
                    m_SharedMaterial.mainTexture = player.texture;
                else if (player.targetTexture != null && m_SharedMaterial.mainTexture != player.targetTexture)
                    m_SharedMaterial.mainTexture = player.targetTexture;

                var renderer = player.targetMaterialRenderer;
                if (renderer != null &&
                    (player.renderMode == VideoRenderMode.MaterialOverride || player.renderMode == VideoRenderMode.RenderTexture) &&
                    renderer.sharedMaterial != m_SharedMaterial &&
                    IsSafeToReplaceMaterial(renderer))
                {
                    if (!m_OriginalMaterials.ContainsKey(renderer))
                        m_OriginalMaterials[renderer] = renderer.sharedMaterial;
                    renderer.sharedMaterial = m_SharedMaterial;
                }
            }

            HookPlayerError(activePlayer);
            UpdateViewerOverlay(activePlayer != null && activePlayer.gameObject.activeInHierarchy);
        }

        void UpdateViewerStatusText()
        {
            if (m_StatusText == null)
                return;
            if (!string.IsNullOrEmpty(m_LastVideoError))
            {
                m_StatusText.color = M3Theme.Error;
                m_StatusText.text = m_LastVideoError.Length > 48 ? m_LastVideoError.Substring(0, 48) : m_LastVideoError;
                return;
            }
            m_StatusText.color = M3Theme.OnSurfaceVariant;
            if (m_LastVideoPlayer != null && m_LastVideoPlayer.isPrepared && m_LastVideoPlayer.width > 0)
                m_StatusText.text = $"{m_LastVideoPlayer.width}x{m_LastVideoPlayer.height} @ {m_LastVideoPlayer.frameRate:F0} fps";
            else
                m_StatusText.text = "";
        }

        void UpdateViewerOverlay(bool show)
        {
            if (!show)
            {
                if (m_ViewerPanel != null && m_ViewerPanel.gameObject.activeSelf)
                    m_ViewerPanel.gameObject.SetActive(false);
                return;
            }

            if (m_ViewerPanel == null)
            {
                var glass = M3Theme.WithAlpha(M3Theme.SurfaceContainer, 0.72f);
                m_ViewerPanel = WorldUi.Panel("360VideoSharpenBar", transform, new Vector2(316f, 102f), M3Theme.k_PanelDistance, glass);
                m_StatusText = M3.Text("VideoStatus", m_ViewerPanel, "",
                    M3Theme.Type.BodyMedium, new Vector2(0f, 26f), new Vector2(288f, 24f), M3Theme.OnSurfaceVariant);
                m_SharpenButton = M3.Button("SharpenToggle", m_ViewerPanel, FormatLabel(m_Preset), M3Button.Variant.Tonal,
                    new Vector2(-72f, -18f), () => CyclePreset(), width: 132f);
                m_SharpenButton.Selected = m_Preset != VideoEnhancePreset.Off;
                m_PlayPauseButton = M3.Button("PlayPauseToggle", m_ViewerPanel, "Pause", M3Button.Variant.Outlined,
                    new Vector2(72f, -18f), TogglePlayPause, width: 132f);
            }

            if (!m_ViewerPanel.gameObject.activeSelf)
            {
                m_ViewerPanel.gameObject.SetActive(true);
                var cam = Camera.main;
                if (cam != null)
                    WorldUi.PlaceInFront(m_ViewerPanel, cam.transform, M3Theme.k_PanelDistance, -26f);
            }
            if (m_PlayPauseButton != null && m_LastVideoPlayer != null)
                m_PlayPauseButton.Text = m_LastVideoPlayer.isPlaying ? "Pause" : "Play";
            UpdateViewerStatusText();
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
