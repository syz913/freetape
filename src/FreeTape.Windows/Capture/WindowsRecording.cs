using FreeTape.Audio;
using ScreenRecorderLib;

namespace FreeTape.Capture;

internal sealed class WindowsRecording : IRecordingSession
{
    private readonly object gate = new();
    private readonly RecordingRequest request;
    private readonly SessionTimer clock = new();
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string scratch;
    private Recorder? recorder;
    private RecordingState state = RecordingState.Starting;

    public WindowsRecording(RecordingRequest request)
    {
        this.request = request;
        Validate();
        var folder = Path.GetDirectoryName(request.OutputPath)!;
        Directory.CreateDirectory(folder);
        scratch = Path.Combine(folder, $".FreeTape-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);
        Completion = Task.Run(RunAsync);
    }

    public RecordingState State { get { lock (gate) return state; } }
    public TimeSpan Elapsed => clock.Elapsed;
    public Task Started => started.Task;
    public Task<string> Completion { get; }

    public void Pause()
    {
        Recorder? active;
        lock (gate)
        {
            if (state != RecordingState.Recording) return;
            clock.Freeze();
            state = RecordingState.Paused;
            active = recorder;
        }
        active?.Pause();
    }

    public void Resume()
    {
        Recorder? active;
        lock (gate)
        {
            if (state != RecordingState.Paused) return;
            state = RecordingState.Recording;
            clock.Begin();
            active = recorder;
        }
        active?.Resume();
    }

    public void Stop()
    {
        Recorder? active;
        lock (gate)
        {
            if (state is not (RecordingState.Recording or RecordingState.Paused)) return;
            state = RecordingState.Finishing;
            clock.Freeze();
            active = recorder;
        }
        active?.Stop();
    }

    private void Validate()
    {
        if (!Path.IsPathFullyQualified(request.OutputPath) || File.Exists(request.OutputPath))
            throw new IOException("请选择可用的保存位置。");
        if (request.Mode == CaptureMode.Window)
        {
            if (request.Window is null || !CaptureTargets.IsValid(request.Window))
                throw new InvalidOperationException("窗口已关闭或最小化，请重新选择。");
        }
        else if (request.Display is null || !CaptureTargets.Displays().Any(display => display == request.Display))
        {
            throw new InvalidOperationException("显示器不可用，请重新选择。");
        }
        if (request.Mode == CaptureMode.Region && (request.Region is null || !request.Display!.Contains(request.Region)))
            throw new InvalidOperationException("请先选择有效的录制区域。");
    }

    private async Task<string> RunAsync()
    {
        List<AudioTrack> tracks = [];
        var video = Path.Combine(scratch, "video.mp4");
        bool saved = false;
        try
        {
            foreach (var input in request.Audio.Cast<AudioInput>())
                tracks.Add(new AudioTrack(input, Path.Combine(scratch, $"audio-{tracks.Count}.wav"), () => clock.ActivePosition));

            try
            {
                await CaptureAsync(video, hardware: true).ConfigureAwait(false);
            }
            catch when (!started.Task.IsCompleted && request.Audio.All(input => input.IsAvailable()))
            {
                video = Path.Combine(scratch, "video-software.mp4");
                await CaptureAsync(video, hardware: false).ConfigureAwait(false);
            }

            foreach (var track in tracks) track.Complete(clock.Elapsed);
            var final = Path.Combine(scratch, "recording.mp4");
            Mp4AudioMuxer.Write(video, tracks.Select(track => track.Path).ToArray(), final);
            File.Move(final, request.OutputPath);
            saved = true;
            return request.OutputPath;
        }
        catch (Exception error)
        {
            if (!started.Task.IsCompleted) started.TrySetException(error);
            throw new RecordingException(error.Message, scratch, error);
        }
        finally
        {
            clock.Freeze();
            foreach (var track in tracks)
            {
                try { track.Dispose(); }
                catch (IOException) { }
            }
            if (saved || !Directory.EnumerateFiles(scratch).Any(file => new FileInfo(file).Length > 64))
            {
                try { Directory.Delete(scratch, recursive: true); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private async Task CaptureAsync(string path, bool hardware)
    {
        var options = RecorderOptions.Default;
        options.SourceOptions.RecordingSources.Add(CreateSource());
        options.AudioOptions.IsAudioEnabled = false;
        options.OutputOptions.RecorderMode = RecorderMode.Video;
        options.VideoEncoderOptions.Encoder = new H264VideoEncoder();
        options.VideoEncoderOptions.IsHardwareEncodingEnabled = hardware;
        options.VideoEncoderOptions.IsFragmentedMp4Enabled = false;
        options.MouseOptions.IsMouseClicksDetected = false;
        using var native = Recorder.CreateRecorder(options);
        TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        native.OnRecordingComplete += (_, _) => completed.TrySetResult();
        native.OnRecordingFailed += (_, args) => completed.TrySetException(new IOException(args.Error));
        native.OnFrameRecorded += (_, _) =>
        {
            lock (gate)
            {
                if (state != RecordingState.Starting) return;
                clock.Begin();
                state = RecordingState.Recording;
                started.TrySetResult();
            }
        };
        native.OnStatusChanged += (_, args) =>
        {
            if (args.Status != RecorderStatus.Finishing) return;
            lock (gate)
            {
                clock.Freeze();
                if (state != RecordingState.Starting) state = RecordingState.Finishing;
            }
        };

        lock (gate) recorder = native;
        try
        {
            native.Record(path);
            var signaled = await Task.WhenAny(started.Task, completed.Task, Task.Delay(TimeSpan.FromSeconds(12))).ConfigureAwait(false);
            if (signaled != started.Task && signaled != completed.Task)
            {
                native.Stop();
                try { await completed.Task.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false); }
                catch (Exception error) when (error is TimeoutException or IOException) { }
                throw new TimeoutException("没有收到录制画面。请检查显示器或窗口是否可用。");
            }
            await completed.Task.ConfigureAwait(false);
            if (!started.Task.IsCompletedSuccessfully)
                throw new IOException("录制结束前没有收到画面。");
            if (!File.Exists(path) || new FileInfo(path).Length < 64)
                throw new IOException("Windows 未生成可用的视频文件。");
        }
        finally
        {
            lock (gate) recorder = null;
        }
    }

    private RecordingSourceBase CreateSource()
    {
        if (request.Mode == CaptureMode.Window)
            return new WindowRecordingSource(request.Window!.Handle) { IsCursorCaptureEnabled = true };

        var display = new DisplayRecordingSource(request.Display!.DeviceName)
        {
            RecorderApi = RecorderApi.WindowsGraphicsCapture,
            IsCursorCaptureEnabled = true
        };
        if (request.Mode == CaptureMode.Region && request.Region is { } region)
            display.SourceRect = new ScreenRect(region.X, region.Y, region.Width & ~1, region.Height & ~1);
        return display;
    }
}
