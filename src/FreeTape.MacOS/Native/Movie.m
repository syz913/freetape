#import "Capture.h"
#import <os/lock.h>

#define FT_EXPORT __attribute__((visibility("default")))

dispatch_queue_t FTQueue(void) {
    static dispatch_queue_t queue;
    static dispatch_once_t once;
    dispatch_once(&once, ^{ queue = dispatch_queue_create("FreeTape.Capture", DISPATCH_QUEUE_SERIAL_WITH_AUTORELEASE_POOL); });
    return queue;
}

CMTime FTHostTime(void) { return CMClockGetTime(CMClockGetHostTimeClock()); }
CMTime FTToHost(CMTime time, CMClockRef clock) {
    return clock && CMTIME_IS_NUMERIC(time) ? CMSyncConvertTime(time, clock, CMClockGetHostTimeClock()) : time;
}

static const double AudioHoldSeconds = 0.20; // Allow separately delivered mic and system samples to arrive before mixing.
static const int AudioRate = 48000;

typedef NS_ENUM(int, FTMovieState) { FTStarting, FTRecording, FTPaused, FTFinishing, FTSaved, FTFailed };
typedef struct {
    double seconds;
    int state;
    int started;
    int recoverable;
} FTMovieStatus;

typedef struct {
    int mode;
    CGDirectDisplayID display;
    CGWindowID window;
    pid_t pid;
    CGRect region;
} FTTarget;

@interface FTMovie : NSObject <SCStreamOutput, SCStreamDelegate>
@property(atomic, copy, readonly) NSString *error;
- (instancetype)initWithTarget:(FTTarget)target path:(NSString *)path playback:(FTAudio *)playback mic:(FTAudio *)mic;
- (void)start;
- (FTMovieStatus)status;
- (void)setPaused:(BOOL)paused;
- (void)stopWithError:(NSError *)error;
@end

@implementation FTMovie {
    FTTarget _target;
    NSURL *_url;
    FTAudio *_playback;
    FTAudio *_mic;
    SCStream *_stream;
    BOOL _streamStarted;
    dispatch_source_t _timer;
    AVAssetWriter *_writer;
    AVAssetWriterInput *_video;
    AVAssetWriterInput *_audio;
    AVAssetWriterInputPixelBufferAdaptor *_adaptor;
    FTAudioMix *_mix;
    CVPixelBufferRef _latestFrame;
    CVPixelBufferRef _pausedFrame;
    CMTime _start;
    CMTime _segmentStart;
    CMTime _lastFrame;
    CMTime _pauseStart;
    CMTime _pausedTotal;
    CMTime _end;
    CMTime _stopHost;
    BOOL _stoppingWhilePaused;
    BOOL _stopCompleted;
    BOOL _writerFinishing;
    BOOL _tailWritten;
    NSError *_stopError;
    FTMovieState _state;
    os_unfair_lock _statusLock;
    FTMovieStatus _published;
}

- (instancetype)initWithTarget:(FTTarget)target path:(NSString *)path playback:(FTAudio *)playback mic:(FTAudio *)mic {
    self = [super init];
    if (!self) return nil;
    _target = target;
    _url = [NSURL fileURLWithPath:path];
    _playback = playback;
    _mic = mic;
    _start = _segmentStart = _lastFrame = _pauseStart = _end = _stopHost = kCMTimeInvalid;
    _pausedTotal = kCMTimeZero;
    return self;
}

- (void)dealloc {
    if (_latestFrame) CVPixelBufferRelease(_latestFrame);
    if (_pausedFrame) CVPixelBufferRelease(_pausedFrame);
}

- (FTMovieStatus)status {
    os_unfair_lock_lock(&_statusLock);
    FTMovieStatus status = _published;
    os_unfair_lock_unlock(&_statusLock);
    return status;
}

