using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace FreeTape;

internal partial class RecordingSetupWindow : Window
{
    private Screen? anchor;
    private ToggleButton? selectedOption;
    private bool updatingOption;
    private bool allowClose;

    public RecordingSetupWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => SnapToBottom();
        Opened += (_, _) => SnapToBottom();
    }

    public event Action? CancelRequested;

    public void ShowOn(Screen? screen)
    {
        anchor = screen ?? Screens.Primary;
        if (anchor is { } target)
        {
            Width = Math.Min(480, target.WorkingArea.Width / target.Scaling - 16);
            OptionScroll.MaxHeight = Math.Clamp(target.WorkingArea.Height / target.Scaling - 150, 80, 340);
            SnapToBottom();
        }
        Show();
        Activate();
    }

    public void ExpandPicture() => SelectPanel(PictureButton);

    public void CollapseOptions() => SelectPanel(null);

    public void ShowNotice(string? message)
    {
        SetupNotice.Text = message;
        SetupNotice.IsVisible = !string.IsNullOrEmpty(message);
        ToolTip.SetTip(SetupNotice, message);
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
        CancelRequested?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        if (Displays.IsDropDownOpen || Windows.IsDropDownOpen || AudioModes.IsDropDownOpen ||
            PlaybackDevices.IsDropDownOpen || Applications.IsDropDownOpen || MicrophoneDevices.IsDropDownOpen) return;
        e.Handled = true;
        if (selectedOption is { } option)
        {
            CollapseOptions();
            option.Focus();
        }
        else CancelRequested?.Invoke();
    }

    private void RequestCancel(object? sender, RoutedEventArgs args) => CancelRequested?.Invoke();

    private void TogglePanel(object? sender, RoutedEventArgs args)
    {
        if (!updatingOption && sender is ToggleButton option)
            SelectPanel(option.IsChecked == true ? option : null);
    }

    private void SelectPanel(ToggleButton? option)
    {
        selectedOption = option;
        updatingOption = true;
        PictureButton.IsChecked = PicturePanel.IsVisible = option == PictureButton;
        AudioButton.IsChecked = AudioPanel.IsVisible = option == AudioButton;
        MicButton.IsChecked = MicPanel.IsVisible = option == MicButton;
        SaveButton.IsChecked = SavePanel.IsVisible = option == SaveButton;
        updatingOption = false;
        OptionScroll.IsVisible = option is not null;
        OptionScroll.Offset = default;
    }

    private void SnapToBottom()
    {
        if (anchor is not { } screen) return;
        var work = screen.WorkingArea;
        var scale = screen.Scaling;
        var height = Bounds.Height > 0 ? Bounds.Height : 60;
        Position = new PixelPoint(work.X + Math.Max(0, (work.Width - (int)Math.Ceiling(Width * scale)) / 2),
            Math.Max(work.Y, work.Bottom - (int)Math.Ceiling((height + 22) * scale)));
    }
}
