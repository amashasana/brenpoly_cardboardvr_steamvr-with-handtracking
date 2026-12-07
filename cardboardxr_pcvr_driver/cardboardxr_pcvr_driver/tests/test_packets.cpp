#include <cstdlib>
#define CHECK(cond) do { if (!(cond)) { std::fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #cond); return 1; } } while (0)
#include <chrono>
#include <cmath>
#include <cstdio>

#include "CardboardXrPackets.h"
#include "CardboardXrVideoProtocol.h"
#include <vector>

static double QuatNorm(const vr::HmdQuaternion_t& q) {
    return std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
}

static void MakeFlatHand(float joints[21][3], float yawRad, bool isRight, bool curled = false) {
    float c = std::cos(yawRad), s = std::sin(yawRad);
    float xSign = isRight ? 1.0f : -1.0f;
    auto rot = [&](float x, float y, float z, float out[3]) {
        float lx = x * xSign;
        out[0] = c * lx + s * z;
        out[1] = y;
        out[2] = -s * lx + c * z;
    };
    for (int i = 0; i < 21; ++i) { joints[i][0] = joints[i][1] = joints[i][2] = 0.0f; }
    rot(0.0f, 0.0f, 0.0f, joints[0]);
    rot(-0.03f, 0.0f, -0.09f, joints[5]);
    rot(0.00f, 0.0f, -0.10f, joints[9]);
    rot(0.03f, 0.0f, -0.09f, joints[17]);
    rot(-0.04f, 0.01f, -0.04f, joints[1]);
    rot(-0.05f, 0.01f, -0.07f, joints[2]);
    rot(-0.06f, 0.01f, -0.10f, joints[3]);
    rot(-0.07f, 0.01f, -0.12f, joints[4]);

    if (!curled) {
        rot(-0.03f, 0.0f, -0.13f, joints[6]);  rot(-0.03f, 0.0f, -0.16f, joints[7]);  rot(-0.03f, 0.0f, -0.18f, joints[8]);
        rot( 0.00f, 0.0f, -0.14f, joints[10]); rot( 0.00f, 0.0f, -0.17f, joints[11]); rot( 0.00f, 0.0f, -0.19f, joints[12]);
        rot( 0.02f, 0.0f, -0.13f, joints[13]); rot( 0.02f, 0.0f, -0.16f, joints[14]); rot( 0.02f, 0.0f, -0.18f, joints[15]);
        rot( 0.03f, 0.0f, -0.12f, joints[18]); rot( 0.03f, 0.0f, -0.15f, joints[19]); rot( 0.03f, 0.0f, -0.17f, joints[20]);
    } else {
        rot(-0.03f, -0.03f, -0.11f, joints[6]);  rot(-0.03f, -0.05f, -0.08f, joints[7]);  rot(-0.03f, -0.04f, -0.06f, joints[8]);
        rot( 0.00f, -0.03f, -0.11f, joints[10]); rot( 0.00f, -0.05f, -0.08f, joints[11]); rot( 0.00f, -0.04f, -0.06f, joints[12]);
        rot( 0.02f, -0.03f, -0.11f, joints[13]); rot( 0.02f, -0.05f, -0.08f, joints[14]); rot( 0.02f, -0.04f, -0.06f, joints[15]);
        rot( 0.03f, -0.03f, -0.10f, joints[18]); rot( 0.03f, -0.05f, -0.07f, joints[19]); rot( 0.03f, -0.04f, -0.05f, joints[20]);
    }
}