- (CMTime)elapsedAt:(CMTime)host {
    if (CMTIME_IS_NUMERIC(_end)) return _end;
    if (!CMTIME_IS_NUMERIC(_start)) return kCMTimeZero;
    CMTime time = _state == FTPaused ? _pauseStart : host;
    return CMTimeMaximum(kCMTimeZero, CMTimeSubtract(CMTimeSubtract(time, _start), _pausedTotal));
}

- (void)publishRecoverable:(BOOL)recoverable {
    FTMovieStatus status = { CMTimeGetSeconds([self elapsedAt:FTHostTime()]), _state, CMTIME_IS_NUMERIC(_start), recoverable };
    os_unfair_lock_lock(&_statusLock);
    _published = status;
    os_unfair_lock_unlock(&_statusLock);
}

- (void)start {
    if (!CGPreflightScreenCaptureAccess()) {
        [self fail:FTError(@"请先在系统设置中允许 FreeTape 录制屏幕与系统音频，然后重新打开应用。")];
        return;
    }
    __weak FTMovie *weakSelf = self;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 12 * NSEC_PER_SEC), FTQueue(), ^{
        FTMovie *movie = weakSelf;
        if (movie && movie->_state == FTStarting) [movie fail:FTError(@"等待首个画面超时，请确认录制目标仍然可见。")];
    });
    [SCShareableContent getShareableContentExcludingDesktopWindows:YES onScreenWindowsOnly:YES
        completionHandler:^(SCShareableContent *content, NSError *error) {
            dispatch_async(FTQueue(), ^{
                FTMovie *movie = weakSelf;
                if (!movie || movie->_state != FTStarting) return;
                if (!content) [movie fail:FTError(FTErrorMessage(@"无法读取录制目标", error))];
                else [movie startWithContent:content];
            });
        }];
}

- (void)startWithContent:(SCShareableContent *)content {
    SCContentFilter *filter;
    if (_target.mode == 1) {
        SCWindow *window = nil;
        for (SCWindow *candidate in content.windows) {
            if (candidate.windowID == _target.window && candidate.owningApplication.processID == _target.pid &&
                candidate.owningApplication.processID != getpid()) { window = candidate; break; }
        }
        if (!window) { [self fail:FTError(@"选定的窗口已关闭、最小化或不可采集。")]; return; }
        filter = [[SCContentFilter alloc] initWithDesktopIndependentWindow:window];
    } else {
        SCDisplay *display = FTDisplay(content, _target.display);
        if (!display) { [self fail:FTError(@"选定的显示器已断开，请重新选择。")]; return; }
        filter = [[SCContentFilter alloc] initWithDisplay:display excludingApplications:FTOwnApplication(content) exceptingWindows:@[]];
    }
    CGFloat scale = filter.pointPixelScale;
    CGSize size = filter.contentRect.size;
    if (!isfinite(scale) || scale <= 0 || size.width < 1 || size.height < 1) {
        [self fail:FTError(@"无法确定录制目标的尺寸。")];
        return;
    }
    SCStreamConfiguration *configuration = [SCStreamConfiguration new];
    if (_target.mode == 2) {
        CGRect pixels = _target.region;
        CGRect bounds = CGRectMake(0, 0, round(size.width * scale), round(size.height * scale));
        if (pixels.size.width < 16 || pixels.size.height < 16 || !CGRectContainsRect(bounds, pixels)) {
            [self fail:FTError(@"显示器尺寸已变更，请重新框选录制区域。")];
            return;
        }
        configuration.sourceRect = CGRectMake(pixels.origin.x / scale, pixels.origin.y / scale,
            pixels.size.width / scale, pixels.size.height / scale);
        size = pixels.size;
    } else {
        size = CGSizeMake(size.width * scale, size.height * scale);
    }
    // Keep the hardware H.264 profile within a UHD-size, even-dimension SDR frame.
    double ratio = fmin(1, fmin(4096.0 / size.width, 2304.0 / size.height));
    size_t width = MAX(16, (int)lround(size.width * ratio) & ~1);
    size_t height = MAX(16, (int)lround(size.height * ratio) & ~1);
    configuration.width = width;
    configuration.height = height;
    configuration.minimumFrameInterval = CMTimeMake(1, 30);
    configuration.queueDepth = 5;
    configuration.pixelFormat = kCVPixelFormatType_32BGRA;
    configuration.showsCursor = YES;
    configuration.capturesAudio = NO;
    configuration.ignoreShadowsSingleWindow = YES;
    configuration.scalesToFit = YES;
    if (![self createWriterWithWidth:width height:height]) return;

    SCStream *stream = [[SCStream alloc] initWithFilter:filter configuration:configuration delegate:self];
    _stream = stream;
    NSError *outputError = nil;
    if (![stream addStreamOutput:self type:SCStreamOutputTypeScreen sampleHandlerQueue:FTQueue() error:&outputError]) {
        [self fail:FTError(FTErrorMessage(@"无法设置 ScreenCaptureKit 画面输出", outputError))];
        return;
    }
    __weak FTMovie *weakSelf = self;
    _playback.samples = ^(AVAudioPCMBuffer *buffer, CMTime time) { [weakSelf audioBuffer:buffer time:time source:0]; };
    _mic.samples = ^(AVAudioPCMBuffer *buffer, CMTime time) { [weakSelf audioBuffer:buffer time:time source:1]; };
    [stream startCaptureWithCompletionHandler:^(NSError *error) {
        dispatch_async(FTQueue(), ^{
            FTMovie *movie = weakSelf;
            if (!movie || movie->_state >= FTFinishing) {
                if (!error) [stream stopCaptureWithCompletionHandler:nil];
                return;
            }
            if (error) [movie stopWithError:FTError(FTErrorMessage(@"无法开始采集画面", error))];
            else movie->_streamStarted = YES;
        });
    }];
}

