# 6DoF VR Headset (PCVR Mode)

Streams CardboardXR's fused 6DoF head tracking (`HeadPoseFusion`: 400 Hz IMU + 30 Hz ARKit/ARCore) over UDP to a Windows OpenVR driver.

## Features

- **App Library Entry**: Automatically registered as **6DoF VR Headset** (`id: pcvr`) via `PcVrSetup.cs`.
- **Thermal-First Defaults**: Launches with `SixDof = Need.On`, `Passthrough = Need.Off`, and `Hands = Need.Off` so MediaPipe BlazePalm/Landmarker AI models and LiDAR depth stay off unless explicitly enabled.
- **Idle Hand Throttling Preserved**: When hand tracking is enabled (via the in-scene **Hands** button or the global **Hands** toolbar toggle), `HandTracker.cs` continues to throttle its palm detector to `m_SearchInterval = 0.5 s` whenever no hand is in view.
- **Non-Hand Game Support**: Toggle **Hands** off at any time from the floating Settings toolbar or the PCVR panel; use the top-right screen gear button (`SettingsPanelHub`) or screen tap to navigate when hands are off.
- **Runtime IP & Port Configuration**: Tap **Edit IP** on the in-VR panel to enter `ip` or `ip:port` via the phone's on-screen keyboard (`TouchScreenKeyboard`), saved to `PlayerPrefs`.

## UDP Packet Formats (Default Port 9946)

`PcVrDemo` sends poses on `Application.onBeforeRender` in OpenVR right-handed coordinates (`-Z` forward), toggled between **28B Raw** (default) and **40B Framed** on the panel:

### 28B Raw (`PcVrProtocol.TrySerializePose`)

| Offset | Type | Field | Conversion from Unity |
| --- | --- | --- | --- |
| `0` | `float32` | `pos.x` | `head.position.x` |
| `4` | `float32` | `pos.y` | `head.position.y` |
| `8` | `float32` | `pos.z` | `-head.position.z` |
| `12` | `float32` | `rot.x` | `-head.rotation.x` |
| `16` | `float32` | `rot.y` | `-head.rotation.y` |
| `20` | `float32` | `rot.z` | `head.rotation.z` |
| `24` | `float32` | `rot.w` | `head.rotation.w` |

### 40B Framed (`PcVrProtocol.TrySerializeFramedPose`)

Prepends a 12-byte header before the 28-byte pose: `uint32` magic (`0x50435652` `"PCVR"`), `uint16` version (`1`), `uint16` packet type (`1` = head pose), and `uint32` monotonic sequence number.

## Launch Options

Override the saved `PlayerPrefs` target IP and port on launch:

```sh
zsh Tools/build_and_run.sh --ei demo 5 --es pcIp 192.168.1.50 --ei pcPort 9946
```

Or on iOS via environment variables (`CARDBOARDXR_pcIp`, `CARDBOARDXR_pcPort`).
