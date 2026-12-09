namespace FreeTape;

public enum CaptureMode { Display, Window, Region }
public enum SystemAudioMode { Off, All, Application }
public enum AudioDirection { Playback, Microphone }
public enum RecordingState { Starting, Recording, Paused, Finishing }

public sealed record CaptureRegion(int X, int Y, int Width, int Height);

public sealed record DisplayTarget(string DeviceName, string Label, int X, int Y, int Width, int Height, bool IsPrimary)
{
    public override string ToString() => Label;

    public bool Contains(CaptureRegion region) => region.X >= 0 && region.Y >= 0 && region.Width >= 16 && region.Height >= 16 &&
        (long)region.X + region.Width <= Width && (long)region.Y + region.Height <= Height;
}

public sealed record WindowTarget(nint Handle, int ProcessId, string ProcessName, string Title)
{
    public override string ToString() => Title;
}

public sealed record ApplicationTarget(int ProcessId, string ProcessName, string Name, string? WindowTitle)
{
    public override string ToString() => Name;
}

public sealed record AudioDevice(string? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record RecordingRequest(CaptureMode Mode, DisplayTarget? Display, WindowTarget? Window,
    CaptureRegion? Region, IReadOnlyList<IAudioInput> Audio, string OutputPath);

public interface IAudioInput : IDisposable
{
    string Name { get; }
    double Level { get; }
    bool IsAvailable();
}

public interface IRecordingSession
{
    RecordingState State { get; }
    TimeSpan Elapsed { get; }
    Task Started { get; }
    Task<string> Completion { get; }
    void Pause();
    void Resume();
    void Stop();
}

public sealed class RecordingException(string message, string workingDirectory, Exception inner) : IOException(message, inner)
{
    public string WorkingDirectory { get; } = workingDirectory;
}

public sealed record RecordingShortcut(string Label, string Keys);

public interface IRecordingShortcuts : IDisposable
{
    IReadOnlyList<RecordingShortcut> Registered { get; }
}

public interface ICaptureBackend
{
    IReadOnlyList<DisplayTarget> GetDisplays();
    IReadOnlyList<WindowTarget> GetWindows();
    IReadOnlyList<ApplicationTarget> GetApplications(IReadOnlyList<WindowTarget> windows);
    IReadOnlyList<AudioDevice> GetAudioDevices(AudioDirection direction);
    IAudioInput OpenAudioDevice(AudioDirection direction, AudioDevice device);
    Task<IAudioInput> OpenApplicationAudioAsync(ApplicationTarget application, CancellationToken cancellationToken);
    IRecordingSession Record(RecordingRequest request);
    IRecordingShortcuts RegisterShortcuts(nint window, Action pauseOrResume, Action stop);
    void SetWindowCaptureExcluded(nint window, bool excluded);
}
