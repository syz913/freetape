using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace FreeTape;

public partial class MainWindow : Window
{
    private readonly Preferences preferences;
    private readonly ICaptureBackend? backend;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly HashSet<IAudioInput> interrupted = [];
    private IAudioInput? systemInput;
    private IAudioInput? micInput;
    private CancellationTokenSource? audioCancellation;
    private Task pendingAudio = Task.CompletedTask;
    private IRecordingSession? session;
    private IRecordingShortcuts? shortcuts;
    private IWindowSelectionOutline? windowOutline;
    private CapturePreview? livePreview;
    private sealed record CapturePreview(CaptureMode Mode, DisplayTarget? Display, WindowTarget? Window, CaptureRegion? Region);
    private bool settingsOpen;
    private TrayIcon? tray;
    private static readonly Lazy<WindowIcon> RecordingTrayIcon = new(() => LoadTrayIcon("TrayRecording.ico"));
    private static readonly Lazy<WindowIcon> PausedTrayIcon = new(() => LoadTrayIcon("TrayPaused.ico"));
    private NativeMenuItem? trayStatus;
    private NativeMenuItem? trayPause;
    private NativeMenuItem? trayStop;
    private readonly RecordingSetupWindow setup;
    private RecordingControlsWindow? controls;
    private RegionPicker? regionPicker;
    private Screen? setupScreen;
    private string? audioProblem;
    private string? interruptionMessage;
    private string? noticeTarget;
    private bool initialized;
    private bool closed;
    private bool updating = true;
    private bool updatingModes;
    private bool refreshingTargets;
    private bool recordingTrial;
    private bool preparing;
    private bool trialDialogOpen;
    private bool quitWhenFinished;
    private bool stopRequested;
    private bool? setupTrial;
    private WindowState beforeFullscreen = WindowState.Normal;
    private int tick;

    public MainWindow() : this(new Preferences(), null) { }

