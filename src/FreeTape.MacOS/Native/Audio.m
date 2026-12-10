#import "Capture.h"

#define FT_EXPORT __attribute__((visibility("default")))

static dispatch_queue_t FTMicQueue(void) {
    static dispatch_queue_t queue;
    static dispatch_once_t once;
    dispatch_once(&once, ^{ queue = dispatch_queue_create("FreeTape.Microphone", DISPATCH_QUEUE_SERIAL_WITH_AUTORELEASE_POOL); });
    return queue;
}

@interface FTAudio () <SCStreamOutput, SCStreamDelegate, AVCaptureAudioDataOutputSampleBufferDelegate>
@property(atomic, readwrite) FTAudioState state;
@property(atomic, copy, readwrite) NSString *error;
@property(atomic) float peak;
@property(atomic) NSTimeInterval lastSample;
@property(atomic, strong) NSRunningApplication *targetApplication;
@end

@implementation FTAudio {
    pid_t _pid;
    NSString *_identifier;
    SCStream *_stream;
    BOOL _screenStarted;
    AVCaptureSession *_session;
    id _disconnectObserver;
    id _runtimeObserver;
    BOOL _closed;
    AVAudioFormat *_outputFormat;
    AVAudioConverter *_converter;
    CMTime _nextPCMTime;
}

- (instancetype)initWithKind:(FTAudioKind)kind pid:(pid_t)pid identifier:(NSString *)identifier {
    self = [super init];
    if (!self) return nil;
    _kind = kind;
    _pid = pid;
    _identifier = [identifier copy];
    _error = @"";
    _nextPCMTime = kCMTimeInvalid;
    _outputFormat = [[AVAudioFormat alloc] initWithCommonFormat:AVAudioPCMFormatFloat32
        sampleRate:48000 channels:2 interleaved:NO];
    return self;
}

- (void)start {
    if (_kind == FTMicrophone) {
        switch ([AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeAudio]) {
            case AVAuthorizationStatusAuthorized: [self startMicrophone]; return;
            case AVAuthorizationStatusNotDetermined: {
                __weak FTAudio *weakSelf = self;
                [AVCaptureDevice requestAccessForMediaType:AVMediaTypeAudio completionHandler:^(BOOL granted) {
                    dispatch_async(FTQueue(), ^{
                        if (granted) [weakSelf startMicrophone];
                        else [weakSelf fail:@"麦克风权限未开启。请在系统设置的“隐私与安全性 → 麦克风”允许 FreeTape。" error:nil];
                    });
                }];
                return;
            }
            default: [self fail:@"麦克风权限未开启。请在系统设置的“隐私与安全性 → 麦克风”允许 FreeTape。" error:nil]; return;
        }
    }
    if (!CGPreflightScreenCaptureAccess()) {
        [self fail:@"请先在系统设置中允许 FreeTape 录制屏幕与系统音频，然后重新打开应用。" error:nil];
        return;
    }
    if (_kind == FTApplication) {
        self.targetApplication = [NSRunningApplication runningApplicationWithProcessIdentifier:_pid];
        if (!self.targetApplication || self.targetApplication.terminated ||
            ![self.targetApplication.bundleIdentifier isEqualToString:_identifier]) {
            [self fail:@"选定的播放应用已退出，请重新选择。" error:nil];
            return;
        }
    }
    __weak FTAudio *weakSelf = self;
    [SCShareableContent getShareableContentExcludingDesktopWindows:NO onScreenWindowsOnly:NO
        completionHandler:^(SCShareableContent *content, NSError *error) {
            dispatch_async(FTQueue(), ^{
                if (!content) [weakSelf fail:@"无法读取 macOS 音频采集来源" error:error];
                else [weakSelf startSystemAudio:content];
            });
        }];
}

