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

public enum ShortcutAction { OpenSetup, PauseResume, Stop }

[Flags]
public enum ShortcutModifiers { None = 0, Ctrl = 1, Alt = 2, Shift = 4 }

// Letter and digit keys use their ASCII codes; function keys use 0x70–0x7B.
public sealed record ShortcutChord(ShortcutModifiers Modifiers, int KeyCode)
{
    public bool IsValid() => (Modifiers & ~(ShortcutModifiers.Ctrl | ShortcutModifiers.Alt | ShortcutModifiers.Shift)) == 0 &&
        (KeyCode is >= 0x70 and <= 0x7B ? Modifiers != ShortcutModifiers.None :
            (Modifiers & (ShortcutModifiers.Ctrl | ShortcutModifiers.Alt)) != 0 &&
            (KeyCode is >= 'A' and <= 'Z' or >= '0' and <= '9'));

    public override string ToString()
    {
        List<string> parts = [];
        if (Modifiers.HasFlag(ShortcutModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ShortcutModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ShortcutModifiers.Shift)) parts.Add("Shift");
        parts.Add(KeyCode is >= 0x70 and <= 0x7B ? $"F{KeyCode - 0x6F}" : ((char)KeyCode).ToString());
        return string.Join(" + ", parts);
    }
}

public sealed record ShortcutBindings
{
    public ShortcutChord? OpenSetup { get; init; } = new(ShortcutModifiers.Ctrl | ShortcutModifiers.Shift, 0x77);
    public ShortcutChord? PauseResume { get; init; } = new(ShortcutModifiers.Ctrl | ShortcutModifiers.Shift, 0x78);
    public ShortcutChord? Stop { get; init; } = new(ShortcutModifiers.Ctrl | ShortcutModifiers.Shift, 0x79);

    public ShortcutChord? For(ShortcutAction action) => action switch
    {
        ShortcutAction.OpenSetup => OpenSetup,
        ShortcutAction.PauseResume => PauseResume,
        ShortcutAction.Stop => Stop,
        _ => null
    };

    public static string Label(ShortcutAction action) => action switch
    {
        ShortcutAction.OpenSetup => L.Text("Open recording setup"),
        ShortcutAction.PauseResume => L.Text("Pause / resume"),
        ShortcutAction.Stop => L.Text("Stop recording"),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}

public interface IRecordingShortcuts : IDisposable
{
    IReadOnlyList<RecordingShortcut> Registered { get; }
    bool CanConfigure => false;
    string? Apply(ShortcutBindings bindings) => L.Text("This platform does not support custom global shortcuts.");
}

public interface IWindowSelectionOutline : IDisposable
{
    bool Show(WindowTarget window);
    bool Show(DisplayTarget display, CaptureRegion? region = null) => false;
    void Hide();
}

public interface ICaptureBackend
{
    IReadOnlyList<DisplayTarget> GetDisplays();
    Task<IReadOnlyList<WindowTarget>> GetWindowsAsync();
    IReadOnlyList<ApplicationTarget> GetApplications(IReadOnlyList<WindowTarget> windows);
    IReadOnlyList<AudioDevice> GetAudioDevices(AudioDirection direction);
    Task<IAudioInput> OpenAudioDeviceAsync(AudioDirection direction, AudioDevice device, CancellationToken cancellationToken);
    Task<IAudioInput> OpenApplicationAudioAsync(ApplicationTarget application, CancellationToken cancellationToken);
    IRecordingSession Record(RecordingRequest request);
    IRecordingShortcuts RegisterShortcuts(nint window, Action pauseOrResume, Action stop);
    IRecordingShortcuts RegisterShortcuts(nint window, Action openSetup, Action pauseOrResume, Action stop, ShortcutBindings bindings) =>
        RegisterShortcuts(window, pauseOrResume, stop);
    IWindowSelectionOutline? CreateWindowSelectionOutline() => null;
    void SetWindowCaptureExcluded(nint window, bool excluded);
}
