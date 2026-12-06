using System;
using System.Net;
using System.Net.Sockets;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.PcVr
{
    // Streams fused 6DoF head tracking (400 Hz IMU + 30 Hz ARKit/ARCore) over UDP to a PC OpenVR
    // driver on port 9946. Starts with AI hand tracking off (DemoRequirements.Hands = Need.Off)
    // for minimal heat and maximum frame rate, while allowing on-demand hand toggling and
    // runtime IP:Port editing via TouchScreenKeyboard.
    public class PcVrDemo : Demo
    {
        const string k_PrefIp = "PcVr_Ip";
        const string k_PrefPort = "PcVr_Port";
        const string k_PrefFramed = "PcVr_Framed";
        const float k_UiUpdateInterval = 0.5f;
        const float k_ErrorLogCooldown = 5f;

        [SerializeField] string m_PcIp = PcVrProtocol.DefaultIp;
        [SerializeField] int m_UdpPort = PcVrProtocol.DefaultPort;

        CoreServices m_Core;
        UdpClient m_Udp;
        IPEndPoint m_RemoteEndPoint;
        readonly byte[] m_RawPacket = new byte[PcVrProtocol.PosePacketBytes];
        readonly byte[] m_FramedPacket = new byte[PcVrProtocol.FramedPacketBytes];
        uint m_Sequence;
        bool m_UseFramedPacket;

        RectTransform m_Panel;
        TMP_Text m_EndpointText;
        TMP_Text m_StatusText;
        M3Button m_StreamButton;
        M3Button m_HandsButton;
        M3Button m_FormatButton;
        TouchScreenKeyboard m_Keyboard;

        bool m_Connected;
        bool m_Paused;
        int m_SentThisWindow;
        int m_DroppedThisWindow;
        float m_WindowStart;
        float m_LastErrorLog = float.NegativeInfinity;
        string m_LastError = "";

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            var savedIp = PlayerPrefs.GetString(k_PrefIp, m_PcIp);
            var savedPort = PlayerPrefs.GetInt(k_PrefPort, m_UdpPort);
            m_PcIp = LaunchOptions.GetString("pcIp", savedIp);
            m_UdpPort = LaunchOptions.GetInt("pcPort", savedPort);
            m_UseFramedPacket = PlayerPrefs.GetInt(k_PrefFramed, 0) != 0;

            ConnectUdp();
            BuildPanel();

            m_WindowStart = Time.unscaledTime;
            Application.onBeforeRender += OnBeforeRender;
            if (m_Core.Settings != null)
                m_Core.Settings.OpenChanged += OnSettingsOpenChanged;

            Debug.Log($"[PcVr] Entered 6DoF VR Headset mode -> {m_PcIp}:{m_UdpPort} " +
                      $"(Hands: {(m_Core.HandsEnabled ? "on" : "off")}, Framed: {m_UseFramedPacket})");
        }

        public override void OnDemoExit(CoreServices core)
        {
            Application.onBeforeRender -= OnBeforeRender;
            if (m_Core != null && m_Core.Settings != null)
                m_Core.Settings.OpenChanged -= OnSettingsOpenChanged;

            m_Keyboard = null;
            CloseUdp();
            if (m_Panel != null)
            {
                Destroy(m_Panel.gameObject);
                m_Panel = null;
            }
            Debug.Log("[PcVr] Exited 6DoF VR Headset mode");
        }

        void OnApplicationPause(bool appPaused)
        {
            if (m_Core == null)
                return;
            if (appPaused)
                CloseUdp();
            else
                ConnectUdp();
        }

        void OnDestroy()
        {
            Application.onBeforeRender -= OnBeforeRender;
            CloseUdp();
        }

        void Update()
        {
            PollKeyboard();
            if (m_StatusText == null)
                return;

            var now = Time.unscaledTime;
            var elapsed = now - m_WindowStart;
            if (elapsed < k_UiUpdateInterval)
                return;

            var hz = Mathf.RoundToInt(m_SentThisWindow / elapsed);
            m_SentThisWindow = 0;
            m_WindowStart = now;

            if (!m_Connected)
            {
                m_StatusText.color = M3Theme.Error;
                m_StatusText.text = $"Disconnected: {m_LastError}";
            }
            else if (m_Paused)
            {
                m_StatusText.color = M3Theme.OnSurfaceVariant;
                m_StatusText.text = "Stream paused";
            }
            else
            {
                m_StatusText.color = M3Theme.OnSurfaceVariant;
                m_StatusText.text = m_DroppedThisWindow > 0
                    ? $"Streaming {hz} Hz ({m_DroppedThisWindow} drops)"
                    : $"Streaming {hz} Hz";
            }

            m_DroppedThisWindow = 0;
            if (m_HandsButton != null && m_Core != null)
            {
                m_HandsButton.Text = m_Core.HandsEnabled ? "Hands: On" : "Hands: Off";
                m_HandsButton.Selected = m_Core.HandsEnabled;
            }
        }

        void PollKeyboard()
        {
            if (m_Keyboard == null)
                return;
            if (m_Keyboard.status == TouchScreenKeyboard.Status.Done)
            {
                var input = m_Keyboard.text;
                m_Keyboard = null;
                if (PcVrProtocol.TryParseHostPort(input, m_UdpPort, out var ip, out var port, out var error))
                {
                    m_PcIp = ip;
                    m_UdpPort = port;
                    ConnectUdp();
                    if (m_EndpointText != null)
                        m_EndpointText.text = $"PCVR Target: {m_PcIp}:{m_UdpPort}";
                }
                else
                {
                    m_LastError = error;
                    m_Connected = false;
                    Debug.LogWarning($"[PcVr] {error}");
                }
            }
            else if (m_Keyboard.status == TouchScreenKeyboard.Status.Canceled ||
                     m_Keyboard.status == TouchScreenKeyboard.Status.LostFocus)
            {
                m_Keyboard = null;
            }
        }

        void ConnectUdp()
        {
            CloseUdp();
            if (!PcVrProtocol.TryValidateEndpoint(m_PcIp, m_UdpPort, out var address, out var error))
            {
                m_LastError = error;
                Debug.LogWarning($"[PcVr] {error}");
                return;
            }

            try
            {
                m_RemoteEndPoint = new IPEndPoint(address, m_UdpPort);
                m_Udp = new UdpClient(address.AddressFamily);
                m_Udp.Client.Blocking = false;
                m_Udp.Connect(m_RemoteEndPoint);
                m_Connected = true;
                m_LastError = "";

                PlayerPrefs.SetString(k_PrefIp, m_PcIp);
                PlayerPrefs.SetInt(k_PrefPort, m_UdpPort);
                PlayerPrefs.Save();
            }
            catch (Exception e)
            {
                m_Connected = false;
                m_LastError = e.Message;
                Debug.LogWarning($"[PcVr] UDP init failed: {e.Message}");
                CloseUdp();
            }
        }

        void CloseUdp()
        {
            m_Connected = false;
            try
            {
                m_Udp?.Close();
            }
            catch (Exception)
            {
                // Ignore socket cleanup errors on shutdown
            }
            m_Udp = null;
        }

        void OnBeforeRender()
        {
            if (!m_Connected || m_Paused || m_Core == null || m_Udp == null)
                return;

            byte[] payload;
            if (m_UseFramedPacket)
            {
                if (!PcVrProtocol.TrySerializeFramedPose(m_Core.Head.position, m_Core.Head.rotation, ++m_Sequence,
                        m_FramedPacket))
                {
                    m_DroppedThisWindow++;
                    return;
                }
                payload = m_FramedPacket;
            }
            else
            {
                if (!PcVrProtocol.TrySerializePose(m_Core.Head.position, m_Core.Head.rotation, m_RawPacket))
                {
                    m_DroppedThisWindow++;
                    return;
                }
                payload = m_RawPacket;
            }

            try
            {
                m_Udp.Send(payload, payload.Length);
                m_SentThisWindow++;
            }
            catch (SocketException e)
            {
                m_DroppedThisWindow++;
                if (Time.unscaledTime - m_LastErrorLog >= k_ErrorLogCooldown)
                {
                    m_LastErrorLog = Time.unscaledTime;
                    Debug.LogWarning($"[PcVr] UDP send error ({e.SocketErrorCode}): {e.Message}");
                }
            }
            catch (ObjectDisposedException)
            {
                m_Connected = false;
                m_LastError = "Socket closed";
            }
        }

        void BuildPanel()
        {
            m_Panel = WorldUi.Panel("PcVr Panel", transform, new Vector2(460f, 256f), M3Theme.k_PanelDistance);
            WorldUi.PlaceInFront(m_Panel, m_Core.Head, M3Theme.k_PanelDistance, -10f);

            m_EndpointText = M3.Text("Endpoint", m_Panel, $"PCVR Target: {m_PcIp}:{m_UdpPort}",
                M3Theme.Type.TitleMedium, new Vector2(0f, 84f), new Vector2(420f, 32f), M3Theme.OnSurface);

            m_StatusText = M3.Text("Status", m_Panel, m_Connected ? "Streaming..." : $"Disconnected: {m_LastError}",
                M3Theme.Type.BodyMedium, new Vector2(0f, 50f), new Vector2(420f, 28f),
                m_Connected ? M3Theme.OnSurfaceVariant : M3Theme.Error);

            // Row 1: Recenter | Pause/Resume | Hands: Off/On
            M3.Button("Recenter", m_Panel, "Recenter", M3Button.Variant.Tonal,
                new Vector2(-138f, -10f), () => m_Core.Fusion.Recenter(), width: 128f);

            m_StreamButton = M3.Button("StreamToggle", m_Panel, "Pause", M3Button.Variant.Tonal,
                new Vector2(0f, -10f), TogglePause, width: 128f);

            m_HandsButton = M3.Button("HandsToggle", m_Panel,
                m_Core.HandsEnabled ? "Hands: On" : "Hands: Off", M3Button.Variant.Tonal,
                new Vector2(138f, -10f), ToggleHands, width: 128f);
            m_HandsButton.Selected = m_Core.HandsEnabled;

            // Row 2: Edit IP | Reconnect | Packet Format
            M3.Button("EditIp", m_Panel, "Edit IP", M3Button.Variant.Outlined,
                new Vector2(-138f, -78f), OpenIpKeyboard, width: 128f);

            M3.Button("Reconnect", m_Panel, "Reconnect", M3Button.Variant.Outlined,
                new Vector2(0f, -78f), ConnectUdp, width: 128f);

            m_FormatButton = M3.Button("PacketFormat", m_Panel,
                m_UseFramedPacket ? "40B Framed" : "28B Raw", M3Button.Variant.Outlined,
                new Vector2(138f, -78f), TogglePacketFormat, width: 128f);
            m_FormatButton.Selected = m_UseFramedPacket;
        }

        void OpenIpKeyboard()
        {
            m_Keyboard = TouchScreenKeyboard.Open($"{m_PcIp}:{m_UdpPort}", TouchScreenKeyboardType.NumbersAndPunctuation,
                autocorrection: false, multiline: false, secure: false, alert: false,
                textPlaceholder: "192.168.1.100:9946");
        }

        void TogglePause()
        {
            m_Paused = !m_Paused;
            if (m_StreamButton != null)
            {
                m_StreamButton.Text = m_Paused ? "Resume" : "Pause";
                m_StreamButton.Selected = m_Paused;
            }
            Debug.Log($"[PcVr] UDP stream {(m_Paused ? "paused" : "resumed")}");
        }

        void ToggleHands()
        {
            m_Core.ToggleHands();
            if (m_HandsButton != null)
            {
                m_HandsButton.Text = m_Core.HandsEnabled ? "Hands: On" : "Hands: Off";
                m_HandsButton.Selected = m_Core.HandsEnabled;
            }
        }

        void TogglePacketFormat()
        {
            m_UseFramedPacket = !m_UseFramedPacket;
            PlayerPrefs.SetInt(k_PrefFramed, m_UseFramedPacket ? 1 : 0);
            PlayerPrefs.Save();
            if (m_FormatButton != null)
            {
                m_FormatButton.Text = m_UseFramedPacket ? "40B Framed" : "28B Raw";
                m_FormatButton.Selected = m_UseFramedPacket;
            }
            Debug.Log($"[PcVr] Packet format: {(m_UseFramedPacket ? "40B Framed" : "28B Raw")}");
        }

        void OnSettingsOpenChanged(bool open)
        {
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(!open);
        }
    }
}
