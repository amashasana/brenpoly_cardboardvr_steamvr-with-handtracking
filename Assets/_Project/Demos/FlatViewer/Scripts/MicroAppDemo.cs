using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Lightweight Demo wrapper so each built-in Micro-App (Notes, Clock, Photos, Docs) appears
    /// as a first-class tile inside the main CardboardXR Apps panel (AppLibrary / DemoCatalog).
    /// </summary>
    public class MicroAppDemo : Demo
    {
        [SerializeField] MicroAppKind m_Kind = MicroAppKind.Notes;

        MicroApps m_Apps;

        public MicroAppKind Kind
        {
            get => m_Kind;
            set => m_Kind = value;
        }

        public override void OnDemoEnter(CoreServices core)
        {
            VisionOSHost.Instance?.CloseAllPanels();
            m_Apps = GetComponent<MicroApps>() ?? gameObject.AddComponent<MicroApps>();
            m_Apps.OnWindowClosed = () => FindFirstObjectByType<DemoManager>()?.ExitToLobby();
            m_Apps.Open(m_Kind, core != null ? core.Head : null);
        }

        public override void OnDemoExit(CoreServices core)
        {
            if (m_Apps != null)
            {
                m_Apps.OnWindowClosed = null;
                m_Apps.CloseAll();
            }
        }
    }
}
