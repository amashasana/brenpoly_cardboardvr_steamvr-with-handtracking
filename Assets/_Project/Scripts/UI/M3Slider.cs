using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CardboardXR.UI
{
    // A Material 3 slider for showing and setting a position, such as a video's: an inactive track,
    // the active part up to the value, and a handle. Clicking anywhere along it reports that point's
    // fraction (Clicked); the gaze pointer gives the clicked point's world position. The handle grows
    // a little while the gaze is on it. Built by M3.Slider.
    public class M3Slider : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] RectTransform m_Track;
        [SerializeField] RectTransform m_Active;
        [SerializeField] RectTransform m_Handle;
        [SerializeField] float m_HandleSize = 20f;

        float m_Value;
        bool m_Hovered;

        // The clicked point's fraction of the way along, from 0 at the left.
        public event Action<float> Clicked;

        public float Value
        {
            get => m_Value;
            set
            {
                m_Value = Mathf.Clamp01(value);
                Layout();
            }
        }

        public void Initialize(RectTransform track, RectTransform active, RectTransform handle, float handleSize)
        {
            m_Track = track;
            m_Active = active;
            m_Handle = handle;
            m_HandleSize = handleSize;
            Layout();
        }

        void Layout()
        {
            if (m_Track == null)
                return;
            var width = m_Track.rect.width > 0f ? m_Track.rect.width : m_Track.sizeDelta.x;
            m_Active.sizeDelta = new Vector2(Mathf.Max(m_Active.sizeDelta.y, width * m_Value), m_Active.sizeDelta.y);
            var size = m_HandleSize * (m_Hovered ? 1.2f : 1f);
            m_Handle.sizeDelta = new Vector2(size, size);
            m_Handle.anchoredPosition = new Vector2(-width / 2f + width * m_Value, 0f);
        }


        public void ApplyTheme()
        {
            if (m_Track != null && m_Track.TryGetComponent<Image>(out var trackImg))
                trackImg.color = M3Theme.SecondaryContainer;
            if (m_Active != null && m_Active.TryGetComponent<Image>(out var activeImg))
                activeImg.color = M3Theme.Primary;
            if (m_Handle != null && m_Handle.TryGetComponent<Image>(out var handleImg))
                handleImg.color = M3Theme.Primary;
        }

        void ReportPointer(PointerEventData eventData)
        {
            if (m_Track == null)
                return;
            Vector3 worldPos = eventData.pointerCurrentRaycast.worldPosition;
            Vector3 local;
            if (worldPos.sqrMagnitude > 0.000001f)
            {
                local = m_Track.InverseTransformPoint(worldPos);
            }
            else if (RectTransformUtility.ScreenPointToLocalPointInRectangle(m_Track, eventData.position, eventData.pressEventCamera, out var pt))
            {
                local = pt;
            }
            else
            {
                return;
            }
            var rect = m_Track.rect;
            float w = rect.width > 0.0001f ? rect.width : m_Track.sizeDelta.x;
            if (w <= 0.0001f)
                return;
            float xMin = rect.width > 0.0001f ? rect.xMin : -w * 0.5f;
            float fraction = Mathf.Clamp01((local.x - xMin) / w);
            Value = fraction;
            Clicked?.Invoke(fraction);
        }

        public void OnPointerDown(PointerEventData eventData) => ReportPointer(eventData);

        public void OnDrag(PointerEventData eventData) => ReportPointer(eventData);

        public void OnPointerClick(PointerEventData eventData) => ReportPointer(eventData);

        public void OnPointerEnter(PointerEventData eventData)
        {
            m_Hovered = true;
            Layout();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            m_Hovered = false;
            Layout();
        }
    }
}
