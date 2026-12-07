#include "CardboardXrUdpReceiver.h"
#include "CardboardXrVideoStreamer.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>
#include <memory>
#if defined(_WIN32)
#include <mmsystem.h>
#endif
#include <string>

namespace {

class CardboardHmdDevice final : public vr::ITrackedDeviceServerDriver,
                               public vr::IVRDisplayComponent,
                               public vr::IVRVirtualDisplay {
public:
    explicit CardboardHmdDevice(cardboardxr::DriverTargets* targets) : targets_(targets) {}

    vr::EVRInitError Activate(uint32_t unObjectId) override {
        id_ = unObjectId;

        vr::EVRSettingsError err = vr::VRSettingsError_None;
        int32_t w = vr::VRSettings()->GetInt32("driver_cardboardxr_hmd", "displayWidth", &err);
        if (err == vr::VRSettingsError_None && w >= 640 && w <= 7680) width_ = w;
        int32_t h = vr::VRSettings()->GetInt32("driver_cardboardxr_hmd", "displayHeight", &err);
        if (err == vr::VRSettingsError_None && h >= 480 && h <= 4320) height_ = h;
        float hz = vr::VRSettings()->GetFloat("driver_cardboardxr_hmd", "displayHz", &err);
        if (err == vr::VRSettingsError_None && std::isfinite(hz) && hz >= 30.0f && hz <= 240.0f) refreshHz_ = hz;

        bool enableVideo = vr::VRSettings()->GetBool("driver_cardboardxr_hmd", "enableVideoStream", &err);
        if (err == vr::VRSettingsError_None) enableVideo_ = enableVideo;
        int32_t vport = vr::VRSettings()->GetInt32("driver_cardboardxr_hmd", "videoPort", &err);
        if (err == vr::VRSettingsError_None && vport >= 1024 && vport <= 65535) videoPort_ = static_cast<uint16_t>(vport);
        int32_t vbps = vr::VRSettings()->GetInt32("driver_cardboardxr_hmd", "videoBitrateMbps", &err);
        if (err == vr::VRSettingsError_None && vbps >= 2 && vbps <= 100) bitrateMbps_ = vbps;

        auto props = vr::VRProperties()->TrackedDeviceToPropertyContainer(id_);
        vr::VRProperties()->SetStringProperty(props, vr::Prop_ModelNumber_String, "CardboardXR-6DoF");
        vr::VRProperties()->SetStringProperty(props, vr::Prop_SerialNumber_String, "CBXR-HMD-0001");
        vr::VRProperties()->SetStringProperty(props, vr::Prop_RenderModelName_String, "generic_hmd");
        vr::VRProperties()->SetFloatProperty(props, vr::Prop_UserIpdMeters_Float, 0.063f);
        vr::VRProperties()->SetFloatProperty(props, vr::Prop_UserHeadToEyeDepthMeters_Float, 0.0f);
        vr::VRProperties()->SetFloatProperty(props, vr::Prop_DisplayFrequency_Float, refreshHz_);
        vr::VRProperties()->SetFloatProperty(props, vr::Prop_SecondsFromVsyncToPhotons_Float, 0.011f);
        vr::VRProperties()->SetUint64Property(props, vr::Prop_CurrentUniverseId_Uint64, 2);
        vr::VRProperties()->SetBoolProperty(props, vr::Prop_IsOnDesktop_Bool, false);
        vr::VRProperties()->SetBoolProperty(props, vr::Prop_HasDriverDirectModeComponent_Bool, false);
        vr::VRProperties()->SetBoolProperty(props, vr::Prop_ContainsProximitySensor_Bool, false);

        if (enableVideo_) {
            bool ok = videoStreamer_.Init(width_, height_, static_cast<int>(std::lround(refreshHz_)), bitrateMbps_, videoPort_);
            char msg[160];
            std::snprintf(msg, sizeof(msg), "[CardboardXR] VideoStreamer(%dx%d@%.0fHz, %dMbps, port=%u): %s\n",
                          width_, height_, refreshHz_, bitrateMbps_, videoPort_, ok ? "READY" : "FAILED");
            vr::VRDriverLog()->Log(msg);
        }

#if defined(_WIN32)
        timeBeginPeriod(1);
#endif
        nextVsync_ = std::chrono::steady_clock::now();
        lastVsyncNs_.store(std::chrono::duration_cast<std::chrono::nanoseconds>(nextVsync_.time_since_epoch()).count());
        if (targets_) targets_->hmdId.store(id_);
        vr::VRDriverLog()->Log("[CardboardXR] HMD activated!\n");
        return vr::VRInitError_None;
    }

    void Deactivate() override {
        videoStreamer_.Shutdown();
#if defined(_WIN32)
        timeEndPeriod(1);
#endif
        if (targets_) targets_->hmdId.store(vr::k_unTrackedDeviceIndexInvalid);
        id_ = vr::k_unTrackedDeviceIndexInvalid;
    }
    void EnterStandby() override {}

    void* GetComponent(const char* pchComponentNameAndVersion) override {
        if (std::strcmp(pchComponentNameAndVersion, vr::IVRDisplayComponent_Version) == 0)
            return static_cast<vr::IVRDisplayComponent*>(this);
        if (enableVideo_ && std::strcmp(pchComponentNameAndVersion, vr::IVRVirtualDisplay_Version) == 0)
            return static_cast<vr::IVRVirtualDisplay*>(this);
        return nullptr;
    }

    void DebugRequest(const char*, char* pchResponseBuffer, uint32_t unResponseBufferSize) override {
        if (unResponseBufferSize > 0) pchResponseBuffer[0] = '\0';
    }

    vr::DriverPose_t GetPose() override {
        vr::DriverPose_t pose{};
        pose.poseIsValid = true;
        pose.result = vr::TrackingResult_Running_OK;
        pose.deviceIsConnected = true;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.vecPosition[1] = 1.6;
        return pose;
    }

    // IVRDisplayComponent
    void GetWindowBounds(int32_t* pnX, int32_t* pnY, uint32_t* pnWidth, uint32_t* pnHeight) override {
        *pnX = 0; *pnY = 0; *pnWidth = static_cast<uint32_t>(width_); *pnHeight = static_cast<uint32_t>(height_);
    }
    bool IsDisplayOnDesktop() override { return !enableVideo_; }
    bool IsDisplayRealDisplay() override { return false; }
    void GetRecommendedRenderTargetSize(uint32_t* pnWidth, uint32_t* pnHeight) override {
        *pnWidth = static_cast<uint32_t>(width_ / 2); *pnHeight = static_cast<uint32_t>(height_);
    }
    void GetEyeOutputViewport(vr::EVREye eEye, uint32_t* pnX, uint32_t* pnY, uint32_t* pnWidth, uint32_t* pnHeight) override {
        *pnY = 0; *pnWidth = static_cast<uint32_t>(width_ / 2); *pnHeight = static_cast<uint32_t>(height_);
        *pnX = (eEye == vr::Eye_Left) ? 0 : static_cast<uint32_t>(width_ / 2);
    }
    void GetProjectionRaw(vr::EVREye, float* pfLeft, float* pfRight, float* pfTop, float* pfBottom) override {
        *pfLeft = -1.0f; *pfRight = 1.0f; *pfTop = -1.0f; *pfBottom = 1.0f;
    }
    vr::DistortionCoordinates_t ComputeDistortion(vr::EVREye, float fU, float fV) override {
        return { { fU, fV }, { fU, fV }, { fU, fV } };
    }
    bool ComputeInverseDistortion(vr::HmdVector2_t* pResult, vr::EVREye, uint32_t, float fU, float fV) override {
        if (pResult) { pResult->v[0] = fU; pResult->v[1] = fV; }
        return true;
    }

    // IVRVirtualDisplay
    void Present(const vr::PresentInfo_t* pPresentInfo, uint32_t unPresentInfoSize) override {
        if (!pPresentInfo || unPresentInfoSize < sizeof(vr::PresentInfo_t)) return;
        lastVsyncNs_.store(std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count());
        ++frameCounter_;
        if (enableVideo_ && targets_) {
            uint32_t phoneIp = targets_->phoneIpv4.load();
            if (phoneIp != 0 && pPresentInfo->backbufferTextureHandle != 0) {
                videoStreamer_.PresentTexture(pPresentInfo->backbufferTextureHandle, phoneIp);
            }
        }
    }

    void WaitForPresent() override {
        auto frameDur = std::chrono::microseconds(static_cast<long long>(1000000.0 / refreshHz_));
        auto now = std::chrono::steady_clock::now();
        nextVsync_ += frameDur;
        if (nextVsync_ < now - frameDur * 2) nextVsync_ = now + frameDur;
        if (nextVsync_ > now) std::this_thread::sleep_until(nextVsync_);
    }

    bool GetTimeSinceLastVsync(float* pfSecondsSinceLastVsync, uint64_t* pulFrameCounter) override {
        auto nowNs = std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
        if (pfSecondsSinceLastVsync) {
            *pfSecondsSinceLastVsync = static_cast<float>(std::max<int64_t>(0, nowNs - lastVsyncNs_.load())) * 1e-9f;
        }
        if (pulFrameCounter) {
            *pulFrameCounter = frameCounter_.load();
        }
        return true;
    }

private:
    cardboardxr::DriverTargets* targets_;
    vr::TrackedDeviceIndex_t id_ = vr::k_unTrackedDeviceIndexInvalid;
    int32_t width_ = 1280;
    int32_t height_ = 720;
    float refreshHz_ = 60.0f;
    bool enableVideo_ = true;
    uint16_t videoPort_ = cardboardxr::kDefaultVideoPort;
    int32_t bitrateMbps_ = 6;
    cardboardxr::VideoStreamer videoStreamer_;
    std::chrono::steady_clock::time_point nextVsync_{}; 
    std::atomic<int64_t> lastVsyncNs_{ 0 };
    std::atomic<uint64_t> frameCounter_{ 0 };
};

class CardboardHandController final : public vr::ITrackedDeviceServerDriver {
public:
    CardboardHandController(bool isRight, cardboardxr::DriverTargets* targets)
        : isRight_(isRight), targets_(targets) {}

