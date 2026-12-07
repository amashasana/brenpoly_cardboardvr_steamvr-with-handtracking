#pragma once
#include <algorithm>
#include <cstdint>
#include <cstring>
#include <vector>

namespace cardboardxr {

constexpr uint32_t kVideoMagic = 0x50435632; // "PCV2"
constexpr uint16_t kDefaultVideoPort = 9945;
constexpr uint16_t kVideoChunkMaxPayload = 1150;
constexpr uint16_t kVideoMaxChunksPerFrame = 512;
constexpr uint8_t kVideoFlagKeyframe = 0x01;

#pragma pack(push, 1)
struct PcVrVideoChunkHeader {
    uint32_t magic;
    uint32_t frameId;
    uint16_t chunkIndex;
    uint16_t chunkCount;
    uint16_t payloadBytes;
    uint8_t flags;
    uint8_t reserved;
};
#pragma pack(pop)

static_assert(sizeof(PcVrVideoChunkHeader) == 16, "PcVrVideoChunkHeader must be 16 bytes");

inline bool BuildVideoChunkPacket(uint32_t frameId, uint16_t chunkIndex, uint16_t chunkCount,
                                  uint8_t flags, const uint8_t* payload, uint16_t payloadBytes,
                                  std::vector<uint8_t>& outPacket) {
    if (!payload || payloadBytes == 0 || payloadBytes > kVideoChunkMaxPayload) return false;
    if (chunkCount == 0 || chunkCount > kVideoMaxChunksPerFrame || chunkIndex >= chunkCount) return false;

    PcVrVideoChunkHeader hdr{};
    hdr.magic = kVideoMagic;
    hdr.frameId = frameId;
    hdr.chunkIndex = chunkIndex;
    hdr.chunkCount = chunkCount;
    hdr.payloadBytes = payloadBytes;
    hdr.flags = flags;
    hdr.reserved = 0;

    outPacket.resize(sizeof(PcVrVideoChunkHeader) + payloadBytes);
    std::memcpy(outPacket.data(), &hdr, sizeof(PcVrVideoChunkHeader));
    std::memcpy(outPacket.data() + sizeof(PcVrVideoChunkHeader), payload, payloadBytes);
    return true;
}

inline bool ParseVideoChunkPacket(const uint8_t* data, size_t len, PcVrVideoChunkHeader& outHdr,
                                  const uint8_t*& outPayload) {
    if (!data || len < sizeof(PcVrVideoChunkHeader)) return false;
    std::memcpy(&outHdr, data, sizeof(PcVrVideoChunkHeader));
    if (outHdr.magic != kVideoMagic || outHdr.chunkCount == 0 ||
        outHdr.chunkCount > kVideoMaxChunksPerFrame ||
        outHdr.chunkIndex >= outHdr.chunkCount ||
        outHdr.payloadBytes == 0 || outHdr.payloadBytes > kVideoChunkMaxPayload) {
        return false;
    }
    if (len < sizeof(PcVrVideoChunkHeader) + outHdr.payloadBytes) return false;
    outPayload = data + sizeof(PcVrVideoChunkHeader);
    return true;
}

struct VideoFrameAssembler {
    uint32_t frameId = 0;
    uint16_t chunkCount = 0;
    uint16_t received = 0;
    std::vector<uint8_t> seen;
    std::vector<std::vector<uint8_t>> chunks;

    void Reset(uint32_t id, uint16_t count) {
        frameId = id;
        chunkCount = count;
        received = 0;
        seen.assign(count, 0);
        chunks.assign(count, {});
    }

    bool AddChunk(const PcVrVideoChunkHeader& hdr, const uint8_t* data, std::vector<uint8_t>& outFrame) {
        if (!data || hdr.chunkCount == 0 || hdr.chunkCount > kVideoMaxChunksPerFrame ||
            hdr.chunkIndex >= hdr.chunkCount || hdr.payloadBytes == 0 || hdr.payloadBytes > kVideoChunkMaxPayload) {
            return false;
        }
        if (chunkCount != 0 && static_cast<int32_t>(hdr.frameId - frameId) < 0) {
            return false; // Drop stale out-of-order frame
        }
        if (hdr.frameId != frameId || hdr.chunkCount != chunkCount) {
            Reset(hdr.frameId, hdr.chunkCount);
        }
        if (seen[hdr.chunkIndex]) return false;
        seen[hdr.chunkIndex] = 1;
        chunks[hdr.chunkIndex].assign(data, data + hdr.payloadBytes);
        ++received;
        if (received < chunkCount) return false;

        size_t total = 0;
        for (const auto& c : chunks) total += c.size();
        outFrame.clear();
        outFrame.reserve(total);
        for (const auto& c : chunks) outFrame.insert(outFrame.end(), c.begin(), c.end());
        chunkCount = 0;
        return true;
    }
};

} // namespace cardboardxr
