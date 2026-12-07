# 6DoF VR Headset (PCVR Mode)

Streams CardboardXR's fused 6DoF head tracking (`HeadPoseFusion`: 400 Hz IMU + 30 Hz ARKit/ARCore) and optional 21-joint hand tracking (`HandTracker`) over UDP to a Windows OpenVR driver or the included Python monitor.

## Features

- **App Library Entry**: Automatically registered as **6DoF VR Headset** (`id: pcvr`) via `PcVrSetup.cs`.
- **Thermal-First Defaults**: Launches with `SixDof = Need.On`, `Passthrough = Need.Off`, and `Hands = Need.Off` so MediaPipe BlazePalm/Landmarker AI models and LiDAR depth stay off unless explicitly enabled.
- **Idle Hand Throttling Preserved**: When hand tracking is enabled (via the in-scene **Hands** button or the global **Hands** toolbar toggle), `HandTracker.cs` continues to throttle its palm detector to `m_SearchInterval = 0.5 s` whenever no hand is in view.
- **Non-Hand Game Support**: Toggle **Hands** off at any time from the floating Settings toolbar or the PCVR panel; use the top-right screen gear button (`SettingsPanelHub`) or screen tap to navigate when hands are off.
- **Runtime IP & Port Configuration**: Tap **Edit IP** on the in-VR panel to enter `ip` or `ip:port` via the phone's on-screen keyboard (`TouchScreenKeyboard`), saved to `PlayerPrefs`.

## UDP Packet Formats (Default Port 9946)

`PcVrDemo` sends poses on `Application.onBeforeRender` in OpenVR right-handed coordinates (`-Z` forward):

### 28B Raw Head Pose (`PcVrProtocol.TrySerializePose`)

| Offset | Type | Field | Conversion from Unity |
| --- | --- | --- | --- |
| `0` | `float32` | `pos.x` | `head.position.x` |
| `4` | `float32` | `pos.y` | `head.position.y` |
| `8` | `float32` | `pos.z` | `-head.position.z` |
| `12` | `float32` | `rot.x` | `-head.rotation.x` |
| `16` | `float32` | `rot.y` | `-head.rotation.y` |
| `20` | `float32` | `rot.z` | `head.rotation.z` |
| `24` | `float32` | `rot.w` | `head.rotation.w` |

### 40B Framed Head Pose (`PcVrProtocol.TrySerializeFramedPose`)

Prepends a 12-byte header before the 28-byte pose: `uint32` magic (`0x50435652` `"PCVR"`), `uint16` version (`1`), `uint16` packet type (`1` = head pose), and `uint32` monotonic sequence number.

### 276B Framed Hand Pose (`PcVrProtocol.TrySerializeHandPose`)

Sent whenever `HandsEnabled && HandTracker.IsTracking`:
- `12B` header: `magic` (`0x50435652`), `version` (`1`), `type` (`2`), `sequence` (`uint32`)
- `12B` metadata: `isTracked` (`uint8`), `isRightHand` (`uint8`), `jointCount` (`uint16 = 21`), `pinchDistance` (`float32`), `pinchRatio` (`float32`)
- `252B` joints: `21 × (x, y, -z)` `float32` world-space coordinates in OpenVR right-handed space

## PC Diagnostic Monitor (`Tools/pcvr_monitor.py`)

Run on your Windows PC before connecting SteamVR to inspect live 6DoF head tracking and 21-joint hand skeletons:

```sh
python3 Tools/pcvr_monitor.py             # Live Tkinter GUI
python3 Tools/pcvr_monitor.py --cli       # Terminal readout
python3 Tools/pcvr_monitor.py --self-test # Built-in protocol & loopback test
```

## Launch Options

Override the saved `PlayerPrefs` target IP and port on launch:

```sh
zsh Tools/build_and_run.sh --ei demo 5 --es pcIp 192.168.1.50 --ei pcPort 9946
```

Or on iOS via environment variables (`CARDBOARDXR_pcIp`, `CARDBOARDXR_pcPort`).

## PC-to-Phone Video Streaming (UDP 9945)
- Receives hardware-decoded H.264 stereo SBS video on UDP port `9945` via iOS `VideoToolbox` (`PcVrVideoDecoder.mm`).
- Ensure `NSLocalNetworkUsageDescription` is present in the Xcode `Info.plist` so iOS allows LAN UDP send/receive.
