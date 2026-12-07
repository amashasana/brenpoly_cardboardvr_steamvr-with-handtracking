#pragma once
#include "CardboardXrPackets.h"
#if defined(_WIN32)
#include <winsock2.h>
#include <ws2tcpip.h>
#pragma comment(lib, "ws2_32.lib")
#else
#include <arpa/inet.h>
#include <netinet/in.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <unistd.h>
#endif
#include <atomic>
#include <chrono>
#include <cstdio>
#include <string>
#include <thread>

namespace cardboardxr {

#if defined(_WIN32)
using SocketHandle = SOCKET;
constexpr SocketHandle kInvalidSocket = INVALID_SOCKET;
#else
using SocketHandle = int;
constexpr SocketHandle kInvalidSocket = -1;
#endif

struct DriverTargets {
    std::atomic<vr::TrackedDeviceIndex_t> hmdId{ vr::k_unTrackedDeviceIndexInvalid };
    std::atomic<vr::TrackedDeviceIndex_t> leftCtrlId{ vr::k_unTrackedDeviceIndexInvalid };
    std::atomic<vr::TrackedDeviceIndex_t> rightCtrlId{ vr::k_unTrackedDeviceIndexInvalid };
    std::atomic<vr::VRInputComponentHandle_t> leftTriggerValue{ vr::k_ulInvalidInputComponentHandle };
    std::atomic<vr::VRInputComponentHandle_t> leftTriggerClick{ vr::k_ulInvalidInputComponentHandle };
    std::atomic<vr::VRInputComponentHandle_t> rightTriggerValue{ vr::k_ulInvalidInputComponentHandle };
    std::atomic<vr::VRInputComponentHandle_t> rightTriggerClick{ vr::k_ulInvalidInputComponentHandle };
    std::atomic<vr::VRInputComponentHandle_t> leftSkeleton{ vr::k_ulInvalidInputComponentHandle };
    std::atomic<vr::VRInputComponentHandle_t> rightSkeleton{ vr::k_ulInvalidInputComponentHandle };
    std::atomic<uint32_t> phoneIpv4{ 0 };
};

class UdpPoseReceiver {
public:
    bool Start(uint16_t port, DriverTargets* targets) {
        if (running_.load()) return true;
        targets_ = targets;
        LoadSettings();

#if defined(_WIN32)
        WSADATA wsa{};
        if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) {
            vr::VRDriverLog()->Log("[CardboardXR] WSAStartup failed\n");
            return false;
        }
#endif

        sock_ = socket(AF_INET6, SOCK_DGRAM, IPPROTO_UDP);
        if (sock_ != kInvalidSocket) {
            int v6only = 0;
            setsockopt(sock_, IPPROTO_IPV6, IPV6_V6ONLY, reinterpret_cast<const char*>(&v6only), sizeof(v6only));
        }
        if (sock_ == kInvalidSocket) {
            vr::VRDriverLog()->Log("[CardboardXR] socket() failed\n");
#if defined(_WIN32)
            WSACleanup();
#endif
            return false;
        }

        sockaddr_in6 addr{};
        addr.sin6_family = AF_INET6;
        addr.sin6_addr = in6addr_any;
        addr.sin6_port = htons(port);
        if (bind(sock_, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0) {
            char msg[128];
            std::snprintf(msg, sizeof(msg), "[CardboardXR] bind(%u) FAILED\n", port);
            vr::VRDriverLog()->Log(msg);
            CloseSocket(sock_);
            sock_ = kInvalidSocket;
#if defined(_WIN32)
            WSACleanup();
#endif
            return false;
        }

#if defined(_WIN32)
        DWORD timeoutMs = 200;
        setsockopt(sock_, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&timeoutMs), sizeof(timeoutMs));
#else
        timeval tv{};
        tv.tv_sec = 0;
        tv.tv_usec = 200000;
        setsockopt(sock_, SOL_SOCKET, SO_RCVTIMEO, &tv, sizeof(tv));
#endif
        char listenMsg[96]; std::snprintf(listenMsg, sizeof(listenMsg), "[CardboardXR] Listening on UDP %u\n", port); vr::VRDriverLog()->Log(listenMsg);

        running_.store(true);
        thread_ = std::thread(&UdpPoseReceiver::Loop, this);
        return true;
    }

    void Stop() {
        running_.store(false);
        if (sock_ != kInvalidSocket) {
#if defined(_WIN32)
            shutdown(sock_, SD_BOTH);
#else
            shutdown(sock_, SHUT_RDWR);
#endif
        }
        if (thread_.joinable()) thread_.join();
        if (sock_ != kInvalidSocket) {
            CloseSocket(sock_);
            sock_ = kInvalidSocket;
        }
#if defined(_WIN32)
        WSACleanup();
#endif
    }

private:
    static void CloseSocket(SocketHandle s) {
#if defined(_WIN32)
        closesocket(s);
#else
        close(s);
#endif
    }

