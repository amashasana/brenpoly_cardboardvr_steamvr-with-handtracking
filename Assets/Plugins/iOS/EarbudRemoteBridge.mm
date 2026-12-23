// Bridges Bluetooth earbud AVRCP touch controls (e.g., Soundcore R50i NC) to Unity on iOS.
// Registers MPRemoteCommandCenter handlers and keeps a lightweight silent AVAudioPlayer active
// so iOS promotes this app to the "Now Playing" receiver instead of swallowing earbud taps.

#import <AVFoundation/AVFoundation.h>
#import <Foundation/Foundation.h>
#import <MediaPlayer/MediaPlayer.h>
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
std::atomic<int> gPendingClick{0};

NSData* MakeSilentWavData()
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
} // namespace

extern "C" void CardboardXR_EarbudRemoteStart()
{
    std::lock_guard<std::mutex> lock(gEarbudMu);
    if (gStarted) return;
    gStarted = true;

    dispatch_async(dispatch_get_main_queue(), ^{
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
            gSilentPlayer = [[AVAudioPlayer alloc] initWithData:MakeSilentWavData() error:&playErr];
            if (gSilentPlayer != nil) {
                gSilentPlayer.numberOfLoops = -1;
                gSilentPlayer.volume = 0.0f;
                [gSilentPlayer prepareToPlay];
                [gSilentPlayer play];
            } else if (playErr != nil) {
                NSLog(@"[Earbud] AVAudioPlayer init failed: %@", playErr.localizedDescription);
            }
        }

        UpdateNowPlaying();

        MPRemoteCommandCenter* cc = [MPRemoteCommandCenter sharedCommandCenter];
        cc.togglePlayPauseCommand.enabled = YES;
        gToggleTarget = [cc.togglePlayPauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            gPendingClick.store(1, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.playCommand.enabled = YES;
        gPlayTarget = [cc.playCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            gPendingClick.store(1, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.pauseCommand.enabled = YES;
        gPauseTarget = [cc.pauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            gPendingClick.store(1, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.nextTrackCommand.enabled = YES;
        gNextTarget = [cc.nextTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            gPendingClick.store(2, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        cc.previousTrackCommand.enabled = YES;
        gPrevTarget = [cc.previousTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
            (void)event;
            gPendingClick.store(3, std::memory_order_release);
            return MPRemoteCommandHandlerStatusSuccess;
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
        if (gSilentPlayer != nil) {
            [gSilentPlayer stop];
            gSilentPlayer = nil;
        }
        MPRemoteCommandCenter* cc = [MPRemoteCommandCenter sharedCommandCenter];
        if (gToggleTarget != nil) { [cc.togglePlayPauseCommand removeTarget:gToggleTarget]; gToggleTarget = nil; }
        if (gPlayTarget != nil)   { [cc.playCommand removeTarget:gPlayTarget]; gPlayTarget = nil; }
        if (gPauseTarget != nil)  { [cc.pauseCommand removeTarget:gPauseTarget]; gPauseTarget = nil; }
        if (gNextTarget != nil)   { [cc.nextTrackCommand removeTarget:gNextTarget]; gNextTarget = nil; }
        if (gPrevTarget != nil)   { [cc.previousTrackCommand removeTarget:gPrevTarget]; gPrevTarget = nil; }
        cc.togglePlayPauseCommand.enabled = NO;
        cc.playCommand.enabled = NO;
        cc.pauseCommand.enabled = NO;
        cc.nextTrackCommand.enabled = NO;
        cc.previousTrackCommand.enabled = NO;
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
