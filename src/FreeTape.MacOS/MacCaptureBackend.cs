using System.Globalization;
using System.Runtime.InteropServices;
using static FreeTape.MacOS.MacNative;

namespace FreeTape.MacOS;

public sealed class MacCaptureBackend : ICaptureBackend
{
    internal static void EnsureScreenPermission()
    {
        if (ft_screen_permission() == 0)
            throw new IOException(L.Text("Allow FreeTape under System Settings → Privacy & Security → Screen & System Audio Recording, then reopen it."));
    }

    public static bool IsAvailable => OperatingSystem.IsMacOSVersionAtLeast(15) &&
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, Library));

    public IReadOnlyList<DisplayTarget> GetDisplays() => Read<DisplayInfo[]>(ft_displays())
        .Select(d => new DisplayTarget(d.Id.ToString(CultureInfo.InvariantCulture), d.Name, d.X, d.Y, d.Width, d.Height, d.Primary))
        .ToArray();

    private static IReadOnlyList<WindowTarget> GetWindows()
    {
        var result = ft_windows(out var nativeError);
        if (result == 0) throw new IOException(TakeString(nativeError));
        return Read<WindowInfo[]>(result).Select(w => new WindowTarget((nint)w.Id, w.Pid, w.Application, w.Title)).ToArray();
    }

    public Task<IReadOnlyList<WindowTarget>> GetWindowsAsync()
    {
        // Request consent from the foreground app, but don't wait for WindowServer on the UI thread.
        EnsureScreenPermission();
        return Task.Run(GetWindows);
    }

    public IReadOnlyList<ApplicationTarget> GetApplications(IReadOnlyList<WindowTarget> windows) =>
        Read<ApplicationInfo[]>(ft_applications()).Select(a => new ApplicationTarget(a.Pid, a.Identifier, a.Name,
            windows.FirstOrDefault(w => w.ProcessId == a.Pid)?.Title)).ToArray();

    public IReadOnlyList<AudioDevice> GetAudioDevices(AudioDirection direction) => direction == AudioDirection.Playback
        ? [new AudioDevice(null, L.Text("macOS system audio"))]
        : [new AudioDevice(null, L.Text("Default microphone")), ..Read<AudioDevice[]>(ft_microphones())];

    public Task<IAudioInput> OpenAudioDeviceAsync(AudioDirection direction, AudioDevice device, CancellationToken cancellationToken) =>
        StartAudioAsync(device.Name, direction == AudioDirection.Playback ? AudioKind.Playback : AudioKind.Microphone, 0, device.Id, cancellationToken);

    public Task<IAudioInput> OpenApplicationAudioAsync(ApplicationTarget application, CancellationToken cancellationToken) =>
        StartAudioAsync(application.Name, AudioKind.Application, application.ProcessId, application.ProcessName, cancellationToken);

    private static async Task<IAudioInput> StartAudioAsync(string name, AudioKind kind, int pid, string? identifier, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (kind != AudioKind.Microphone) EnsureScreenPermission();
        var input = new MacAudioInput(name, kind, pid, identifier);
        try
        {
            if (input.Handle.IsInvalid) throw new IOException(L.Text("Could not create a macOS audio source."));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2)); // The user may be responding to a microphone consent dialog.
            while (ft_audio_state(input.Handle) == 0) await Task.Delay(75, timeout.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!input.IsAvailable()) throw new IOException(TakeString(ft_audio_error(input.Handle)));
            return input;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            input.Dispose();
            throw new TimeoutException(L.Text("Timed out waiting for a macOS audio device or permission."));
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public IRecordingSession Record(RecordingRequest request) => new MacRecording(request);
    public IRecordingShortcuts RegisterShortcuts(nint window, Action pauseOrResume, Action stop) => EmptyShortcuts.Instance;
    // Display/region filters exclude the whole current application. Single-window capture cannot select FreeTape itself.
    public void SetWindowCaptureExcluded(nint window, bool excluded) { }

    private sealed record DisplayInfo(uint Id, string Name, int X, int Y, int Width, int Height, bool Primary);
    private sealed record WindowInfo(uint Id, int Pid, string Application, string Title);
    private sealed record ApplicationInfo(int Pid, string Identifier, string Name);

    private sealed class EmptyShortcuts : IRecordingShortcuts
    {
        internal static readonly EmptyShortcuts Instance = new();
        public IReadOnlyList<RecordingShortcut> Registered => [];
        public void Dispose() { }
    }
}

internal enum AudioKind { Playback, Application, Microphone }

internal sealed class MacAudioInput(string name, AudioKind kind, int pid, string? identifier) : IAudioInput
{
    internal MacNative.AudioHandle Handle { get; } = ft_audio_create((int)kind, pid, identifier);
    internal AudioKind Kind => kind;
    public string Name => name;
    public double Level => Handle.IsClosed || Handle.IsInvalid ? 0 : ft_audio_level(Handle);
    public bool IsAvailable() => !Handle.IsClosed && !Handle.IsInvalid && ft_audio_state(Handle) == 1;
    public void Dispose() => Handle.Dispose();
}
