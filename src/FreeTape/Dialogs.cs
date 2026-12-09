using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace FreeTape;

internal sealed class SettingsWindow : Window
{
    public SettingsWindow(Appearance current, IReadOnlyList<RecordingShortcut> shortcuts, Action<Appearance> choose)
    {
        Title = "FreeTape 设置";
        Width = 382;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var options = new ComboBox
        {
            ItemsSource = new[] { "跟随系统", "浅色", "深色" },
            SelectedIndex = (int)current,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 7)
        };
        options.SelectionChanged += (_, _) => { if (options.SelectedIndex >= 0) choose((Appearance)options.SelectedIndex); };
        StackPanel body = new() { Margin = new Thickness(22, 18, 22, 22), Spacing = 9 };
        body.Children.Add(new TextBlock { Text = "外观", Classes = { "section" } });
        body.Children.Add(options);
        body.Children.Add(new TextBlock { Text = "全局快捷键", Classes = { "section" } });
        foreach (var shortcut in shortcuts)
        {
            var name = new TextBlock { Text = shortcut.Label };
            var keys = new TextBlock { Text = shortcut.Keys, Classes = { "secondary" }, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(keys, 1);
            body.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { name, keys } });
        }
        if (shortcuts.Count < 2)
            body.Children.Add(new TextBlock { Text = "部分全局快捷键不可用。可从系统托盘操作。", TextWrapping = TextWrapping.Wrap, Classes = { "secondary" } });
        var done = new Button { Content = "完成", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        done.Click += (_, _) => Close();
        body.Children.Add(done);
        Content = body;
        KeyDown += (_, args) => { if (args.Key == Key.Escape) Close(); };
    }
}

internal enum TrialAction { Close, Retry, Record }

internal sealed class TrialWindow : Window
{
    private readonly TextBlock report = new() { TextWrapping = TextWrapping.Wrap };

    public TrialWindow(string file, string? warning)
    {
        Title = "FreeTape 试录";
        Width = 444;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var play = new Button { Content = "▷  播放试录", Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var folder = new Button { Content = "打开文件夹", Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var retry = new Button { Content = "重新试录…", Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var record = new Button { Content = "设置正式录制…", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetColumn(folder, 1);
        Grid.SetColumn(record, 1);
        play.Click += (_, _) => Open(file);
        folder.Click += (_, _) => Open(Path.GetDirectoryName(file)!);
        retry.Click += (_, _) => Close(TrialAction.Retry);
        record.Click += (_, _) => Close(TrialAction.Record);
        report.Text = warning;
        report.IsVisible = warning is not null;
        Content = new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 11,
            Children =
            {
                new TextBlock { Text = "试录已保存", FontSize = 22, FontWeight = FontWeight.SemiBold },
                new SelectableTextBlock { Text = file, Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap },
                new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Children = { play, folder } },
                report,
                new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Children = { retry, record } }
            }
        };
        KeyDown += (_, args) => { if (args.Key == Key.Escape) Close(TrialAction.Close); };
    }

    private void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error)
        {
            report.Text = $"无法打开文件或文件夹。{error.Message}";
            report.IsVisible = true;
        }
    }
}

internal sealed class AudioWarningWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(7) };

    public AudioWarningWindow(string message)
    {
        Title = "FreeTape · 音频中断";
        Width = 352;
        SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        Topmost = true;
        var dismiss = new Button { Content = "关闭", Classes = { "link" }, HorizontalAlignment = HorizontalAlignment.Right };
        dismiss.Click += (_, _) => Close();
        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#7198ED")),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(15, 12),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "音频中断", FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    dismiss
                }
            }
        };
        Opened += (_, _) =>
        {
            if (Screens.Primary is { } screen)
            {
                var bounds = screen.WorkingArea;
                Position = new PixelPoint(bounds.Right - (int)((Width + 16) * screen.Scaling),
                    bounds.Bottom - (int)((Bounds.Height + 16) * screen.Scaling));
            }
            timer.Start();
        };
        timer.Tick += (_, _) => Close();
        Closed += (_, _) => timer.Stop();
    }
}
