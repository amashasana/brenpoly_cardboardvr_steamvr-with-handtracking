# CardboardXR Standalone OpenVR Driver (`cardboardxr_hmd`)

Standalone SteamVR driver (Windows, Linux, macOS) that receives CardboardXR's **6DoF head tracking** (`28B` raw or `40B` framed) and **21-joint hand tracking** (`276B` framed) over **UDP port 9946** and exposes an HMD + Left/Right Index-compatible skeletal hand controllers in SteamVR and VRChat.

## Key Features
- **6DoF HMD (`CBXR-HMD-0001`):** Atomic activation, normalized quaternions, `-11 ms` pose prediction offset, proximity sensor disabled, configurable `displayWidth`/`displayHeight`/`displayHz`.
- **Dual Skeletal Hand Controllers (`CBXR-HAND-L` / `CBXR-HAND-R`):**
  - Maps to Valve's official OpenVR Hand Skeleton bind pose (`-Z` forward, `+Y` pinky-to-index, `+X = Y × Z`).
  - Preserves the **`10 0 0` (`pitch=10°, yaw=0°, roll=0°`)** rotation preset (`vr_controller_vive_1_5` render model + `knuckles` input profile so VRChat auto-binds 5-finger skeletal input without Index's ~35° grip offset).
  - Orthonormalized rotation matrix, edge-on foreshortening guard (`< 2.0 cm`), 120° inversion rejection with 5-frame recovery, per-hand quaternion One Euro Filter (`minCutoff = 1.2 Hz`, `beta = 0.35`), and 31-bone skeletal output including auxiliary bones (`26..30`).
- **Settings Precedence:**
  1. SteamVR `default.vrsettings` / `steamvr.vrsettings` (`flipHandedness`, `handPitchDeg`, `handYawDeg`, `handRollDeg`, `allowedSenderIp`, `displayWidth`, `displayHeight`, `displayHz`).
  2. Live override via `%USERPROFILE%\cardboardxr_cal.txt` (Windows) or `$HOME/cardboardxr_cal.txt` (POSIX) containing `pitch yaw roll` (checked every `500 ms`).

## Build, Test & Register on Windows

1. Open **x64 Native Tools Command Prompt for VS 2022** (or PowerShell with CMake + Visual Studio 2022 installed).
2. Run:
   ```bat
   build_and_register.bat
   ```
   *(Builds Release, runs `ctest`, and registers `cardboardxr_hmd` via `vrpathreg.exe`. Uses `OPENVR_ROOT` or `third_party\openvr\headers\openvr_driver.h` if present; otherwise fetches `openvr v2.5.1`.)*
3. Allow UDP `9946` in Windows Firewall (if not already allowed):
   ```powershell
   New-NetFirewallRule -DisplayName "CardboardXR PCVR UDP 9946" -Direction Inbound -Protocol UDP -LocalPort 9946 -Action Allow
   New-NetFirewallRule -DisplayName "CardboardXR PCVR Video UDP 9945" -Direction Outbound -Protocol UDP -RemotePort 9945 -Action Allow
   ```
4. Launch **SteamVR** and start **6DoF VR Headset** on your phone with **Hands: On**.
