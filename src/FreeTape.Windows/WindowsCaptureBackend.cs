using System.Runtime.InteropServices;
using FreeTape.Audio;
using FreeTape.Capture;
using NAudio.CoreAudioApi;

namespace FreeTape.Windows;

public sealed class WindowsCaptureBackend : ICaptureBackend
{
    public IReadOnlyList<DisplayTarget> GetDisplays() => CaptureTargets.Displays();
    public Task<IReadOnlyList<WindowTarget>> GetWindowsAsync() => Task.FromResult(CaptureTargets.Windows());
    public IReadOnlyList<ApplicationTarget> GetApplications(IReadOnlyList<WindowTarget> windows) => CaptureTargets.Applications(windows);
    public IReadOnlyList<AudioDevice> GetAudioDevices(AudioDirection direction) => AudioInput.Devices(Flow(direction));
    public Task<IAudioInput> OpenAudioDeviceAsync(AudioDirection direction, AudioDevice device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IAudioInput>(AudioInput.OpenDevice(Flow(direction), device));
    }
    public async Task<IAudioInput> OpenApplicationAudioAsync(ApplicationTarget application, CancellationToken cancellationToken) =>
        await AudioInput.OpenProcessAsync(application.ProcessId, application.Name, cancellationToken).ConfigureAwait(false);
    public IRecordingSession Record(RecordingRequest request) => new WindowsRecording(request);
    public IRecordingShortcuts RegisterShortcuts(nint window, Action pauseOrResume, Action stop) =>
        new Hotkeys(window, () => { }, pauseOrResume, stop, new ShortcutBindings { OpenSetup = null });
    public IRecordingShortcuts RegisterShortcuts(nint window, Action openSetup, Action pauseOrResume, Action stop, ShortcutBindings bindings) =>
        new Hotkeys(window, openSetup, pauseOrResume, stop, bindings);
    public IWindowSelectionOutline CreateWindowSelectionOutline() => new WindowSelectionOutline();
    public void SetWindowCaptureExcluded(nint window, bool excluded) => SetWindowDisplayAffinity(window, excluded ? 0x11u : 0);

    private static DataFlow Flow(AudioDirection direction) => direction == AudioDirection.Playback ? DataFlow.Render : DataFlow.Capture;

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
}
