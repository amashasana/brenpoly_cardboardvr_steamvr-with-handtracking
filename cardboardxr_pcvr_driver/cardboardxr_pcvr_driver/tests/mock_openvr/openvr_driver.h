#pragma once
namespace vr {
struct HmdVector4_t { float v[4]; };
struct HmdQuaternion_t { double w, x, y, z; };
struct HmdQuaternionf_t { float w, x, y, z; };
struct VRBoneTransform_t { HmdVector4_t position; HmdQuaternionf_t orientation; };
} // namespace vr
