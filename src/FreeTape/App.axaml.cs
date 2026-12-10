using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace FreeTape;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Preferences.Load();
            L.Configure(settings.Language);
            ApplyAppearance(settings.Appearance);
            ICaptureBackend? backend = null;
#if WINDOWS_CAPTURE
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                backend = new Windows.WindowsCaptureBackend();
#endif
#if MACOS_CAPTURE
            if (MacOS.MacCaptureBackend.IsAvailable)
                backend = new MacOS.MacCaptureBackend();
#endif
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = new MainWindow(settings, backend);
        }
        base.OnFrameworkInitializationCompleted();
    }

    internal void ReloadLanguage(MainWindow previous, Preferences settings, ICaptureBackend? backend)
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop || desktop.MainWindow != previous) return;
        L.Configure(settings.Language);
        var next = new MainWindow(settings, backend);
        next.RestorePlacement(previous);
        // Reassign first so closing the old shell does not stop the desktop lifetime.
        desktop.MainWindow = next;
        previous.Close();
        next.Show();
        next.Activate();
        _ = next.ShowSettingsAsync();
    }

    internal void ApplyAppearance(Appearance appearance) => RequestedThemeVariant = appearance switch
    {
        Appearance.Light => ThemeVariant.Light,
        Appearance.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };
}
