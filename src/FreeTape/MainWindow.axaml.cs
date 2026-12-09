using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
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
    private TrayIcon? tray;
    private NativeMenuItem? trayStatus;
    private NativeMenuItem? trayPause;
    private NativeMenuItem? trayStop;
    private Window? audioWarning;
    private string? audioProblem;
    private string? interruptionMessage;
    private string? noticeTarget;
    private bool initialized;
    private bool updating = true;
    private bool recordingTrial;
    private bool preparing;
    private bool trialDialogOpen;
    private bool quitWhenFinished;
    private int tick;

    public MainWindow() : this(new Preferences(), null) { }

    internal MainWindow(Preferences preferences, ICaptureBackend? backend)
    {
        this.preferences = preferences;
        this.backend = backend;
        InitializeComponent();
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        timer.Tick += OnTick;
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        if (initialized) return;
        initialized = true;
        UpdateSavePath();
        if (backend is null)
        {
            updating = false;
            SetNotice("当前版本的录制功能需要 Windows 11 x64。");
            UpdateControls();
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle != 0)
        {
            shortcuts = backend.RegisterShortcuts(handle, () => Dispatcher.UIThread.Post(TogglePause),
                () => Dispatcher.UIThread.Post(StopActiveRecording));
        }
        try { SetUpTray(); }
        catch (Exception error) { SetNotice($"无法打开系统托盘。{error.Message}"); }
        try
        {
            var displays = backend.GetDisplays();
            Displays.ItemsSource = displays;
            Displays.SelectedItem = displays.FirstOrDefault(display => display.DeviceName == preferences.DisplayName)
                ?? displays.FirstOrDefault(display => display.IsPrimary) ?? displays.FirstOrDefault();
            if (Displays.SelectedItem is DisplayTarget selected)
            {
                if (preferences.DisplayName is not null && selected.DeviceName != preferences.DisplayName)
                    preferences.Region = null;
                preferences.DisplayName = selected.DeviceName;
            }
            ReloadWindows();
            ReloadApplications();
            LoadAudioDevices(PlaybackDevices, AudioDirection.Playback, preferences.PlaybackId);
            LoadAudioDevices(MicrophoneDevices, AudioDirection.Microphone, preferences.MicrophoneId);
        }
        catch (Exception error)
        {
            SetNotice($"无法读取部分设备。{error.Message}");
        }
        AudioModes.SelectedIndex = (int)preferences.AudioMode;
        MicrophoneToggle.IsChecked = preferences.MicrophoneEnabled;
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
        menu.Items.Add(MenuItem("打开 FreeTape", ShowMain));
        trayPause = MenuItem("暂停", TogglePause);
        trayStop = MenuItem("停止录制", StopActiveRecording);
        menu.Items.Add(trayPause);
        menu.Items.Add(trayStop);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("退出", () =>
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

    private static NativeMenuItem MenuItem(string label, Action action)
    {
        var item = new NativeMenuItem { Header = label };
        item.Click += (_, _) => action();
        return item;
    }

    private void ReloadWindows()
    {
        var old = Windows.SelectedItem as WindowTarget;
        var windows = backend!.GetWindows();
        Windows.ItemsSource = windows;
        Windows.SelectedItem = (old is null ? null : windows.FirstOrDefault(item => item.Handle == old.Handle && item.ProcessId == old.ProcessId))
            ?? windows.FirstOrDefault(item => item.ProcessName == preferences.WindowProcess && item.Title == preferences.WindowTitle);
    }

    private void ReloadApplications()
    {
        var old = Applications.SelectedItem as ApplicationTarget;
        var targets = backend!.GetApplications(backend.GetWindows());
        Applications.ItemsSource = targets;
        var match = targets.Where(item => item.ProcessName == preferences.ApplicationName).ToArray();
        Applications.SelectedItem = (old is null ? null : targets.FirstOrDefault(item => item.ProcessId == old.ProcessId && item.ProcessName == old.ProcessName))
            ?? match.FirstOrDefault(item => item.WindowTitle == preferences.ApplicationWindowTitle)
            ?? (match.Length == 1 ? match[0] : null);
    }

    private void LoadAudioDevices(ComboBox control, AudioDirection direction, string? selected)
    {
        var list = backend!.GetAudioDevices(direction);
        control.ItemsSource = list;
        control.SelectedItem = list.FirstOrDefault(item => item.Id == selected);
    }

    private void SelectDisplayMode(object? sender, RoutedEventArgs args) => SelectMode(CaptureMode.Display);
    private void SelectWindowMode(object? sender, RoutedEventArgs args) => SelectMode(CaptureMode.Window);
    private void SelectRegionMode(object? sender, RoutedEventArgs args) => SelectMode(CaptureMode.Region);

    private void SelectMode(CaptureMode mode)
    {
        preferences.CaptureMode = mode;
        SavePreferences();
        UpdateControls();
    }

    private void DisplayChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || Displays.SelectedItem is not DisplayTarget selected) return;
        if (selected.DeviceName != preferences.DisplayName) preferences.Region = null;
        preferences.DisplayName = selected.DeviceName;
        SavePreferences();
        UpdateControls();
    }

    private void WindowChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || Windows.SelectedItem is not WindowTarget selected) return;
        preferences.WindowTitle = selected.Title;
        preferences.WindowProcess = selected.ProcessName;
        SavePreferences();
        UpdateControls();
    }

    private void RefreshWindows(object? sender, EventArgs args)
    {
        if (updating || backend is null) return;
        updating = true;
        try { ReloadWindows(); }
        finally { updating = false; }
        UpdateControls();
    }

    private void RefreshApplications(object? sender, EventArgs args)
    {
        if (updating || backend is null) return;
        var pid = (Applications.SelectedItem as ApplicationTarget)?.ProcessId;
        updating = true;
        try { ReloadApplications(); }
        finally { updating = false; }
        if (pid != (Applications.SelectedItem as ApplicationTarget)?.ProcessId || systemInput?.IsAvailable() != true)
            RefreshAudio();
    }

    private void RefreshPlaybackDevices(object? sender, EventArgs args) =>
        RefreshDevices(PlaybackDevices, AudioDirection.Playback, preferences.PlaybackId, systemInput);

    private void RefreshMicrophoneDevices(object? sender, EventArgs args) =>
        RefreshDevices(MicrophoneDevices, AudioDirection.Microphone, preferences.MicrophoneId, micInput);

    private void RefreshDevices(ComboBox control, AudioDirection direction, string? id, IAudioInput? current)
    {
        if (updating || backend is null) return;
        updating = true;
        try { LoadAudioDevices(control, direction, id); }
        catch (Exception error) { SetNotice($"无法更新音频设备。{error.Message}"); }
        finally { updating = false; }
        if (current?.IsAvailable() != true || id is null) RefreshAudio();
    }

    private async void SelectRegion(object? sender, RoutedEventArgs args)
    {
        if (backend is null || Displays.SelectedItem is not DisplayTarget display) return;
        var screen = Screens.All.FirstOrDefault(item => item.Bounds.X == display.X && item.Bounds.Y == display.Y);
        if (screen is null)
        {
            SetNotice("显示器已变更，请重新打开 FreeTape 后选择。");
            return;
        }
        var picker = new RegionPicker(display, screen.Scaling, preferences.Region);
        var selected = await picker.ShowDialog<CaptureRegion?>(this);
        if (selected is not null)
        {
            preferences.Region = selected;
            SavePreferences();
            UpdateControls();
        }
    }

    private void AudioModeChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || AudioModes.SelectedIndex < 0) return;
        preferences.AudioMode = (SystemAudioMode)AudioModes.SelectedIndex;
        SavePreferences();
        RefreshAudio();
    }

    private void PlaybackChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || PlaybackDevices.SelectedItem is not AudioDevice selected) return;
        preferences.PlaybackId = selected.Id;
        SavePreferences();
        RefreshAudio();
    }

    private void ApplicationChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || Applications.SelectedItem is not ApplicationTarget selected) return;
        preferences.ApplicationName = selected.ProcessName;
        preferences.ApplicationWindowTitle = selected.WindowTitle;
        SavePreferences();
        RefreshAudio();
    }

    private void MicrophoneChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (updating || MicrophoneDevices.SelectedItem is not AudioDevice selected) return;
        preferences.MicrophoneId = selected.Id;
        SavePreferences();
        RefreshAudio();
    }

    private void MicrophoneToggleChanged(object? sender, RoutedEventArgs args)
    {
        if (updating) return;
        preferences.MicrophoneEnabled = MicrophoneToggle.IsChecked == true;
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
            if (preferences.AudioMode == SystemAudioMode.All && PlaybackDevices.SelectedItem is AudioDevice playback)
                system = backend.OpenAudioDevice(AudioDirection.Playback, playback);
            else if (preferences.AudioMode == SystemAudioMode.Application && Applications.SelectedItem is ApplicationTarget target)
                system = await backend.OpenApplicationAudioAsync(target, cancellationToken);
            else if (preferences.AudioMode != SystemAudioMode.Off)
                audioProblem = preferences.AudioMode == SystemAudioMode.Application ? "请选择正在运行的音频应用。" : "请选择可用的播放设备。";

            cancellationToken.ThrowIfCancellationRequested();
            if (preferences.MicrophoneEnabled && MicrophoneDevices.SelectedItem is AudioDevice microphoneDevice)
                microphone = backend.OpenAudioDevice(AudioDirection.Microphone, microphoneDevice);
            else if (preferences.MicrophoneEnabled)
                audioProblem = "请选择可用的麦克风。";

            systemInput = system;
            micInput = microphone;
            system = microphone = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cancellationToken.IsCancellationRequested)
                audioProblem = $"无法开启选定的音频来源。{error.Message}";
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
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择 FreeTape 保存目录",
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(preferences.SaveDirectory)
        });
        var chosen = result.FirstOrDefault()?.TryGetLocalPath();
        if (chosen is null) return;
        preferences.SaveDirectory = chosen;
        SavePath.Text = chosen;
        ToolTip.SetTip(SavePath, chosen);
        SavePreferences();
    }

    private void UpdateSavePath()
    {
        var defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "FreeTape");
        SavePath.Text = preferences.SaveDirectory == defaultFolder ? @"视频\FreeTape" : preferences.SaveDirectory;
        ToolTip.SetTip(SavePath, preferences.SaveDirectory);
    }

    private void OpenSaveDirectory(object? sender, RoutedEventArgs args)
    {
        try
        {
            Directory.CreateDirectory(preferences.SaveDirectory);
            OpenLocal(preferences.SaveDirectory);
        }
        catch (Exception error) { SetNotice(error.Message); }
    }

    private async void OpenSettings(object? sender, RoutedEventArgs args)
    {
        var window = new SettingsWindow(preferences.Appearance, shortcuts?.Registered ?? [], appearance =>
        {
            preferences.Appearance = appearance;
            (Application.Current as App)?.ApplyAppearance(appearance);
            SavePreferences();
        });
        await window.ShowDialog(this);
    }

    private async void StartTrial(object? sender, RoutedEventArgs args) => await BeginRecordingAsync(trial: true);
    private async void StartRecording(object? sender, RoutedEventArgs args) => await BeginRecordingAsync(trial: false);
    private void PauseOrResume(object? sender, RoutedEventArgs args) => TogglePause();
    private void StopRecording(object? sender, RoutedEventArgs args) => StopActiveRecording();

    private async Task BeginRecordingAsync(bool trial)
    {
        if (backend is null || session is not null || preparing || trialDialogOpen) return;
        preparing = true;
        recordingTrial = trial;
        interruptionMessage = null;
        interrupted.Clear();
        ClearNotice();
        UpdateControls();
        string? path = null;
        string? trialFolder = null;
        var windowHandle = TryGetPlatformHandle()?.Handle ?? 0;
        try
        {
            await pendingAudio;
            List<IAudioInput> inputs = [];
            if (preferences.AudioMode != SystemAudioMode.Off)
            {
                if (systemInput?.IsAvailable() != true) throw new InvalidOperationException(audioProblem ?? "系统声音不可用，请重新选择来源。");
                inputs.Add(systemInput);
            }
            if (preferences.MicrophoneEnabled)
            {
                if (micInput?.IsAvailable() != true) throw new InvalidOperationException(audioProblem ?? "麦克风不可用，请重新选择。");
                inputs.Add(micInput);
            }
            if (trial) trialFolder = Path.Combine(Path.GetTempPath(), "FreeTape", Guid.NewGuid().ToString("N"));
            var folder = trialFolder ?? preferences.SaveDirectory;
            var plannedPath = Path.Combine(folder, $"FreeTape-{DateTime.Now:yyyy-MM-dd-HH-mm-ss-fff}.mp4");
            var request = new RecordingRequest(preferences.CaptureMode, Displays.SelectedItem as DisplayTarget,
                Windows.SelectedItem as WindowTarget, preferences.Region, inputs, plannedPath);
            if (windowHandle != 0) backend.SetWindowCaptureExcluded(windowHandle, true);
            if (tray is not null) Hide();
            session = backend.Record(request);
            try { await session.Started; }
            catch { /* Completion carries the recording error and any recovery path. */ }
            if (quitWhenFinished) StopActiveRecording();
            path = await session.Completion;
        }
        catch (Exception error)
        {
            var recovery = error is RecordingException record && Directory.Exists(record.WorkingDirectory) ? record.WorkingDirectory : null;
            SetNotice(error.Message, recovery, "打开临时文件夹");
            if (recovery is not null) trialFolder = null; // Retain the raw recording for recovery.
        }
        finally
        {
            if (windowHandle != 0) backend.SetWindowCaptureExcluded(windowHandle, false);
            session = null;
            preparing = false;
            audioWarning?.Close();
            audioWarning = null;
            UpdateControls();
        }

        if (quitWhenFinished)
        {
            RemoveTrialFolder(trialFolder);
            Close();
            return;
        }
        ShowMain();
        if (!trial || path is null)
        {
            if (path is not null)
                SetNotice(interruptionMessage is null ? "录制已保存。" : $"录制已保存。{interruptionMessage}", path, "打开视频");
            RemoveTrialFolder(trialFolder);
            return;
        }

        trialDialogOpen = true;
        TrialAction next;
        try
        {
            var preview = new TrialWindow(path, preferences.SaveDirectory, interruptionMessage);
            next = await preview.ShowDialog<TrialAction>(this);
        }
        finally
        {
            trialDialogOpen = false;
            RemoveTrialFolder(trialFolder);
        }
        if (next == TrialAction.Retry) await BeginRecordingAsync(trial: true);
        if (next == TrialAction.Record) await BeginRecordingAsync(trial: false);
    }

    private void TogglePause()
    {
        if (recordingTrial || session is null) return;
        if (session.State == RecordingState.Recording) session.Pause();
        else if (session.State == RecordingState.Paused) session.Resume();
        UpdateControls();
    }

    private void StopActiveRecording()
    {
        session?.Stop();
        UpdateControls();
    }

    private void OnTick(object? sender, EventArgs args)
    {
        SystemMeter.Value = systemInput?.Level ?? 0;
        MicMeter.Value = micInput?.Level ?? 0;
        var current = session;
        if (current is null) return;
        if (recordingTrial && current.State == RecordingState.Recording && current.Elapsed >= TimeSpan.FromSeconds(5))
            current.Stop();
        UpdateControls();
        if (++tick % 11 != 0 || current.State is not (RecordingState.Recording or RecordingState.Paused)) return;
        CheckAudio(systemInput, "系统声音");
        CheckAudio(micInput, "麦克风");
    }

    private void CheckAudio(IAudioInput? input, string path)
    {
        if (input is null || input.IsAvailable() || !interrupted.Add(input)) return;
        var message = $"{path}中断：{input.Name} 已不可用。画面继续录制。";
        interruptionMessage = interruptionMessage is null ? message : interruptionMessage + "\n" + message;
        SetNotice(interruptionMessage);
        audioWarning?.Close();
        var warning = new AudioWarningWindow(message);
        audioWarning = warning;
        warning.Opened += (_, _) =>
        {
            var handle = warning.TryGetPlatformHandle()?.Handle ?? 0;
            if (handle != 0) backend?.SetWindowCaptureExcluded(handle, true);
        };
        warning.Show();
    }

    private void UpdateControls()
    {
        DisplayMode.IsChecked = preferences.CaptureMode == CaptureMode.Display;
        WindowMode.IsChecked = preferences.CaptureMode == CaptureMode.Window;
        RegionMode.IsChecked = preferences.CaptureMode == CaptureMode.Region;
        Displays.IsVisible = preferences.CaptureMode != CaptureMode.Window;
        Windows.IsVisible = preferences.CaptureMode == CaptureMode.Window;
        RegionPanel.IsVisible = preferences.CaptureMode == CaptureMode.Region;
        var validRegion = Displays.SelectedItem is DisplayTarget display && preferences.Region is { } region && display.Contains(region);
        RegionSize.Text = validRegion ? $"{preferences.Region!.Width & ~1} × {preferences.Region.Height & ~1}" : "未选区域";
        RegionCaption.Text = validRegion ? "已选区域" : "录制区域";
        RegionButton.Content = validRegion ? "重新框选" : "框选区域";
        PlaybackDevices.IsVisible = preferences.AudioMode == SystemAudioMode.All;
        Applications.IsVisible = preferences.AudioMode == SystemAudioMode.Application;
        MicrophoneDevices.IsVisible = preferences.MicrophoneEnabled;
        CaptureOptions.IsEnabled = backend is not null && !preparing;
        CaptureOptions.IsVisible = !preparing;
        IdleActions.IsVisible = !preparing;
        LiveActions.IsVisible = LiveStatus.IsVisible = preparing;
        bool canStart = backend is not null && !preparing && preferences.CaptureMode switch
        {
            CaptureMode.Region => validRegion,
            CaptureMode.Window => Windows.SelectedItem is WindowTarget,
            _ => Displays.SelectedItem is DisplayTarget
        };
        TrialButton.IsEnabled = RecordButton.IsEnabled = canStart;
        var state = session?.State ?? RecordingState.Starting;
        var elapsed = session?.Elapsed ?? TimeSpan.Zero;
        var status = state switch
        {
            RecordingState.Paused => "已暂停",
            RecordingState.Recording when recordingTrial => "正在试录",
            RecordingState.Recording => "录制中",
            RecordingState.Finishing => "正在保存",
            _ => "正在准备录制"
        };
        var formatted = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        RecordingLabel.Text = status;
        ElapsedLabel.Text = formatted;
        PauseButton.Content = state == RecordingState.Paused ? "继续" : "暂停";
        PauseButton.IsEnabled = !recordingTrial && state is RecordingState.Recording or RecordingState.Paused;
        StopButton.IsEnabled = state is RecordingState.Recording or RecordingState.Paused;
        if (tray is not null)
        {
            var label = preparing ? $"FreeTape · {status} {formatted}" : "FreeTape";
            if (tray.ToolTipText != label) tray.ToolTipText = label;
            trayStatus!.Header = interruptionMessage is not null && preparing ? $"{status} {formatted} · 音频中断" : label;
            trayPause!.Header = state == RecordingState.Paused ? "继续" : "暂停";
            trayPause.IsEnabled = PauseButton.IsEnabled;
            trayStop!.IsEnabled = StopButton.IsEnabled;
        }
    }

    private void ShowMain()
    {
        if (!IsVisible) Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void SetNotice(string text, string? target = null, string? action = null)
    {
        Notice.Text = text;
        noticeTarget = target;
        NoticeAction.IsVisible = target is not null;
        NoticeAction.Content = action;
        NoticePanel.IsVisible = true;
    }

    private void ClearNotice()
    {
        NoticePanel.IsVisible = false;
        Notice.Text = null;
        noticeTarget = null;
    }

    private void OpenNoticeTarget(object? sender, RoutedEventArgs args)
    {
        if (noticeTarget is not null) OpenLocal(noticeTarget);
    }

    private void OpenLocal(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error) { SetNotice($"无法打开文件或文件夹。{error.Message}"); }
    }

    private void SavePreferences()
    {
        try { preferences.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SetNotice($"无法保存设置。{error.Message}"); }
    }

    private static void RemoveTrialFolder(string? folder)
    {
        if (folder is null) return;
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!preparing) return;
        args.Cancel = true;
        if (tray is not null) Hide();
        else StopActiveRecording();
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        timer.Stop();
        audioCancellation?.Cancel();
        audioCancellation?.Dispose();
        systemInput?.Dispose();
        micInput?.Dispose();
        shortcuts?.Dispose();
        tray?.Dispose();
    }
}