    void LoadSettings() {
        vr::EVRSettingsError err = vr::VRSettingsError_None;
        bool flip = vr::VRSettings()->GetBool("driver_cardboardxr_hmd", "flipHandedness", &err);
        flipHandedness_ = (err == vr::VRSettingsError_None) ? flip : false;

        auto readFloat = [](const char* key, float fallback) {
            vr::EVRSettingsError e = vr::VRSettingsError_None;
            float v = vr::VRSettings()->GetFloat("driver_cardboardxr_hmd", key, &e);
            return (e == vr::VRSettingsError_None && std::isfinite(v)) ? std::clamp(v, -180.0f, 180.0f) : fallback;
        };
        defaultPitchDeg_ = readFloat("handPitchDeg", kDefaultHandPitchDeg);
        defaultYawDeg_ = readFloat("handYawDeg", kDefaultHandYawDeg);
        defaultRollDeg_ = readFloat("handRollDeg", kDefaultHandRollDeg);

        char ipBuf[64]{};
        vr::EVRSettingsError ipErr = vr::VRSettingsError_None;
        vr::VRSettings()->GetString("driver_cardboardxr_hmd", "allowedSenderIp", ipBuf, sizeof(ipBuf), &ipErr);
        hasAllowedIp_ = false;
        if (ipErr == vr::VRSettingsError_None && ipBuf[0] != '\0') {
            in_addr parsed{};
            if (inet_pton(AF_INET, ipBuf, &parsed) == 1) {
                allowedIpAddr_ = parsed.s_addr;
                hasAllowedIp_ = true;
            } else {
                vr::VRDriverLog()->Log("[CardboardXR] WARNING: Invalid allowedSenderIp; IP filter disabled.\n");
            }
        }

        char msg[192];
        std::snprintf(msg, sizeof(msg), "[CardboardXR] Settings: flip=%d, preset=%.1f %.1f %.1f, ipFilter=%d\n",
                      flipHandedness_ ? 1 : 0, defaultPitchDeg_, defaultYawDeg_, defaultRollDeg_, hasAllowedIp_ ? 1 : 0);
        vr::VRDriverLog()->Log(msg);
    }

    void Loop() {
        uint8_t buf[1024];
        bool loggedHead = false;
        bool loggedHand = false;
        auto lastPoseTime = std::chrono::steady_clock::now();
        while (running_.load()) {
            sockaddr_storage sender{};
#if defined(_WIN32)
            int senderLen = sizeof(sender);
#else
            socklen_t senderLen = sizeof(sender);
#endif
            int bytes = static_cast<int>(recvfrom(sock_, reinterpret_cast<char*>(buf), sizeof(buf), 0,
                                                  reinterpret_cast<sockaddr*>(&sender), &senderLen));
            auto nowRx = std::chrono::steady_clock::now();
            if (bytes <= 0) {
                if (targets_ && std::chrono::duration<double>(nowRx - lastPoseTime).count() > 3.0) {
                    targets_->phoneIpv4.store(0);
                }
                continue;
            }
            uint32_t senderV4 = 0;
            if (sender.ss_family == AF_INET) {
                senderV4 = reinterpret_cast<sockaddr_in*>(&sender)->sin_addr.s_addr;
            } else if (sender.ss_family == AF_INET6) {
                const auto& in6 = reinterpret_cast<sockaddr_in6*>(&sender)->sin6_addr;
                if (IN6_IS_ADDR_V4MAPPED(&in6)) {
                    std::memcpy(&senderV4, in6.s6_addr + 12, 4);
                }
            }
            if (hasAllowedIp_ && senderV4 != allowedIpAddr_) {
                continue;
            }
            lastPoseTime = nowRx;
            if (targets_ && senderV4 != 0) {
                targets_->phoneIpv4.store(senderV4);
            }

            if (bytes == sizeof(PcVrRawPose)) {
                if (!loggedHead) {
                    loggedHead = true;
                    vr::VRDriverLog()->Log("[CardboardXR] First 28B raw head packet received!\n");
                }
                PcVrRawPose p{};
                std::memcpy(&p, buf, sizeof(p));
                EmitHmd(p);
            } else if (bytes == sizeof(PcVrFramedPose)) {
                PcVrFramedPose f{};
                std::memcpy(&f, buf, sizeof(f));
                if (f.magic != kMagic || f.version != kProtocolVersion || f.type != kPacketHeadPose) continue;
                if (!loggedHead) {
                    loggedHead = true;
                    vr::VRDriverLog()->Log("[CardboardXR] First 40B framed head packet received!\n");
                }
                if (!headSeq_.Accept(f.sequence)) continue;
                EmitHmd(f.pose);
            } else if (bytes == sizeof(PcVrHandPose)) {
                PcVrHandPose h{};
                std::memcpy(&h, buf, sizeof(h));
                if (h.magic != kMagic || h.version != kProtocolVersion || h.type != kPacketHandPose ||
                    h.jointCount != kHandJointCount) {
                    continue;
                }
                if (!loggedHand) {
                    loggedHand = true;
                    vr::VRDriverLog()->Log("[CardboardXR] First 276B hand packet received!\n");
                }
                EmitHand(h);
            }
        }
    }

