// Bridges Bluetooth earbud AVRCP touch controls (e.g., Soundcore R50i NC) to Unity on iOS.
// Re-asserts AVAudioSessionCategoryPlayback after Unity FMOD init, calls beginReceivingRemoteControlEvents,
// keeps a virtually silent non-zero AVAudioPlayer active, and registers MPRemoteCommandCenter handlers.

#import <AVFoundation/AVFoundation.h>
#import <Foundation/Foundation.h>
#import <MediaPlayer/MediaPlayer.h>
#import <UIKit/UIKit.h>
#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <vector>

namespace {
std::mutex gEarbudMu;
bool gStarted = false;
AVAudioPlayer* gSilentPlayer = nil;
id gToggleTarget = nil;
id gPlayTarget = nil;
id gPauseTarget = nil;
id gNextTarget = nil;
id gPrevTarget = nil;
id gSkipFwdTarget = nil;
id gSkipBackTarget = nil;
id gActiveObs = nil;
id gRouteObs = nil;
id gInterruptObs = nil;
std::atomic<int> gPendingClick{0};

NSData* MakeNearSilentWavData()
{
    const uint32_t sampleRate = 8000;
    const uint32_t numSamples = sampleRate;
    const uint16_t numChannels = 1;
    const uint16_t bitsPerSample = 16;
    const uint32_t dataSize = numSamples * numChannels * (bitsPerSample / 8);
    const uint32_t chunkSize = 36 + dataSize;
    const uint32_t byteRate = sampleRate * numChannels * (bitsPerSample / 8);
    const uint16_t blockAlign = numChannels * (bitsPerSample / 8);

    std::vector<uint8_t> wav(44 + dataSize, 0);
    auto writeStr = [&](size_t off, const char* s) { std::memcpy(wav.data() + off, s, 4); };
    auto writeU32 = [&](size_t off, uint32_t v) { std::memcpy(wav.data() + off, &v, 4); };
    auto writeU16 = [&](size_t off, uint16_t v) { std::memcpy(wav.data() + off, &v, 2); };

    writeStr(0, "RIFF");
    writeU32(4, chunkSize);
    writeStr(8, "WAVE");
    writeStr(12, "fmt ");
    writeU32(16, 16);
    writeU16(20, 1);
    writeU16(22, numChannels);
    writeU32(24, sampleRate);
    writeU32(28, byteRate);
    writeU16(32, blockAlign);
    writeU16(34, bitsPerSample);
    writeStr(36, "data");
    writeU32(40, dataSize);

    // Imperceptible +/-1 LSB sample so iOS never optimizes the audio track away as zero-energy silence.
    for (uint32_t i = 0; i < numSamples; ++i) {
        int16_t sample = (i & 1) ? 1 : -1;
        std::memcpy(wav.data() + 44 + (size_t)i * 2, &sample, 2);
    }
    return [NSData dataWithBytes:wav.data() length:wav.size()];
}

void UpdateNowPlaying()
{
    MPNowPlayingInfoCenter* info = [MPNowPlayingInfoCenter defaultCenter];
    info.nowPlayingInfo = @{
        MPMediaItemPropertyTitle : @"CardboardXR VR",
        MPNowPlayingInfoPropertyPlaybackRate : @(1.0),
        MPNowPlayingInfoPropertyElapsedPlaybackTime : @(0.0),
        MPMediaItemPropertyPlaybackDuration : @(60.0)
    };
}

void EnsureAudioAndNowPlayingOnMain()
{
    AVAudioSession* session = [AVAudioSession sharedInstance];
    NSError* err = nil;
    if (![session setCategory:AVAudioSessionCategoryPlayback error:&err] && err != nil) {
        NSLog(@"[Earbud] setCategory failed: %@", err.localizedDescription);
    }
    err = nil;
    if (![session setActive:YES error:&err] && err != nil) {
        NSLog(@"[Earbud] setActive(YES) failed: %@", err.localizedDescription);
    }

    if (gSilentPlayer == nil) {
        NSError* playErr = nil;
        gSilentPlayer = [[AVAudioPlayer alloc] initWithData:MakeNearSilentWavData() error:&playErr];
        if (gSilentPlayer != nil) {
            gSilentPlayer.numberOfLoops = -1;
            gSilentPlayer.volume = 0.01f;
            [gSilentPlayer prepareToPlay];
            [gSilentPlayer play];
        } else if (playErr != nil) {
            NSLog(@"[Earbud] AVAudioPlayer init failed: %@", playErr.localizedDescription);
        }
    } else if (!gSilentPlayer.isPlaying) {
        [gSilentPlayer play];
    }

    [[UIApplication sharedApplication] beginReceivingRemoteControlEvents];
    UpdateNowPlaying();
}
} // namespace

