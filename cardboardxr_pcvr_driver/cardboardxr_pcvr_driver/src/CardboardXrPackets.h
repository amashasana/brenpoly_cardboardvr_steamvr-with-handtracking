#pragma once
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <openvr_driver.h>

namespace cardboardxr {

constexpr uint32_t kMagic = 0x50435652; // "PCVR"
constexpr uint16_t kProtocolVersion = 1;
constexpr uint16_t kPacketHeadPose = 1;
constexpr uint16_t kPacketHandPose = 2;
constexpr uint16_t kHandJointCount = 21;

constexpr float kDefaultHandPitchDeg = 10.0f;
constexpr float kDefaultHandYawDeg = 0.0f;
constexpr float kDefaultHandRollDeg = 0.0f;
constexpr float kMaxPlayspaceMeters = 50.0f;

#pragma pack(push, 1)
struct PcVrRawPose {
    float px, py, pz;
    float qx, qy, qz, qw;
};

struct PcVrFramedPose {
    uint32_t magic;
    uint16_t version;
    uint16_t type;
    uint32_t sequence;
    PcVrRawPose pose;
};

struct PcVrHandPose {
    uint32_t magic;
    uint16_t version;
    uint16_t type;
    uint32_t sequence;
    uint8_t isTracked;
    uint8_t isRightHand;
    uint16_t jointCount;
    float pinchDistance;
    float pinchRatio;
    float joints[21][3]; // OpenVR right-handed (x, y, z)
};
#pragma pack(pop)

static_assert(sizeof(PcVrRawPose) == 28, "PcVrRawPose must be 28 bytes");
static_assert(sizeof(PcVrFramedPose) == 40, "PcVrFramedPose must be 40 bytes");
static_assert(sizeof(PcVrHandPose) == 276, "PcVrHandPose must be 276 bytes");

inline bool IsFinite(float v) {
    return std::isfinite(v);
}

inline bool IsValidHeadPose(const PcVrRawPose& p) {
    if (!IsFinite(p.px) || !IsFinite(p.py) || !IsFinite(p.pz) ||
        !IsFinite(p.qx) || !IsFinite(p.qy) || !IsFinite(p.qz) || !IsFinite(p.qw)) {
        return false;
    }
    return std::abs(p.px) <= kMaxPlayspaceMeters &&
           std::abs(p.py) <= kMaxPlayspaceMeters &&
           std::abs(p.pz) <= kMaxPlayspaceMeters;
}

inline vr::HmdQuaternion_t PacketsQuatMul(const vr::HmdQuaternion_t& a, const vr::HmdQuaternion_t& b) {
    return {
        a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z,
        a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
        a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
        a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w
    };
}

inline vr::HmdQuaternion_t PacketsQuatNormalize(const vr::HmdQuaternion_t& q) {
    if (!std::isfinite(q.w) || !std::isfinite(q.x) || !std::isfinite(q.y) || !std::isfinite(q.z)) {
        return { 1.0, 0.0, 0.0, 0.0 };
    }
    double mag = std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
    if (mag < 1e-9) return { 1.0, 0.0, 0.0, 0.0 };
    double inv = 1.0 / mag;
    return { q.w * inv, q.x * inv, q.y * inv, q.z * inv };
}

inline vr::HmdQuaternion_t PacketsQuatSlerp(vr::HmdQuaternion_t a, vr::HmdQuaternion_t b, double t) {
    t = std::clamp(t, 0.0, 1.0);
    double dot = a.w * b.w + a.x * b.x + a.y * b.y + a.z * b.z;
    if (dot < 0.0) {
        b.w = -b.w; b.x = -b.x; b.y = -b.y; b.z = -b.z;
        dot = -dot;
    }
    if (dot > 0.9995) {
        return PacketsQuatNormalize({
            a.w + t * (b.w - a.w),
            a.x + t * (b.x - a.x),
            a.y + t * (b.y - a.y),
            a.z + t * (b.z - a.z)
        });
    }
    double theta0 = std::acos(std::clamp(dot, -1.0, 1.0));
    double theta = theta0 * t;
    double sinTheta = std::sin(theta);
    double sinTheta0 = std::sin(theta0);
    if (std::abs(sinTheta0) < 1e-9) return PacketsQuatNormalize(b);
    double s0 = std::cos(theta) - dot * sinTheta / sinTheta0;
    double s1 = sinTheta / sinTheta0;
    return PacketsQuatNormalize({
        s0 * a.w + s1 * b.w,
        s0 * a.x + s1 * b.x,
        s0 * a.y + s1 * b.y,
        s0 * a.z + s1 * b.z
    });
}

inline vr::HmdQuaternion_t PacketsEulerDegToQuat(float pitchDeg, float yawDeg, float rollDeg) {
    constexpr double kDegToRad = 3.14159265358979323846 / 180.0;
    double hp = pitchDeg * kDegToRad * 0.5;
    double hy = yawDeg * kDegToRad * 0.5;
    double hr = rollDeg * kDegToRad * 0.5;
    double cp = std::cos(hp), sp = std::sin(hp);
    double cy = std::cos(hy), sy = std::sin(hy);
    double cr = std::cos(hr), sr = std::sin(hr);
    vr::HmdQuaternion_t qx{ cp, sp, 0.0, 0.0 };
    vr::HmdQuaternion_t qy{ cy, 0.0, sy, 0.0 };
    vr::HmdQuaternion_t qz{ cr, 0.0, 0.0, sr };
    return PacketsQuatNormalize(PacketsQuatMul(qy, PacketsQuatMul(qx, qz)));
}

inline double OneEuroAlpha(double cutoffHz, double dt) {
    constexpr double kTwoPi = 6.28318530717958647692;
    double tau = 1.0 / (kTwoPi * std::max(cutoffHz, 0.01));
    return 1.0 / (1.0 + tau / std::max(dt, 1e-4));
}

struct OneEuroQuatFilter {
    bool initialized = false;
    std::chrono::steady_clock::time_point lastTime{};
    vr::HmdQuaternion_t prevRaw{ 1.0, 0.0, 0.0, 0.0 };
    vr::HmdQuaternion_t prevFiltered{ 1.0, 0.0, 0.0, 0.0 };
    double edSpeed = 0.0;