- (BOOL)createWriterWithWidth:(size_t)width height:(size_t)height {
    NSError *error = nil;
    _writer = [[AVAssetWriter alloc] initWithURL:_url fileType:AVFileTypeMPEG4 error:&error];
    if (!_writer) { [self fail:FTError(FTErrorMessage(@"无法创建 MP4", error))]; return NO; }
    NSDictionary *videoSettings = @{AVVideoCodecKey: AVVideoCodecTypeH264,
        AVVideoWidthKey: @(width), AVVideoHeightKey: @(height),
        AVVideoCompressionPropertiesKey: @{AVVideoExpectedSourceFrameRateKey: @30, AVVideoAllowFrameReorderingKey: @NO} };
    _video = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeVideo outputSettings:videoSettings];
    _video.expectsMediaDataInRealTime = YES;
    if (![_writer canAddInput:_video]) { [self fail:FTError(@"无法设置 MP4 画面编码器。")]; return NO; }
    [_writer addInput:_video];
    _adaptor = [AVAssetWriterInputPixelBufferAdaptor assetWriterInputPixelBufferAdaptorWithAssetWriterInput:_video
        sourcePixelBufferAttributes:@{(__bridge NSString *)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA),
            (__bridge NSString *)kCVPixelBufferWidthKey: @(width), (__bridge NSString *)kCVPixelBufferHeightKey: @(height)}];
    if (_playback || _mic) {
        NSDictionary *audioSettings = @{AVFormatIDKey: @(kAudioFormatMPEG4AAC), AVSampleRateKey: @(AudioRate),
            AVNumberOfChannelsKey: @2, AVEncoderBitRateKey: @160000};
        _audio = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeAudio outputSettings:audioSettings];
        _audio.expectsMediaDataInRealTime = YES;
        if (![_writer canAddInput:_audio]) { [self fail:FTError(@"无法设置 MP4 音频编码器。")]; return NO; }
        [_writer addInput:_audio];
        _mix = [[FTAudioMix alloc] initWithInput:_audio];
        if (!_mix) { [self fail:FTError(@"无法设置音频混音器。")]; return NO; }
    }
    if (![_writer startWriting]) { [self fail:FTError(FTErrorMessage(@"无法开始写入 MP4", _writer.error))]; return NO; }
    [_writer startSessionAtSourceTime:kCMTimeZero];
    return YES;
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sample ofType:(SCStreamOutputType)type {
    if (type != SCStreamOutputTypeScreen || _state >= FTFinishing || !CMSampleBufferIsValid(sample)) return;
    NSArray<NSDictionary *> *attachments = (__bridge NSArray *)CMSampleBufferGetSampleAttachmentsArray(sample, false);
    NSNumber *frameStatus = attachments.firstObject[SCStreamFrameInfoStatus];
    if (frameStatus && frameStatus.integerValue != SCFrameStatusComplete && frameStatus.integerValue != SCFrameStatusStarted) return;
    CVPixelBufferRef pixels = CMSampleBufferGetImageBuffer(sample);
    CMTime host = FTToHost(CMSampleBufferGetPresentationTimeStamp(sample), stream.synchronizationClock);
    if (!pixels || !CMTIME_IS_NUMERIC(host)) return;
    if (_state == FTPaused) {
        CVPixelBufferRetain(pixels);
        if (_pausedFrame) CVPixelBufferRelease(_pausedFrame);
        _pausedFrame = pixels;
        return;
    }
    if (_writer.status == AVAssetWriterStatusFailed) { [self fail:_writer.error]; return; }
    if (_pausedFrame && ![self writeResumeFrame]) return;
    if (!_video.readyForMoreMediaData || (_state == FTRecording && CMTimeCompare(host, _segmentStart) < 0)) return;
    CMTime time = _state == FTStarting ? kCMTimeZero : [self elapsedAt:host];
    if (CMTIME_IS_NUMERIC(_lastFrame) && CMTimeCompare(time, _lastFrame) <= 0) return;
    if (![self appendPixels:pixels time:time]) return;
    CVPixelBufferRetain(pixels);
    if (_latestFrame) CVPixelBufferRelease(_latestFrame);
    _latestFrame = pixels;
    if (_state == FTStarting) {
        _segmentStart = _start = host;
        _state = FTRecording;
        [self publishRecoverable:NO];
        [self startTimer];
    }
}

