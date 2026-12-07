# CardboardXR PCVR

Turn an iPhone in a Google Cardboard-style viewer into a wireless **6DoF SteamVR headset** with **60 Hz 21-joint hand tracking** and **720p60 H.264 stereo video streaming**, paired with an inbuilt **360/180 local video viewer**.

---

## Features

- **Wireless 6DoF Head Tracking:** Fuses Apple ARKit 6DoF tracking with high-rate IMU orientation and an adaptive `OneEuroPoseFilter` stabilizer (`Smooth: On/Off` toggle) streamed over UDP `9946`.
- **60 Hz Hand Tracking to SteamVR Controllers:** On-device MediaPipe BlazeHand (Unity Inference Engine) tracks 21 joints at 60 Hz and maps them to dual SteamVR 31-bone Vive/Index skeletal controllers with pinch-to-trigger hysteresis and the `10 0 0` hand calibration preset.
- **720p60 Stereo PC-to-Phone Video:** Captures SteamVR's `IVRVirtualDisplay` backbuffer via Direct3D 11, encodes H.264 Baseline (zero B-frames) via Windows Media Foundation, and decodes asynchronously on iOS with Apple VideoToolbox (`UDP 9945`).
- **2.4 GHz Wi-Fi + Bluetooth Coexistence:** Tuned for `1280×720 @ 60 Hz` at `6 Mbps` CBR (within a `10 Mbps` router limit) using `1150B` UDP chunks, `GOP = 30` (`0.5 s` IDR recovery), and burst micro-pacing to stay smooth alongside Bluetooth controllers.
- **Clean 6DoF VR Headset Mode:** Automatically hides the iOS hand skeleton, hand ray, floor `+` reticle, room boundary scanning, LiDAR depth, and XRI rig while streaming PCVR.
- **Inbuilt 360/180 Video Viewer:** Includes an iOS Files picker (`UIDocumentPickerViewController`) to import local MP4/MOV/M4V videos alongside bundled and Google Drive media.

---

## Architecture

| Direction | Port | Protocol | Payload |
| :--- | :--- | :--- | :--- |
| iPhone → PC | `UDP 9946` | Raw / `"PCVR"` | `28B` raw or `40B` framed 6DoF HMD pose + `276B` `"PCVH"` 21-joint hand pose |
| PC → iPhone | `UDP 9945` | `"PCV2"` | `1280×720 @ 60 Hz` H.264 Baseline (`6 Mbps`, `1150B` chunks, `16B` header) |

---

## Step-by-Step Setup

### Prerequisites

- **PC:** Windows 10/11, [SteamVR](https://www.google.com/search?q=https%3A%2F%2Fstore.steampowered.com%2Fapp%2F250820%2FSteamVR%2F), Visual Studio 2022 (C++ Desktop workload) or Build Tools, CMake `3.20+`, and Git.
- **Phone:** iPhone running **iOS 15.0+** (ARKit supported) + a Cardboard-compatible viewer.
- **Network:** PC and iPhone on the same local Wi-Fi network (PC on Ethernet recommended if using 2.4 GHz Wi-Fi).
- **CI (for iOS `.ipa`):** GitHub repository with Actions secrets `UNITY_LICENSE`, `UNITY_EMAIL`, and `UNITY_PASSWORD`.

---

### Step 1: Build & Register the Windows OpenVR Driver

1. Extract `cardboardxr_pcvr_driver` to a local folder (e.g., `C:\Users\<you>\Downloads\cardboardxr_pcvr_driver\cardboardxr_pcvr_driver`).
2. Configure, build, and run unit tests in PowerShell:

```powershell
Stop-Process -Name vrserver,vrmonitor -Force -ErrorAction SilentlyContinue
cd "C:\Users\<you>\Downloads\cardboardxr_pcvr_driver\cardboardxr_pcvr_driver"
cmake -B build_out -S .
cmake --build build_out --config Release
ctest --test-dir build_out -C Release --output-on-failure
```

3. Register the driver with SteamVR (replace `<you>` with your Windows username):

```powershell
& "C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\vrpathreg.exe" adddriver "C:\Users\<you>\Downloads\cardboardxr_pcvr_driver\cardboardxr_pcvr_driver\cardboardxr_hmd"
& "C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\vrpathreg.exe" show
```

4. *(Optional)* Allow UDP ports `9945` and `9946` in Windows Defender Firewall for private networks if prompted.

---

### Step 2: Build & Install the iOS App (`.ipa`)

1. Push the Unity 6 (`6000.6.8f1`) project to your GitHub repository (`main` branch).
2. Add your Unity activation credentials under **Repository Settings → Secrets and variables → Actions**:
   - `UNITY_LICENSE` (contents of your `.ulf` file)
   - `UNITY_EMAIL`
   - `UNITY_PASSWORD`
3. Wait for the **Build Full CardboardXR iOS IPA** workflow (`.github/workflows/build-unity-ios.yml`) to complete:
   - The Linux job exports the Xcode project with 8 GB swap configured to prevent Unity 6 OOM (`exit 137`).
   - The macOS job builds and packages `CardboardXR-iOS-unsigned.ipa`.
4. Download the `CardboardXR-iOS-ipa` artifact from GitHub Actions and sideload it onto your iPhone using **Sideloadly** or **AltStore** with your Apple ID.

---

### Step 3: Connect & Play in SteamVR

1. Find your PC's local IPv4 address in PowerShell (`ipconfig`).
2. Launch **SteamVR** on your PC (SteamVR will detect `CardboardXR-6DoF` and wait for the headset).
3. Open **CardboardXR** on your iPhone, grant Camera access, and select **6DoF VR Headset**.
4. Tap **Edit IP** on the floating PCVR panel, enter `<PC_IP>:9946`, and tap **Done**.
   - Once pose packets arrive on `UDP 9946`, the PC driver automatically captures the phone's IP and begins streaming 720p60 H.264 video back to `UDP 9945`.
5. Tap **Hands: On** to stream 60 Hz hand tracking, tap **X** to close the floating panel (open **Settings** anytime via the phone-screen gear button to bring it back), and place your iPhone into your Cardboard viewer.

---

## Configuration & Tuning

Driver settings live in `cardboardxr_hmd/resources/settings/default.vrsettings`:

```json
{
    "driver_cardboardxr_hmd": {
        "enable": true,
        "flipHandedness": false,
        "handPitchDeg": 10.0,
        "handYawDeg": 0.0,
        "handRollDeg": 0.0,
        "allowedSenderIp": "",
        "enableVideoStream": true,
        "videoPort": 9945,
        "videoBitrateMbps": 6,
        "displayWidth": 1280,
        "displayHeight": 720,
        "displayHz": 60.0
    }
}
```

- **Router Bandwidth:** Keep `videoBitrateMbps` at `6` for 10 Mbps / 2.4 GHz routers; increase to `10–12` on 5 GHz Wi-Fi.
- **Live Telemetry Debug:** Run `python pcvr_monitor.py` on your PC to inspect raw `UDP 9946` head and 21-joint hand packets without launching SteamVR.

---

## Tech Stack

- **iOS App:** Unity `6000.6.8f1`, URP `17.6.0`, ARFoundation / ARKit `6.7.1`, Unity Inference Engine `2.6.1` (BlazeHand), XR Interaction Toolkit `3.6.1`, Objective-C++ (`VideoToolbox`, `CoreMedia`, `CoreVideo`, `Metal`, `UniformTypeIdentifiers`).
- **PC Driver:** C++17, CMake `3.20+`, Valve OpenVR SDK `v2.5.1`, Direct3D 11 / DXGI, Windows Media Foundation, Winsock2, `winmm`.
