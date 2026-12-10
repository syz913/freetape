using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace FreeTape;

internal sealed class SettingsWindow : Window
{
    public SettingsWindow(Preferences settings, IRecordingShortcuts? shortcuts, Action save, Func<UiLanguage, string?> saveLanguage)
    {
        Title = L.Text("FreeTape settings");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (Screens.Primary is { } screen) MaxHeight = screen.WorkingArea.Height / screen.Scaling - 56;
        var appearance = new ComboBox
        {
            ItemsSource = new[] { L.Text("Follow system"), L.Text("Light"), L.Text("Dark") },
            SelectedIndex = (int)settings.Appearance,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        appearance.SelectionChanged += (_, _) =>
        {
            if (appearance.SelectedIndex < 0) return;
            settings.Appearance = (Appearance)appearance.SelectedIndex;
            (Application.Current as App)?.ApplyAppearance(settings.Appearance);
            save();
        };
        var language = new ComboBox
        {
            ItemsSource = new[] { L.Text("Follow system"), "简体中文", "English" },
            SelectedIndex = (int)settings.Language,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var languageError = new TextBlock { Classes = { "secondary" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedIndex < 0 || language.SelectedIndex == (int)settings.Language) return;
            var error = saveLanguage((UiLanguage)language.SelectedIndex);
            if (error is null) Close(true);
            else
            {
                languageError.Text = error;
                languageError.IsVisible = true;
                language.SelectedIndex = (int)settings.Language;
            }
        };
        AutomationProperties.SetName(language, L.Text("Language"));
        AutomationProperties.SetName(appearance, L.Text("Appearance"));
        var done = new Button { Content = L.Text("Done"), Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Right };
        done.Click += (_, _) => Close();
        var body = new StackPanel { Margin = new Thickness(20), Spacing = 9 };
        body.Children.Add(new TextBlock { Text = L.Text("Appearance"), Classes = { "section" } });
        body.Children.Add(appearance);
        body.Children.Add(new TextBlock { Text = L.Text("Language"), Classes = { "section" } });
        body.Children.Add(language);
        body.Children.Add(languageError);
        var separator = new Separator { Margin = new Thickness(0, 6) };
        body.Children.Add(separator);
        body.Children.Add(new ShortcutEditor(settings.Shortcuts ?? new(), shortcuts, bindings =>
        {
            settings.Shortcuts = bindings;
            save();
        }));
        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }, done }
        };
        done.Margin = new Thickness(20, 0, 20, 16);
        Grid.SetRow(done, 1);
        KeyDown += (_, args) => { if (args.Key == Key.Escape && !args.Handled) Close(); };
    }
}

internal enum TrialAction { Close, Retry, Record }

internal sealed class TrialWindow : Window
{
    private readonly TextBlock report = new() { TextWrapping = TextWrapping.Wrap };

    public TrialWindow(string file, string? warning)
    {
        Title = L.Text("FreeTape test clip");
        Width = 444;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var playIcon = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M 2,0 L 12,6 L 2,12 Z"), Width = 12, Height = 12,
            Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center
        };
        playIcon.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, new DynamicResourceExtension("AccentBrush"));
        var play = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
                Children = { playIcon, new TextBlock { Text = L.Text("Play test clip") } } },
            Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(play, L.Text("Play test clip"));
        var folder = new Button { Content = L.Text("Open folder"), Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var retry = new Button { Content = L.Text("Test again…"), Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var record = new Button { Content = L.Text("Set up recording…"), Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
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
                new TextBlock { Text = L.Text("Test clip saved"), FontSize = 22, FontWeight = FontWeight.SemiBold },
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
            report.Text = L.Format("Could not open the file or folder. {0}", error.Message);
            report.IsVisible = true;
        }
    }
}
