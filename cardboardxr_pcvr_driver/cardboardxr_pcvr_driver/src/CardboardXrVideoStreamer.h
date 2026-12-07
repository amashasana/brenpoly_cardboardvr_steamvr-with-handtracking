#pragma once
#include "CardboardXrVideoProtocol.h"
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <thread>
#include <vector>

#if defined(_WIN32)
#include <winsock2.h>
#include <ws2tcpip.h>
#include <d3d11.h>
#include <dxgi.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mftransform.h>
#include <strmif.h>
#include <mferror.h>
#include <codecapi.h>
#include <wrl/client.h>

#pragma comment(lib, "ws2_32.lib")
#pragma comment(lib, "d3d11.lib")
#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "mfplat.lib")
#pragma comment(lib, "mfuuid.lib")
#pragma comment(lib, "ole32.lib")
#endif

namespace cardboardxr {

class VideoStreamer {
public:
    bool Init(int width, int height, int fps, int bitrateMbps, uint16_t videoPort) {
        if (width <= 0 || height <= 0 || fps <= 0 || bitrateMbps <= 0) return false;
        std::lock_guard<std::mutex> lock(mu_);
        if (initialized_) return true;
        width_ = width;
        height_ = height;
        fps_ = fps;
        bitrateBps_ = bitrateMbps * 1000000;
        videoPort_ = videoPort;

#if defined(_WIN32)
        WSADATA wsa{};
        if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return false;
        wsaStarted_ = true;

        HRESULT coHr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        coInitialized_ = (coHr == S_OK || coHr == S_FALSE);

        sock_ = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (sock_ == INVALID_SOCKET) {
            ShutdownLocked();
            return false;
        }
        int sndBuf = 2 * 1024 * 1024;
        setsockopt(sock_, SOL_SOCKET, SO_SNDBUF, reinterpret_cast<const char*>(&sndBuf), sizeof(sndBuf));

        UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT;
        D3D_FEATURE_LEVEL fl{};
        HRESULT hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, flags,
                                       nullptr, 0, D3D11_SDK_VERSION, &device_, &fl, &ctx_);
        if (FAILED(hr)) {
            hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                   nullptr, 0, D3D11_SDK_VERSION, &device_, &fl, &ctx_);
            if (FAILED(hr)) {
                ShutdownLocked();
                return false;
            }
        }
        Microsoft::WRL::ComPtr<ID3D10Multithread> mt;
        if (SUCCEEDED(device_.As(&mt))) mt->SetMultithreadProtected(TRUE);

        if (FAILED(MFStartup(MF_VERSION, MFSTARTUP_LITE))) {
            ShutdownLocked();
            return false;
        }
        mfStarted_ = true;

        if (!InitEncoder()) {
            ShutdownLocked();
            return false;
        }

        nv12Buffer_.resize(static_cast<size_t>(width_) * height_ * 3 / 2);
        sxMap_.resize(static_cast<size_t>(width_));
        MFCreateMemoryBuffer(static_cast<DWORD>(nv12Buffer_.size()), &inBuf_);
        if (inBuf_) { MFCreateSample(&inSample_); if (inSample_) inSample_->AddBuffer(inBuf_.Get()); }
        workerRunning_.store(true);
        workerThread_ = std::thread(&VideoStreamer::EncoderLoop, this);
        initialized_ = true;
        return true;
#else
        (void)width_; (void)height_; (void)fps_; (void)bitrateBps_; (void)videoPort_;
        return false;
#endif
    }

    void Shutdown() {
        workerRunning_.store(false);
        workerCv_.notify_all();
        if (workerThread_.joinable()) workerThread_.join();
        std::lock_guard<std::mutex> lock(mu_);
        ShutdownLocked();
    }

    // Copies shared D3D11 texture quickly and queues NV12 conversion + H.264 encode onto worker thread
    void PresentTexture(uint64_t sharedHandle, uint32_t phoneIpv4NetworkOrder) {
        if (!initialized_ || sharedHandle == 0 || phoneIpv4NetworkOrder == 0) return;
#if defined(_WIN32)
        UINT srcW = 0, srcH = 0;
        bool isBgra = true;
        {
            std::lock_guard<std::mutex> lock(mu_);
            if (!initialized_) return;
            ID3D11Texture2D* src = GetOrOpenShared(reinterpret_cast<HANDLE>(sharedHandle));
            if (!src) return;

            Microsoft::WRL::ComPtr<IDXGIKeyedMutex> km;
            bool locked = false;
            if (SUCCEEDED(src->QueryInterface(__uuidof(IDXGIKeyedMutex), reinterpret_cast<void**>(km.GetAddressOf())))) {
                if (km->AcquireSync(0, 10) != S_OK) return;
                locked = true;
            }

            D3D11_TEXTURE2D_DESC desc{};
            src->GetDesc(&desc);
            bool ok = CopyToStagingBytes(src, desc, captureScratch_);
            if (locked) km->ReleaseSync(0);
            if (!ok) return;
            srcW = desc.Width;
            srcH = desc.Height;
            isBgra = (desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM || desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB);
        }

        {
            std::lock_guard<std::mutex> qlock(queueMu_);
            pendingBgra_.swap(captureScratch_);
            pendingW_ = srcW;
            pendingH_ = srcH;
            pendingIsBgra_ = isBgra;
            pendingPhoneIp_ = phoneIpv4NetworkOrder;
            hasPendingFrame_ = true;
        }
        workerCv_.notify_one();
#else
        (void)phoneIpv4NetworkOrder;
#endif
    }

