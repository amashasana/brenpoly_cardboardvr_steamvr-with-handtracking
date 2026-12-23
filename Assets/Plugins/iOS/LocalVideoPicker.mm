#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <cstring>

extern "C" void UnitySendMessage(const char* obj, const char* method, const char* msg);
extern UIViewController* UnityGetGLViewController(void);

static NSString* FourCCToString(FourCharCode code) {
    char s[5] = {
        (char)((code >> 24) & 0xFF),
        (char)((code >> 16) & 0xFF),
        (char)((code >> 8) & 0xFF),
        (char)(code & 0xFF),
        '\0'
    };
    return [NSString stringWithUTF8String:s];
}

static void LogVideoMetadata(NSString* filePath) {
    if (filePath.length == 0) return;
    AVURLAsset* asset = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:filePath] options:nil];
    NSArray<AVAssetTrack*>* tracks = [asset tracksWithMediaType:AVMediaTypeVideo];
    if (tracks.count == 0) {
        NSLog(@"[Video] No video track found in %@", filePath.lastPathComponent);
        return;
    }
    AVAssetTrack* track = tracks.firstObject;
    CGSize sz = track.naturalSize;
    CGAffineTransform t = track.preferredTransform;
    CGSize disp = CGSizeApplyAffineTransform(sz, t);
    int w = (int)llround(fabs(disp.width));
    int h = (int)llround(fabs(disp.height));
    float fps = track.nominalFrameRate;
    NSString* codec = @"unknown";
    if (track.formatDescriptions.count > 0) {
        CMFormatDescriptionRef fd = (__bridge CMFormatDescriptionRef)track.formatDescriptions.firstObject;
        if (fd != NULL) {
            codec = FourCCToString(CMFormatDescriptionGetMediaSubType(fd));
        }
    }
    BOOL playable = asset.isPlayable;
    NSLog(@"[Video] Picked %@: %dx%d @ %.1f fps, codec=%@, isPlayable=%@",
          filePath.lastPathComponent, w, h, fps, codec, playable ? @"YES" : @"NO");
}

@interface PcVrVideoPickerDelegate : NSObject <UIDocumentPickerDelegate, UIAdaptivePresentationControllerDelegate>
@property (nonatomic, copy) NSString* destFolder;
@property (nonatomic, copy) NSString* callbackObject;
@property (nonatomic, copy) NSString* callbackMethod;
@property (nonatomic) BOOL finished;
@end

static PcVrVideoPickerDelegate* g_pickerDelegate = nil;

@implementation PcVrVideoPickerDelegate

- (void)finishWithPath:(NSString*)path {
    if (self.finished) return;
    self.finished = YES;
    const char* obj = self.callbackObject ? [self.callbackObject UTF8String] : "";
    const char* method = self.callbackMethod ? [self.callbackMethod UTF8String] : "";
    const char* msg = path ? [path UTF8String] : "";
    if (obj[0] != '\0' && method[0] != '\0') {
        UnitySendMessage(obj, method, msg);
    }
    g_pickerDelegate = nil;
}

- (void)documentPicker:(UIDocumentPickerViewController*)controller didPickDocumentsAtURLs:(NSArray<NSURL*>*)urls {
    if (urls.count == 0) {
        [self finishWithPath:@""];
        return;
    }
    NSURL* srcUrl = urls.firstObject;
    NSString* dest = self.destFolder;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        BOOL accessing = [srcUrl startAccessingSecurityScopedResource];
        NSString* copiedPath = @"";
        NSFileManager* fm = [NSFileManager defaultManager];
        if (dest.length > 0) {
            NSError* dirErr = nil;
            if (![fm createDirectoryAtPath:dest withIntermediateDirectories:YES attributes:nil error:&dirErr] && dirErr != nil) {
                NSLog(@"[Video] Failed to create video folder %@: %@", dest, dirErr.localizedDescription);
            }
            NSString* baseName = srcUrl.lastPathComponent.length > 0 ? srcUrl.lastPathComponent : @"video.mp4";
            NSString* stem = [baseName stringByDeletingPathExtension];
            NSString* ext = [baseName pathExtension];
            NSString* target = [dest stringByAppendingPathComponent:baseName];
            int suffix = 1;
            while ([fm fileExistsAtPath:target]) {
                NSString* candidate = ext.length > 0
                    ? [NSString stringWithFormat:@"%@_%d.%@", stem, suffix++, ext]
                    : [NSString stringWithFormat:@"%@_%d", stem, suffix++];
                target = [dest stringByAppendingPathComponent:candidate];
            }
            NSDictionary* fsAttrs = [fm attributesOfFileSystemForPath:dest error:nil];
            unsigned long long freeBytes = [fsAttrs[NSFileSystemFreeSize] unsignedLongLongValue];
            NSNumber* fileSizeNum = nil;
            [srcUrl getResourceValue:&fileSizeNum forKey:NSURLFileSizeKey error:nil];
            unsigned long long srcBytes = [fileSizeNum unsignedLongLongValue];
            NSError* err = nil;
            if (srcBytes > 0 && freeBytes > 0 && freeBytes < srcBytes + (256ULL * 1024ULL * 1024ULL)) {
                NSLog(@"[Video] Aborting 4K copy due to low disk space: need %llu bytes, free %llu bytes", srcBytes, freeBytes);
            } else if ([fm copyItemAtURL:srcUrl toURL:[NSURL fileURLWithPath:target] error:&err]) {
                copiedPath = target;
                LogVideoMetadata(copiedPath);
            } else if (err != nil) {
                NSLog(@"[Video] Failed to copy picked video to %@: %@", target, err.localizedDescription);
            }
        }
        if (accessing) {
            [srcUrl stopAccessingSecurityScopedResource];
        }
        dispatch_async(dispatch_get_main_queue(), ^{
            [self finishWithPath:copiedPath];
        });
    });
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController*)controller {
    [self finishWithPath:@""];
}

- (void)presentationControllerDidDismiss:(UIPresentationController*)presentationController {
    [self finishWithPath:@""];
}

@end

extern "C" {

bool PcVrPickLocalVideo(const char* destFolder, const char* callbackObj, const char* callbackMethod) {
    if (!destFolder || !callbackObj || !callbackMethod) return false;
    NSString* folder = [NSString stringWithUTF8String:destFolder];
    NSString* obj = [NSString stringWithUTF8String:callbackObj];
    NSString* method = [NSString stringWithUTF8String:callbackMethod];

    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController* root = UnityGetGLViewController();
        if (!root || g_pickerDelegate != nil || root.presentedViewController != nil) {
            UnitySendMessage([obj UTF8String], [method UTF8String], "");
            return;
        }

        PcVrVideoPickerDelegate* del = [[PcVrVideoPickerDelegate alloc] init];
        del.destFolder = folder;
        del.callbackObject = obj;
        del.callbackMethod = method;
        g_pickerDelegate = del;

        NSArray<UTType*>* types = @[ UTTypeMovie, UTTypeVideo, UTTypeMPEG4Movie, UTTypeQuickTimeMovie ];
        UIDocumentPickerViewController* picker = [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:types asCopy:YES];
        picker.delegate = del;
        picker.allowsMultipleSelection = NO;
        picker.presentationController.delegate = del;
        [root presentViewController:picker animated:YES completion:nil];
    });
    return true;
}

} // extern "C"
