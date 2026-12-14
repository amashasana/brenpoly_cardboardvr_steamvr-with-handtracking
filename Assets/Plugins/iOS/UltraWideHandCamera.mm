// Parallel 0.5x Ultra Wide camera stream for wide-FOV hand tracking alongside ARKit 1x world tracking.
// Keeps ARWorldTrackingConfiguration untouched for 6DoF head pose while capturing BGRA frames,
// presentation timestamps, and simd matrix_float3x3 intrinsics from AVCaptureDeviceTypeBuiltInUltraWideCamera.

#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <Foundation/Foundation.h>
#import <simd/simd.h>
#import <mutex>
#import <vector>

@interface CardboardXRUWDelegate : NSObject <AVCaptureVideoDataOutputSampleBufferDelegate>
@end

namespace {
std::mutex gUwMutex;
AVCaptureMultiCamSession* gUwSession = nil;
dispatch_queue_t gUwQueue = nil;
CardboardXRUWDelegate* gUwDelegate = nil;
std::vector<uint8_t> gLatestBgra;
int gLatestWidth = 0;
int gLatestHeight = 0;
float gFx = 0.0f;
float gFy = 0.0f;
float gCx = 0.0f;
float gCy = 0.0f;
int64_t gLatestPtsNs = 0;
uint64_t gFrameSeq = 0;
} // namespace

@implementation CardboardXRUWDelegate
- (void)captureOutput:(AVCaptureOutput*)output
didOutputSampleBuffer:(CMSampleBufferRef)sampleBuffer
       fromConnection:(AVCaptureConnection*)connection
{
    (void)output;
    (void)connection;
    CVPixelBufferRef pb = CMSampleBufferGetImageBuffer(sampleBuffer);
    if (!pb) return;

    if (CVPixelBufferLockBaseAddress(pb, kCVPixelBufferLock_ReadOnly) != kCVReturnSuccess) return;
    const int w = (int)CVPixelBufferGetWidth(pb);
    const int h = (int)CVPixelBufferGetHeight(pb);
    const size_t stride = CVPixelBufferGetBytesPerRow(pb);
    const uint8_t* src = (const uint8_t*)CVPixelBufferGetBaseAddress(pb);

    float fx = 0.0f, fy = 0.0f, cx = (float)w * 0.5f, cy = (float)h * 0.5f;
    CFTypeRef intr = CMGetAttachment(sampleBuffer, kCMSampleBufferAttachmentKey_CameraIntrinsicMatrix, nullptr);
    if (intr && CFGetTypeID(intr) == CFDataGetTypeID()) {
        CFDataRef data = (CFDataRef)intr;
        if (CFDataGetLength(data) >= (CFIndex)sizeof(matrix_float3x3)) {
            const matrix_float3x3* m = (const matrix_float3x3*)CFDataGetBytePtr(data);
            fx = m->columns[0][0];
            fy = m->columns[1][1];
            cx = m->columns[2][0];
            cy = m->columns[2][1];
        }
    }
    const CMTime pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer);
    const int64_t ptsNs = CMTIME_IS_VALID(pts) ? (int64_t)(CMTimeGetSeconds(pts) * 1e9) : 0;

    if (w > 0 && h > 0 && src != nullptr) {
        std::lock_guard<std::mutex> lock(gUwMutex);
        const size_t rowBytes = (size_t)w * 4;
        gLatestBgra.resize(rowBytes * (size_t)h);
        for (int y = 0; y < h; ++y) {
            memcpy(gLatestBgra.data() + (size_t)y * rowBytes, src + (size_t)y * stride, rowBytes);
        }
        gLatestWidth = w;
        gLatestHeight = h;
        if (fx > 1.0f && fy > 1.0f) {
            gFx = fx;
            gFy = fy;
            gCx = cx;
            gCy = cy;
        }
        if (ptsNs > 0) gLatestPtsNs = ptsNs;
        ++gFrameSeq;
    }
    CVPixelBufferUnlockBaseAddress(pb, kCVPixelBufferLock_ReadOnly);
}
@end

extern "C" int CardboardXR_UltraWideSupported()
{
    if (![AVCaptureMultiCamSession isMultiCamSupported]) return 0;
    AVCaptureDevice* dev = [AVCaptureDevice defaultDeviceWithDeviceType:AVCaptureDeviceTypeBuiltInUltraWideCamera
                                                              mediaType:AVMediaTypeVideo
                                                               position:AVCaptureDevicePositionBack];
    return dev != nil ? 1 : 0;
}

extern "C" void CardboardXR_UltraWideStop()
{
    AVCaptureMultiCamSession* toStop = nil;
    {
        std::lock_guard<std::mutex> lock(gUwMutex);
        toStop = gUwSession;
        gUwSession = nil;
        gUwDelegate = nil;
        gLatestBgra.clear();
        gLatestWidth = 0;
        gLatestHeight = 0;
        gLatestPtsNs = 0;
    }
    if (toStop != nil) {
        [toStop stopRunning];
    }
}