private:
    void ShutdownLocked() {
#if defined(_WIN32)
        if (encoder_) {
            encoder_->ProcessMessage(MFT_MESSAGE_NOTIFY_END_OF_STREAM, 0);
            encoder_->ProcessMessage(MFT_MESSAGE_COMMAND_FLUSH, 0);
            inSample_.Reset();
        inBuf_.Reset();
        encoder_.Reset();
        }
        sharedCache_.clear();
        resolveTex_.Reset();
        stagingBgra_.Reset();
        ctx_.Reset();
        device_.Reset();
        if (mfStarted_) { MFShutdown(); mfStarted_ = false; }
        if (sock_ != INVALID_SOCKET) { closesocket(sock_); sock_ = INVALID_SOCKET; }
        if (coInitialized_) { CoUninitialize(); coInitialized_ = false; }
        if (wsaStarted_) { WSACleanup(); wsaStarted_ = false; }
#endif
        initialized_ = false;
    }

#if defined(_WIN32)
    struct SharedEntry {
        HANDLE handle = nullptr;
        Microsoft::WRL::ComPtr<ID3D11Texture2D> tex;
    };

    ID3D11Texture2D* GetOrOpenShared(HANDLE h) {
        for (auto& e : sharedCache_) {
            if (e.handle == h) return e.tex.Get();
        }
        Microsoft::WRL::ComPtr<ID3D11Texture2D> tex;
        if (FAILED(device_->OpenSharedResource(h, __uuidof(ID3D11Texture2D),
                                               reinterpret_cast<void**>(tex.GetAddressOf())))) {
            return nullptr;
        }
        if (sharedCache_.size() >= 8) sharedCache_.erase(sharedCache_.begin());
        sharedCache_.push_back({ h, tex });
        return tex.Get();
    }

    bool InitEncoder() {
        MFT_REGISTER_TYPE_INFO outInfo{ MFMediaType_Video, MFVideoFormat_H264 };
        IMFActivate** activates = nullptr;
        UINT32 count = 0;
        UINT32 enumFlags = MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER;
        if (FAILED(MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, enumFlags, nullptr, &outInfo, &activates, &count)) || count == 0) {
            return false;
        }

        bool configured = false;
        for (UINT32 i = 0; i < count && !configured; ++i) {
            Microsoft::WRL::ComPtr<IMFTransform> candidate;
            if (FAILED(activates[i]->ActivateObject(IID_PPV_ARGS(&candidate))) || !candidate) continue;

            Microsoft::WRL::ComPtr<IMFAttributes> attrs;
            if (SUCCEEDED(candidate->GetAttributes(&attrs))) {
                UINT32 isAsync = 0;
                if (SUCCEEDED(attrs->GetUINT32(MF_TRANSFORM_ASYNC, &isAsync)) && isAsync) {
                    attrs->SetUINT32(MF_TRANSFORM_ASYNC_UNLOCK, TRUE);
                }
            }

            Microsoft::WRL::ComPtr<ICodecAPI> codecApi;
            if (SUCCEEDED(candidate.As(&codecApi))) {
                VARIANT v{};
                v.vt = VT_BOOL; v.boolVal = VARIANT_TRUE;
                codecApi->SetValue(&CODECAPI_AVLowLatencyMode, &v);
                v.vt = VT_UI4; v.ulVal = eAVEncCommonRateControlMode_CBR;
                codecApi->SetValue(&CODECAPI_AVEncCommonRateControlMode, &v);
                v.vt = VT_UI4; v.ulVal = static_cast<ULONG>(bitrateBps_);
                codecApi->SetValue(&CODECAPI_AVEncCommonMeanBitrate, &v);
                v.vt = VT_UI4; v.ulVal = static_cast<ULONG>(std::max(15, fps_ / 2));
                codecApi->SetValue(&CODECAPI_AVEncMPVGOPSize, &v);
                v.vt = VT_UI4; v.ulVal = 0; // Zero B-frames for instant decode
                codecApi->SetValue(&CODECAPI_AVEncMPVDefaultBPictureCount, &v);
                v.vt = VT_UI4; v.ulVal = 0; // Maximum encode speed for 60 Hz
                codecApi->SetValue(&CODECAPI_AVEncCommonQualityVsSpeed, &v);
            }

            Microsoft::WRL::ComPtr<IMFMediaType> outType;
            MFCreateMediaType(&outType);
            outType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            outType->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264);
            outType->SetUINT32(MF_MT_AVG_BITRATE, static_cast<UINT32>(bitrateBps_));
            outType->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
            MFSetAttributeSize(outType.Get(), MF_MT_FRAME_SIZE, width_, height_);
            MFSetAttributeRatio(outType.Get(), MF_MT_FRAME_RATE, fps_, 1);
            MFSetAttributeRatio(outType.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
            outType->SetUINT32(MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_Baseline);
            if (FAILED(candidate->SetOutputType(0, outType.Get(), 0))) continue;

            Microsoft::WRL::ComPtr<IMFMediaType> inType;
            MFCreateMediaType(&inType);
            inType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            inType->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12);
            inType->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
            MFSetAttributeSize(inType.Get(), MF_MT_FRAME_SIZE, width_, height_);
            MFSetAttributeRatio(inType.Get(), MF_MT_FRAME_RATE, fps_, 1);
            MFSetAttributeRatio(inType.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
            if (FAILED(candidate->SetInputType(0, inType.Get(), 0))) continue;

            candidate->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
            candidate->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
            encoder_ = candidate;
            configured = true;
        }

        for (UINT32 i = 0; i < count; ++i) activates[i]->Release();
        CoTaskMemFree(activates);
        return configured;
    }

    bool EnsureStaging(UINT w, UINT h, DXGI_FORMAT fmt) {
        if (stagingBgra_) {
            D3D11_TEXTURE2D_DESC d{};
            stagingBgra_->GetDesc(&d);
            if (d.Width == w && d.Height == h && d.Format == fmt) return true;
            stagingBgra_.Reset();
        }
        D3D11_TEXTURE2D_DESC sd{};
        sd.Width = w;
        sd.Height = h;
        sd.MipLevels = 1;
        sd.ArraySize = 1;
        sd.Format = fmt;
        sd.SampleDesc.Count = 1;
        sd.Usage = D3D11_USAGE_STAGING;
        sd.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        return SUCCEEDED(device_->CreateTexture2D(&sd, nullptr, &stagingBgra_));
    }

    bool CopyToStagingBytes(ID3D11Texture2D* src, const D3D11_TEXTURE2D_DESC& desc, std::vector<uint8_t>& outBytes) {
        if (!EnsureStaging(desc.Width, desc.Height, desc.Format)) return false;
        if (desc.SampleDesc.Count > 1) {
            D3D11_TEXTURE2D_DESC rd = desc;
            rd.SampleDesc.Count = 1;
            rd.SampleDesc.Quality = 0;
            rd.Usage = D3D11_USAGE_DEFAULT;
            rd.BindFlags = 0;
            rd.CPUAccessFlags = 0;
            rd.MiscFlags = 0;
            if (!resolveTex_) device_->CreateTexture2D(&rd, nullptr, &resolveTex_);
            if (!resolveTex_) return false;
            ctx_->ResolveSubresource(resolveTex_.Get(), 0, src, 0, desc.Format);
            ctx_->CopyResource(stagingBgra_.Get(), resolveTex_.Get());
        } else {
            ctx_->CopyResource(stagingBgra_.Get(), src);
        }

        D3D11_MAPPED_SUBRESOURCE mapped{};
        if (FAILED(ctx_->Map(stagingBgra_.Get(), 0, D3D11_MAP_READ, 0, &mapped))) return false;
        size_t rowBytes = static_cast<size_t>(desc.Width) * 4;
        outBytes.resize(rowBytes * desc.Height);
        for (UINT y = 0; y < desc.Height; ++y) {
            std::memcpy(outBytes.data() + y * rowBytes,
                        static_cast<const uint8_t*>(mapped.pData) + y * mapped.RowPitch,
                        rowBytes);
        }
        ctx_->Unmap(stagingBgra_.Get(), 0);
        return true;
    }

    void EncoderLoop() {
        while (workerRunning_.load()) {
            std::vector<uint8_t> bgra;
            UINT srcW = 0, srcH = 0;
            bool isBgra = true;
            uint32_t phoneIp = 0;
            {
                std::unique_lock<std::mutex> qlock(queueMu_);
                workerCv_.wait(qlock, [&] { return !workerRunning_.load() || hasPendingFrame_; });
                if (!workerRunning_.load()) break;
                bgra = std::move(pendingBgra_);
                srcW = pendingW_;
                srcH = pendingH_;
                isBgra = pendingIsBgra_;
                phoneIp = pendingPhoneIp_;
                hasPendingFrame_ = false;
            }
            if (!bgra.empty() && srcW > 0 && srcH > 0 && phoneIp != 0) {
                EncodeAndSend(bgra.data(), srcW, srcH, isBgra, phoneIp);
            }
        }
    }

    void EncodeAndSend(const uint8_t* pixels, UINT srcW, UINT srcH, bool isBgra, uint32_t phoneIpv4) {
        if (!encoder_ || nv12Buffer_.empty()) return;
        uint8_t* yPlane = nv12Buffer_.data();
        uint8_t* uvPlane = yPlane + static_cast<size_t>(width_) * height_;
        size_t srcStride = static_cast<size_t>(srcW) * 4;

        if (lastSrcW_ != srcW) {
            lastSrcW_ = srcW;
            for (int x = 0; x < width_; ++x) {
                sxMap_[x] = ((x * static_cast<int>(srcW)) / width_) * 4;
            }
        }
        const int rOff = isBgra ? 2 : 0;
        const int bOff = isBgra ? 0 : 2;
        for (int y = 0; y < height_; ++y) {
            int sy = (y * static_cast<int>(srcH)) / height_;
            const uint8_t* row = pixels + static_cast<size_t>(sy) * srcStride;
            uint8_t* yRow = yPlane + static_cast<size_t>(y) * width_;
            if ((y & 1) == 0) {
                uint8_t* uvRow = uvPlane + static_cast<size_t>(y >> 1) * width_;
                for (int x = 0; x < width_; x += 2) {
                    const uint8_t* px0 = row + sxMap_[x];
                    int r0 = px0[rOff], g0 = px0[1], b0 = px0[bOff];
                    int y0 = ((66 * r0 + 129 * g0 + 25 * b0 + 128) >> 8) + 16;
                    yRow[x] = static_cast<uint8_t>(y0 < 0 ? 0 : (y0 > 255 ? 255 : y0));
                    int uVal = ((-38 * r0 - 74 * g0 + 112 * b0 + 128) >> 8) + 128;
                    int vVal = ((112 * r0 - 94 * g0 - 18 * b0 + 128) >> 8) + 128;
                    uvRow[x + 0] = static_cast<uint8_t>(uVal < 0 ? 0 : (uVal > 255 ? 255 : uVal));
                    uvRow[x + 1] = static_cast<uint8_t>(vVal < 0 ? 0 : (vVal > 255 ? 255 : vVal));
                    if (x + 1 < width_) {
                        const uint8_t* px1 = row + sxMap_[x + 1];
                        int r1 = px1[rOff], g1 = px1[1], b1 = px1[bOff];
                        int y1 = ((66 * r1 + 129 * g1 + 25 * b1 + 128) >> 8) + 16;
                        yRow[x + 1] = static_cast<uint8_t>(y1 < 0 ? 0 : (y1 > 255 ? 255 : y1));
                    }
                }
            } else {
                for (int x = 0; x < width_; ++x) {
                    const uint8_t* px = row + sxMap_[x];
                    int r = px[rOff], g = px[1], b = px[bOff];
                    int yVal = ((66 * r + 129 * g + 25 * b + 128) >> 8) + 16;
                    yRow[x] = static_cast<uint8_t>(yVal < 0 ? 0 : (yVal > 255 ? 255 : yVal));
                }
            }
        }

        if (!inBuf_ || !inSample_) return;
        BYTE* dst = nullptr;
        if (FAILED(inBuf_->Lock(&dst, nullptr, nullptr))) return;
        std::memcpy(dst, nv12Buffer_.data(), nv12Buffer_.size());
        inBuf_->Unlock();
        inBuf_->SetCurrentLength(static_cast<DWORD>(nv12Buffer_.size()));

        LONGLONG dur = 10000000LL / fps_;
        inSample_->SetSampleTime(static_cast<LONGLONG>(frameId_) * dur);
        inSample_->SetSampleDuration(dur);

        if (FAILED(encoder_->ProcessInput(0, inSample_.Get(), 0))) return;

        for (;;) {
            MFT_OUTPUT_STREAM_INFO osi{};
            encoder_->GetOutputStreamInfo(0, &osi);
            Microsoft::WRL::ComPtr<IMFMediaBuffer> outBuf;
            MFCreateMemoryBuffer(osi.cbSize > 0 ? osi.cbSize : 512 * 1024, &outBuf);
            Microsoft::WRL::ComPtr<IMFSample> outSample;
            MFCreateSample(&outSample);
            outSample->AddBuffer(outBuf.Get());

            MFT_OUTPUT_DATA_BUFFER odb{};
            odb.dwStreamID = 0;
            odb.pSample = outSample.Get();
            DWORD status = 0;
            HRESULT hr = encoder_->ProcessOutput(0, 1, &odb, &status);
            if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT) break;
            if (FAILED(hr)) break;

            Microsoft::WRL::ComPtr<IMFMediaBuffer> encodedBuf;
            outSample->ConvertToContiguousBuffer(&encodedBuf);
            BYTE* encPtr = nullptr;
            DWORD encLen = 0;
            if (SUCCEEDED(encodedBuf->Lock(&encPtr, nullptr, &encLen)) && encLen > 0) {
                UINT32 cleanPoint = 0;
                outSample->GetUINT32(MFSampleExtension_CleanPoint, &cleanPoint);
                uint8_t flags = cleanPoint ? kVideoFlagKeyframe : 0;

                size_t totalChunks = (static_cast<size_t>(encLen) + kVideoChunkMaxPayload - 1) / kVideoChunkMaxPayload;
                if (totalChunks > 0 && totalChunks <= kVideoMaxChunksPerFrame) {
                    uint16_t chunkCount = static_cast<uint16_t>(totalChunks);
                    sockaddr_in dstAddr{};
                    dstAddr.sin_family = AF_INET;
                    dstAddr.sin_addr.s_addr = phoneIpv4;
                    dstAddr.sin_port = htons(videoPort_);
                    auto& pkt = pktScratch_;
                    for (uint16_t c = 0; c < chunkCount; ++c) {
                        size_t off = static_cast<size_t>(c) * kVideoChunkMaxPayload;
                        uint16_t part = static_cast<uint16_t>(std::min<size_t>(kVideoChunkMaxPayload, encLen - off));
                        if (BuildVideoChunkPacket(frameId_, c, chunkCount, flags, encPtr + off, part, pkt)) {
                            sendto(sock_, reinterpret_cast<const char*>(pkt.data()),
                                   static_cast<int>(pkt.size()), 0,
                                   reinterpret_cast<const sockaddr*>(&dstAddr), sizeof(dstAddr));
                            if ((c & 3) == 3 && c + 1 < chunkCount) std::this_thread::yield();
                        }
                    }
                }
                encodedBuf->Unlock();
            }
        }
        ++frameId_;
    }

    SOCKET sock_ = INVALID_SOCKET;
    bool wsaStarted_ = false;
    bool coInitialized_ = false;
    bool mfStarted_ = false;
    Microsoft::WRL::ComPtr<ID3D11Device> device_;
    Microsoft::WRL::ComPtr<ID3D11DeviceContext> ctx_;
    Microsoft::WRL::ComPtr<ID3D11Texture2D> resolveTex_;
    Microsoft::WRL::ComPtr<ID3D11Texture2D> stagingBgra_;
    Microsoft::WRL::ComPtr<IMFTransform> encoder_;
    Microsoft::WRL::ComPtr<IMFMediaBuffer> inBuf_;
    Microsoft::WRL::ComPtr<IMFSample> inSample_;
    std::vector<SharedEntry> sharedCache_;
    std::vector<uint8_t> nv12Buffer_;
    std::vector<uint8_t> captureScratch_;
    std::vector<uint8_t> pktScratch_;
    std::vector<int> sxMap_;
    UINT lastSrcW_ = 0;
#endif

    std::mutex mu_;
    std::mutex queueMu_;
    std::condition_variable workerCv_;
    std::thread workerThread_;
    std::atomic<bool> workerRunning_{ false };
    std::vector<uint8_t> pendingBgra_;
    uint32_t pendingW_ = 0;
    uint32_t pendingH_ = 0;
    bool pendingIsBgra_ = true;
    uint32_t pendingPhoneIp_ = 0;
    bool hasPendingFrame_ = false;

    bool initialized_ = false;
    int width_ = 1280;
    int height_ = 720;
    int fps_ = 60;
    int bitrateBps_ = 6000000;
    uint16_t videoPort_ = kDefaultVideoPort;
    uint32_t frameId_ = 0;
};

} // namespace cardboardxr
