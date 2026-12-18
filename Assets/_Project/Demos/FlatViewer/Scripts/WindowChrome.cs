using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Universal visionOS bottom pill grab bar for any floating world-space panel.
    /// Tap/pinch the bar to enter Move mode, then look where you want it and tap/pinch
    /// ANYWHERE to drop and lock it — never chase a moving grab bar with the reticle.
    /// </summary>
    public class WindowGrabBar : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        const float k_DropGraceSeconds = 0.22f;

        RectTransform m_Target;
        Image m_Pill;
        bool m_Moving;
        bool m_Hovered;
        float m_Distance = 1.65f;
        float m_MoveStartedAt;
        float m_JustDroppedAt = -10f;

        public static float LastDropTime { get; private set; } = -10f;
        public static bool IsDropCooldownActive => Time.unscaledTime - LastDropTime < 0.35f;
        public bool IsMoving => m_Moving;
        public event Action<bool> MovingChanged;

        public static WindowGrabBar AttachToPanel(RectTransform panel, float distance = 1.65f)
        {
            if (panel == null)
                return null;
            float barWidth = Mathf.Clamp(panel.sizeDelta.x * 0.34f, 120f, 220f);
            var go = new GameObject("GrabBar", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(panel, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(barWidth + 24f, 36f);
            rt.anchoredPosition = new Vector2(0f, -(panel.sizeDelta.y * 0.5f + 24f));
            var hit = go.GetComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            var pillGo = new GameObject("Pill", typeof(RectTransform), typeof(Image));
            pillGo.transform.SetParent(go.transform, false);
            var pillRt = (RectTransform)pillGo.transform;
            pillRt.sizeDelta = new Vector2(barWidth, 10f);
            pillRt.anchoredPosition = Vector2.zero;
            var img = pillGo.GetComponent<Image>();
            img.color = new Color(0.85f, 0.88f, 0.94f, 0.65f);
            img.raycastTarget = false;

            var bar = go.AddComponent<WindowGrabBar>();
            bar.m_Target = panel;
            bar.m_Pill = img;
            bar.m_Distance = distance;
            return bar;
        }

        public void SetMoving(bool moving)
        {
            if (m_Moving == moving)
                return;
            m_Moving = moving;
            if (m_Moving)
                m_MoveStartedAt = Time.unscaledTime;
            UpdateColor();
            MovingChanged?.Invoke(m_Moving);
        }

        void OnDisable()
        {
            if (m_Moving)
                SetMoving(false);
        }

        void UpdateColor()
        {
            if (m_Pill == null)
                return;
            if (m_Moving) m_Pill.color = new Color(0.35f, 0.72f, 1.0f, 1.0f);
            else m_Pill.color = m_Hovered ? new Color(1f, 1f, 1f, 0.95f) : new Color(0.85f, 0.88f, 0.94f, 0.65f);
        }

        void LateUpdate()
        {
            if (!m_Moving || m_Target == null)
                return;
            var core = CoreServices.Instance;
            if (core == null || core.Head == null)
                return;

            var pos = core.Head.position + core.Head.forward * m_Distance;
            m_Target.position = Vector3.Lerp(m_Target.position, pos, Time.unscaledDeltaTime * 10f);
            m_Target.rotation = Quaternion.LookRotation(m_Target.position - core.Head.position, Vector3.up);

            // Drop & lock immediately on a tap/click ANYWHERE (after a brief grace period)
            // so the user never has to chase the moving grab bar with the center reticle.
            if (Time.unscaledTime - m_MoveStartedAt >= k_DropGraceSeconds)
            {
                var pointer = Pointer.current;
                if (pointer != null && pointer.press.wasPressedThisFrame)
                {
                    m_JustDroppedAt = Time.unscaledTime;
                    LastDropTime = m_JustDroppedAt;
                    UiSoundBank.PlaySelect();
                    SetMoving(false);
                }
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            m_Hovered = true;
            UiSoundBank.PlayHover();
            UpdateColor();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            m_Hovered = false;
            UpdateColor();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (IsDropCooldownActive || Time.unscaledTime - m_JustDroppedAt < 0.35f)
                return;
            if (m_Moving)
            {
                m_JustDroppedAt = Time.unscaledTime;
                LastDropTime = m_JustDroppedAt;
            }
            UiSoundBank.PlayClick();
            SetMoving(!m_Moving);
        }

        /// <summary>Supports future two-hand pinch-distance scaling when a second hand is available.</summary>
        public static float ComputeTwoHandScale(float startScale, float startDist, float currentDist, float minScale = 0.5f, float maxScale = 2.5f)
        {
            if (startDist <= 0.01f)
                return Mathf.Clamp(startScale, minScale, maxScale);
            return Mathf.Clamp(startScale * (currentDist / startDist), minScale, maxScale);
        }
    }
}
