#import "Capture.h"

enum { SampleRate = 48000, BlockFrames = 480, Channels = 2, SourceCount = 2, LeadFrames = SampleRate };

typedef struct {
    float samples[SourceCount][BlockFrames][Channels];
} MixBlock;

@implementation FTAudioMix {
    AVAssetWriterInput *_input;
    CMAudioFormatDescriptionRef _format;
    NSMutableDictionary<NSNumber *, NSMutableData *> *_blocks;
}

- (instancetype)initWithInput:(AVAssetWriterInput *)input {
    self = [super init];
    if (!self) return nil;
    _input = input;
    _blocks = [NSMutableDictionary dictionary];
    AudioStreamBasicDescription pcm = {
        .mSampleRate = SampleRate, .mFormatID = kAudioFormatLinearPCM,
        .mFormatFlags = kAudioFormatFlagsNativeFloatPacked, .mBytesPerPacket = sizeof(float) * Channels,
        .mFramesPerPacket = 1, .mBytesPerFrame = sizeof(float) * Channels,
        .mChannelsPerFrame = Channels, .mBitsPerChannel = 8 * sizeof(float)
    };
    if (CMAudioFormatDescriptionCreate(kCFAllocatorDefault, &pcm, 0, NULL, 0, NULL, NULL, &_format) != noErr) return nil;
    return self;
}

- (void)dealloc {
    if (_format) CFRelease(_format);
}

- (void)addBuffer:(AVAudioPCMBuffer *)buffer startFrame:(int64_t)start source:(NSInteger)source {
    float *const *samples = buffer.floatChannelData;
    if (!samples || source < 0 || source >= SourceCount) return;
    int64_t end = MIN(start + buffer.frameLength, _nextFrame + LeadFrames);
    for (int64_t frame = MAX(start, _nextFrame); frame < end;) {
        NSNumber *key = @(frame / BlockFrames);
        NSMutableData *data = _blocks[key];
        if (!data) _blocks[key] = data = [NSMutableData dataWithLength:sizeof(MixBlock)];
        MixBlock *block = data.mutableBytes;
        int offset = (int)(frame % BlockFrames);
        int count = (int)MIN(end - frame, BlockFrames - offset);
        for (int i = 0; i < count; i++) {
            block->samples[source][offset + i][0] = samples[0][frame - start + i];
            block->samples[source][offset + i][1] = samples[1][frame - start + i];
        }
        frame += count;
    }
}

- (void)discardStartingAtFrame:(int64_t)frame {
    int64_t lastBlock = frame / BlockFrames;
    for (NSNumber *key in _blocks.allKeys) {
        if (key.longLongValue > lastBlock) {
            [_blocks removeObjectForKey:key];
        } else if (key.longLongValue == lastBlock) {
            int offset = (int)(frame % BlockFrames);
            MixBlock *block = _blocks[key].mutableBytes;
            for (int source = 0; source < SourceCount; source++)
                memset(&block->samples[source][offset], 0, (BlockFrames - offset) * sizeof(block->samples[source][0]));
        }
    }
}

- (BOOL)drainThrough:(int64_t)limit flush:(BOOL)flush {
    while (_input.readyForMoreMediaData && _nextFrame < limit) {
        int count = (int)MIN(limit - _nextFrame, BlockFrames);
        if (count < BlockFrames && !flush) break;
        NSNumber *key = @(_nextFrame / BlockFrames);
        NSData *data = _blocks[key];
        const MixBlock *block = data.bytes;
        float pcm[BlockFrames][Channels] = {0};
        if (block) {
            for (int i = 0; i < count; i++) for (int c = 0; c < Channels; c++) {
                float sum = block->samples[0][i][c] + block->samples[1][i][c];
                pcm[i][c] = isfinite(sum) ? fmaxf(-1, fminf(1, sum)) : 0;
            }
        }
        size_t byteCount = sizeof(pcm[0]) * (size_t)count;
        CMBlockBufferRef bytes = NULL;
        CMSampleBufferRef buffer = NULL;
        OSStatus status = CMBlockBufferCreateWithMemoryBlock(kCFAllocatorDefault, NULL, byteCount,
            kCFAllocatorDefault, NULL, 0, byteCount, kCMBlockBufferAssureMemoryNowFlag, &bytes);
        if (status == noErr) status = CMBlockBufferReplaceDataBytes(pcm, bytes, 0, byteCount);
        if (status == noErr) status = CMAudioSampleBufferCreateReadyWithPacketDescriptions(kCFAllocatorDefault,
            bytes, _format, count, CMTimeMake(_nextFrame, SampleRate), NULL, &buffer);
        BOOL success = status == noErr && [_input appendSampleBuffer:buffer];
        if (buffer) CFRelease(buffer);
        if (bytes) CFRelease(bytes);
        if (!success) return NO;
        [_blocks removeObjectForKey:key];
        _nextFrame += count;
    }
    return YES;
}
@end