    vr::HmdQuaternion_t Filter(const vr::HmdQuaternion_t& rawIn,
                               std::chrono::steady_clock::time_point now = std::chrono::steady_clock::now()) {
        constexpr double kMinCutoff = 1.2;
        constexpr double kBeta = 0.35;
        constexpr double kDCutoff = 1.0;

        vr::HmdQuaternion_t raw = PacketsQuatNormalize(rawIn);
        if (!initialized) {
            initialized = true;
            lastTime = now;
            prevRaw = raw;
            prevFiltered = raw;
            edSpeed = 0.0;
            return raw;
        }

        double dt = std::chrono::duration<double>(now - lastTime).count();
        lastTime = now;
        if (dt > 0.25) {
            prevRaw = raw;
            prevFiltered = raw;
            edSpeed = 0.0;
            return raw;
        }
        dt = std::clamp(dt, 0.001, 0.25);

        double dot = std::abs(raw.w * prevRaw.w + raw.x * prevRaw.x +
                              raw.y * prevRaw.y + raw.z * prevRaw.z);
        double angle = 2.0 * std::acos(std::clamp(dot, 0.0, 1.0));
        double speed = angle / dt;

        double aD = OneEuroAlpha(kDCutoff, dt);
        edSpeed = edSpeed + aD * (speed - edSpeed);

        double cutoff = kMinCutoff + kBeta * std::abs(edSpeed);
        double a = OneEuroAlpha(cutoff, dt);

        prevRaw = raw;
        prevFiltered = PacketsQuatSlerp(prevFiltered, raw, a);
        return prevFiltered;
    }
};

struct PalmOrientationState {
    bool hasPrev = false;
    std::chrono::steady_clock::time_point lastTime{};
    float prevU[3]{};
    int rejectCount = 0;
    OneEuroQuatFilter quatFilter{};
};

struct HandSkeletonSmoother {
    float curl[15]{};
};

struct HandCalibrationCache {
    bool hasChecked = false;
    std::chrono::steady_clock::time_point lastCheck{};
    float pitch = kDefaultHandPitchDeg;
    float yaw = kDefaultHandYawDeg;
    float roll = kDefaultHandRollDeg;
};

struct SequenceTracker {
    bool initialized = false;
    uint32_t lastSeq = 0;
    std::chrono::steady_clock::time_point lastTime{};