    internal MainWindow(Preferences preferences, ICaptureBackend? backend)
    {
        this.preferences = preferences;
        this.backend = backend;
        InitializeComponent();
        setup = new RecordingSetupWindow();
        ConnectSetup();
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.F11 || args.Key == Key.Escape && WindowState == WindowState.FullScreen)
            {
                args.Handled = true;
                ToggleFullscreen();
            }
        };
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        timer.Tick += OnTick;
    }

    private void ConnectSetup()
    {
        setup.CancelRequested += LeaveSetup;
        setup.ConfirmButton.Click += ConfirmRecording;
        setup.DisplayMode.IsCheckedChanged += (_, _) => ChangeMode(CaptureMode.Display, setup.DisplayMode.IsChecked == true);
        setup.WindowMode.IsCheckedChanged += (_, _) => ChangeMode(CaptureMode.Window, setup.WindowMode.IsChecked == true);
        setup.RegionMode.IsCheckedChanged += (_, _) => ChangeMode(CaptureMode.Region, setup.RegionMode.IsChecked == true);
        setup.Displays.SelectionChanged += DisplayChanged;
        setup.Windows.SelectionChanged += WindowChanged;
        setup.Windows.DropDownOpened += RefreshWindows;
        setup.RegionButton.Click += async (_, _) => await PickRegionAsync();
        setup.AudioModes.SelectionChanged += AudioModeChanged;
        setup.PlaybackDevices.SelectionChanged += PlaybackChanged;
        setup.PlaybackDevices.DropDownOpened += RefreshPlaybackDevices;
        setup.Applications.SelectionChanged += ApplicationChanged;
        setup.Applications.DropDownOpened += RefreshApplications;
        setup.MicrophoneDevices.SelectionChanged += MicrophoneChanged;
        setup.MicrophoneDevices.DropDownOpened += RefreshMicrophoneDevices;
        setup.MicrophoneToggle.IsCheckedChanged += MicrophoneToggleChanged;
        setup.ChangeFolderButton.Click += ChangeSaveDirectory;
        setup.OpenFolderButton.Click += OpenSaveDirectory;
    }

    private async void OnOpened(object? sender, EventArgs args)
    {
        if (initialized) return;
        initialized = true;
        UpdateSavePath();
        if (backend is null)
        {
            updating = false;
            SetNotice(L.Text(OperatingSystem.IsMacOS()
                ? "macOS recording requires Apple Silicon, macOS 15 or later, and a packaged FreeTape.app."
                : "Recording in this build requires Windows 11 x64."));
            UpdateControls();
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle != 0)
        {
            shortcuts = backend.RegisterShortcuts(handle, () => Dispatcher.UIThread.Post(OpenSetupShortcut),
                () => Dispatcher.UIThread.Post(TogglePause), () => Dispatcher.UIThread.Post(StopActiveRecording), preferences.Shortcuts ?? new());
        }
        windowOutline = backend.CreateWindowSelectionOutline();
        try { SetUpTray(); }
        catch (Exception error) { SetNotice(L.Format("Could not open the system tray. {0}", error.Message)); }
        try
        {
            var displays = backend.GetDisplays();
            setup.Displays.ItemsSource = displays;
            setup.Displays.SelectedItem = displays.FirstOrDefault(display => display.DeviceName == preferences.DisplayName)
                ?? displays.FirstOrDefault(display => display.IsPrimary) ?? displays.FirstOrDefault();
            if (setup.Displays.SelectedItem is DisplayTarget selected)
            {
                if (preferences.DisplayName is not null && selected.DeviceName != preferences.DisplayName)
                    preferences.Region = null;
                preferences.DisplayName = selected.DeviceName;
            }
            LoadAudioDevices(setup.PlaybackDevices, AudioDirection.Playback, preferences.PlaybackId);
            LoadAudioDevices(setup.MicrophoneDevices, AudioDirection.Microphone, preferences.MicrophoneId);
        }
        catch (Exception error)
        {
            SetNotice(L.Format("Could not load some devices. {0}", error.Message));
        }
        var windows = await ReadWindowsAsync();
        if (closed) return;
        ApplyWindows(windows);
        ReloadApplications(windows);
        setup.AudioModes.SelectedIndex = (int)preferences.AudioMode;
        setup.MicrophoneToggle.IsChecked = preferences.MicrophoneEnabled;
        updating = false;
        UpdateControls();
        RefreshAudio();
        timer.Start();
    }

    private void SetUpTray()
    {
        var menu = new NativeMenu();
        trayStatus = new NativeMenuItem { Header = "FreeTape", IsEnabled = false };
        menu.Items.Add(trayStatus);
        menu.Items.Add(MenuItem(L.Text("Open FreeTape"), ShowMain));
        trayPause = MenuItem(L.Text("Pause"), TogglePause);
        trayStop = MenuItem(L.Text("Stop recording"), StopActiveRecording);
        trayPause.IsEnabled = trayStop.IsEnabled = false;
        menu.Items.Add(trayPause);
        menu.Items.Add(trayStop);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem(L.Text("Quit"), () =>
        {
            if (session is null && !preparing) Close();
            else
            {
                quitWhenFinished = true;
                StopActiveRecording();
            }
        }));
        tray = new TrayIcon { Icon = Icon, Menu = menu, ToolTipText = "FreeTape", IsVisible = true };
        tray.Clicked += (_, _) => ShowMain();
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { tray });
    }

    private static WindowIcon LoadTrayIcon(string asset)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://FreeTape/Assets/{asset}"));
        return new WindowIcon(stream);
    }

    private static NativeMenuItem MenuItem(string label, Action action)
    {
        var item = new NativeMenuItem { Header = label };
        item.Click += (_, _) => action();
        return item;
    }

    private async Task<IReadOnlyList<WindowTarget>> ReadWindowsAsync()
    {
        try { return await backend!.GetWindowsAsync(); }
        catch (Exception error)
        {
            if (!closed) SetNotice(L.Format("Could not read the window list. {0}", error.Message));
            return [];
        }
    }

    private void ApplyWindows(IReadOnlyList<WindowTarget> windows)
    {
        var old = setup.Windows.SelectedItem as WindowTarget;
        setup.Windows.ItemsSource = windows;
        setup.Windows.SelectedItem = (old is null ? null : windows.FirstOrDefault(item => item.Handle == old.Handle && item.ProcessId == old.ProcessId))
            ?? windows.FirstOrDefault(item => item.ProcessName == preferences.WindowProcess && item.Title == preferences.WindowTitle);
    }

    private void ReloadApplications(IReadOnlyList<WindowTarget> windows)
    {
        try
        {
            var old = setup.Applications.SelectedItem as ApplicationTarget;
            var targets = backend!.GetApplications(windows);
            setup.Applications.ItemsSource = targets;
            var match = targets.Where(item => item.ProcessName == preferences.ApplicationName).ToArray();
            setup.Applications.SelectedItem = (old is null ? null : targets.FirstOrDefault(item => item.ProcessId == old.ProcessId && item.ProcessName == old.ProcessName))
                ?? match.FirstOrDefault(item => item.WindowTitle == preferences.ApplicationWindowTitle)
                ?? (match.Length == 1 ? match[0] : null);
        }
        catch (Exception error) { SetNotice(L.Format("Could not read the app list. {0}", error.Message)); }
    }

    private void LoadAudioDevices(ComboBox control, AudioDirection direction, string? selected)
    {
        var list = backend!.GetAudioDevices(direction);
        control.ItemsSource = list;
        control.SelectedItem = list.FirstOrDefault(item => item.Id == selected);
    }

    private void ChangeMode(CaptureMode mode, bool selected)
    {
        if (updatingModes) return;
        if (selected && preferences.CaptureMode != mode)
        {
            preferences.CaptureMode = mode;
            SavePreferences();
        }
        UpdateControls();
    }

    private void DisplayChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || setup.Displays.SelectedItem is not DisplayTarget selected) return;
        if (selected.DeviceName != preferences.DisplayName) preferences.Region = null;
        preferences.DisplayName = selected.DeviceName;
        SavePreferences();
        UpdateControls();
    }

    private void WindowChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating) return;
        if (setup.Windows.SelectedItem is WindowTarget selected)
        {
            preferences.WindowTitle = selected.Title;
            preferences.WindowProcess = selected.ProcessName;
            SavePreferences();
        }
        UpdateControls();
    }

    private async void RefreshWindows(object? sender, EventArgs args) => await RefreshTargetsAsync(applications: false);
    private async void RefreshApplications(object? sender, EventArgs args) => await RefreshTargetsAsync(applications: true);

    private async Task RefreshTargetsAsync(bool applications)
    {
        if (updating || refreshingTargets || preparing || backend is null) return;
        refreshingTargets = true;
        UpdateControls();
        try
        {
            var windows = await ReadWindowsAsync();
            if (closed) return;
            var pid = (setup.Applications.SelectedItem as ApplicationTarget)?.ProcessId;
            updating = true;
            try
            {
                if (applications) ReloadApplications(windows);
                else ApplyWindows(windows);
            }
            finally { updating = false; }
            if (applications && (pid != (setup.Applications.SelectedItem as ApplicationTarget)?.ProcessId || systemInput?.IsAvailable() != true))
                RefreshAudio();
        }
        finally
        {
            refreshingTargets = false;
            if (!closed) UpdateControls();
        }
    }

    private void RefreshPlaybackDevices(object? sender, EventArgs args) =>
        RefreshDevices(setup.PlaybackDevices, AudioDirection.Playback, preferences.PlaybackId, systemInput);

    private void RefreshMicrophoneDevices(object? sender, EventArgs args) =>
        RefreshDevices(setup.MicrophoneDevices, AudioDirection.Microphone, preferences.MicrophoneId, micInput);

    private void RefreshDevices(ComboBox control, AudioDirection direction, string? id, IAudioInput? current)
    {
        if (updating || backend is null) return;
        updating = true;
        try { LoadAudioDevices(control, direction, id); }
        catch (Exception error) { SetNotice(L.Format("Could not refresh audio devices. {0}", error.Message)); }
        finally { updating = false; }
        if (current?.IsAvailable() != true || id is null) RefreshAudio();
    }

    private async Task PickRegionAsync()
    {
        if (backend is null || regionPicker is not null || setupTrial is not { } trial ||
            setup.Displays.SelectedItem is not DisplayTarget display) return;
        var screen = ScreenFor(display);
        if (screen is null)
        {
            SetNotice(L.Text("The display changed. Restart FreeTape and select it again."));
            return;
        }
        HideSetup();
        var picker = new RegionPicker(display, screen.Bounds, CaptureScale(display, screen), RegionFor(display), trial);
        regionPicker = picker;
        RegionSelection? selected;
        try { selected = await picker.PickAsync(); }
        finally { regionPicker = null; }
        if (setupTrial is null) return;
        if (selected is not null)
        {
            preferences.Region = selected.Region;
            SavePreferences();
            UpdateControls();
            if (selected.Action != RegionAction.Confirm)
            {
                await BeginRecordingAsync(selected.Action == RegionAction.Trial);
                return;
            }
            setup.CollapseOptions();
        }
        ShowSetup();
    }

    private Screen? ScreenFor(DisplayTarget display) =>
        OperatingSystem.IsMacOS() && uint.TryParse(display.DeviceName, out var displayId)
            ? Screens.All.FirstOrDefault(screen => screen.TryGetPlatformHandle()?.Handle == (nint)displayId)
            : Screens.All.FirstOrDefault(screen => screen.Bounds.X == display.X && screen.Bounds.Y == display.Y);

    // Avalonia's macOS Screen.Bounds use Cocoa points, while capture regions use backing pixels.
    private static double CaptureScale(DisplayTarget display, Screen screen) => OperatingSystem.IsMacOS() && screen.Bounds.Width > 0
        ? (double)display.Width / screen.Bounds.Width : screen.Scaling;

    private void AudioModeChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || setup.AudioModes.SelectedIndex < 0) return;
        preferences.AudioMode = (SystemAudioMode)setup.AudioModes.SelectedIndex;
        SavePreferences();
        RefreshAudio();
    }

    private void PlaybackChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || setup.PlaybackDevices.SelectedItem is not AudioDevice selected) return;
        preferences.PlaybackId = selected.Id;
        SavePreferences();
        RefreshAudio();
    }

    private void ApplicationChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || setup.Applications.SelectedItem is not ApplicationTarget selected) return;
        preferences.ApplicationName = selected.ProcessName;
        preferences.ApplicationWindowTitle = selected.WindowTitle;
        SavePreferences();
        RefreshAudio();
    }

    private void MicrophoneChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || setup.MicrophoneDevices.SelectedItem is not AudioDevice selected) return;
        preferences.MicrophoneId = selected.Id;
        SavePreferences();
        RefreshAudio();
    }

    private void MicrophoneToggleChanged(object? sender, RoutedEventArgs args)
    {
        if (updating) return;
        preferences.MicrophoneEnabled = setup.MicrophoneToggle.IsChecked == true;
        SavePreferences();
        RefreshAudio();
    }

    private void RefreshAudio()
    {
        if (backend is null || session is not null) return;
        audioCancellation?.Cancel();
        audioCancellation?.Dispose();
        audioCancellation = new CancellationTokenSource();
        systemInput?.Dispose();
        micInput?.Dispose();
        systemInput = micInput = null;
        audioProblem = null;
        pendingAudio = LoadAudioAsync(audioCancellation.Token);
        UpdateControls();
    }

    private async Task LoadAudioAsync(CancellationToken cancellationToken)
    {
        if (backend is null) return;
        IAudioInput? system = null;
        IAudioInput? microphone = null;
        try
        {
            if (preferences.AudioMode == SystemAudioMode.All && setup.PlaybackDevices.SelectedItem is AudioDevice playback)
                system = await backend.OpenAudioDeviceAsync(AudioDirection.Playback, playback, cancellationToken);
            else if (preferences.AudioMode == SystemAudioMode.Application && setup.Applications.SelectedItem is ApplicationTarget target)
                system = await backend.OpenApplicationAudioAsync(target, cancellationToken);
            else if (preferences.AudioMode != SystemAudioMode.Off)
                audioProblem = preferences.AudioMode == SystemAudioMode.Application ? L.Text("Choose a running app for playback audio.") : L.Text("Choose an available playback device.");

            cancellationToken.ThrowIfCancellationRequested();
            if (preferences.MicrophoneEnabled && setup.MicrophoneDevices.SelectedItem is AudioDevice microphoneDevice)
                microphone = await backend.OpenAudioDeviceAsync(AudioDirection.Microphone, microphoneDevice, cancellationToken);
            else if (preferences.MicrophoneEnabled)
                audioProblem = L.Text("Choose an available microphone.");

            cancellationToken.ThrowIfCancellationRequested();
            systemInput = system;
            micInput = microphone;
            system = microphone = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cancellationToken.IsCancellationRequested)
                audioProblem = L.Format("Could not open the selected audio source. {0}", error.Message);
        }
        finally
        {
            system?.Dispose();
            microphone?.Dispose();
            if (!cancellationToken.IsCancellationRequested)
            {
                if (audioProblem is not null) SetNotice(audioProblem);
                else if (Notice.Text == lastAudioNotice) ClearNotice();
                lastAudioNotice = audioProblem;
                UpdateControls();
            }
        }
    }

    private string? lastAudioNotice;

    private async void ChangeSaveDirectory(object? sender, RoutedEventArgs args)
    {
        var provider = setup.StorageProvider;
        var result = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = L.Text("Choose where FreeTape saves recordings"),
            AllowMultiple = false,
            SuggestedStartLocation = await provider.TryGetFolderFromPathAsync(preferences.SaveDirectory)
        });
        var chosen = result.FirstOrDefault()?.TryGetLocalPath();
        if (chosen is null) return;
        preferences.SaveDirectory = chosen;
        UpdateSavePath();
        SavePreferences();
    }

    private void UpdateSavePath()
    {
        var path = preferences.SaveDirectory == Preferences.DefaultSaveDirectory
            ? (OperatingSystem.IsMacOS() ? "~/Movies/FreeTape" : Path.Combine(L.Text("Videos"), "FreeTape"))
            : preferences.SaveDirectory;
        ReadyPath.Text = L.Format("Save to: {0}", path);
        ToolTip.SetTip(ReadyPath, preferences.SaveDirectory);
        setup.SavePath.Text = setupTrial == true ? TrialDirectory : preferences.SaveDirectory;
        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(preferences.SaveDirectory));
        setup.SaveChoice.Text = setupTrial == true ? L.Text("Test clips") : string.IsNullOrEmpty(folderName) ? path : folderName;
        ToolTip.SetTip(setup.SaveButton, setup.SavePath.Text);
    }

    private void OpenSaveDirectory(object? sender, RoutedEventArgs args)
    {
        try
        {
            var folder = setupTrial == true ? TrialDirectory : preferences.SaveDirectory;
            Directory.CreateDirectory(folder);
            OpenLocal(folder);
        }
        catch (Exception error) { SetNotice(error.Message); }
    }

    private async void OpenSettings(object? sender, RoutedEventArgs args)
    {
        await ShowSettingsAsync();
    }

    internal async Task ShowSettingsAsync()
    {
        if (settingsOpen || preparing || setupTrial is not null || trialDialogOpen) return;
        settingsOpen = true;
        try
        {
            var changed = await new SettingsWindow(preferences, shortcuts, SavePreferences, SaveLanguage).ShowDialog<bool>(this);
            if (changed) (Application.Current as App)?.ReloadLanguage(this, preferences, backend);
        }
        finally { settingsOpen = false; }
    }

    private string? SaveLanguage(UiLanguage language)
    {
        var previous = preferences.Language;
        preferences.Language = language;
        try { preferences.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            preferences.Language = previous;
            return L.Format("Could not save settings. {0}", error.Message);
        }
        return null;
    }

    private void OpenSetupShortcut()
    {
        if (settingsOpen || trialDialogOpen || preparing) return;
        if (setupTrial is not null) ShowMain();
        else EnterSetup(trial: false);
    }

    private string TrialDirectory => Path.Combine(preferences.SaveDirectory, L.Text("Trials"));

    private void StartTrial(object? sender, RoutedEventArgs args) => EnterSetup(trial: true);
    private void StartRecording(object? sender, RoutedEventArgs args) => EnterSetup(trial: false);

    private void EnterSetup(bool trial)
    {
        if (backend is null || updating || preparing || trialDialogOpen || setupTrial is not null) return;
        setupScreen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        setupTrial = trial;
        ClearNotice();
        setup.ShowNotice(audioProblem);
        UpdateSavePath();
        UpdateControls();
        setup.CollapseOptions();
        if (!setup.ConfirmButton.IsEnabled) setup.ExpandPicture();
        ShowSetup();
        Hide();
    }

    private void ShowSetup()
    {
        if (setup.IsVisible) setup.Activate();
        else setup.ShowOn(setupScreen);
        UpdateCaptureOutline();
    }

    private void HideSetup(bool keepOutline = false)
    {
        if (!keepOutline) windowOutline?.Hide();
        setup.Hide();
    }

    private CaptureRegion RegionFor(DisplayTarget display) =>
        preferences.Region is { } region && display.Contains(region) ? region : RegionPicker.DefaultRegion(display);

    private CapturePreview SelectedCapture()
    {
        var mode = preferences.CaptureMode;
        var display = setup.Displays.SelectedItem as DisplayTarget;
        return new CapturePreview(mode, display, setup.Windows.SelectedItem as WindowTarget,
            mode == CaptureMode.Region && display is not null ? RegionFor(display) : null);
    }

    private bool UpdateCaptureOutline()
    {
        var source = livePreview ?? (setup.IsVisible && !preparing ? SelectedCapture() : null);
        if (source is { Mode: CaptureMode.Window, Window: { } window }) return windowOutline?.Show(window) == true;
        if (source is { Mode: not CaptureMode.Window, Display: { } display })
            return windowOutline?.Show(display, source.Region) == true;
        windowOutline?.Hide();
        return false;
    }

    private void LeaveSetup()
    {
        if (setupTrial is null || preparing) return;
        setupTrial = null;
        HideSetup();
        setup.CollapseOptions();
        setup.ShowNotice(null);
        UpdateSavePath();
        UpdateControls();
        ShowMain();
        RevealNotice();
    }

    private async void ConfirmRecording(object? sender, RoutedEventArgs args)
    {
        if (setupTrial is not { } trial) return;
        await BeginRecordingAsync(trial);
    }

    internal void RestorePlacement(MainWindow previous)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = previous.Position;
        if (previous.WindowState == WindowState.Normal)
        {
            Width = previous.ClientSize.Width;
            Height = previous.ClientSize.Height;
        }
        beforeFullscreen = previous.beforeFullscreen;
        WindowState = previous.WindowState;
        FullscreenButton.Content = L.Text(WindowState == WindowState.FullScreen ? "Exit full screen" : "Full screen");
    }

    private void ToggleFullscreenClick(object? sender, RoutedEventArgs args) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (WindowState == WindowState.FullScreen) WindowState = beforeFullscreen;
        else
        {
            beforeFullscreen = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            WindowState = WindowState.FullScreen;
        }
        FullscreenButton.Content = WindowState == WindowState.FullScreen ? L.Text("Exit full screen") : L.Text("Full screen");
    }

    private async Task BeginRecordingAsync(bool trial)
    {
        if (backend is null || session is not null || updating || refreshingTargets || preparing || trialDialogOpen) return;
        preparing = true;
        recordingTrial = trial;
        stopRequested = false;
        interruptionMessage = null;
        interrupted.Clear();
        ClearNotice();
        var source = SelectedCapture();
        livePreview = source;
        HideSetup(keepOutline: true);
        string? path = null;
        try
        {
            var display = source.Display;
            var screen = source.Mode != CaptureMode.Window && display is not null ? ScreenFor(display) : setupScreen;
            var bar = new RecordingControlsWindow();
            PixelRect? area = null;
            if (display is not null && screen is not null && source.Region is { } region)
            {
                var scale = OperatingSystem.IsMacOS() ? CaptureScale(display, screen) : 1;
                area = new PixelRect(screen.Bounds.X + (int)Math.Floor(region.X / scale),
                    screen.Bounds.Y + (int)Math.Floor(region.Y / scale),
                    (int)Math.Ceiling((region.Width & ~1) / scale), (int)Math.Ceiling((region.Height & ~1) / scale));
            }
            if (UpdateCaptureOutline()) bar.ShowCaptureHint();
            controls = bar;
            bar.PauseRequested += TogglePause;
            bar.StopRequested += StopActiveRecording;
            UpdateLiveStatus();
            bar.ShowOn(screen, area, handle => backend.SetWindowCaptureExcluded(handle, true));
            await pendingAudio;
            if (stopRequested) throw new OperationCanceledException();
            List<IAudioInput> inputs = [];
            if (preferences.AudioMode != SystemAudioMode.Off)
            {
                if (systemInput?.IsAvailable() != true) throw new InvalidOperationException(audioProblem ?? L.Text("System audio is unavailable. Choose another source."));
                inputs.Add(systemInput);
            }
            if (preferences.MicrophoneEnabled)
            {
                if (micInput?.IsAvailable() != true) throw new InvalidOperationException(audioProblem ?? L.Text("The microphone is unavailable. Choose it again."));
                inputs.Add(micInput);
            }
            var folder = trial ? TrialDirectory : preferences.SaveDirectory;
            var prefix = trial ? L.Text("FreeTape-test") : "FreeTape";
            var plannedPath = Path.Combine(folder, $"{prefix}-{DateTime.Now:yyyy-MM-dd-HH-mm-ss-fff}.mp4");
            var request = new RecordingRequest(source.Mode, display, source.Window, source.Region, inputs, plannedPath);
            session = backend.Record(request);
            try { await session.Started; }
            catch { /* Completion carries the recording error and any recovery path. */ }
            if (stopRequested) session.Stop();
            UpdateLiveStatus();
            path = await session.Completion;
        }
        catch (OperationCanceledException) when (stopRequested)
        {
            SetNotice(L.Text("Recording cancelled."));
        }
        catch (Exception error)
        {
            var recovery = error is RecordingException record && Directory.Exists(record.WorkingDirectory) ? record.WorkingDirectory : null;
            SetNotice(error.Message, recovery, L.Text("Open recovery folder"));
        }
        finally
        {
            livePreview = null;
            windowOutline?.Hide();
            controls?.ClosePermanently();
            controls = null;
            session = null;
            preparing = false;
            UpdateLiveStatus();
        }

        if (quitWhenFinished)
        {
            Close();
            return;
        }
        if (path is null)
        {
            ShowSetup();
            return;
        }

        setupTrial = null;
        ShowMain();
        UpdateSavePath();
        UpdateControls();
        var savedMessage = $"{L.Text(trial ? "Test clip saved:" : "Recording saved:")}\n{path}";
        if (interruptionMessage is not null) savedMessage += $"\n{interruptionMessage}";
        SetNotice(savedMessage, path, L.Text("Open video"), showFolder: true);
        RevealNotice();
        if (!trial) return;

        trialDialogOpen = true;
        TrialAction next;
        try
        {
            var preview = new TrialWindow(path, interruptionMessage);
            next = await preview.ShowDialog<TrialAction>(this);
        }
        finally
        {
            trialDialogOpen = false;
        }
        if (next == TrialAction.Retry) EnterSetup(trial: true);
        if (next == TrialAction.Record) EnterSetup(trial: false);
    }

    private void TogglePause()
    {
        if (recordingTrial || session is null) return;
        if (session.State == RecordingState.Recording) session.Pause();
        else if (session.State == RecordingState.Paused) session.Resume();
        UpdateLiveStatus();
    }

    private void StopActiveRecording()
    {
        if (!preparing || stopRequested || session?.State == RecordingState.Finishing) return;
        stopRequested = true;
        session?.Stop();
        UpdateLiveStatus();
    }

    private void OnTick(object? sender, EventArgs args)
    {
        if (setup.IsVisible)
        {
            UpdateCaptureOutline();
            UpdateMeter(setup.SystemMeter, setup.SystemMeterLabel, systemInput, preferences.AudioMode != SystemAudioMode.Off);
            UpdateMeter(setup.MicMeter, setup.MicMeterLabel, micInput, preferences.MicrophoneEnabled);
        }
        var current = session;
        if (current is null) return;
        if (livePreview?.Mode == CaptureMode.Window) UpdateCaptureOutline();
        if (recordingTrial && current.State == RecordingState.Recording && current.Elapsed >= TimeSpan.FromSeconds(5))
            current.Stop();
        UpdateLiveStatus();
        if (++tick % 11 != 0 || current.State is not (RecordingState.Recording or RecordingState.Paused)) return;
        CheckAudio(systemInput, L.Text("System audio"));
        CheckAudio(micInput, L.Text("Microphone"));
    }

    private void CheckAudio(IAudioInput? input, string path)
    {
        if (input is null || input.IsAvailable() || !interrupted.Add(input)) return;
        var message = L.Format("{0} was interrupted: {1} is unavailable. Video is still recording.", path, input.Name);
        interruptionMessage = interruptionMessage is null ? message : interruptionMessage + "\n" + message;
        UpdateLiveStatus();
    }

    private static void UpdateMeter(ProgressBar meter, TextBlock label, IAudioInput? input, bool enabled)
    {
        var level = enabled ? input?.Level ?? 0 : 0;
        meter.Value = level;
        meter.IsVisible = enabled && level >= 0.02;
        label.Text = !enabled ? L.Text("Off") : input is null ? L.Text("Not connected") : meter.IsVisible ? L.Text("Signal detected") : L.Text("No signal");
    }

    private void UpdateControls()
    {
        updatingModes = true;
        setup.DisplayMode.IsChecked = preferences.CaptureMode == CaptureMode.Display;
        setup.WindowMode.IsChecked = preferences.CaptureMode == CaptureMode.Window;
        setup.RegionMode.IsChecked = preferences.CaptureMode == CaptureMode.Region;
        updatingModes = false;
        setup.Displays.IsVisible = preferences.CaptureMode != CaptureMode.Window;
        setup.Windows.IsVisible = preferences.CaptureMode == CaptureMode.Window;
        setup.SelectedWindowLabel.IsVisible = setup.Windows.IsVisible && setup.Windows.SelectedItem is WindowTarget;
        setup.SelectedWindowLabel.Text = setup.Windows.SelectedItem is WindowTarget selectedWindow
            ? L.Format("Selected: {0}", selectedWindow.Title) : null;
        ToolTip.SetTip(setup.SelectedWindowLabel, setup.SelectedWindowLabel.Text);
        UpdateCaptureOutline();
        setup.RegionPanel.IsVisible = preferences.CaptureMode == CaptureMode.Region;
        var region = setup.Displays.SelectedItem is DisplayTarget display ? RegionFor(display) : null;
        var dimensions = region is not null ? $"{region.Width & ~1} × {region.Height & ~1}" : L.Text("No region selected");
        setup.RegionSize.Text = dimensions;
        setup.RegionButton.Content = L.Text("Adjust region");
        setup.PlaybackDevices.IsVisible = preferences.AudioMode == SystemAudioMode.All;
        setup.Applications.IsVisible = preferences.AudioMode == SystemAudioMode.Application;
        setup.MicrophoneDevices.IsVisible = preferences.MicrophoneEnabled;
        TrialButton.IsEnabled = RecordButton.IsEnabled = backend is not null && !updating;
        setup.ConfirmButton.Content = setupTrial == true ? L.Text("Start test") : L.Text("Record");
        setup.ConfirmButton.IsEnabled = !refreshingTargets && (preferences.CaptureMode == CaptureMode.Window
            ? setup.Windows.SelectedItem is WindowTarget : setup.Displays.SelectedItem is DisplayTarget);
        setup.RegionButton.IsEnabled = !refreshingTargets;
        var picture = preferences.CaptureMode switch
        {
            CaptureMode.Window => (setup.Windows.SelectedItem as WindowTarget)?.Title ?? L.Text("No window selected"),
            CaptureMode.Region => region is not null ? L.Format("Region {0}", dimensions) : L.Text("No region selected"),
            _ => (setup.Displays.SelectedItem as DisplayTarget)?.Label ?? L.Text("No display selected")
        };
        setup.PictureChoice.Text = preferences.CaptureMode switch
        {
            CaptureMode.Window => picture,
            CaptureMode.Region => region is not null ? dimensions : L.Text("No region selected"),
            _ => L.Text("Screen")
        };
        ToolTip.SetTip(setup.PictureButton, picture);
        var playback = preferences.AudioMode switch
        {
            SystemAudioMode.Off => L.Text("Off"),
            SystemAudioMode.Application => (setup.Applications.SelectedItem as ApplicationTarget)?.Name ?? L.Text("No app selected"),
            _ => L.Text("All audio")
        };
        setup.AudioChoice.Text = playback;
        ToolTip.SetTip(setup.AudioButton, playback);
        setup.MicChoice.Text = preferences.MicrophoneEnabled ? L.Text("On") : L.Text("Off");
        ReadyPicture.Text = L.Format("Picture: {0}", picture);
        ReadySound.Text = L.Format("Audio: {0} · Mic: {1}", playback, setup.MicChoice.Text);
    }

    private void UpdateLiveStatus()
    {
        var state = session?.State ?? RecordingState.Starting;
        var elapsed = session?.Elapsed ?? TimeSpan.Zero;
        var status = state switch
        {
            RecordingState.Finishing => L.Text("Saving"),
            _ when stopRequested => L.Text("Stopping"),
            RecordingState.Paused => L.Text("Paused"),
            RecordingState.Recording when recordingTrial => L.Text("Testing"),
            RecordingState.Recording => L.Text("Recording"),
            _ => L.Text("Starting")
        };
        var formatted = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        var stopKeys = shortcuts?.Registered.FirstOrDefault(item => item.Label == ShortcutBindings.Label(ShortcutAction.Stop))?.Keys;
        var hint = state switch
        {
            RecordingState.Starting when !stopRequested => L.Text("Waiting for video and audio"),
            RecordingState.Finishing => L.Text("Saving the MP4…"),
            _ when stopRequested => L.Text("Finishing capture…"),
            _ when recordingTrial => L.Text("Saves automatically after 5 seconds"),
            _ => stopKeys is null ? L.Text("Stop and save video") : $"{L.Text("Stop and save video")} · {stopKeys}"
        };
        bool canPause = !stopRequested && !recordingTrial && state is (RecordingState.Recording or RecordingState.Paused);
        string stopLabel = state == RecordingState.Starting ? L.Text("Cancel") : recordingTrial ? L.Text("End test") : L.Text("Stop recording");
        bool canStop = preparing && !stopRequested && state != RecordingState.Finishing;
        bool recording = preparing && !stopRequested && state == RecordingState.Recording;
        bool paused = preparing && !stopRequested && state == RecordingState.Paused;
        controls?.UpdateStatus(status, recordingTrial ? L.Format("{0:00} / 05 s", Math.Clamp((int)elapsed.TotalSeconds, 0, 5)) : formatted,
            recording, recordingTrial, paused,
            canPause, stopLabel, canStop, hint, interruptionMessage);
        if (tray is not null)
        {
            var stateIcon = paused ? PausedTrayIcon.Value : recording ? RecordingTrayIcon.Value : Icon;
            if (tray.Icon != stateIcon) tray.Icon = stateIcon;
            var label = preparing ? $"FreeTape · {status} {formatted}" : "FreeTape";
            if (tray.ToolTipText != label) tray.ToolTipText = label;
            trayStatus!.Header = interruptionMessage is not null && preparing ? $"{status} {formatted} · {L.Text("Audio lost")}" : label;
            trayPause!.Header = state == RecordingState.Paused ? L.Text("Resume") : L.Text("Pause");
            trayPause.IsEnabled = canPause;
            trayStop!.Header = stopLabel;
            trayStop.IsEnabled = canStop;
        }
    }

    private void ShowMain()
    {
        if (preparing)
        {
            controls?.Activate();
            return;
        }
        if (regionPicker is { } picker)
        {
            picker.Activate();
            return;
        }
        if (setupTrial is not null)
        {
            ShowSetup();
            return;
        }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void SetNotice(string text, string? target = null, string? action = null, bool showFolder = false)
    {
        Notice.Text = text;
        if (setupTrial is not null) setup.ShowNotice(text);
        noticeTarget = target;
        NoticeAction.IsVisible = target is not null;
        NoticeAction.Content = action;
        NoticeFolder.IsVisible = showFolder && target is not null;
        NoticePanel.IsVisible = true;
    }

    private void ClearNotice()
    {
        NoticePanel.IsVisible = false;
        setup.ShowNotice(null);
        Notice.Text = null;
        noticeTarget = null;
    }

    private void OpenNoticeTarget(object? sender, RoutedEventArgs args)
    {
        if (noticeTarget is not null) OpenLocal(noticeTarget);
    }

    private void OpenNoticeFolder(object? sender, RoutedEventArgs args)
    {
        if (noticeTarget is not null && Path.GetDirectoryName(noticeTarget) is { } folder) OpenLocal(folder);
    }

    private void RevealNotice() => Dispatcher.UIThread.Post(() =>
    {
        if (NoticePanel.IsVisible) NoticePanel.BringIntoView();
    }, DispatcherPriority.Loaded);

    private void OpenLocal(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error) { SetNotice(L.Format("Could not open the file or folder. {0}", error.Message)); }
    }

    private void SavePreferences()
    {
        try { preferences.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SetNotice(L.Format("Could not save settings. {0}", error.Message)); }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!preparing) return;
        args.Cancel = true;
        quitWhenFinished = true;
        StopActiveRecording();
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        closed = true;
        timer.Stop();
        setupTrial = null;
        regionPicker?.Close();
        setup.ClosePermanently();
        audioCancellation?.Cancel();
        audioCancellation?.Dispose();
        systemInput?.Dispose();
        micInput?.Dispose();
        windowOutline?.Dispose();
        shortcuts?.Dispose();
        tray?.Dispose();
    }
}
