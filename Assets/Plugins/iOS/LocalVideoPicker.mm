#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <cstring>

extern "C" void UnitySendMessage(const char* obj, const char* method, const char* msg);
extern UIViewController* UnityGetGLViewController(void);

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
            NSError* err = nil;
            if ([fm copyItemAtURL:srcUrl toURL:[NSURL fileURLWithPath:target] error:&err]) {
                copiedPath = target;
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

        NSArray<UTType*>* types = @[ UTTypeMovie, UTTypeMPEG4Movie, UTTypeQuickTimeMovie ];
        UIDocumentPickerViewController* picker = [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:types asCopy:YES];
        picker.delegate = del;
        picker.allowsMultipleSelection = NO;
        picker.presentationController.delegate = del;
        [root presentViewController:picker animated:YES completion:nil];
    });
    return true;
}

} // extern "C"
