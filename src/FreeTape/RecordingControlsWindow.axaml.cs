using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace FreeTape;

internal partial class RecordingControlsWindow : Window
{
    private bool allowClose;

    public RecordingControlsWindow()
    {
        InitializeComponent();
    }

    public event Action? PauseRequested;
    public event Action? StopRequested;

    public void ShowOn(Screen? screen, PixelRect? selectedArea, Action<nint> exclude)
    {
        if ((screen ?? Screens.Primary) is { } target)
        {
            Frame.Measure(Size.Infinity);
            var scale = target.Scaling;
            var work = target.WorkingArea;
            int width = (int)Math.Ceiling(Frame.DesiredSize.Width * scale);
            int height = (int)Math.Ceiling(Frame.DesiredSize.Height * scale);
            int gap = (int)Math.Ceiling(22 * scale);
            int x = work.X + Math.Max(0, (work.Width - width) / 2);
            int y = Math.Max(work.Y, work.Bottom - height - gap);
            if (selectedArea is { } area && x < area.Right && x + width > area.X && y < area.Bottom && y + height > area.Y)
            {
                if (area.Bottom + gap + height <= work.Bottom) y = area.Bottom + gap;
                else if (area.Y - gap - height >= work.Y) y = area.Y - gap - height;
            }
            Position = new PixelPoint(x, y);
        }
        // Apply exclusion before the first captured frame, not after recording starts.
        if (TryGetPlatformHandle()?.Handle is { } handle && handle != 0) exclude(handle);
        Show();
    }

    public void ShowCaptureHint() => RegionHint.IsVisible = true;

    public void UpdateStatus(string status, string elapsed, bool recording, bool trial, bool paused,
        bool canPause, string stopLabel, bool canStop, string hint, string? audioWarning)
    {
        RecordingLabel.Text = status;
        ElapsedLabel.Text = elapsed;
        RecordingDot.IsVisible = recording;
        PausedMark.IsVisible = paused;
        PauseButton.IsVisible = !trial;
        PauseActionIcon.IsVisible = !paused;
        ResumeActionIcon.IsVisible = paused;
        PauseActionText.Text = L.Text(paused ? "Resume" : "Pause");
        AutomationProperties.SetName(PauseButton, PauseActionText.Text);
        PauseButton.IsEnabled = canPause;
        StopButton.Content = stopLabel;
        StopButton.IsEnabled = canStop;
        ToolTip.SetTip(StopButton, hint);
        AudioNotice.Text = audioWarning is null ? null : L.Text("Audio lost · Video still recording");
        AudioNotice.IsVisible = audioWarning is not null;
        ToolTip.SetTip(AudioNotice, audioWarning);
    }

    public void ClosePermanently()
    {
        allowClose = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (allowClose || e.CloseReason == WindowCloseReason.ApplicationShutdown) return;
        e.Cancel = true;
        StopRequested?.Invoke();
    }

    private void DragControls(object? sender, PointerPressedEventArgs args)
    {
        if (args.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(args);
    }

    private void PauseOrResume(object? sender, RoutedEventArgs args) => PauseRequested?.Invoke();
    private void StopRecording(object? sender, RoutedEventArgs args) => StopRequested?.Invoke();
}