extern "C" int CardboardXR_UltraWideStart()
{
    if (!CardboardXR_UltraWideSupported()) return 0;
    CardboardXR_UltraWideStop();

    AVCaptureDevice* dev = [AVCaptureDevice defaultDeviceWithDeviceType:AVCaptureDeviceTypeBuiltInUltraWideCamera
                                                              mediaType:AVMediaTypeVideo
                                                               position:AVCaptureDevicePositionBack];
    if (!dev) return 0;

    // Pick lowest-bandwidth >= 640x480 format (<= 1280x720) to keep thermal load and copy size low.
    if ([dev lockForConfiguration:nil]) {
        AVCaptureDeviceFormat* chosen = nil;
        int bestPixels = INT_MAX;
        for (AVCaptureDeviceFormat* fmt in dev.formats) {
            CMVideoDimensions dim = CMVideoFormatDescriptionGetDimensions(fmt.formatDescription);
            const int px = dim.width * dim.height;
            if (dim.width >= 640 && dim.height >= 480 && dim.width <= 1280 && dim.height <= 720 && px < bestPixels) {
                bestPixels = px;
                chosen = fmt;
            }
        }
        if (chosen) dev.activeFormat = chosen;
        [dev unlockForConfiguration];
    }

    NSError* err = nil;
    AVCaptureDeviceInput* input = [AVCaptureDeviceInput deviceInputWithDevice:dev error:&err];
    if (!input || err) return 0;

    AVCaptureMultiCamSession* session = [[AVCaptureMultiCamSession alloc] init];
    [session beginConfiguration];
    if (![session canAddInput:input]) {
        [session commitConfiguration];
        return 0;
    }
    [session addInputWithNoConnections:input];

    AVCaptureVideoDataOutput* out = [[AVCaptureVideoDataOutput alloc] init];
    out.alwaysDiscardsLateVideoFrames = YES;
    out.videoSettings = @{
        (id)kCVPixelBufferPixelFormatTypeKey : @(kCVPixelFormatType_32BGRA)
    };
    if (![session canAddOutput:out]) {
        [session commitConfiguration];
        return 0;
    }
    [session addOutputWithNoConnections:out];

    NSArray<AVCaptureInputPort*>* ports = [input portsWithMediaType:AVMediaTypeVideo
                                                   sourceDeviceType:AVCaptureDeviceTypeBuiltInUltraWideCamera
                                                 sourceDevicePosition:AVCaptureDevicePositionBack];
    if (ports.count == 0) {
        [session commitConfiguration];
        return 0;
    }
    AVCaptureConnection* conn = [AVCaptureConnection connectionWithInputPorts:ports output:out];
    if (![session canAddConnection:conn]) {
        [session commitConfiguration];
        return 0;
    }
    [session addConnection:conn];
    if (conn.isCameraIntrinsicMatrixDeliverySupported) {
        conn.cameraIntrinsicMatrixDeliveryEnabled = YES;
    }
    [session commitConfiguration];

    dispatch_queue_t q = dispatch_queue_create("com.cardboardxr.ultrawide.hands", DISPATCH_QUEUE_SERIAL);
    CardboardXRUWDelegate* del = [[CardboardXRUWDelegate alloc] init];
    [out setSampleBufferDelegate:del queue:q];

    {
        std::lock_guard<std::mutex> lock(gUwMutex);
        gUwQueue = q;
        gUwDelegate = del;
        gUwSession = session;
    }
    dispatch_async(q, ^{
        [session startRunning];
    });
    return 1;
}

extern "C" int CardboardXR_UltraWideCopyLatestBGRA(
    uint8_t* dst, int dstCapacityBytes,
    int* outWidth, int* outHeight,
    float* outFx, float* outFy, float* outCx, float* outCy,
    int64_t* outPtsNs,
    uint64_t* outSeq)
{
    if (!dst || dstCapacityBytes <= 0) return 0;
    std::lock_guard<std::mutex> lock(gUwMutex);
    const size_t needed = gLatestBgra.size();
    if (needed == 0 || needed > (size_t)dstCapacityBytes) return 0;
    memcpy(dst, gLatestBgra.data(), needed);
    if (outWidth) *outWidth = gLatestWidth;
    if (outHeight) *outHeight = gLatestHeight;
    if (outFx) *outFx = gFx;
    if (outFy) *outFy = gFy;
    if (outCx) *outCx = gCx;
    if (outCy) *outCy = gCy;
    if (outPtsNs) *outPtsNs = gLatestPtsNs;
    if (outSeq) *outSeq = gFrameSeq;
    return (int)needed;
}
