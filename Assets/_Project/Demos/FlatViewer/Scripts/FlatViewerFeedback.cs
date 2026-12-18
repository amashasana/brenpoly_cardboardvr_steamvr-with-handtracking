using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Zero-asset procedural UI sound synthesizer (gentle hover tick + crisp glass click)
    /// and subtle gaze-hover scale response for Flat Viewer controls.
    /// </summary>
    public class FlatViewerFeedback : MonoBehaviour
    {
        AudioSource m_Source;
        AudioClip m_HoverClip;
        AudioClip m_ClickClip;
        float m_LastHoverTime = -1f;
        float m_LastClickTime = -1f;

        void Awake()
        {
            m_Source = gameObject.AddComponent<AudioSource>();
            m_Source.playOnAwake = false;
            m_Source.loop = false;
            m_Source.spatialBlend = 0f;
            m_Source.volume = 1f;
            m_Source.mute = false;
            m_Source.priority = 0;
            m_Source.ignoreListenerPause = true;
            m_Source.bypassEffects = true;
            m_Source.bypassListenerEffects = true;
            m_Source.bypassReverbZones = true;

            m_HoverClip = CreateToneClip("FlatUI_Hover", 0.032f, 1280f, 1920f, 0.28f, 65f);
            m_ClickClip = CreateToneClip("FlatUI_Click", 0.065f, 880f, 1320f, 0.55f, 42f);
        }

        void OnDestroy()
        {
            if (m_HoverClip != null) Destroy(m_HoverClip);
            if (m_ClickClip != null) Destroy(m_ClickClip);
        }

        public void PlayHover()
        {
            if (m_Source == null || m_HoverClip == null)
                return;
            // Rate-limit hover ticks so sweeping across buttons never sounds noisy.
            if (Time.unscaledTime - m_LastHoverTime < 0.08f)
                return;
            m_LastHoverTime = Time.unscaledTime;
            if (UiSoundBank.Instance != null)
            {
                UiSoundBank.PlayHover();
                return;
            }
            m_Source.PlayOneShot(m_HoverClip);
        }

        public void PlayClick()
        {
            if (m_Source == null || m_ClickClip == null)
                return;
            // Deduplicate if both Button.onClick and IPointerClickHandler fire for one tap.
            if (Time.unscaledTime - m_LastClickTime < 0.04f)
                return;
            m_LastClickTime = Time.unscaledTime;
            if (UiSoundBank.Instance != null)
            {
                UiSoundBank.PlayClick();
                return;
            }
            m_Source.PlayOneShot(m_ClickClip);
        }

        public void Attach(Component target, bool scaleOnHover = true)
        {
            if (target == null)
                return;
            var relay = target.gameObject.GetComponent<HoverFeedbackRelay>()
                ?? target.gameObject.AddComponent<HoverFeedbackRelay>();
            relay.Init(this, scaleOnHover);
        }

        static AudioClip CreateToneClip(string name, float duration, float freqA, float freqB, float amp, float decay)
        {
            const int sampleRate = 22050;
            int samples = Mathf.Max(1, Mathf.RoundToInt(duration * sampleRate));
            var data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-decay * t);
                float attack = Mathf.Clamp01(t / 0.002f);
                float wave = Mathf.Sin(2f * Mathf.PI * freqA * t);
                if (freqB > 0f)
                    wave = wave * 0.65f + Mathf.Sin(2f * Mathf.PI * freqB * t) * 0.35f;
                data[i] = wave * env * attack * amp;
            }
            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        sealed class HoverFeedbackRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
        {
            FlatViewerFeedback m_Owner;
            bool m_ScaleOnHover;
            Vector3 m_BaseScale = Vector3.one;
            bool m_HasBaseScale;

            public void Init(FlatViewerFeedback owner, bool scaleOnHover)
            {
                m_Owner = owner;
                m_ScaleOnHover = scaleOnHover;
                if (!m_HasBaseScale)
                {
                    m_BaseScale = transform.localScale;
                    m_HasBaseScale = true;
                }
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                m_Owner?.PlayHover();
                if (m_ScaleOnHover && m_HasBaseScale)
                    transform.localScale = m_BaseScale * 1.045f;
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (m_ScaleOnHover && m_HasBaseScale)
                    transform.localScale = m_BaseScale;
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                m_Owner?.PlayClick();
            }

            void OnDisable()
            {
                if (m_ScaleOnHover && m_HasBaseScale)
                    transform.localScale = m_BaseScale;
            }
        }
    }
}
