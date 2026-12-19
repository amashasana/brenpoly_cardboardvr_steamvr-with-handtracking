using System;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    public enum EyeCorner
    {
        TopRight = 0,
        TopLeft = 1,
        BottomRight = 2,
        BottomLeft = 3,
    }

    /// <summary>
    /// Front-camera double-blink click detector tuned for iPhone inside Google Cardboard,
    /// where the eye peeks through the corner of the lens aperture (standard ARKit face
    /// tracking fails because ~80% of the face is occluded by the headset).
    ///
    /// Uses a low-resolution WebCamTexture (160x120) and a lighting-invariant relative-darkness
    /// detector (fraction of ROI pixels darker than 0.62x local median luma). Double-blinking
    /// fires DoubleBlink, which VisionOSHost routes into PinchRouter for gaze-pointer clicks.
    /// </summary>
    public class BlinkClickBridge : MonoBehaviour
    {
        const string k_PrefEnabled = "VisionOS.BlinkClick";
        const string k_PrefCorner = "VisionOS.BlinkCorner";

        // Tuned directly against iPhone 12 Pro Cardboard front-camera footage:
        // Open eye darkRel ~0.345 (max 0.391), closed/blink ~0.098.
        const int k_ReqWidth = 160;
        const int k_ReqHeight = 120;
        const int k_ReqFps = 30;
        const float k_MinBaseline = 0.10f;
        const float k_EnterRatio = 0.55f;
        const float k_ExitRatio = 0.72f;
        const float k_DarkOfMedian = 0.62f;
        const float k_MinBlinkSec = 0.05f;
        const float k_MaxBlinkSec = 0.65f;
        const float k_MinDoubleGapSec = 0.12f;
        const float k_MaxDoubleGapSec = 0.95f;
        const float k_ClickCooldownSec = 0.55f;

        WebCamTexture m_Cam;
        Color32[] m_Pixels;
        readonly int[] m_Hist = new int[32];

        bool m_Enabled;
        EyeCorner m_Corner = EyeCorner.TopRight;
        string m_Status = "Off";

        float m_Baseline;
        bool m_HasBaseline;
        bool m_GotFirstFrame;
        bool m_InBlink;
        float m_BlinkStartTime;
        float m_LastBlinkEndTime = -10f;
        float m_LastClickTime = -10f;
        float m_StatusHoldUntil;

        public bool IsEnabled => m_Enabled;
        public EyeCorner Corner => m_Corner;
        public string Status => m_Status;

        public event Action DoubleBlink;
        public event Action StateChanged;

        public static string CornerShortLabel(EyeCorner corner) => corner switch
        {
            EyeCorner.TopRight => "TR",
            EyeCorner.TopLeft => "TL",
            EyeCorner.BottomRight => "BR",
            EyeCorner.BottomLeft => "BL",
            _ => "TR",
        };

        void Awake()
        {
            m_Corner = (EyeCorner)Mathf.Clamp(PlayerPrefs.GetInt(k_PrefCorner, (int)EyeCorner.TopRight), 0, 3);
            bool savedOn = PlayerPrefs.GetInt(k_PrefEnabled, 0) != 0;
            if (savedOn)
                SetEnabled(true, save: false);
        }

        void OnDestroy()
        {
            StopCamera();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused)
                StopCamera();
            else if (m_Enabled)
                StartCamera();
        }

        public void Toggle() => SetEnabled(!m_Enabled, save: true);

        public void SetEnabled(bool enabled, bool save = true)
        {
            if (m_Enabled == enabled && (enabled == (m_Cam != null)))
                return;

            m_Enabled = enabled;
            if (save)
            {
                PlayerPrefs.SetInt(k_PrefEnabled, m_Enabled ? 1 : 0);
                PlayerPrefs.Save();
            }

            if (m_Enabled)
            {
                ResetState();
                StartCamera();
            }
            else
            {
                StopCamera();
                SetStatus("Off");
            }
            StateChanged?.Invoke();
        }

        public void CycleCorner()
        {
            m_Corner = (EyeCorner)(((int)m_Corner + 1) % 4);
            PlayerPrefs.SetInt(k_PrefCorner, (int)m_Corner);
            PlayerPrefs.Save();
            Calibrate();
            StateChanged?.Invoke();
        }

        public void Calibrate()
        {
            if (!m_Enabled)
            {
                SetStatus("Enable", 0.9f);
                return;
            }
            ResetState();
            if (m_Cam != null)
                SetStatus("Calib...", 0.7f);
            StateChanged?.Invoke();
        }

        void ResetState()
        {
            m_Baseline = 0f;
            m_HasBaseline = false;
            m_GotFirstFrame = false;
            m_InBlink = false;
            m_BlinkStartTime = 0f;
            m_LastBlinkEndTime = -10f;
        }

        void StartCamera()
        {
            StopCamera();

            var devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0)
            {
                SetStatus("No Cam");
                return;
            }

            string frontName = null;
            for (int i = 0; i < devices.Length; i++)
            {
                if (devices[i].isFrontFacing)
                {
                    frontName = devices[i].name;
                    break;
                }
            }
            if (string.IsNullOrEmpty(frontName))
            {
                SetStatus("No Front");
                return;
            }

            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                SetStatus("No Perm");
            }
            try
            {
                m_GotFirstFrame = false;
                m_Cam = new WebCamTexture(frontName, k_ReqWidth, k_ReqHeight, k_ReqFps);
                m_Cam.Play();
                if (Application.HasUserAuthorization(UserAuthorization.WebCam))
                    SetStatus("Starting");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BlinkClick] Could not start front camera: {ex.Message}");
                m_Cam = null;
                SetStatus("Cam Err");
            }
        }

        void StopCamera()
        {
            if (m_Cam != null)
            {
                try
                {
                    if (m_Cam.isPlaying)
                        m_Cam.Stop();
                }
                catch { /* ignore shutdown errors */ }
                Destroy(m_Cam);
                m_Cam = null;
            }
            m_Pixels = null;
        }

        void Update()
        {
            if (!m_Enabled || m_Cam == null || !m_Cam.isPlaying)
                return;

            float now = Time.unscaledTime;
            if (m_StatusHoldUntil > 0f && now >= m_StatusHoldUntil)
            {
                m_StatusHoldUntil = 0f;
                SetStatus("Live");
            }

            if (!m_Cam.didUpdateThisFrame)
                return;

            if (!m_GotFirstFrame)
            {
                m_GotFirstFrame = true;
                SetStatus("Live");
            }

            int w = m_Cam.width;
            int h = m_Cam.height;
            if (w < 16 || h < 16)
                return;

            int count = w * h;
            if (m_Pixels == null || m_Pixels.Length != count)
                m_Pixels = new Color32[count];

            m_Cam.GetPixels32(m_Pixels);

            float darkRel = ComputeDarkRelative(m_Pixels, w, h, m_Corner, m_Cam.videoVerticallyMirrored);
            if (darkRel < 0f)
                return;

            ProcessSample(darkRel, now);
        }

        float ComputeDarkRelative(Color32[] pixels, int w, int h, EyeCorner corner, bool vertMirrored)
        {
            // Corner bounds in top-down normalized coordinates (y=0 top, y=1 bottom).
            float nx0, nx1, ny0, ny1;
            switch (corner)
            {
                case EyeCorner.TopLeft:
                    nx0 = 0.02f; nx1 = 0.28f; ny0 = 0.00f; ny1 = 0.32f;
                    break;
                case EyeCorner.BottomRight:
                    nx0 = 0.72f; nx1 = 0.98f; ny0 = 0.68f; ny1 = 1.00f;
                    break;
                case EyeCorner.BottomLeft:
                    nx0 = 0.02f; nx1 = 0.28f; ny0 = 0.68f; ny1 = 1.00f;
                    break;
                default: // TopRight (matches iPhone 12 Pro Cardboard footage)
                    nx0 = 0.72f; nx1 = 0.98f; ny0 = 0.00f; ny1 = 0.32f;
                    break;
            }

            int x0 = Mathf.Clamp(Mathf.FloorToInt(nx0 * w), 0, w - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(nx1 * w), x0 + 1, w);

            // Unity WebCamTexture rows are bottom-up unless videoVerticallyMirrored is true.
            int y0, y1;
            if (vertMirrored)
            {
                y0 = Mathf.Clamp(Mathf.FloorToInt(ny0 * h), 0, h - 1);
                y1 = Mathf.Clamp(Mathf.CeilToInt(ny1 * h), y0 + 1, h);
            }
            else
            {
                y0 = Mathf.Clamp(Mathf.FloorToInt((1f - ny1) * h), 0, h - 1);
                y1 = Mathf.Clamp(Mathf.CeilToInt((1f - ny0) * h), y0 + 1, h);
            }

            int rw = x1 - x0;
            int rh = y1 - y0;
            int step = Mathf.Max(1, Mathf.Max(rw, rh) / 28);

            Array.Clear(m_Hist, 0, m_Hist.Length);
            int total = 0;

            for (int y = y0; y < y1; y += step)
            {
                int row = y * w;
                for (int x = x0; x < x1; x += step)
                {
                    Color32 c = pixels[row + x];
                    int luma255 = (c.r * 77 + c.g * 150 + c.b * 29) >> 8;
                    int bin = luma255 >> 3; // 0..31
                    if (bin > 31) bin = 31;
                    m_Hist[bin]++;
                    total++;
                }
            }

            if (total == 0)
                return -1f;

            int half = total / 2;
            int acc = 0;
            int medBin = 15;
            for (int i = 0; i < 32; i++)
            {
                acc += m_Hist[i];
                if (acc >= half)
                {
                    medBin = i;
                    break;
                }
            }

            float median255 = (medBin + 0.5f) * 8f;
            float darkCutoff = median255 * k_DarkOfMedian;
            int darkCount = 0;

            for (int y = y0; y < y1; y += step)
            {
                int row = y * w;
                for (int x = x0; x < x1; x += step)
                {
                    Color32 c = pixels[row + x];
                    int luma255 = (c.r * 77 + c.g * 150 + c.b * 29) >> 8;
                    if (luma255 < darkCutoff)
                        darkCount++;
                }
            }

            return (float)darkCount / total;
        }

        void ProcessSample(float darkRel, float now)
        {
            if (!m_HasBaseline)
            {
                m_Baseline = darkRel;
                m_HasBaseline = true;
                return;
            }

            if (!m_InBlink)
            {
                // Track open-eye baseline upward quickly, downward slowly so blinks don't drag it down.
                if (darkRel > m_Baseline)
                    m_Baseline = m_Baseline * 0.80f + darkRel * 0.20f;
                else
                    m_Baseline = m_Baseline * 0.985f + darkRel * 0.015f;
            }

            if (!m_InBlink && m_Baseline > k_MinBaseline && darkRel < m_Baseline * k_EnterRatio)
            {
                m_InBlink = true;
                m_BlinkStartTime = now;
            }
            else if (m_InBlink && darkRel > m_Baseline * k_ExitRatio)
            {
                float dur = now - m_BlinkStartTime;
                m_InBlink = false;

                if (dur >= k_MinBlinkSec && dur <= k_MaxBlinkSec)
                {
                    float gap = now - m_LastBlinkEndTime;
                    if (gap >= k_MinDoubleGapSec && gap <= k_MaxDoubleGapSec && (now - m_LastClickTime) >= k_ClickCooldownSec)
                    {
                        m_LastClickTime = now;
                        m_LastBlinkEndTime = -10f;
                        SetStatus("CLICK!", 0.45f);
                        DoubleBlink?.Invoke();
                    }
                    else
                    {
                        m_LastBlinkEndTime = now;
                        SetStatus("Blink 1", 0.35f);
                    }
                }
            }
        }

        void SetStatus(string text, float holdSec = 0f)
        {
            m_StatusHoldUntil = holdSec > 0f ? Time.unscaledTime + holdSec : 0f;
            if (m_Status == text)
                return;
            m_Status = text;
            StateChanged?.Invoke();
        }
    }
}
