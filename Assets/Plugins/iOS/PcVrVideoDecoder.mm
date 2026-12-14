#import <Foundation/Foundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <VideoToolbox/VideoToolbox.h>
#import <CoreVideo/CVMetalTextureCache.h>
#import <Metal/Metal.h>
#include <arpa/inet.h>
#include <netinet/in.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <unistd.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <thread>
#include <vector>

namespace {

constexpr uint32_t kVideoMagic = 0x50435632; // "PCV2"
constexpr uint16_t kMaxChunks = 512;
constexpr uint16_t kMaxPayload = 1150;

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

struct FrameAssembly {
    uint32_t frameId = 0;
    uint16_t chunkCount = 0;
    uint16_t received = 0;
    std::vector<uint8_t> seen = std::vector<uint8_t>(kMaxChunks, 0);
    std::vector<uint16_t> lengths = std::vector<uint16_t>(kMaxChunks, 0);
    std::vector<uint8_t> flatBuf = std::vector<uint8_t>(static_cast<size_t>(kMaxChunks) * kMaxPayload);

    void Reset(uint32_t id, uint16_t count) {
        frameId = id;
        chunkCount = count;
        received = 0;
        std::fill_n(seen.begin(), count, 0);
        std::fill_n(lengths.begin(), count, 0);
    }

