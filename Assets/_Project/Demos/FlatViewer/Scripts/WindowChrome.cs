using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Universal visionOS bottom pill grab bar for any floating world-space panel.
    /// Single-hand tap toggles lazy gaze-follow move; single-hand drag smoothly repositions.
    /// </summary>
    public class WindowGrabBar : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        RectTransform m_Target;
        Image m_Pill;
        bool m_Moving;
        bool m_Hovered;
        float m_Distance = 1.65f;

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
            rt.sizeDelta = new Vector2(barWidth + 24f, 32f);
            rt.anchoredPosition = new Vector2(0f, -(panel.sizeDelta.y * 0.5f + 22f));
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

        void UpdateColor()
        {
            if (m_Pill == null)
                return;
            if (m_Moving) m_Pill.color = new Color(0.45f, 0.72f, 1.0f, 1.0f);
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
            m_Moving = !m_Moving;
            UiSoundBank.PlayClick();
            UpdateColor();
            MovingChanged?.Invoke(m_Moving);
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