    void EmitHmd(const PcVrRawPose& p) {
        if (!targets_) return;
        auto hmdId = targets_->hmdId.load();
        if (hmdId == vr::k_unTrackedDeviceIndexInvalid) return;
        if (!IsValidHeadPose(p)) return;

        vr::DriverPose_t pose{};
        pose.poseTimeOffset = -0.011;
        pose.poseIsValid = true;
        pose.result = vr::TrackingResult_Running_OK;
        pose.deviceIsConnected = true;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.vecPosition[0] = p.px;
        pose.vecPosition[1] = p.py;
        pose.vecPosition[2] = p.pz;
        pose.qRotation = PacketsQuatNormalize({ p.qw, p.qx, p.qy, p.qz });
        vr::VRServerDriverHost()->TrackedDevicePoseUpdated(hmdId, pose, sizeof(pose));
    }

    void EmitHand(const PcVrHandPose& h) {
        if (!targets_) return;
        bool isRight = (h.isRightHand != 0);
        if (flipHandedness_) isRight = !isRight;
        const int idx = isRight ? 1 : 0;

        if (!handSeq_[idx].Accept(h.sequence)) return;

        const auto ctrlId = isRight ? targets_->rightCtrlId.load() : targets_->leftCtrlId.load();
        if (ctrlId == vr::k_unTrackedDeviceIndexInvalid) return;

        vr::DriverPose_t pose{};
        pose.poseTimeOffset = -0.011;
        pose.deviceIsConnected = true;
        pose.poseIsValid = (h.isTracked != 0) &&
            IsFinite(h.joints[0][0]) && IsFinite(h.joints[0][1]) && IsFinite(h.joints[0][2]) &&
            std::abs(h.joints[0][0]) <= kMaxPlayspaceMeters &&
            std::abs(h.joints[0][1]) <= kMaxPlayspaceMeters &&
            std::abs(h.joints[0][2]) <= kMaxPlayspaceMeters;
        pose.result = pose.poseIsValid ? vr::TrackingResult_Running_OK : vr::TrackingResult_Calibrating_OutOfRange;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        if (pose.poseIsValid) {
            pose.vecPosition[0] = h.joints[0][0];
            pose.vecPosition[1] = h.joints[0][1];
            pose.vecPosition[2] = h.joints[0][2];
            pose.qRotation = MakePalmOrientation(h.joints, isRight, &palmStates_[idx],
                                                 defaultPitchDeg_, defaultYawDeg_, defaultRollDeg_, &calCache_);
        }
        vr::VRServerDriverHost()->TrackedDevicePoseUpdated(ctrlId, pose, sizeof(pose));

        float trigger = 0.0f;
        ComputePinchHysteresis(pose.poseIsValid, h.pinchRatio, pinchLatched_[idx], trigger);
        auto valHandle = isRight ? targets_->rightTriggerValue.load() : targets_->leftTriggerValue.load();
        auto clkHandle = isRight ? targets_->rightTriggerClick.load() : targets_->leftTriggerClick.load();
        if (valHandle != vr::k_ulInvalidInputComponentHandle)
            vr::VRDriverInput()->UpdateScalarComponent(valHandle, trigger, 0.0);
        if (clkHandle != vr::k_ulInvalidInputComponentHandle)
            vr::VRDriverInput()->UpdateBooleanComponent(clkHandle, pinchLatched_[idx], 0.0);

        auto skelHandle = isRight ? targets_->rightSkeleton.load() : targets_->leftSkeleton.load();
        if (skelHandle != vr::k_ulInvalidInputComponentHandle && pose.poseIsValid) {
            vr::VRBoneTransform_t bones[31]{};
            BuildOpenVrHandSkeleton(h.joints, isRight, bones, &skelSmoothers_[idx]);
            vr::VRDriverInput()->UpdateSkeletonComponent(skelHandle, vr::VRSkeletalMotionRange_WithoutController, bones, 31);
            vr::VRDriverInput()->UpdateSkeletonComponent(skelHandle, vr::VRSkeletalMotionRange_WithController, bones, 31);
        }
    }

    DriverTargets* targets_ = nullptr;
    SocketHandle sock_ = kInvalidSocket;
    std::atomic<bool> running_{ false };
    std::thread thread_;

    bool flipHandedness_ = false;
    float defaultPitchDeg_ = kDefaultHandPitchDeg;
    float defaultYawDeg_ = kDefaultHandYawDeg;
    float defaultRollDeg_ = kDefaultHandRollDeg;
    bool hasAllowedIp_ = false;
    uint32_t allowedIpAddr_ = 0;

    SequenceTracker headSeq_{};
    SequenceTracker handSeq_[2]{};
    PalmOrientationState palmStates_[2]{};
    HandSkeletonSmoother skelSmoothers_[2]{};
    HandCalibrationCache calCache_{};
    bool pinchLatched_[2]{ false, false };
};

} // namespace cardboardxr