extern "C" void CardboardXR_EarbudRemoteStart()
{
    std::lock_guard<std::mutex> lock(gEarbudMu);
    if (gStarted) return;
    gStarted = true;

    dispatch_async(dispatch_get_main_queue(), ^{
        EnsureAudioAndNowPlayingOnMain();

        // Re-assert after Unity's FMOD audio engine finishes initializing (~1 s after launch).
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(1.0 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            std::lock_guard<std::mutex> innerLock(gEarbudMu);
            if (gStarted) EnsureAudioAndNowPlayingOnMain();
        });

        MPRemoteCommandCenter* cc = [MPRemoteCommandCenter sharedCommandCenter];
        cc.togglePlayPauseCommand.enabled = YES;
        gToggleTarget = [cc.togglePlayPauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received togglePlayPause");
            gPendingClick.store(1, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.playCommand.enabled = YES;
        gPlayTarget = [cc.playCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received playCommand");
            gPendingClick.store(1, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.pauseCommand.enabled = YES;
        gPauseTarget = [cc.pauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received pauseCommand");
            gPendingClick.store(1, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.nextTrackCommand.enabled = YES;
        gNextTarget = [cc.nextTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received nextTrack");
            gPendingClick.store(2, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.previousTrackCommand.enabled = YES;
        gPrevTarget = [cc.previousTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received previousTrack");
            gPendingClick.store(3, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.skipForwardCommand.enabled = YES;
        gSkipFwdTarget = [cc.skipForwardCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received skipForward");
            gPendingClick.store(2, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.skipBackwardCommand.enabled = YES;
        gSkipBackTarget = [cc.skipBackwardCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            NSLog(@"[Earbud] Received skipBackward");
            gPendingClick.store(3, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        NSNotificationCenter* nc = [NSNotificationCenter defaultCenter];
        gActiveObs = [nc addObserverForName:UIApplicationDidBecomeActiveNotification
                                     object:nil
                                      queue:[NSOperationQueue mainQueue]
                                 usingBlock:^(NSNotification* note) {
                                     (void)note;
                                     std::lock_guard<std::mutex> innerLock(gEarbudMu);
                                     if (gStarted) EnsureAudioAndNowPlayingOnMain();
                                 }];
        gRouteObs = [nc addObserverForName:AVAudioSessionRouteChangeNotification
                                    object:nil
                                     queue:[NSOperationQueue mainQueue]
                                usingBlock:^(NSNotification* note) {
                                    (void)note;
                                    std::lock_guard<std::mutex> innerLock(gEarbudMu);
                                    if (gStarted) EnsureAudioAndNowPlayingOnMain();
                                }];
        gInterruptObs = [nc addObserverForName:AVAudioSessionInterruptionNotification
                                        object:nil
                                         queue:[NSOperationQueue mainQueue]
                                    usingBlock:^(NSNotification* note) {
                                        NSNumber* typeNum = note.userInfo[AVAudioSessionInterruptionTypeKey];
                                        if (typeNum != nil && typeNum.unsignedIntegerValue == AVAudioSessionInterruptionTypeBegan)
                                            return;
                                        std::lock_guard<std::mutex> innerLock(gEarbudMu);
                                        if (gStarted) EnsureAudioAndNowPlayingOnMain();
                                    }];
    });
}

extern "C" void CardboardXR_EarbudRemoteStop()
{
    std::lock_guard<std::mutex> lock(gEarbudMu);
    if (!gStarted) return;
    gStarted = false;
    gPendingClick.store(0, std::memory_order_release);

    dispatch_async(dispatch_get_main_queue(), ^{
        NSNotificationCenter* nc = [NSNotificationCenter defaultCenter];
        if (gActiveObs != nil) { [nc removeObserver:gActiveObs]; gActiveObs = nil; }
        if (gRouteObs != nil) { [nc removeObserver:gRouteObs]; gRouteObs = nil; }
        if (gInterruptObs != nil) { [nc removeObserver:gInterruptObs]; gInterruptObs = nil; }

        if (gSilentPlayer != nil) {
            [gSilentPlayer stop];
            gSilentPlayer = nil;
        }
        MPRemoteCommandCenter* cc = [MPRemoteCommandCenter sharedCommandCenter];
        if (gToggleTarget != nil)   { [cc.togglePlayPauseCommand removeTarget:gToggleTarget]; gToggleTarget = nil; }
        if (gPlayTarget != nil)     { [cc.playCommand removeTarget:gPlayTarget]; gPlayTarget = nil; }
        if (gPauseTarget != nil)    { [cc.pauseCommand removeTarget:gPauseTarget]; gPauseTarget = nil; }
        if (gNextTarget != nil)     { [cc.nextTrackCommand removeTarget:gNextTarget]; gNextTarget = nil; }
        if (gPrevTarget != nil)     { [cc.previousTrackCommand removeTarget:gPrevTarget]; gPrevTarget = nil; }
        if (gSkipFwdTarget != nil)  { [cc.skipForwardCommand removeTarget:gSkipFwdTarget]; gSkipFwdTarget = nil; }
        if (gSkipBackTarget != nil) { [cc.skipBackwardCommand removeTarget:gSkipBackTarget]; gSkipBackTarget = nil; }
        cc.togglePlayPauseCommand.enabled = NO;
        cc.playCommand.enabled = NO;
        cc.pauseCommand.enabled = NO;
        cc.nextTrackCommand.enabled = NO;
        cc.previousTrackCommand.enabled = NO;
        cc.skipForwardCommand.enabled = NO;
        cc.skipBackwardCommand.enabled = NO;
        [[UIApplication sharedApplication] endReceivingRemoteControlEvents];
        [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = nil;

        NSError* err = nil;
        if (![[AVAudioSession sharedInstance] setActive:NO
                                            withOptions:AVAudioSessionSetActiveOptionNotifyOthersOnDeactivation
                                                  error:&err] && err != nil) {
            NSLog(@"[Earbud] setActive(NO) failed: %@", err.localizedDescription);
        }
    });
}

extern "C" int CardboardXR_EarbudRemotePopClick()
{
    return gPendingClick.exchange(0, std::memory_order_acq_rel);
}