- (void)startSystemAudio:(SCShareableContent *)content {
    if (_closed) return;
    SCDisplay *display = FTDisplay(content, CGMainDisplayID()) ?: content.displays.firstObject;
    if (!display) { [self fail:@"没有可用于系统声音采集的显示器。" error:nil]; return; }
    SCContentFilter *filter;
    if (_kind == FTApplication) {
        SCRunningApplication *match = nil;
        for (SCRunningApplication *app in content.applications) {
            if (app.processID == _pid && [app.bundleIdentifier isEqualToString:_identifier]) { match = app; break; }
        }
        // Never broaden the filter to whole-system sound when an app is not shareable.
        if (!match) { [self fail:@"ScreenCaptureKit 无法采集选定的应用，请重新选择。" error:nil]; return; }
        filter = [[SCContentFilter alloc] initWithDisplay:display includingApplications:@[match] exceptingWindows:@[]];
    } else {
        filter = [[SCContentFilter alloc] initWithDisplay:display excludingApplications:FTOwnApplication(content) exceptingWindows:@[]];
    }
    SCStreamConfiguration *config = [SCStreamConfiguration new];
    config.capturesAudio = YES;
    config.excludesCurrentProcessAudio = YES;
    config.sampleRate = 48000;
    config.channelCount = 2;
    // A tiny, discarded video output allows the audio stream to use a display
    // filter without depending on audio-only SCStream behavior across OS versions.
    config.width = 32;
    config.height = 32;
    config.minimumFrameInterval = CMTimeMake(1, 1);
    config.queueDepth = 3;
    config.showsCursor = NO;
    SCStream *stream = [[SCStream alloc] initWithFilter:filter configuration:config delegate:self];
    _stream = stream;
    NSError *error = nil;
    if (![stream addStreamOutput:self type:SCStreamOutputTypeAudio sampleHandlerQueue:FTQueue() error:&error] ||
        ![stream addStreamOutput:self type:SCStreamOutputTypeScreen sampleHandlerQueue:FTQueue() error:&error]) {
        [self fail:@"无法设置 ScreenCaptureKit 音频输出" error:error];
        return;
    }
    __weak FTAudio *weakSelf = self;
    [stream startCaptureWithCompletionHandler:^(NSError *result) {
        dispatch_async(FTQueue(), ^{
            FTAudio *audio = weakSelf;
            if (!audio || audio->_closed) {
                if (!result) [stream stopCaptureWithCompletionHandler:nil];
                return;
            }
            if (result) [audio fail:@"无法开始采集 macOS 系统声音" error:result];
            else {
                audio->_screenStarted = YES;
                audio.state = FTAudioReady;
            }
        });
    }];
}