- (BOOL)writeResumeFrame {
    // An idle screen may not deliver another complete frame on resume.
    if (!_pausedFrame) return YES;
    if (!_video.readyForMoreMediaData) return NO;
    CMTime time = [self elapsedAt:_segmentStart];
    if (_state == FTFinishing) time = CMTimeSubtract(CMTimeSubtract(_segmentStart, _start), _pausedTotal);
    if (CMTimeCompare(time, _lastFrame) > 0 && ![self appendPixels:_pausedFrame time:time]) return NO;
    if (_latestFrame) CVPixelBufferRelease(_latestFrame);
    _latestFrame = _pausedFrame;
    _pausedFrame = NULL;
    return YES;
}

- (BOOL)appendPixels:(CVPixelBufferRef)pixels time:(CMTime)time {
    if (![_adaptor appendPixelBuffer:pixels withPresentationTime:time]) {
        [self fail:FTError(FTErrorMessage(@"无法写入 MP4 画面", _writer.error))];
        return NO;
    }
    _lastFrame = time;
    return YES;
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    dispatch_async(FTQueue(), ^{ [self stopWithError:FTError(FTErrorMessage(@"画面采集已中断", error))]; });
}

- (void)audioBuffer:(AVAudioPCMBuffer *)buffer time:(CMTime)host source:(NSInteger)source {
    if (_state != FTRecording && (_state != FTFinishing || _stoppingWhilePaused || _writerFinishing)) return;
    if (CMTimeCompare(host, _segmentStart) < 0 || (_state == FTFinishing && CMTimeCompare(host, _stopHost) >= 0)) return;
    CMTime offset = CMTimeSubtract(CMTimeSubtract(host, _start), _pausedTotal);
    CMTime startFrame = CMTimeConvertScale(offset, AudioRate, kCMTimeRoundingMethod_RoundHalfAwayFromZero);
    if (CMTIME_IS_NUMERIC(startFrame)) [_mix addBuffer:buffer startFrame:startFrame.value source:source];
}