    vr::EVRInitError Activate(uint32_t unObjectId) override {
        id_ = unObjectId;
        auto props = vr::VRProperties()->TrackedDeviceToPropertyContainer(id_);
        vr::VRProperties()->SetStringProperty(props, vr::Prop_ModelNumber_String, "CardboardXR-Hand");
        vr::VRProperties()->SetStringProperty(props, vr::Prop_SerialNumber_String,
            isRight_ ? "CBXR-HAND-R" : "CBXR-HAND-L");
        vr::VRProperties()->SetStringProperty(props, vr::Prop_RenderModelName_String, "vr_controller_vive_1_5");
        vr::VRProperties()->SetStringProperty(props, vr::Prop_ControllerType_String, "knuckles");
        vr::VRProperties()->SetInt32Property(props, vr::Prop_ControllerRoleHint_Int32,
            isRight_ ? vr::TrackedControllerRole_RightHand : vr::TrackedControllerRole_LeftHand);
        vr::VRProperties()->SetStringProperty(props, vr::Prop_InputProfilePath_String,
            "{indexcontroller}/input/index_controller_profile.json");

        vr::VRDriverInput()->CreateScalarComponent(props, "/input/trigger/value", &triggerValue_,
            vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
        vr::VRDriverInput()->CreateBooleanComponent(props, "/input/trigger/click", &triggerClick_);
        vr::VRDriverInput()->CreateScalarComponent(props, "/input/grip/value", &gripValue_,
            vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
        vr::VRDriverInput()->CreateScalarComponent(props, "/input/grip/force", &gripForce_,
            vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
        vr::VRDriverInput()->CreateBooleanComponent(props, "/input/grip/touch", &gripTouch_);
        vr::VRDriverInput()->CreateScalarComponent(props, "/input/thumbstick/x", &thumbX_,
            vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedTwoSided);
        vr::VRDriverInput()->CreateScalarComponent(props, "/input/thumbstick/y", &thumbY_,
            vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedTwoSided);
        vr::VRDriverInput()->CreateBooleanComponent(props, "/input/a/click", &aClick_);
        vr::VRDriverInput()->CreateBooleanComponent(props, "/input/b/click", &bClick_);

        vr::VRDriverInput()->UpdateScalarComponent(triggerValue_, 0.0f, 0.0);
        vr::VRDriverInput()->UpdateBooleanComponent(triggerClick_, false, 0.0);
        vr::VRDriverInput()->UpdateScalarComponent(gripValue_, 0.0f, 0.0);
        vr::VRDriverInput()->UpdateScalarComponent(gripForce_, 0.0f, 0.0);
        vr::VRDriverInput()->UpdateBooleanComponent(gripTouch_, false, 0.0);
        vr::VRDriverInput()->UpdateScalarComponent(thumbX_, 0.0f, 0.0);
        vr::VRDriverInput()->UpdateScalarComponent(thumbY_, 0.0f, 0.0);
        vr::VRDriverInput()->UpdateBooleanComponent(aClick_, false, 0.0);
        vr::VRDriverInput()->UpdateBooleanComponent(bClick_, false, 0.0);

        vr::VRDriverInput()->CreateSkeletonComponent(
            props,
            isRight_ ? "/input/skeleton/right" : "/input/skeleton/left",
            isRight_ ? "/skeleton/hand/right" : "/skeleton/hand/left",
            "/pose/raw",
            vr::VRSkeletalTracking_Full,
            nullptr, 0,
            &skeleton_);

        if (targets_) {
            if (isRight_) {
                targets_->rightCtrlId.store(id_);
                targets_->rightTriggerValue.store(triggerValue_);
                targets_->rightTriggerClick.store(triggerClick_);
                targets_->rightSkeleton.store(skeleton_);
            } else {
                targets_->leftCtrlId.store(id_);
                targets_->leftTriggerValue.store(triggerValue_);
                targets_->leftTriggerClick.store(triggerClick_);
                targets_->leftSkeleton.store(skeleton_);
            }
        }
        return vr::VRInitError_None;
    }

    void Deactivate() override {
        if (targets_) {
            if (isRight_) {
                targets_->rightCtrlId.store(vr::k_unTrackedDeviceIndexInvalid);
                targets_->rightTriggerValue.store(vr::k_ulInvalidInputComponentHandle);
                targets_->rightTriggerClick.store(vr::k_ulInvalidInputComponentHandle);
                targets_->rightSkeleton.store(vr::k_ulInvalidInputComponentHandle);
            } else {
                targets_->leftCtrlId.store(vr::k_unTrackedDeviceIndexInvalid);
                targets_->leftTriggerValue.store(vr::k_ulInvalidInputComponentHandle);
                targets_->leftTriggerClick.store(vr::k_ulInvalidInputComponentHandle);
                targets_->leftSkeleton.store(vr::k_ulInvalidInputComponentHandle);
            }
        }
        id_ = vr::k_unTrackedDeviceIndexInvalid;
    }
    void EnterStandby() override {}
    void* GetComponent(const char*) override { return nullptr; }
    void DebugRequest(const char*, char* pchResponseBuffer, uint32_t unResponseBufferSize) override {
        if (unResponseBufferSize > 0) pchResponseBuffer[0] = '\0';
    }

    vr::DriverPose_t GetPose() override {
        vr::DriverPose_t pose{};
        pose.deviceIsConnected = true;
        pose.poseIsValid = false;
        pose.result = vr::TrackingResult_Calibrating_OutOfRange;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        return pose;
    }

private:
    bool isRight_;
    cardboardxr::DriverTargets* targets_;
    vr::TrackedDeviceIndex_t id_ = vr::k_unTrackedDeviceIndexInvalid;
    vr::VRInputComponentHandle_t triggerValue_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t triggerClick_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t gripValue_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t gripForce_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t gripTouch_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t thumbX_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t thumbY_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t aClick_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t bClick_ = vr::k_ulInvalidInputComponentHandle;
    vr::VRInputComponentHandle_t skeleton_ = vr::k_ulInvalidInputComponentHandle;
};

class CardboardServerProvider final : public vr::IServerTrackedDeviceProvider {
public:
    vr::EVRInitError Init(vr::IVRDriverContext* pDriverContext) override {
        VR_INIT_SERVER_DRIVER_CONTEXT(pDriverContext);

        hmd_ = std::make_unique<CardboardHmdDevice>(&targets_);
        leftHand_ = std::make_unique<CardboardHandController>(false, &targets_);
        rightHand_ = std::make_unique<CardboardHandController>(true, &targets_);

        if (!vr::VRServerDriverHost()->TrackedDeviceAdded("CBXR-HMD-0001", vr::TrackedDeviceClass_HMD, hmd_.get()) ||
            !vr::VRServerDriverHost()->TrackedDeviceAdded("CBXR-HAND-L", vr::TrackedDeviceClass_Controller, leftHand_.get()) ||
            !vr::VRServerDriverHost()->TrackedDeviceAdded("CBXR-HAND-R", vr::TrackedDeviceClass_Controller, rightHand_.get())) {
            vr::VRDriverLog()->Log("[CardboardXR] TrackedDeviceAdded failed\n");
            return vr::VRInitError_Driver_Failed;
        }

        vr::EVRSettingsError perr = vr::VRSettingsError_None;
        int32_t posePort = vr::VRSettings()->GetInt32("driver_cardboardxr_hmd", "posePort", &perr);
        uint16_t activePosePort = (perr == vr::VRSettingsError_None && posePort >= 1024 && posePort <= 65535)
            ? static_cast<uint16_t>(posePort) : 9946;
        if (!receiver_.Start(activePosePort, &targets_)) {
            vr::VRDriverLog()->Log("[CardboardXR] UdpPoseReceiver::Start failed\n");
            return vr::VRInitError_Driver_Failed;
        }
        return vr::VRInitError_None;
    }

    void Cleanup() override {
        receiver_.Stop();
        hmd_.reset();
        leftHand_.reset();
        rightHand_.reset();
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
    }

    const char* const* GetInterfaceVersions() override { return vr::k_InterfaceVersions; }
    void RunFrame() override {}
    bool ShouldBlockStandbyMode() override { return false; }
    void EnterStandby() override {}
    void LeaveStandby() override {}

private:
    cardboardxr::DriverTargets targets_{};
    std::unique_ptr<CardboardHmdDevice> hmd_;
    std::unique_ptr<CardboardHandController> leftHand_;
    std::unique_ptr<CardboardHandController> rightHand_;
    cardboardxr::UdpPoseReceiver receiver_;
};

CardboardServerProvider g_provider;

} // namespace

#if defined(_WIN32)
#define HMD_DLL_EXPORT extern "C" __declspec(dllexport)
#else
#define HMD_DLL_EXPORT extern "C" __attribute__((visibility("default")))
#endif

HMD_DLL_EXPORT void* HmdDriverFactory(const char* pInterfaceName, int* pReturnCode) {
    if (std::strcmp(pInterfaceName, vr::IServerTrackedDeviceProvider_Version) == 0)
        return &g_provider;
    if (pReturnCode)
        *pReturnCode = vr::VRInitError_Init_InterfaceNotFound;
    return nullptr;
}
