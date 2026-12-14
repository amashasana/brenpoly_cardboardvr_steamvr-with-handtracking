#!/usr/bin/env python3
"""Comprehensive static & schema validator for CardboardXR PCVR release."""
import json
from pathlib import Path

BASE = Path(__file__).resolve().parents[2]
MANIFEST = BASE / "cardboardxr_pcvr_driver/cardboardxr_hmd/driver.vrdrivermanifest"
SETTINGS = BASE / "cardboardxr_pcvr_driver/cardboardxr_hmd/resources/settings/default.vrsettings"
PROTO = BASE / "cardboardxr_pcvr_driver/src/CardboardXrVideoProtocol.h"
DRV_CPP = BASE / "cardboardxr_pcvr_driver/src/driver_cardboardxr_hmd.cpp"
DECODER = BASE / "CardboardXR-main/Assets/Plugins/iOS/PcVrVideoDecoder.mm"
DEMO = BASE / "CardboardXR-main/Assets/_Project/Demos/PcVr/Scripts/PcVrDemo.cs"
YML1 = BASE / "CardboardXR-main/.github/workflows/build-unity-ios.yml"
YML2 = BASE / "CardboardXR-main/.github/workflows/ios-ipa.yml"

m = json.loads(MANIFEST.read_text(encoding="utf-8"))
assert m["name"] == "cardboardxr_hmd"

cfg = json.loads(SETTINGS.read_text(encoding="utf-8"))["driver_cardboardxr_hmd"]
drv_src = DRV_CPP.read_text(encoding="utf-8")
for key in [
    "displayWidth", "displayHeight", "displayHz", "enableVideoStream", "videoPort",
    "videoBitrateMbps", "gopFrames", "enablePaceYield", "paceYieldMinChunks",
    "preferDiscreteGpu", "colorMatrix", "videoNominalRange", "redactClientIpInLogs",
    "posePredictionMs", "handPredictionMs", "userIpdMeters", "distortionK1", "distortionK2",
]:
    assert key in cfg and f'"{key}"' in drv_src, f"Missing setting wire: {key}"

assert "kVideoChunkMaxPayload = 1150" in PROTO.read_text(encoding="utf-8")
assert "kMaxPayload = 1150" in DECODER.read_text(encoding="utf-8")
demo_src = DEMO.read_text(encoding="utf-8")
assert demo_src.count("Application.onBeforeRender -= OnBeforeRenderVideoPoll;") == 2
for yml in (YML1, YML2):
    txt = yml.read_text(encoding="utf-8")
    assert "macos-15" in txt
    assert "temp_sign_pass" not in txt

print("PROJECT_VALIDATION_PASSED")