- (void)setPaused:(BOOL)paused {
    if (paused && _state == FTRecording) {
        if (_pausedFrame) {
            CVPixelBufferRelease(_pausedFrame);
            _pausedFrame = NULL;
        }
        _pauseStart = FTHostTime();
        _state = FTPaused;
        int64_t cutoff = CMTimeConvertScale([self elapsedAt:_pauseStart], AudioRate, kCMTimeRoundingMethod_RoundTowardZero).value;
        [_mix discardStartingAtFrame:cutoff];
    } else if (!paused && _state == FTPaused) {
        _segmentStart = FTHostTime();
        _pausedTotal = CMTimeAdd(_pausedTotal, CMTimeSubtract(_segmentStart, _pauseStart));
        _state = FTRecording;
        [self writeResumeFrame];
        if (_state == FTFailed) return;
    } else {
        return;
    }
    [self publishRecoverable:NO];
}

- (void)startTimer {
    _timer = dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER, 0, 0, FTQueue());
    dispatch_source_set_timer(_timer, DISPATCH_TIME_NOW, NSEC_PER_SEC / 40, NSEC_PER_SEC / 200);
    __weak FTMovie *weakSelf = self;
    dispatch_source_set_event_handler(_timer, ^{ [weakSelf tick]; });
    dispatch_resume(_timer);
}

- (void)tick {
    if (_writerFinishing || _state >= FTSaved) return;
    if (_writer.status == AVAssetWriterStatusFailed) {
        [self fail:FTError(FTErrorMessage(@"MP4 编码已中断", _writer.error))];
        return;
    }
    CMTime host = FTHostTime();
    CMTime elapsed = [self elapsedAt:host];
    BOOL settled = _state == FTFinishing &&
        CMTimeGetSeconds(CMTimeSubtract(host, _stopHost)) >= AudioHoldSeconds;
    int64_t frames = CMTimeConvertScale(elapsed, AudioRate, kCMTimeRoundingMethod_RoundTowardZero).value;
    int64_t limit = settled ? frames : MAX(0, frames - (int64_t)(AudioHoldSeconds * AudioRate));
    if (_mix && ![_mix drainThrough:limit flush:settled]) {
        [self fail:FTError(FTErrorMessage(@"无法写入 MP4 音频", _writer.error))];
        return;
    }
    [self publishRecoverable:NO];
    if ((_state == FTRecording || (_state == FTFinishing && !_stoppingWhilePaused)) && ![self writeResumeFrame]) return;
    if (!settled || !_stopCompleted || (_mix && _mix.nextFrame < frames)) return;
    if (!_tailWritten && _video.readyForMoreMediaData) {
        if (CMTimeCompare(_end, _lastFrame) > 0 && ![self appendPixels:_latestFrame time:_end]) return;
        _tailWritten = YES;
    }
    if (!_tailWritten) return;
    _writerFinishing = YES;
    _playback.samples = nil;
    _mic.samples = nil;
    [_writer endSessionAtSourceTime:_end];
    [_video markAsFinished];
    [_audio markAsFinished];
    __weak FTMovie *weakSelf = self;
    [_writer finishWritingWithCompletionHandler:^{ dispatch_async(FTQueue(), ^{ [weakSelf finishedWriting]; }); }];
}

