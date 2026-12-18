using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    public enum EarphoneCommand
    {
        None = 0,
        Click = 1,
        Next = 2,
        Previous = 3,
    }

    /// <summary>
    /// Bridges wireless AirPods / Bluetooth earphone / wired EarPods media button presses
    /// (iOS MPRemoteCommandCenter) into gaze-confirm clicks and skip actions.
    /// </summary>
    public class EarphoneClickBridge : MonoBehaviour
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void EarphoneClick_Start(string gameObjectName);
        [DllImport("__Internal")] static extern void EarphoneClick_Stop();
#endif

        bool m_Enabled;

        public bool IsEnabled => m_Enabled;

        public event Action ClickPressed;
        public event Action NextPressed;
        public event Action PrevPressed;

        public void SetEnabled(bool enabled)
        {
            if (m_Enabled == enabled)
                return;
            m_Enabled = enabled;
#if UNITY_IOS && !UNITY_EDITOR
            if (m_Enabled)
                EarphoneClick_Start(gameObject.name);
            else
                EarphoneClick_Stop();
#endif
        }

        public void Toggle() => SetEnabled(!m_Enabled);

        void OnDestroy()
        {
            if (m_Enabled)
            {
                m_Enabled = false;
#if UNITY_IOS && !UNITY_EDITOR
                EarphoneClick_Stop();
#endif
            }
        }

        /// <summary>Invoked from native iOS plugin via UnitySendMessage.</summary>
        public void OnEarphoneCommand(string command)
        {
            switch (ParseCommand(command))
            {
                case EarphoneCommand.Click:
                    ClickPressed?.Invoke();
                    break;
                case EarphoneCommand.Next:
                    NextPressed?.Invoke();
                    break;
                case EarphoneCommand.Previous:
                    PrevPressed?.Invoke();
                    break;
            }
        }

        public static EarphoneCommand ParseCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return EarphoneCommand.None;
            return command.Trim().ToLowerInvariant() switch
            {
                "click" or "toggle" or "play" or "pause" => EarphoneCommand.Click,
                "next" => EarphoneCommand.Next,
                "prev" or "previous" => EarphoneCommand.Previous,
                _ => EarphoneCommand.None,
            };
        }
    }
}