- (void)startMicrophone {
    if (_closed) return;
    AVCaptureDevice *device = nil;
    if (_identifier) {
        for (AVCaptureDevice *candidate in FTMicrophones()) {
            if ([candidate.uniqueID isEqualToString:_identifier]) { device = candidate; break; }
        }
    } else {
        device = [AVCaptureDevice defaultDeviceWithMediaType:AVMediaTypeAudio];
    }
    if (!device || !device.connected) { [self fail:@"选定的麦克风不可用。" error:nil]; return; }
    NSError *error = nil;
    AVCaptureDeviceInput *input = [AVCaptureDeviceInput deviceInputWithDevice:device error:&error];
    AVCaptureSession *session = [AVCaptureSession new];
    AVCaptureAudioDataOutput *output = [AVCaptureAudioDataOutput new];
    output.audioSettings = @{AVFormatIDKey: @(kAudioFormatLinearPCM), AVLinearPCMBitDepthKey: @32,
        AVLinearPCMIsFloatKey: @YES, AVLinearPCMIsBigEndianKey: @NO};
    if (!input || ![session canAddInput:input]) { [self fail:@"无法打开选定的麦克风" error:error]; return; }
    [session addInput:input];
    if (![session canAddOutput:output]) { [self fail:@"无法设置麦克风输出。" error:nil]; return; }
    [session addOutput:output];
    [output setSampleBufferDelegate:self queue:FTQueue()];
    _session = session;
    __weak FTAudio *weakSelf = self;
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    _disconnectObserver = [center addObserverForName:AVCaptureDeviceWasDisconnectedNotification object:device queue:nil
        usingBlock:^(NSNotification *note) {
            dispatch_async(FTQueue(), ^{ [weakSelf fail:@"麦克风已断开。" error:nil]; });
        }];
    _runtimeObserver = [center addObserverForName:AVCaptureSessionRuntimeErrorNotification object:session queue:nil
        usingBlock:^(NSNotification *note) {
            dispatch_async(FTQueue(), ^{ [weakSelf fail:@"麦克风采集已中断" error:note.userInfo[AVCaptureSessionErrorKey]]; });
        }];
    dispatch_async(FTMicQueue(), ^{
        [session startRunning];
        BOOL running = session.running;
        dispatch_async(FTQueue(), ^{
            FTAudio *audio = weakSelf;
            if (!audio || audio->_closed) return;
            if (running) audio.state = FTAudioReady;
            else [audio fail:@"无法开始采集麦克风。" error:nil];
        });
    });
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sample ofType:(SCStreamOutputType)type {
    if (type == SCStreamOutputTypeAudio && !_closed) [self readSample:sample clock:stream.synchronizationClock];
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    dispatch_async(FTQueue(), ^{ [self fail:@"系统声音采集已中断" error:error]; });
}

- (void)captureOutput:(AVCaptureOutput *)output didOutputSampleBuffer:(CMSampleBufferRef)sample
    fromConnection:(AVCaptureConnection *)connection {
    if (!_closed) [self readSample:sample clock:_session.synchronizationClock];
}

- (void)readSample:(CMSampleBufferRef)sample clock:(CMClockRef)clock {
    if (!CMSampleBufferIsValid(sample) || !CMSampleBufferDataIsReady(sample)) return;
    const AudioStreamBasicDescription *description = CMAudioFormatDescriptionGetStreamBasicDescription(CMSampleBufferGetFormatDescription(sample));
    CMItemCount count = CMSampleBufferGetNumSamples(sample);
    if (count <= 0) return;
    if (!description || description->mFormatID != kAudioFormatLinearPCM || count > INT32_MAX || description->mSampleRate <= 0) {
        [self fail:@"音频设备未提供可用的 PCM 采样。" error:nil];
        return;
    }
    CMTime time = FTToHost(CMSampleBufferGetPresentationTimeStamp(sample), clock);
    if (!CMTIME_IS_NUMERIC(time)) return;
    AVAudioFormat *format = [[AVAudioFormat alloc] initWithStreamDescription:description];
    if (!format) { [self fail:@"无法读取音频格式。" error:nil]; return; }
    if (!_converter || ![_converter.inputFormat isEqual:format]) {
        _converter = [[AVAudioConverter alloc] initFromFormat:format toFormat:_outputFormat];
        if (!_converter) { [self fail:@"无法转换选定的音频格式。" error:nil]; return; }
        _converter.primeMethod = AVAudioConverterPrimeMethod_None;
        if (format.channelCount == 1) _converter.channelMap = @[@0, @0];
        _nextPCMTime = kCMTimeInvalid;
    }
    AVAudioPCMBuffer *pcm = [[AVAudioPCMBuffer alloc] initWithPCMFormat:format frameCapacity:(AVAudioFrameCount)count];
    pcm.frameLength = (AVAudioFrameCount)count;
    if (!pcm || CMSampleBufferCopyPCMDataIntoAudioBufferList(sample, 0, (int32_t)count, pcm.mutableAudioBufferList) != noErr) {
        [self fail:@"无法读取音频采样。" error:nil];
        return;
    }
    if (CMTIME_IS_NUMERIC(_nextPCMTime) && fabs(CMTimeGetSeconds(CMTimeSubtract(time, _nextPCMTime))) <= 0.005) {
        time = _nextPCMTime; // Avoid rounding gaps when the converter emits a fractional frame at a later callback.
    } else {
        [_converter reset];
    }
    AVAudioFrameCount capacity = (AVAudioFrameCount)ceil((double)count * 48000 / format.sampleRate) + 32;
    AVAudioPCMBuffer *converted = [[AVAudioPCMBuffer alloc] initWithPCMFormat:_outputFormat frameCapacity:capacity];
    if (!converted) { [self fail:@"无法分配音频转换缓冲区。" error:nil]; return; }
    __block BOOL supplied = NO;
    NSError *error = nil;
    AVAudioConverterOutputStatus status = [_converter convertToBuffer:converted error:&error
        withInputFromBlock:^AVAudioBuffer *(AVAudioPacketCount frames, AVAudioConverterInputStatus *inputStatus) {
            *inputStatus = supplied ? AVAudioConverterInputStatus_NoDataNow : AVAudioConverterInputStatus_HaveData;
            if (supplied) return nil;
            supplied = YES;
            return pcm;
        }];
    if (status == AVAudioConverterOutputStatus_Error) { [self fail:@"无法转换音频采样" error:error]; return; }
    if (converted.frameLength == 0) return;
    _nextPCMTime = CMTimeAdd(time, CMTimeMake(converted.frameLength, 48000));
    float *const *channels = converted.floatChannelData;
    float peak = 0;
    for (AVAudioFrameCount i = 0; i < converted.frameLength; i++)
        peak = fmaxf(peak, fmaxf(fabsf(channels[0][i]), fabsf(channels[1][i])));
    self.peak = peak;
    self.lastSample = NSProcessInfo.processInfo.systemUptime;
    if (self.samples) self.samples(converted, time);
}

- (double)level {
    if (self.state != FTAudioReady) return 0;
    double age = NSProcessInfo.processInfo.systemUptime - self.lastSample;
    double peak = self.peak * fmax(0, 1 - age * 3);
    return fmin(1, fmax(0, (20 * log10(fmax(peak, 0.001)) + 60) / 60));
}

- (void)fail:(NSString *)message error:(NSError *)error {
    if (_closed) return;
    self.error = FTErrorMessage(message, error);
    self.state = FTAudioFailed;
    [self close];
}

- (void)close {
    if (_closed) return;
    _closed = YES;
    self.samples = nil;
    if (_screenStarted) [_stream stopCaptureWithCompletionHandler:nil];
    [_stream removeStreamOutput:self type:SCStreamOutputTypeScreen error:NULL];
    [_stream removeStreamOutput:self type:SCStreamOutputTypeAudio error:NULL];
    _stream = nil;
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    if (_disconnectObserver) [center removeObserver:_disconnectObserver];
    if (_runtimeObserver) [center removeObserver:_runtimeObserver];
    _disconnectObserver = _runtimeObserver = nil;
    AVCaptureSession *session = _session;
    _session = nil;
    if (session) dispatch_async(FTMicQueue(), ^{ [session stopRunning]; });
}
@end

FT_EXPORT void *ft_audio_create(int kind, int pid, const char *identifier) {
    @autoreleasepool {
        FTAudio *audio = [[FTAudio alloc] initWithKind:kind pid:pid
            identifier:identifier ? [NSString stringWithUTF8String:identifier] : nil];
        dispatch_async(FTQueue(), ^{ [audio start]; });
        return (__bridge_retained void *)audio;
    }
}

FT_EXPORT int ft_audio_state(void *handle) {
    @autoreleasepool {
        FTAudio *audio = (__bridge FTAudio *)handle;
        if (audio.kind == FTApplication && audio.state == FTAudioReady && audio.targetApplication.terminated) {
            dispatch_async(FTQueue(), ^{ [audio fail:@"选定的播放应用已退出，请重新选择。" error:nil]; });
            // Publish the failure message and state together on the queue.
        }
        return audio.state;
    }
}

FT_EXPORT double ft_audio_level(void *handle) { @autoreleasepool { return [(__bridge FTAudio *)handle level]; } }
FT_EXPORT char *ft_audio_error(void *handle) { @autoreleasepool { return FTString([(__bridge FTAudio *)handle error]); } }
FT_EXPORT void ft_audio_release(void *handle) {
    @autoreleasepool {
        FTAudio *audio = (__bridge_transfer FTAudio *)handle;
        dispatch_async(FTQueue(), ^{ [audio close]; });
    }
}