    bool AddChunk(const PcVrVideoChunkHeader& hdr, const uint8_t* data, std::vector<uint8_t>& outFrame) {
        int32_t delta = static_cast<int32_t>(hdr.frameId - frameId);
        bool isKeyframe = (hdr.flags & 1) != 0;
        // Allow wrap/restart if keyframe or large backward jump (streamer restarted)
        if (chunkCount != 0 && delta < 0 && delta > -60 && !isKeyframe) {
            return false; // Ignore stale out-of-order frame
        }
        if (hdr.frameId != frameId || hdr.chunkCount != chunkCount) {
            Reset(hdr.frameId, hdr.chunkCount);
        }
        if (hdr.chunkIndex >= chunkCount || seen[hdr.chunkIndex]) return false;
        seen[hdr.chunkIndex] = 1;
        lengths[hdr.chunkIndex] = hdr.payloadBytes;
        std::memcpy(flatBuf.data() + static_cast<size_t>(hdr.chunkIndex) * kMaxPayload, data, hdr.payloadBytes);
        ++received;
        if (received < chunkCount) return false;

        size_t total = 0;
        for (uint16_t i = 0; i < chunkCount; ++i) total += lengths[i];
        outFrame.resize(total);
        size_t off = 0;
        for (uint16_t i = 0; i < chunkCount; ++i) {
            uint16_t len = lengths[i];
            std::memcpy(outFrame.data() + off, flatBuf.data() + static_cast<size_t>(i) * kMaxPayload, len);
            off += len;
        }
        chunkCount = 0;
        return true;
    }
};

class H264UdpDecoder {
public:
    ~H264UdpDecoder() { Stop(); }
    bool Start(int port, const char* allowedPcIp) {
        std::lock_guard<std::mutex> lifecycleLock(lifecycleMu_);
        StopLocked();

        hasAllowedIp_ = false;
        if (allowedPcIp && allowedPcIp[0] != '\0') {
            in_addr parsed{};
            if (inet_pton(AF_INET, allowedPcIp, &parsed) == 1) {
                allowedIpV4_ = parsed.s_addr;
                hasAllowedIp_ = true;
            } else {
                NSLog(@"[PcVrVideo] Invalid allowedPcIp '%s'; ignoring IP filter", allowedPcIp);
            }
        }

        sock_ = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (sock_ < 0) return false;

        int rcvBuf = 4 * 1024 * 1024;
        setsockopt(sock_, SOL_SOCKET, SO_RCVBUF, &rcvBuf, sizeof(rcvBuf));
        timeval tv{};
        tv.tv_sec = 0;
        tv.tv_usec = 50000;
        setsockopt(sock_, SOL_SOCKET, SO_RCVTIMEO, &tv, sizeof(tv));

        sockaddr_in addr{};
        addr.sin_family = AF_INET;
        addr.sin_addr.s_addr = htonl(INADDR_ANY);
        addr.sin_port = htons(static_cast<uint16_t>(port));
        if (bind(sock_, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0) {
            close(sock_);
            sock_ = -1;
            return false;
        }

        running_.store(true);
        thread_ = std::thread(&H264UdpDecoder::Loop, this);
        return true;
    }

    void Stop() {
        std::lock_guard<std::mutex> lifecycleLock(lifecycleMu_);
        StopLocked();
    }

    int CopyLatest(uint8_t* outBgra, int maxBytes, int* outW, int* outH) {
        std::lock_guard<std::mutex> lock(frameMu_);
        if (!hasNewFrame_ || latestBgra_.empty() || !outBgra) return 0;
        int need = width_ * height_ * 4;
        if (need <= 0 || need > maxBytes) return -need;
        std::memcpy(outBgra, latestBgra_.data(), static_cast<size_t>(need));
        if (outW) *outW = width_;
        if (outH) *outH = height_;
        hasNewFrame_ = false;
        return need;
    }

    int GetFps() const { return fps_.load(); }

private:
    void StopLocked() {
        running_.store(false);
        if (sock_ >= 0) shutdown(sock_, SHUT_RDWR);
        if (thread_.joinable()) thread_.join();
        if (sock_ >= 0) { close(sock_); sock_ = -1; }
        DestroySession();
        sps_.clear();
        pps_.clear();
        hasKeyframe_ = false;
        std::lock_guard<std::mutex> lock(frameMu_);
        latestBgra_.clear();
        width_ = 0;
        height_ = 0;
        hasNewFrame_ = false;
        fps_.store(0);
        decodedInWindow_.store(0);
    }

    static void OutputCallback(void* decompressionOutputRefCon, void*, OSStatus status,
                               VTDecodeInfoFlags, CVImageBufferRef imageBuffer, CMTime, CMTime) {
        if (status != noErr || !imageBuffer) return;
        auto* self = static_cast<H264UdpDecoder*>(decompressionOutputRefCon);
        CVPixelBufferLockBaseAddress(imageBuffer, kCVPixelBufferLock_ReadOnly);
        int w = static_cast<int>(CVPixelBufferGetWidth(imageBuffer));
        int h = static_cast<int>(CVPixelBufferGetHeight(imageBuffer));
        size_t stride = CVPixelBufferGetBytesPerRow(imageBuffer);
        const uint8_t* src = static_cast<const uint8_t*>(CVPixelBufferGetBaseAddress(imageBuffer));
        if (src && w > 0 && h > 0) {
            std::lock_guard<std::mutex> lock(self->frameMu_);
            self->width_ = w;
            self->height_ = h;
            self->latestBgra_.resize(static_cast<size_t>(w) * h * 4);
            const size_t rowBytes = static_cast<size_t>(w) * 4;
            if (stride == rowBytes) {
                std::memcpy(self->latestBgra_.data(), src, rowBytes * static_cast<size_t>(h));
            } else {
                for (int y = 0; y < h; ++y) {
                    std::memcpy(self->latestBgra_.data() + static_cast<size_t>(y) * rowBytes,
                                src + static_cast<size_t>(y) * stride,
                                rowBytes);
                }
            }
            self->hasNewFrame_ = true;
            ++self->decodedInWindow_;
        }
        CVPixelBufferUnlockBaseAddress(imageBuffer, kCVPixelBufferLock_ReadOnly);
    }

    void DestroySession() {
        hasKeyframe_ = false;
        if (session_) {
            VTDecompressionSessionWaitForAsynchronousFrames(session_);
            VTDecompressionSessionInvalidate(session_);
            CFRelease(session_);
            session_ = nullptr;
        }
        if (formatDesc_) {
            CFRelease(formatDesc_);
            formatDesc_ = nullptr;
        }
    }

    bool EnsureSession() {
        if (sps_.empty() || pps_.empty()) return false;
        if (session_) return true;

        if (formatDesc_) {
            CFRelease(formatDesc_);
            formatDesc_ = nullptr;
        }
        const uint8_t* paramSets[2] = { sps_.data(), pps_.data() };
        size_t paramSizes[2] = { sps_.size(), pps_.size() };
        OSStatus st = CMVideoFormatDescriptionCreateFromH264ParameterSets(
            kCFAllocatorDefault, 2, paramSets, paramSizes, 4, &formatDesc_);
        if (st != noErr || !formatDesc_) return false;

        NSDictionary* attrs = @{
            (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA),
            (id)kCVPixelBufferMetalCompatibilityKey: @YES
        };
        VTDecompressionOutputCallbackRecord cb{ OutputCallback, this };
        st = VTDecompressionSessionCreate(kCFAllocatorDefault, formatDesc_, nullptr,
                                          (__bridge CFDictionaryRef)attrs, &cb, &session_);
        if (st != noErr || !session_) {
            CFRelease(formatDesc_);
            formatDesc_ = nullptr;
            return false;
        }
        VTSessionSetProperty(session_, kVTDecompressionPropertyKey_RealTime, kCFBooleanTrue);
        return true;
    }

    void DecodeAnnexB(const std::vector<uint8_t>& frame) {
        auto findStart = [&](size_t from, size_t& scLen) -> size_t {
            for (size_t k = from; k + 3 < frame.size(); ++k) {
                if (frame[k] == 0 && frame[k + 1] == 0) {
                    if (frame[k + 2] == 1) { scLen = 3; return k; }
                    if (k + 4 < frame.size() && frame[k + 2] == 0 && frame[k + 3] == 1) { scLen = 4; return k; }
                }
            }
            return frame.size();
        };

        avcc_.clear();
        auto& avcc = avcc_;
        bool isIdr = false;
        size_t scLen = 0;
        size_t pos = findStart(0, scLen);
        while (pos < frame.size()) {
            size_t nalStart = pos + scLen;
            size_t nextScLen = 0;
            size_t nextPos = findStart(nalStart, nextScLen);
            size_t nalLen = nextPos - nalStart;
            if (nalLen > 0) {
                uint8_t nalType = frame[nalStart] & 0x1F;
                if (nalType == 7) {
                    std::vector<uint8_t> newSps(frame.begin() + nalStart, frame.begin() + nalStart + nalLen);
                    if (newSps != sps_) {
                        if (session_) DestroySession();
                        sps_ = std::move(newSps);
                    }
                } else if (nalType == 8) {
                    std::vector<uint8_t> newPps(frame.begin() + nalStart, frame.begin() + nalStart + nalLen);
                    if (newPps != pps_) {
                        if (session_) DestroySession();
                        pps_ = std::move(newPps);
                    }
                } else if (nalType == 5 || nalType == 1) {
                    if (nalType == 5) isIdr = true;
                    uint32_t beLen = htonl(static_cast<uint32_t>(nalLen));
                    size_t off = avcc.size();
                    avcc.resize(off + 4 + nalLen);
                    std::memcpy(avcc.data() + off, &beLen, 4);
                    std::memcpy(avcc.data() + off + 4, frame.data() + nalStart, nalLen);
                }
            }
            pos = nextPos;
            scLen = nextScLen;
        }

        if (avcc.empty() || !EnsureSession()) return;
        if (isIdr) hasKeyframe_ = true;
        if (!hasKeyframe_) return;

        CMBlockBufferRef blockBuf = nullptr;
        if (CMBlockBufferCreateWithMemoryBlock(kCFAllocatorDefault, nullptr, avcc.size(),
                                               kCFAllocatorDefault, nullptr, 0, avcc.size(),
                                               kCMBlockBufferAssureMemoryNowFlag, &blockBuf) != noErr ||
            !blockBuf) {
            return;
        }
        if (CMBlockBufferReplaceDataBytes(avcc.data(), blockBuf, 0, avcc.size()) != noErr) {
            CFRelease(blockBuf);
            return;
        }
        CMSampleBufferRef sampleBuf = nullptr;
        const size_t sampleSize = avcc.size();
        if (CMSampleBufferCreateReady(kCFAllocatorDefault, blockBuf, formatDesc_, 1, 0, nullptr,
                                      1, &sampleSize, &sampleBuf) == noErr && sampleBuf) {
            VTDecodeInfoFlags infoFlags = 0;
            VTDecompressionSessionDecodeFrame(session_, sampleBuf, kVTDecodeFrame_EnableAsynchronousDecompression, nullptr, &infoFlags);
            CFRelease(sampleBuf);
        }
        CFRelease(blockBuf);
    }

    void Loop() {
        uint8_t buf[2048];
        FrameAssembly assembly;
        std::vector<uint8_t> frame;
        auto windowStart = std::chrono::steady_clock::now();

        while (running_.load()) {
            auto now = std::chrono::steady_clock::now();
            double elapsed = std::chrono::duration<double>(now - windowStart).count();
            if (elapsed >= 1.0) {
                fps_.store(static_cast<int>(decodedInWindow_.exchange(0) / elapsed + 0.5));
                windowStart = now;
            }

            sockaddr_in sender{};
            socklen_t senderLen = sizeof(sender);
            ssize_t n = recvfrom(sock_, buf, sizeof(buf), 0, reinterpret_cast<sockaddr*>(&sender), &senderLen);
            if (n < static_cast<ssize_t>(sizeof(PcVrVideoChunkHeader))) continue;
            if (hasAllowedIp_ && sender.sin_family == AF_INET && sender.sin_addr.s_addr != allowedIpV4_) {
                continue;
            }

            PcVrVideoChunkHeader hdr{};
            std::memcpy(&hdr, buf, sizeof(hdr));
            if (hdr.magic != kVideoMagic || hdr.chunkCount == 0 || hdr.chunkCount > kMaxChunks ||
                hdr.chunkIndex >= hdr.chunkCount || hdr.payloadBytes == 0 || hdr.payloadBytes > kMaxPayload) {
                continue;
            }
            if (static_cast<size_t>(n) < sizeof(hdr) + hdr.payloadBytes) continue;

            if (assembly.AddChunk(hdr, buf + sizeof(hdr), frame)) {
                DecodeAnnexB(frame);
            }
        }
    }

    std::mutex lifecycleMu_;
    int sock_ = -1;
    bool hasAllowedIp_ = false;
    uint32_t allowedIpV4_ = 0;
    std::atomic<bool> running_{ false };
    std::thread thread_;
    std::atomic<int> fps_{ 0 };
    std::atomic<int> decodedInWindow_{ 0 };

    CMVideoFormatDescriptionRef formatDesc_ = nullptr;
    VTDecompressionSessionRef session_ = nullptr;
    std::vector<uint8_t> sps_;
    std::vector<uint8_t> pps_;
    std::vector<uint8_t> avcc_;
    bool hasKeyframe_ = false;

    std::mutex frameMu_;
    std::vector<uint8_t> latestBgra_;
    int width_ = 0;
    int height_ = 0;
    bool hasNewFrame_ = false;
};

H264UdpDecoder g_decoder;

} // namespace

extern "C" {

bool PcVrVideoStart(int port, const char* allowedPcIp) {
    return g_decoder.Start(port, allowedPcIp);
}

void PcVrVideoStop() {
    g_decoder.Stop();
}

int PcVrVideoCopyLatestFrame(uint8_t* outBgra, int maxBytes, int* outWidth, int* outHeight) {
    return g_decoder.CopyLatest(outBgra, maxBytes, outWidth, outHeight);
}

int PcVrVideoGetFps() {
    return g_decoder.GetFps();
}

} // extern "C"

extern "C" void* PcVrVideoGetLatestMetalTexture(int* outW, int* outH) {
#if TARGET_OS_IPHONE
    if (outW) *outW = 0;
    if (outH) *outH = 0;
#endif
    return nullptr;
}
