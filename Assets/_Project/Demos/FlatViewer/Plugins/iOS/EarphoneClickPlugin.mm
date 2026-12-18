#import <AVFoundation/AVFoundation.h>
#import <Foundation/Foundation.h>
#import <MediaPlayer/MediaPlayer.h>

extern "C" void UnitySendMessage(const char* obj, const char* method, const char* msg);

static NSString* s_TargetObject = nil;
static BOOL s_Active = NO;
static id s_ToggleTarget = nil;
static id s_PlayTarget = nil;
static id s_PauseTarget = nil;
static id s_NextTarget = nil;
static id s_PrevTarget = nil;

// Ensures iOS plays Unity AudioSource output (UI sounds & ambience) even when the hardware
// Ring/Silent switch is on, while allowing coexistence with other audio when EarPods remote
// mode isn't claimed.
extern "C" void AudioSession_EnsureActive(void)
{
    NSError* error = nil;
    AVAudioSession* session = [AVAudioSession sharedInstance];
    AVAudioSessionCategoryOptions opts = AVAudioSessionCategoryOptionMixWithOthers;
    [session setCategory:AVAudioSessionCategoryPlayback withOptions:opts error:&error];
    if (error != nil)
        NSLog(@"[CardboardXR Audio] setCategory error: %@", error.localizedDescription);
    error = nil;
    [session setActive:YES error:&error];
    if (error != nil)
        NSLog(@"[CardboardXR Audio] setActive error: %@", error.localizedDescription);
}

static void SendCommand(const char* cmd)
{
    if (!s_Active || s_TargetObject == nil)
        return;
    dispatch_async(dispatch_get_main_queue(), ^{
        if (s_Active && s_TargetObject != nil)
        {
            UnitySendMessage([s_TargetObject UTF8String], "OnEarphoneCommand", cmd);
        }
    });
}

extern "C" void EarphoneClick_Start(const char* gameObjectName)
{
    if (gameObjectName == nullptr)
        return;

    s_TargetObject = [NSString stringWithUTF8String:gameObjectName];
    if (s_Active)
        return;

    s_Active = YES;

    NSError* error = nil;
    AVAudioSession* session = [AVAudioSession sharedInstance];
    [session setCategory:AVAudioSessionCategoryPlayback withOptions:AVAudioSessionCategoryOptionMixWithOthers error:&error];
    [session setActive:YES error:&error];

    MPRemoteCommandCenter* cc = [MPRemoteCommandCenter sharedCommandCenter];

    cc.togglePlayPauseCommand.enabled = YES;
    s_ToggleTarget = [cc.togglePlayPauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
        SendCommand("click");
        return MPRemoteCommandHandlerStatusSuccess;
    }];

    cc.playCommand.enabled = YES;
    s_PlayTarget = [cc.playCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
        SendCommand("click");
        return MPRemoteCommandHandlerStatusSuccess;
    }];

    cc.pauseCommand.enabled = YES;
    s_PauseTarget = [cc.pauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
        SendCommand("click");
        return MPRemoteCommandHandlerStatusSuccess;
    }];

    cc.nextTrackCommand.enabled = YES;
    s_NextTarget = [cc.nextTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
        SendCommand("next");
        return MPRemoteCommandHandlerStatusSuccess;
    }];

    cc.previousTrackCommand.enabled = YES;
    s_PrevTarget = [cc.previousTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent* event) {
        SendCommand("prev");
        return MPRemoteCommandHandlerStatusSuccess;
    }];

    [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = @{
        MPMediaItemPropertyTitle: @"CardboardXR Flat Viewer",
        MPMediaItemPropertyArtist: @"EarPods Click Active"
    };
}

extern "C" void EarphoneClick_Stop(void)
{
    if (!s_Active)
        return;

    s_Active = NO;
    MPRemoteCommandCenter* cc = [MPRemoteCommandCenter sharedCommandCenter];

    if (s_ToggleTarget != nil) { [cc.togglePlayPauseCommand removeTarget:s_ToggleTarget]; s_ToggleTarget = nil; }
    if (s_PlayTarget != nil)   { [cc.playCommand removeTarget:s_PlayTarget]; s_PlayTarget = nil; }
    if (s_PauseTarget != nil)  { [cc.pauseCommand removeTarget:s_PauseTarget]; s_PauseTarget = nil; }
    if (s_NextTarget != nil)   { [cc.nextTrackCommand removeTarget:s_NextTarget]; s_NextTarget = nil; }
    if (s_PrevTarget != nil)   { [cc.previousTrackCommand removeTarget:s_PrevTarget]; s_PrevTarget = nil; }

    cc.togglePlayPauseCommand.enabled = NO;
    cc.playCommand.enabled = NO;
    cc.pauseCommand.enabled = NO;
    cc.nextTrackCommand.enabled = NO;
    cc.previousTrackCommand.enabled = NO;

    [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = nil;
    s_TargetObject = nil;

    // Restore mixable Playback session so Home UI & ambient sounds keep working.
    AudioSession_EnsureActive();
}