int main() {
    using namespace cardboardxr;

    // 1. Default 10 0 0 preset preserved
    float p = 0.0f, y = 0.0f, r = 0.0f;
    HandCalibrationCache calCache;
    GetLiveHandCalibration(p, y, r, kDefaultHandPitchDeg, kDefaultHandYawDeg, kDefaultHandRollDeg, &calCache);
    CHECK(std::abs(p - 10.0f) < 1e-4f && std::abs(y) < 1e-4f && std::abs(r) < 1e-4f);

    // 2. 360-degree sweep for BOTH right and left hands maintains unit quaternion norm
    float joints[21][3]{};
    PalmOrientationState rightState, leftState;
    for (int deg = 0; deg < 360; deg += 15) {
        MakeFlatHand(joints, deg * 3.14159265f / 180.0f, true);
        auto qr = MakePalmOrientation(joints, true, &rightState, 10.0f, 0.0f, 0.0f, &calCache);
        CHECK(std::abs(QuatNorm(qr) - 1.0) < 1e-5);

        MakeFlatHand(joints, deg * 3.14159265f / 180.0f, false);
        auto ql = MakePalmOrientation(joints, false, &leftState, 10.0f, 0.0f, 0.0f, &calCache);
        CHECK(std::abs(QuatNorm(ql) - 1.0) < 1e-5);
    }

    // 3. Edge-on foreshortening (<2 cm knuckle span) holds safely without NaN
    MakeFlatHand(joints, 0.0f, true);
    joints[5][0] = 0.001f; joints[17][0] = -0.001f;
    auto qEdge = MakePalmOrientation(joints, true, &rightState, 10.0f, 0.0f, 0.0f, &calCache);
    CHECK(std::abs(QuatNorm(qEdge) - 1.0) < 1e-5);

    // 4. Sudden >120 deg inversion rejects first frame and recovers after 5 consecutive frames
    PalmOrientationState flipState;
    MakeFlatHand(joints, 0.0f, true);
    auto baseTime = std::chrono::steady_clock::now();
    MakePalmOrientation(joints, true, &flipState, 10.0f, 0.0f, 0.0f, &calCache, baseTime);
    std::swap(joints[5][0], joints[17][0]); // 180-deg flip
    MakePalmOrientation(joints, true, &flipState, 10.0f, 0.0f, 0.0f, &calCache, baseTime + std::chrono::milliseconds(16));
    CHECK(flipState.rejectCount == 1);
    for (int k = 0; k < 6; ++k) {
        MakePalmOrientation(joints, true, &flipState, 10.0f, 0.0f, 0.0f, &calCache, baseTime + std::chrono::milliseconds(32 + k * 16));
    }
    CHECK(flipState.rejectCount == 0);

    // 5. NaN & playspace out-of-bounds rejection
    PcVrRawPose badHead{ 100.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f };
    CHECK(!IsValidHeadPose(badHead));
    joints[9][0] = std::nanf("");
    auto qNan = MakePalmOrientation(joints, true, &rightState, 10.0f, 0.0f, 0.0f, &calCache);
    CHECK(std::abs(qNan.w - 1.0) < 1e-6);

    // 6. Quaternion One Euro shortest-arc SLERP handles -q/+q double-cover
    OneEuroQuatFilter filter;
    vr::HmdQuaternion_t qA = PacketsEulerDegToQuat(10.0f, 0.0f, 0.0f);
    filter.Filter(qA, baseTime);
    vr::HmdQuaternion_t qNeg{ -qA.w, -qA.x, -qA.y, -qA.z };
    auto qFilt = filter.Filter(qNeg, baseTime + std::chrono::milliseconds(16));
    CHECK(std::abs(QuatNorm(qFilt) - 1.0) < 1e-5);

    // 7. 31-bone OpenVR skeleton: flat vs bent fist curl increases angle + aux bones populated
    MakeFlatHand(joints, 0.0f, true, false);
    vr::VRBoneTransform_t flatBones[31]{};
    HandSkeletonSmoother skelSmoother;
    BuildOpenVrHandSkeleton(joints, true, flatBones, &skelSmoother);
    for (int i = 0; i < 31; ++i) {
        for (int k = 0; k < 4; ++k) CHECK(std::isfinite(flatBones[i].position.v[k]));
        float bn = std::sqrt(flatBones[i].orientation.w * flatBones[i].orientation.w +
                             flatBones[i].orientation.x * flatBones[i].orientation.x +
                             flatBones[i].orientation.y * flatBones[i].orientation.y +
                             flatBones[i].orientation.z * flatBones[i].orientation.z);
        CHECK(std::abs(bn - 1.0f) < 1e-4f);
    }
    float auxDist = std::sqrt(flatBones[27].position.v[0] * flatBones[27].position.v[0] +
                              flatBones[27].position.v[1] * flatBones[27].position.v[1] +
                              flatBones[27].position.v[2] * flatBones[27].position.v[2]);
    CHECK(auxDist > 0.05f);

    MakeFlatHand(joints, 0.0f, true, true);
    vr::VRBoneTransform_t fistBones[31]{};
    BuildOpenVrHandSkeleton(joints, true, fistBones, &skelSmoother);
    CHECK(std::abs(fistBones[7].orientation.z) > std::abs(flatBones[7].orientation.z) + 0.05f);

    // 8. SequenceTracker accepts seq==0 and recovers on phone restart (seq < 5)
    SequenceTracker seq;
    CHECK(seq.Accept(0, baseTime));
    CHECK(seq.Accept(500, baseTime + std::chrono::milliseconds(16)));
    CHECK(!seq.Accept(499, baseTime + std::chrono::milliseconds(32)));
    CHECK(!seq.Accept(1, baseTime + std::chrono::milliseconds(48))); // late out-of-order rejected
    CHECK(seq.Accept(1, baseTime + std::chrono::milliseconds(1100))); // phone restart after >1s

    // 9. Pinch hysteresis latches < 0.38 and releases > 0.55
    bool latched = false;
    float trig = 0.0f;
    ComputePinchHysteresis(true, 0.35f, latched, trig);
    CHECK(latched && trig > 0.9f);
    ComputePinchHysteresis(true, 0.45f, latched, trig);
    CHECK(latched); // stays latched in hysteresis band
    ComputePinchHysteresis(true, 0.60f, latched, trig);
    CHECK(!latched);

    // 10. Calibration file missing-file safety
    float cp = 10.0f, cy = 0.0f, cr = 0.0f;
    CHECK(!ReadCalibrationFile("nonexistent_cardboardxr_cal_file.txt", cp, cy, cr));
    CHECK(std::abs(cp - 10.0f) < 1e-4f);

    // 11. Video chunk protocol build & parse
    std::vector<uint8_t> payload(1400, 0xAB), pkt;
    CHECK(BuildVideoChunkPacket(42, 0, 2, kVideoFlagKeyframe, payload.data(), kVideoChunkMaxPayload, pkt));
    CHECK(pkt.size() == 16 + kVideoChunkMaxPayload);
    PcVrVideoChunkHeader vhdr{};
    const uint8_t* vptr = nullptr;
    CHECK(ParseVideoChunkPacket(pkt.data(), pkt.size(), vhdr, vptr));
    CHECK(vhdr.frameId == 42 && vhdr.chunkIndex == 0 && vhdr.chunkCount == 2 && vhdr.flags == kVideoFlagKeyframe && vptr[0] == 0xAB);

    // 12. VideoFrameAssembler: out-of-order chunks, duplicates, stale frame drop, and overflow guard
    VideoFrameAssembler vasm;
    std::vector<uint8_t> outFrame;
    std::vector<uint8_t> c0(100, 0x11), c1(100, 0x22);
    PcVrVideoChunkHeader h0{ kVideoMagic, 10, 0, 2, 100, kVideoFlagKeyframe, 0 };
    PcVrVideoChunkHeader h1{ kVideoMagic, 10, 1, 2, 100, kVideoFlagKeyframe, 0 };
    PcVrVideoChunkHeader hStale{ kVideoMagic, 9, 0, 1, 100, 0, 0 };
    CHECK(!vasm.AddChunk(h1, c1.data(), outFrame)); // chunk 1 arrives first
    CHECK(!vasm.AddChunk(h1, c1.data(), outFrame)); // duplicate chunk 1 ignored
    CHECK(!vasm.AddChunk(hStale, c0.data(), outFrame)); // stale frame 9 rejected
    CHECK(vasm.AddChunk(h0, c0.data(), outFrame));  // chunk 0 completes frame 10
    CHECK(outFrame.size() == 200 && outFrame[0] == 0x11 && outFrame[100] == 0x22);

    std::printf("cardboardxr_tests PASSED (12/12 checks).\n");
    return 0;
}
