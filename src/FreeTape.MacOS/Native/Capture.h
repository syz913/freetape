#import <AppKit/AppKit.h>
#import <AVFoundation/AVFoundation.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <math.h>
#import <stdint.h>
#import <stdlib.h>
#import <string.h>
#import <unistd.h>

// Native sources, mixer, and movie writer share one serial sample queue. Capture
// startup/consent and finalization are asynchronous; no render callback waits for them.
dispatch_queue_t FTQueue(void);
NSError *FTError(NSString *message);
NSString *FTErrorMessage(NSString *message, NSError *_Nullable error);
CMTime FTHostTime(void);
CMTime FTToHost(CMTime timestamp, CMClockRef _Nullable clock);

typedef NS_ENUM(int, FTAudioKind) { FTPlayback, FTApplication, FTMicrophone };
typedef NS_ENUM(int, FTAudioState) { FTAudioStarting, FTAudioReady, FTAudioFailed };

@interface FTAudio : NSObject
@property(atomic, readonly) FTAudioState state;
@property(atomic, copy, readonly) NSString *error;
@property(nonatomic, readonly) double level;
@property(nonatomic, readonly) FTAudioKind kind;
// Both handler assignment and sample delivery happen on FTQueue.
@property(nonatomic, copy, nullable) void (^samples)(AVAudioPCMBuffer *, CMTime);
- (instancetype)initWithKind:(FTAudioKind)kind pid:(pid_t)pid identifier:(nullable NSString *)identifier;
- (void)start;
- (void)close;
@end

NS_ASSUME_NONNULL_BEGIN

SCDisplay *_Nullable FTDisplay(SCShareableContent *content, CGDirectDisplayID display);
NSArray<SCRunningApplication *> *FTOwnApplication(SCShareableContent *content);
NSArray<AVCaptureDevice *> *FTMicrophones(void);
char *_Nullable FTString(NSString *text);

@interface FTAudioMix : NSObject
- (instancetype)initWithInput:(AVAssetWriterInput *)input;
- (void)addBuffer:(AVAudioPCMBuffer *)buffer startFrame:(int64_t)start source:(NSInteger)source;
- (void)discardStartingAtFrame:(int64_t)frame;
// Returns NO only on a writer/allocation failure. Backpressure leaves data queued.
- (BOOL)drainThrough:(int64_t)frame flush:(BOOL)flush;
@property(nonatomic, readonly) int64_t nextFrame;
@end

NS_ASSUME_NONNULL_END
