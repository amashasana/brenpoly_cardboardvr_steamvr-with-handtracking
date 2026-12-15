using System;
using System.Net;
using System.Net.Sockets;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos.PcVr
{
    // Streams fused 6DoF head tracking (400 Hz IMU + 30 Hz ARKit/ARCore) and optional 21-joint
    // hand tracking over UDP to a PC OpenVR driver or diagnostic monitor on port 9946.
    // All configuration (IP, Hands, Video, Rate, UDP format, Head Smooth) is managed in the Prefs app.
    public class PcVrDemo : Demo
    {
        const string k_PrefIp = "PcVr_Ip";
        const string k_PrefPort = "PcVr_Port";
        const string k_PrefHands = "PcVr_Hands";
        const string k_PrefFramed = "PcVr_Framed";
        const string k_PrefVideo = "PcVr_Video";
        const string k_PrefHandHz = "PcVr_HandHz";
        const string k_PrefSmooth = "PcVr_Smooth";
        const float k_HandGraceSeconds = 0.25f;
        const float k_UiUpdateInterval = 0.5f;
        const float k_ErrorLogCooldown = 5f;
        const float k_DarkGlassOpacity = 0.72f;
        const float k_LightGlassOpacity = 0.82f;

        [SerializeField] string m_PcIp = PcVrProtocol.DefaultIp;
        [SerializeField] int m_UdpPort = PcVrProtocol.DefaultPort;

        CoreServices m_Core;
        UdpClient m_Udp;
        IPEndPoint m_RemoteEndPoint;
        readonly byte[] m_RawPacket = new byte[PcVrProtocol.PosePacketBytes];
        readonly byte[] m_FramedPacket = new byte[PcVrProtocol.FramedPacketBytes];
        readonly byte[] m_HandPacket = new byte[PcVrProtocol.HandPacketBytes];
        uint m_Sequence;
        uint m_HandSequence;
        bool m_UseFramedPacket;
        bool m_WasHandTracked;

        RectTransform m_Panel;
        Image m_PanelImage;
        TMP_Text m_EndpointText;
        TMP_Text m_StatusText;
        M3Button m_StreamButton;
        PcVrVideoReceiver m_VideoReceiver;

        bool m_Connected;
        bool m_Paused;
        bool m_VideoEnabled = true;
        bool m_PanelHiddenByUser;
        bool m_StabilizeHead = true;
        readonly OneEuroPoseFilter m_HeadStabilizer = new();
        bool m_SavedPlacerEnabled;
        bool m_HasSavedPlacer;
        bool m_SavedHandRigEnabled;
        bool m_HasSavedHandRig;
        int m_SavedTargetFrameRate = -1;
        int m_HandRateIndex;
        static readonly int[] k_HandRates = { 60, -1, 30, 20 }; // 60=Original 60Hz, -1=Auto(Thermal)
        bool m_HasSmoothedHand;
        float m_SmoothedRightChance;
        bool m_SmoothedIsRight;
        float m_LastHandTrackedTime = float.NegativeInfinity;
        readonly Vector3[] m_LastHandJoints = new Vector3[PcVrProtocol.HandJointCount];
        float m_LastPinchDist;
        float m_LastPinchRatio = 1f;
        int m_SentThisWindow;
        int m_DroppedThisWindow;
        float m_WindowStart;
        float m_LastErrorLog = float.NegativeInfinity;
        string m_LastError = "";

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            M3Theme.SetDarkMode(SettingsStore.Current.darkMode, persist: true);

            var savedIp = PlayerPrefs.GetString(k_PrefIp, m_PcIp);
            var savedPort = PlayerPrefs.GetInt(k_PrefPort, m_UdpPort);
            m_PcIp = LaunchOptions.GetString("pcIp", savedIp);
            m_UdpPort = LaunchOptions.GetInt("pcPort", savedPort);
            m_UseFramedPacket = PlayerPrefs.GetInt(k_PrefFramed, 0) != 0;
            m_VideoEnabled = PlayerPrefs.GetInt(k_PrefVideo, 1) != 0;
            m_HandRateIndex = Mathf.Clamp(PlayerPrefs.GetInt(k_PrefHandHz, 0), 0, k_HandRates.Length - 1);
            m_StabilizeHead = PlayerPrefs.GetInt(k_PrefSmooth, 1) != 0;
            bool wantHands = PlayerPrefs.GetInt(k_PrefHands, 0) != 0;
            if (m_Core != null && m_Core.HandsEnabled != wantHands)
                m_Core.ToggleHands();

            m_HeadStabilizer.Reset();
            m_PanelHiddenByUser = false;
            m_HasSmoothedHand = false;
            m_WasHandTracked = false;

            // Keep display & video receiver paced at >= 60 Hz on iOS.
            m_SavedTargetFrameRate = Application.targetFrameRate;
            int targetHz = Mathf.Max(60, SettingsStore.Current.targetRefreshHz);
            if (Application.targetFrameRate < targetHz)
            {
                Application.targetFrameRate = targetHz;
                DisplayRefreshRate.Request(targetHz);
            }

            // Disable room scanning, floor reticle, hand skeleton visuals, LiDAR depth, and XRI rig in 6DoF VR Headset mode.
            HandJointsView.SuppressAll = true;
            HandRayView.SuppressAll = true;
            if (m_Core.HandTracker != null)
                m_Core.HandTracker.SuppressDepth = true;
            if (m_Core.HandRig != null)
            {
                m_SavedHandRigEnabled = m_Core.HandRig.enabled;
                m_HasSavedHandRig = true;
                m_Core.HandRig.enabled = false;
            }
            if (m_Core.Boundary != null)
                m_Core.Boundary.DisableScanning = true;
            if (m_Core.Placer != null)
            {
                m_SavedPlacerEnabled = m_Core.Placer.enabled;
                m_HasSavedPlacer = true;
                m_Core.Placer.enabled = false;
            }

            ConnectUdp();
            m_VideoReceiver = new PcVrVideoReceiver();
            if (m_VideoEnabled) m_VideoReceiver.Start(m_Core.Head, PcVrVideoReceiver.DefaultVideoPort, m_PcIp);
            BuildPanel();
            ApplyAccessibilityAndIpd();
            M3Theme.ThemeChanged += ApplyThemeColors;

            m_WindowStart = Time.unscaledTime;
            Application.onBeforeRender += OnBeforeRender;
            Application.onBeforeRender += OnBeforeRenderVideoPoll;
            if (m_Core.HandTracker != null)
                ApplyHandRate();
            if (m_Core.Settings != null)
            {
                m_Core.Settings.SuppressGesture = true;
                m_Core.Settings.OpenChanged += OnSettingsOpenChanged;
            }

            string maskedIp = m_PcIp;
            if (!string.IsNullOrEmpty(m_PcIp))
            {
                string[] parts = m_PcIp.Split('.');
                if (parts.Length == 4) maskedIp = $"{parts[0]}.{parts[1]}.x.x";
            }
            Debug.Log($"[PcVr] Entered 6DoF VR Headset mode -> {maskedIp}:{m_UdpPort} " +
                      $"(Hands: {(m_Core.HandsEnabled ? "on" : "off")}, Framed: {m_UseFramedPacket})");
        }

        public override void OnDemoExit(CoreServices core)
        {
            M3Theme.ThemeChanged -= ApplyThemeColors;
            Application.onBeforeRender -= OnBeforeRender;
            Application.onBeforeRender -= OnBeforeRenderVideoPoll;
            HandJointsView.SuppressAll = false;
            HandRayView.SuppressAll = false;
            if (m_Core != null)
            {
                if (m_Core.HandTracker != null)
                    m_Core.HandTracker.SuppressDepth = SettingsStore.Current.cameraMode == (int)HandCameraMode.UltraWide05xNoLiDAR;
                if (m_HasSavedHandRig && m_Core.HandRig != null)
                {
                    m_Core.HandRig.enabled = m_SavedHandRigEnabled;
                    m_HasSavedHandRig = false;
                }
                if (m_Core.Gaze != null)
                    m_Core.Gaze.enabled = true;
                if (m_Core.Boundary != null)
                    m_Core.Boundary.DisableScanning = false;
                if (m_HasSavedPlacer && m_Core.Placer != null)
                {
                    m_Core.Placer.enabled = m_SavedPlacerEnabled;
                    m_HasSavedPlacer = false;
                }
                if (m_Core.Settings != null)
                {
                    m_Core.Settings.SuppressGesture = false;
                    m_Core.Settings.OpenChanged -= OnSettingsOpenChanged;
                }
            }

            if (m_WasHandTracked && m_Connected && m_Udp != null)
            {
                if (PcVrProtocol.TrySerializeHandPose(false, true, 0f, 1f, null, ++m_HandSequence, m_HandPacket))
                    SendPacket(m_HandPacket);
                m_WasHandTracked = false;
            }

            m_VideoReceiver?.Dispose();
            m_VideoReceiver = null;
            CloseUdp();
            if (m_Panel != null)
            {
                Destroy(m_Panel.gameObject);
                m_Panel = null;
            }
            m_PanelImage = null;
            if (m_SavedTargetFrameRate >= 0)
            {
                Application.targetFrameRate = m_SavedTargetFrameRate;
                m_SavedTargetFrameRate = -1;
            }
            m_Core = null;
            Debug.Log("[PcVr] Exited 6DoF VR Headset mode");
        }

        void OnApplicationPause(bool appPaused)
        {
            if (m_Core == null)
                return;
            if (appPaused)
            {
                m_VideoReceiver?.Stop();
                CloseUdp();
            }
            else
            {
                m_HeadStabilizer.Reset();
                ConnectUdp();
                if (m_VideoEnabled) m_VideoReceiver?.Start(m_Core.Head, PcVrVideoReceiver.DefaultVideoPort, m_PcIp);
            }
        }

        void OnDestroy()
        {
            M3Theme.ThemeChanged -= ApplyThemeColors;
            Application.onBeforeRender -= OnBeforeRender;
            Application.onBeforeRender -= OnBeforeRenderVideoPoll;
            HandJointsView.SuppressAll = false;
            HandRayView.SuppressAll = false;
            if (m_Core != null)
            {
                if (m_Core.HandTracker != null)
                    m_Core.HandTracker.SuppressDepth = SettingsStore.Current.cameraMode == (int)HandCameraMode.UltraWide05xNoLiDAR;
                if (m_HasSavedHandRig && m_Core.HandRig != null)
                {
                    m_Core.HandRig.enabled = m_SavedHandRigEnabled;
                    m_HasSavedHandRig = false;
                }
                if (m_Core.Gaze != null)
                    m_Core.Gaze.enabled = true;
                if (m_Core.Boundary != null)
                    m_Core.Boundary.DisableScanning = false;
                if (m_HasSavedPlacer && m_Core.Placer != null)
                {
                    m_Core.Placer.enabled = m_SavedPlacerEnabled;
                    m_HasSavedPlacer = false;
                }
                if (m_Core.Settings != null)
                {
                    m_Core.Settings.SuppressGesture = false;
                    m_Core.Settings.OpenChanged -= OnSettingsOpenChanged;
                }
            }
            m_VideoReceiver?.Dispose();
            m_VideoReceiver = null;
            CloseUdp();
        }

        void Update()
        {
            // Video polling runs in OnBeforeRenderVideoPoll to shave up to 16.7 ms off display presentation.
            if (m_StatusText == null)
                return;

            var now = Time.unscaledTime;
            var elapsed = now - m_WindowStart;
            if (elapsed < k_UiUpdateInterval)
                return;

            var hz = Mathf.RoundToInt(m_SentThisWindow / elapsed);
            m_SentThisWindow = 0;
            m_WindowStart = now;

            var handStatus = GetHandStatusLabel();
            m_StatusText.color = HighContrastUi ? (M3Theme.IsDarkMode ? Color.white : Color.black) : (!m_Connected ? M3Theme.Error : (m_Paused ? M3Theme.OnSurfaceVariant : M3Theme.OnSurface));
            var vfps = m_VideoReceiver != null ? m_VideoReceiver.VideoFps : 0;
            var vrun = m_VideoReceiver != null && m_VideoReceiver.IsRunning;
            m_StatusText.text = FormatStreamStatus(m_Connected, m_Paused, hz, m_DroppedThisWindow, handStatus, m_LastError, vfps, m_VideoEnabled, vrun);
            m_DroppedThisWindow = 0;
        }

        string GetHandStatusLabel() =>
            m_Core == null || m_Core.HandTracker == null
                ? "Off"
                : FormatHandStatus(m_Core.HandsEnabled, m_Core.HandTracker.IsPaused, m_Core.HandTracker.IsTracking);

        public static string FormatHandStatus(bool handsEnabled, bool isPaused, bool isTracking)
        {
            if (!handsEnabled)
                return "Off";
            if (isPaused)
                return "Paused (Scan)";
            return isTracking ? "[OK] 21-joint hand tracking" : "Searching";
        }

        public static string FormatStreamStatus(bool connected, bool paused, int hz, int drops, string handStatus,
            string lastError, int videoFps = 0, bool videoEnabled = false, bool videoRunning = true)
        {
            if (!connected)
                return $"Disconnected: {lastError}";
            if (paused)
                return $"Stream paused  •  Hands: {handStatus}";
            var vidState = !videoRunning ? "Decoder unavailable" : (videoFps > 0 ? $"{videoFps} fps" : "Waiting for PC");
            var vid = videoEnabled ? $"  •  Video: {vidState}" : "";
            return drops > 0
                ? $"Streaming {hz} Hz ({drops} drops)  •  Hands: {handStatus}{vid}"
                : $"Streaming {hz} Hz  •  Hands: {handStatus}{vid}";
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

        public float AccessibleUiScale => PlayerPrefs.GetFloat("cbxr_ui_scale", 1.0f);
        public bool HighContrastUi => PlayerPrefs.GetInt("cbxr_high_contrast", 0) == 1;
        public float UserIpdMillimeters => Mathf.Clamp(PlayerPrefs.GetFloat("cbxr_ipd_mm", 63.0f), 55.0f, 75.0f);

        void ApplyAccessibilityAndIpd()
        {
            var scale = Mathf.Clamp(AccessibleUiScale, 1.0f, 1.5f);
            if (m_StatusText != null)
            {
                m_StatusText.fontSize = Mathf.RoundToInt(14f * scale);
                if (HighContrastUi) m_StatusText.color = M3Theme.IsDarkMode ? Color.white : Color.black;
            }
            PlayerPrefs.SetFloat("cbxr_ipd_mm", UserIpdMillimeters);
        }

        void OnBeforeRenderVideoPoll()
        {
            if (m_VideoEnabled) m_VideoReceiver?.Update();
        }

        void OnBeforeRender()
        {
            if (!m_Connected || m_Paused || m_Core == null || m_Udp == null)
                return;

            var headPos = m_Core.Head.position;
            var headRot = m_Core.Head.rotation;
            if (m_StabilizeHead)
                m_HeadStabilizer.Filter(headPos, headRot, Time.unscaledTimeAsDouble, out headPos, out headRot);

            byte[] headPayload;
            if (m_UseFramedPacket)
            {
                if (!PcVrProtocol.TrySerializeFramedPose(headPos, headRot, ++m_Sequence,
                        m_FramedPacket))
                {
                    m_DroppedThisWindow++;
                    return;
                }
                headPayload = m_FramedPacket;
            }
            else
            {
                if (!PcVrProtocol.TrySerializePose(headPos, headRot, m_RawPacket))
                {
                    m_DroppedThisWindow++;
                    return;
                }
                headPayload = m_RawPacket;
            }

            SendPacket(headPayload);

            var tracker = m_Core.HandTracker;
            var handActive = m_Core.HandsEnabled && tracker != null && tracker.IsTracking;
            if (handActive)
            {
                m_SmoothedIsRight = SmoothHandedness(tracker.HandednessScore, ref m_HasSmoothedHand,
                    ref m_SmoothedRightChance, m_SmoothedIsRight);
                Array.Copy(tracker.Joints, m_LastHandJoints, PcVrProtocol.HandJointCount);
                m_LastPinchDist = tracker.PinchDistance;
                m_LastPinchRatio = tracker.PinchRatio;
                m_LastHandTrackedTime = Time.unscaledTime;

                if (PcVrProtocol.TrySerializeHandPose(
                        true,
                        m_SmoothedIsRight,
                        m_LastPinchDist,
                        m_LastPinchRatio,
                        m_LastHandJoints,
                        ++m_HandSequence,
                        m_HandPacket))
                {
                    SendPacket(m_HandPacket);
                }
                m_WasHandTracked = true;
            }
            else if (ShouldHoldHandGrace(m_WasHandTracked, m_Core.HandsEnabled, Time.unscaledTime - m_LastHandTrackedTime))
            {
                if (PcVrProtocol.TrySerializeHandPose(
                        true,
                        m_SmoothedIsRight,
                        m_LastPinchDist,
                        m_LastPinchRatio,
                        m_LastHandJoints,
                        ++m_HandSequence,
                        m_HandPacket))
                {
                    SendPacket(m_HandPacket);
                }
            }
            else if (m_WasHandTracked)
            {
                if (PcVrProtocol.TrySerializeHandPose(false, true, 0f, 1f, null, ++m_HandSequence, m_HandPacket))
                    SendPacket(m_HandPacket);
                m_WasHandTracked = false;
                m_HasSmoothedHand = false;
            }
        }

        void SendPacket(byte[] payload)
        {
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
            var glass = GlassColor();
            m_Panel = WorldUi.Panel("PcVr Panel", transform, new Vector2(468f, 224f), M3Theme.k_PanelDistance, glass);
            m_PanelImage = m_Panel.GetComponent<Image>();
            WorldUi.PlaceInFront(m_Panel, m_Core.Head, M3Theme.k_PanelDistance, -10f);

            m_EndpointText = M3.Text("Endpoint", m_Panel, $"6DoF VR Headset  •  {m_PcIp}:{m_UdpPort}",
                M3Theme.Type.TitleMedium, new Vector2(-24f, 68f), new Vector2(372f, 32f), M3Theme.OnSurface);
            M3.IconButton("ClosePanel", m_Panel, "close", M3Button.Variant.Text, new Vector2(198f, 68f), HidePanel);

            m_StatusText = M3.Text("Status", m_Panel,
                m_Connected ? $"Streaming...  •  Hands: {GetHandStatusLabel()}" : $"Disconnected: {m_LastError}",
                M3Theme.Type.BodyMedium, new Vector2(0f, 24f), new Vector2(428f, 28f),
                m_Connected ? M3Theme.OnSurface : M3Theme.Error);

            M3.Button("Recenter", m_Panel, "Recenter", M3Button.Variant.Tonal,
                new Vector2(-138f, -42f), () => m_Core.Fusion.Recenter(), width: 128f);

            m_StreamButton = M3.Button("StreamToggle", m_Panel, "Pause", M3Button.Variant.Tonal,
                new Vector2(0f, -42f), TogglePause, width: 128f);

            M3.Button("Reconnect", m_Panel, "Reconnect", M3Button.Variant.Outlined,
                new Vector2(138f, -42f), ReconnectAll, width: 128f);
        }

        static Color GlassColor() => M3Theme.WithAlpha(M3Theme.SurfaceContainer,
            M3Theme.IsDarkMode ? k_DarkGlassOpacity : k_LightGlassOpacity);

        void ApplyThemeColors()
        {
            if (m_PanelImage != null)
                m_PanelImage.color = GlassColor();
            if (m_EndpointText != null)
                m_EndpointText.color = M3Theme.OnSurface;
            if (m_StatusText != null)
                m_StatusText.color = HighContrastUi ? (M3Theme.IsDarkMode ? Color.white : Color.black) : (!m_Connected ? M3Theme.Error : (m_Paused ? M3Theme.OnSurfaceVariant : M3Theme.OnSurface));
        }

        void ReconnectAll()
        {
            ConnectUdp();
            if (m_VideoEnabled)
                m_VideoReceiver?.Start(m_Core.Head, PcVrVideoReceiver.DefaultVideoPort, m_PcIp);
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

        public static bool SmoothHandedness(float rawScore, ref bool hasHand, ref float rightChance, bool currentIsRight)
        {
            if (!hasHand)
            {
                hasHand = true;
                rightChance = rawScore;
                return rawScore >= 0.5f;
            }
            rightChance = Mathf.Lerp(rightChance, rawScore, 0.25f);
            if (currentIsRight ? rightChance < 0.40f : rightChance > 0.60f)
                return !currentIsRight;
            return currentIsRight;
        }

        public static bool ShouldHoldHandGrace(bool wasTracked, bool handsEnabled, float elapsedSeconds) =>
            wasTracked && handsEnabled && elapsedSeconds >= 0f && elapsedSeconds <= k_HandGraceSeconds;

        public static string FormatHandRateLabel(int rateSetting) => rateSetting switch
        {
            < 0 => "Hands: Auto",
            0 => "Hands: 60 Hz",
            _ => $"Hands: {rateSetting} Hz"
        };

        void HidePanel()
        {
            m_PanelHiddenByUser = true;
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(false);
            UpdateGazeActive();
        }

        void UpdateGazeActive()
        {
            if (m_Core?.Gaze == null)
                return;
            bool needGaze = !m_PanelHiddenByUser || (m_Core.Settings != null && m_Core.Settings.IsOpen);
            if (m_Core.Gaze.enabled != needGaze)
                m_Core.Gaze.enabled = needGaze;
            if (!needGaze && m_Core.Gaze.Reticle != null && m_Core.Gaze.Reticle.gameObject.activeSelf)
                m_Core.Gaze.Reticle.gameObject.SetActive(false);
        }

        void ApplyHandRate()
        {
            if (m_Core?.HandTracker == null)
                return;
            var setting = k_HandRates[m_HandRateIndex];
            // 60 -> 0 (every 60 Hz camera frame); -1 -> Auto (thermal step-down); >0 -> fixed Hz
            m_Core.HandTracker.SetTrackHz(setting == 60 ? 0 : setting);
        }

        void OnSettingsOpenChanged(bool open)
        {
            if (open)
                m_PanelHiddenByUser = false;
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(!open && !m_PanelHiddenByUser);
            UpdateGazeActive();
        }
    }
}