    bool Accept(uint32_t seq, std::chrono::steady_clock::time_point now = std::chrono::steady_clock::now()) {
        if (!initialized || std::chrono::duration<double>(now - lastTime).count() > 1.0) {
            initialized = true;
            lastSeq = seq;
            lastTime = now;
            return true;
        }
        // Accept forward progress, wrap-around, or fresh phone restart (seq < 5)
        if (seq > lastSeq || (lastSeq - seq) > 1000) {
            lastSeq = seq;
            lastTime = now;
            return true;
        }
        return false;
    }
};

inline bool ComputePinchHysteresis(bool isTracked, float pinchRatio, bool& pinchLatched, float& outTrigger) {
    if (!isTracked || !IsFinite(pinchRatio)) {
        pinchLatched = false;
        outTrigger = 0.0f;
        return false;
    }
    if (!pinchLatched && pinchRatio < 0.38f) pinchLatched = true;
    else if (pinchLatched && pinchRatio > 0.55f) pinchLatched = false;
    outTrigger = std::clamp((0.80f - pinchRatio) / (0.80f - 0.35f), 0.0f, 1.0f);
    return true;
}

inline bool ReadCalibrationFile(const char* path, float& pitchDeg, float& yawDeg, float& rollDeg) {
    if (!path || !path[0]) return false;
    FILE* f = nullptr;
#if defined(_WIN32)
    if (fopen_s(&f, path, "r") != 0) f = nullptr;
#else
    f = std::fopen(path, "r");
#endif
    if (f == nullptr) return false;
    bool ok = false;
    char line[128]{};
    if (std::fgets(line, sizeof(line), f) != nullptr) {
        char* p1 = line;
        char* p2 = nullptr;
        float p = std::strtof(p1, &p2);
        if (p2 != p1 && std::isfinite(p)) {
            char* p3 = nullptr;
            float y = std::strtof(p2, &p3);
            if (p3 != p2 && std::isfinite(y)) {
                char* p4 = nullptr;
                float r = std::strtof(p3, &p4);
                if (p4 != p3 && std::isfinite(r)) {
                    pitchDeg = std::clamp(p, -180.0f, 180.0f);
                    yawDeg = std::clamp(y, -180.0f, 180.0f);
                    rollDeg = std::clamp(r, -180.0f, 180.0f);
                    ok = true;
                }
            }
        }
    }
    std::fclose(f);
    return ok;
}

inline void GetLiveHandCalibration(float& pitchDeg, float& yawDeg, float& rollDeg,
                                   float defaultPitch = kDefaultHandPitchDeg,
                                   float defaultYaw = kDefaultHandYawDeg,
                                   float defaultRoll = kDefaultHandRollDeg,
                                   HandCalibrationCache* cache = nullptr) {
    static HandCalibrationCache sCache;
    HandCalibrationCache& c = cache ? *cache : sCache;
    auto now = std::chrono::steady_clock::now();
    if (!c.hasChecked || std::chrono::duration_cast<std::chrono::milliseconds>(now - c.lastCheck).count() >= 500) {
        c.hasChecked = true;
        c.lastCheck = now;
        c.pitch = defaultPitch;
        c.yaw = defaultYaw;
        c.roll = defaultRoll;
        char path[512]{};
        bool hasPath = false;
#if defined(_WIN32)
        char* userProf = nullptr;
        size_t len = 0;
        if (_dupenv_s(&userProf, &len, "USERPROFILE") == 0 && userProf != nullptr) {
            std::snprintf(path, sizeof(path), "%s\\cardboardxr_cal.txt", userProf);
            std::free(userProf);
            hasPath = true;
        }
#else
        if (const char* home = std::getenv("HOME")) {
            std::snprintf(path, sizeof(path), "%s/cardboardxr_cal.txt", home);
            hasPath = true;
        }
#endif
        if (hasPath) {
            ReadCalibrationFile(path, c.pitch, c.yaw, c.roll);
        }
    }
    pitchDeg = c.pitch;
    yawDeg = c.yaw;
    rollDeg = c.roll;
}

// Aligns to Valve's official OpenVR Hand Skeleton bind pose:
//   -Z = fingers forward (wrist -> middle MCP)
//   +Y = pinky MCP -> index MCP (upward; palms face -X for right hand, +X for left hand)
//   +X = Y x Z (right-handed)
// Preserves the 10 0 0 preset and guards against edge-on foreshortening inversions.
inline vr::HmdQuaternion_t MakePalmOrientation(
    const float joints[21][3], bool isRight,
    PalmOrientationState* state = nullptr,
    float defaultPitch = kDefaultHandPitchDeg,
    float defaultYaw = kDefaultHandYawDeg,
    float defaultRoll = kDefaultHandRollDeg,
    HandCalibrationCache* calCache = nullptr,
    std::chrono::steady_clock::time_point now = std::chrono::steady_clock::now()) {
    for (int j : { 0, 5, 9, 17 }) {
        if (!IsFinite(joints[j][0]) || !IsFinite(joints[j][1]) || !IsFinite(joints[j][2])) {
            return { 1.0, 0.0, 0.0, 0.0 };
        }
    }

    float zx = joints[0][0] - joints[9][0];
    float zy = joints[0][1] - joints[9][1];
    float zz = joints[0][2] - joints[9][2];
    float zl = std::sqrt(zx * zx + zy * zy + zz * zz);
    if (zl < 1e-5f) return { 1.0, 0.0, 0.0, 0.0 };
    zx /= zl; zy /= zl; zz /= zl;

    float ux = joints[5][0] - joints[17][0];
    float uy = joints[5][1] - joints[17][1];
    float uz = joints[5][2] - joints[17][2];

    float dotUZ = ux * zx + uy * zy + uz * zz;
    ux -= dotUZ * zx;
    uy -= dotUZ * zy;
    uz -= dotUZ * zz;
    float ul = std::sqrt(ux * ux + uy * uy + uz * uz);

    static PalmOrientationState sStates[2];
    PalmOrientationState& st = state ? *state : sStates[isRight ? 1 : 0];
    if (st.hasPrev && std::chrono::duration<double>(now - st.lastTime).count() > 0.35) {
        st.hasPrev = false;
        st.rejectCount = 0;
    }
    st.lastTime = now;

    if (ul < 0.020f) {
        if (!st.hasPrev) return { 1.0, 0.0, 0.0, 0.0 };
        ux = st.prevU[0]; uy = st.prevU[1]; uz = st.prevU[2];
    } else {
        ux /= ul; uy /= ul; uz /= ul;
        if (st.hasPrev) {
            float align = ux * st.prevU[0] + uy * st.prevU[1] + uz * st.prevU[2];
            if (align < -0.5f && st.rejectCount < 5) {
                st.rejectCount++;
                ux = st.prevU[0]; uy = st.prevU[1]; uz = st.prevU[2];
            } else if (align < -0.5f) {
                // 5 consecutive frames confirmed intentional flip: snap to new vector
                st.rejectCount = 0;
            } else {
                st.rejectCount = 0;
                constexpr float kRollAlpha = 0.20f;
                ux = st.prevU[0] + kRollAlpha * (ux - st.prevU[0]);
                uy = st.prevU[1] + kRollAlpha * (uy - st.prevU[1]);
                uz = st.prevU[2] + kRollAlpha * (uz - st.prevU[2]);
                float sl = std::sqrt(ux * ux + uy * uy + uz * uz);
                if (sl > 1e-5f) { ux /= sl; uy /= sl; uz /= sl; }
            }
        } else {
            st.hasPrev = true;
            st.rejectCount = 0;
        }
    }

    float dotHeld = ux * zx + uy * zy + uz * zz;
    ux -= dotHeld * zx; uy -= dotHeld * zy; uz -= dotHeld * zz;
    float ulFinal = std::sqrt(ux * ux + uy * uy + uz * uz);
    if (ulFinal < 1e-5f) return { 1.0, 0.0, 0.0, 0.0 };
    ux /= ulFinal; uy /= ulFinal; uz /= ulFinal;
    st.prevU[0] = ux; st.prevU[1] = uy; st.prevU[2] = uz;

    float rx = uy * zz - uz * zy;
    float ry = uz * zx - ux * zz;
    float rz = ux * zy - uy * zx;
    float rl = std::sqrt(rx * rx + ry * ry + rz * rz);
    if (rl < 1e-5f) return { 1.0, 0.0, 0.0, 0.0 };
    rx /= rl; ry /= rl; rz /= rl;

    float trace = rx + uy + zz;
    vr::HmdQuaternion_t q{};
    if (trace > 0.0f) {
        float s = std::sqrt(trace + 1.0f) * 2.0f;
        q.w = 0.25f * s;
        q.x = (uz - zy) / s;
        q.y = (zx - rz) / s;
        q.z = (ry - ux) / s;
    } else if (rx > uy && rx > zz) {
        float s = std::sqrt(1.0f + rx - uy - zz) * 2.0f;
        q.w = (uz - zy) / s;
        q.x = 0.25f * s;
        q.y = (ux + ry) / s;
        q.z = (zx + rz) / s;
    } else if (uy > zz) {
        float s = std::sqrt(1.0f + uy - rx - zz) * 2.0f;
        q.w = (zx - rz) / s;
        q.x = (ux + ry) / s;
        q.y = 0.25f * s;
        q.z = (zy + uz) / s;
    } else {
        float s = std::sqrt(1.0f + zz - rx - uy) * 2.0f;
        q.w = (ry - ux) / s;
        q.x = (zx + rz) / s;
        q.y = (zy + uz) / s;
        q.z = 0.25f * s;
    }
    q = PacketsQuatNormalize(q);

    float pitchDeg = defaultPitch, yawDeg = defaultYaw, rollDeg = defaultRoll;
    GetLiveHandCalibration(pitchDeg, yawDeg, rollDeg, defaultPitch, defaultYaw, defaultRoll, calCache);
    if (pitchDeg != 0.0f || yawDeg != 0.0f || rollDeg != 0.0f) {
        q = PacketsQuatNormalize(PacketsQuatMul(q, PacketsEulerDegToQuat(pitchDeg, yawDeg, rollDeg)));
    }
    return st.quatFilter.Filter(q, now);
}

inline float ComputeJointBendRad(const float a[3], const float b[3], const float c[3]) {
    if (!IsFinite(a[0]) || !IsFinite(a[1]) || !IsFinite(a[2]) ||
        !IsFinite(b[0]) || !IsFinite(b[1]) || !IsFinite(b[2]) ||
        !IsFinite(c[0]) || !IsFinite(c[1]) || !IsFinite(c[2])) return 0.0f;
    float v1x = b[0] - a[0], v1y = b[1] - a[1], v1z = b[2] - a[2];
    float v2x = c[0] - b[0], v2y = c[1] - b[1], v2z = c[2] - b[2];
    float l1 = std::sqrt(v1x * v1x + v1y * v1y + v1z * v1z);
    float l2 = std::sqrt(v2x * v2x + v2y * v2y + v2z * v2z);
    if (l1 < 1e-5f || l2 < 1e-5f) return 0.0f;
    float dot = (v1x * v2x + v1y * v2y + v1z * v2z) / (l1 * l2);
    return std::acos(std::clamp(dot, -1.0f, 1.0f));
}

inline vr::HmdQuaternionf_t QuatMulF(const vr::HmdQuaternionf_t& a, const vr::HmdQuaternionf_t& b) {
    return {
        a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z,
        a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
        a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
        a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w
    };
}

inline vr::HmdQuaternionf_t QuatFromLocalZ_F(float angleRad) {
    float h = angleRad * 0.5f;
    return { std::cos(h), 0.0f, 0.0f, std::sin(h) };
}

inline void RotateVecByQuatF(const vr::HmdQuaternionf_t& q, const float v[3], float out[3]) {
    float ix = q.w * v[0] + q.y * v[2] - q.z * v[1];
    float iy = q.w * v[1] + q.z * v[0] - q.x * v[2];
    float iz = q.w * v[2] + q.x * v[1] - q.y * v[0];
    float iw = -q.x * v[0] - q.y * v[1] - q.z * v[2];
    out[0] = ix * q.w - iw * q.x - iy * q.z + iz * q.y;
    out[1] = iy * q.w - iw * q.y - iz * q.x + ix * q.z;
    out[2] = iz * q.w - iw * q.z - ix * q.y + iy * q.x;
}

inline void BuildOpenVrHandSkeleton(const float joints[21][3], bool isRight, vr::VRBoneTransform_t outBones[31],
                                    HandSkeletonSmoother* smoother = nullptr) {
    for (int i = 0; i < 31; ++i) {
        outBones[i].position = { { 0.0f, 0.0f, 0.0f, 1.0f } };
        outBones[i].orientation = { 1.0f, 0.0f, 0.0f, 0.0f };
    }

    const float s = isRight ? 1.0f : -1.0f;
    outBones[2].position  = { {  0.020f * s,  0.015f, -0.025f, 1.0f } };
    outBones[3].position  = { {  0.000f,      0.000f, -0.035f, 1.0f } };
    outBones[4].position  = { {  0.000f,      0.000f, -0.030f, 1.0f } };
    outBones[5].position  = { {  0.000f,      0.000f, -0.024f, 1.0f } };
    outBones[6].position  = { {  0.010f * s,  0.026f, -0.020f, 1.0f } };
    outBones[7].position  = { {  0.000f,      0.000f, -0.068f, 1.0f } };
    outBones[8].position  = { {  0.000f,      0.000f, -0.040f, 1.0f } };
    outBones[9].position  = { {  0.000f,      0.000f, -0.025f, 1.0f } };
    outBones[10].position = { {  0.000f,      0.000f, -0.022f, 1.0f } };
    outBones[11].position = { {  0.004f * s,  0.006f, -0.020f, 1.0f } };
    outBones[12].position = { {  0.000f,      0.000f, -0.070f, 1.0f } };
    outBones[13].position = { {  0.000f,      0.000f, -0.045f, 1.0f } };
    outBones[14].position = { {  0.000f,      0.000f, -0.028f, 1.0f } };
    outBones[15].position = { {  0.000f,      0.000f, -0.023f, 1.0f } };
    outBones[16].position = { {  0.000f,     -0.014f, -0.020f, 1.0f } };
    outBones[17].position = { {  0.000f,      0.000f, -0.065f, 1.0f } };
    outBones[18].position = { {  0.000f,      0.000f, -0.042f, 1.0f } };
    outBones[19].position = { {  0.000f,      0.000f, -0.026f, 1.0f } };
    outBones[20].position = { {  0.000f,      0.000f, -0.022f, 1.0f } };
    outBones[21].position = { { -0.004f * s, -0.032f, -0.020f, 1.0f } };
    outBones[22].position = { {  0.000f,      0.000f, -0.056f, 1.0f } };
    outBones[23].position = { {  0.000f,      0.000f, -0.032f, 1.0f } };
    outBones[24].position = { {  0.000f,      0.000f, -0.020f, 1.0f } };
    outBones[25].position = { {  0.000f,      0.000f, -0.018f, 1.0f } };

    const vr::HmdQuaternionf_t magic = isRight
        ? vr::HmdQuaternionf_t{ 0.5f, -0.5f, 0.5f, 0.5f }
        : vr::HmdQuaternionf_t{ 0.5f,  0.5f, -0.5f, 0.5f };
    const int metacarpals[5] = { 2, 6, 11, 16, 21 };
    for (int m : metacarpals) {
        outBones[m].orientation = magic;
    }

    static HandSkeletonSmoother sSmoothers[2];
    HandSkeletonSmoother& sm = smoother ? *smoother : sSmoothers[isRight ? 1 : 0];
    const int chains[5][4] = {
        { 1, 2, 3, 4 },
        { 0, 5, 6, 7 },
        { 0, 9, 10, 11 },
        { 0, 13, 14, 15 },
        { 0, 17, 18, 19 }
    };
    const int tips[5][2] = {
        { 3, 4 }, { 7, 8 }, { 11, 12 }, { 15, 16 }, { 19, 20 }
    };

    float raw[15]{};
    for (int f = 0; f < 5; ++f) {
        raw[f * 3 + 0] = ComputeJointBendRad(joints[chains[f][0]], joints[chains[f][1]], joints[chains[f][2]]);
        raw[f * 3 + 1] = ComputeJointBendRad(joints[chains[f][1]], joints[chains[f][2]], joints[chains[f][3]]);
        raw[f * 3 + 2] = ComputeJointBendRad(joints[chains[f][2]], joints[tips[f][0]], joints[tips[f][1]]);
    }
    for (int i = 0; i < 15; ++i) {
        sm.curl[i] += 0.35f * (raw[i] - sm.curl[i]);
    }

    const float curlSign = isRight ? 1.0f : -1.0f;
    outBones[2].orientation = QuatMulF(magic, QuatFromLocalZ_F(curlSign * sm.curl[0] * 0.5f));
    outBones[3].orientation = QuatFromLocalZ_F(curlSign * sm.curl[1]);
    outBones[4].orientation = QuatFromLocalZ_F(curlSign * sm.curl[2]);

    const int boneStart[4] = { 7, 12, 17, 22 };
    for (int f = 0; f < 4; ++f) {
        int b = boneStart[f];
        outBones[b + 0].orientation = QuatFromLocalZ_F(curlSign * sm.curl[(f + 1) * 3 + 0]);
        outBones[b + 1].orientation = QuatFromLocalZ_F(curlSign * sm.curl[(f + 1) * 3 + 1]);
        outBones[b + 2].orientation = QuatFromLocalZ_F(curlSign * sm.curl[(f + 1) * 3 + 2]);
    }

    const int chainEnds[5] = { 4, 9, 14, 19, 24 };
    const int chainStarts[5] = { 2, 6, 11, 16, 21 };
    for (int f = 0; f < 5; ++f) {
        float pos[3]{ 0.0f, 0.0f, 0.0f };
        vr::HmdQuaternionf_t rot{ 1.0f, 0.0f, 0.0f, 0.0f };
        for (int b = chainStarts[f]; b <= chainEnds[f]; ++b) {
            float step[3]{};
            RotateVecByQuatF(rot, outBones[b].position.v, step);
            pos[0] += step[0];
            pos[1] += step[1];
            pos[2] += step[2];
            rot = QuatMulF(rot, outBones[b].orientation);
        }
        outBones[26 + f].position = { { pos[0], pos[1], pos[2], 1.0f } };
        outBones[26 + f].orientation = rot;
    }
}

} // namespace cardboardxr