- (void)stopWithError:(NSError *)error {
    if (_state >= FTFinishing) return;
    if (_state == FTStarting) {
        [self fail:error ?: FTError(@"录制在收到首帧前已停止，没有生成视频。")];
        return;
    }
    _stopHost = FTHostTime();
    _end = CMTimeMaximum([self elapsedAt:_stopHost], CMTimeAdd(_lastFrame, CMTimeMake(1, 600)));
    _stoppingWhilePaused = _state == FTPaused;
    _state = FTFinishing;
    _stopError = error;
    [self publishRecoverable:NO];
    __weak FTMovie *weakSelf = self;
    SCStream *stream = _stream;
    _streamStarted = NO;
    if (error) _stopCompleted = YES; // The delegate already reported termination.
    else [stream stopCaptureWithCompletionHandler:^(NSError *stopError) {
        dispatch_async(FTQueue(), ^{
            FTMovie *movie = weakSelf;
            if (!movie || movie->_state != FTFinishing) return;
            movie->_stopError = stopError ? FTError(FTErrorMessage(@"停止画面采集时发生错误", stopError)) : nil;
            movie->_stopCompleted = YES;
        });
    }];
    [_stream removeStreamOutput:self type:SCStreamOutputTypeScreen error:NULL];
    _stream = nil;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 20 * NSEC_PER_SEC), FTQueue(), ^{
        FTMovie *movie = weakSelf;
        if (movie && movie->_state == FTFinishing) [movie fail:FTError(@"保存 MP4 超时。")];
    });
}

- (void)finishedWriting {
    if (_state != FTFinishing) return;
    if (_writer.status != AVAssetWriterStatusCompleted) {
        [self fail:FTError(FTErrorMessage(@"MP4 保存失败", _writer.error))];
        return;
    }
    if (_timer) dispatch_source_cancel(_timer);
    _timer = nil;
    _error = _stopError.localizedDescription ?: @"";
    _state = _stopError ? FTFailed : FTSaved;
    [self publishRecoverable:_stopError != nil];
}

- (void)fail:(NSError *)error {
    if (_state >= FTSaved) return;
    if (_timer) dispatch_source_cancel(_timer);
    _timer = nil;
    if (_streamStarted) [_stream stopCaptureWithCompletionHandler:nil];
    [_stream removeStreamOutput:self type:SCStreamOutputTypeScreen error:NULL];
    _stream = nil;
    _playback.samples = nil;
    _mic.samples = nil;
    BOOL recoverable = _writer.status == AVAssetWriterStatusCompleted;
    if (!recoverable) [_writer cancelWriting];
    _end = [self elapsedAt:FTHostTime()];
    _error = error.localizedDescription ?: @"macOS 录制失败。";
    _state = FTFailed;
    [self publishRecoverable:recoverable];
}
@end

FT_EXPORT void *ft_movie_create(int mode, uint32_t display, uint32_t window, int pid, int x, int y,
    int width, int height, const char *path, void *playback, void *mic) {
    @autoreleasepool {
        FTTarget target = { mode, display, window, pid, CGRectMake(x, y, width, height) };
        FTMovie *movie = [[FTMovie alloc] initWithTarget:target path:[NSString stringWithUTF8String:path]
            playback:(__bridge FTAudio *)playback mic:(__bridge FTAudio *)mic];
        dispatch_async(FTQueue(), ^{ [movie start]; });
        return (__bridge_retained void *)movie;
    }
}

FT_EXPORT FTMovieStatus ft_movie_status(void *handle) { return [(__bridge FTMovie *)handle status]; }
FT_EXPORT char *ft_movie_error(void *handle) { @autoreleasepool { return FTString([(__bridge FTMovie *)handle error]); } }
FT_EXPORT void ft_movie_pause(void *handle, int paused) {
    FTMovie *movie = (__bridge FTMovie *)handle;
    dispatch_async(FTQueue(), ^{ [movie setPaused:paused != 0]; });
}
FT_EXPORT void ft_movie_stop(void *handle) {
    FTMovie *movie = (__bridge FTMovie *)handle;
    dispatch_async(FTQueue(), ^{ [movie stopWithError:nil]; });
}
FT_EXPORT void ft_movie_release(void *handle) {
    FTMovie *movie = (__bridge_transfer FTMovie *)handle;
    dispatch_async(FTQueue(), ^{ [movie stopWithError:nil]; });
}
