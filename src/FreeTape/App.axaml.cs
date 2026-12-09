using Avalonia;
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
            ApplyAppearance(settings.Appearance);
            ICaptureBackend? backend = null;
#if WINDOWS_CAPTURE
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                backend = new Windows.WindowsCaptureBackend();
#endif
            desktop.MainWindow = new MainWindow(settings, backend);
        }
        base.OnFrameworkInitializationCompleted();
    }

    internal void ApplyAppearance(Appearance appearance) => RequestedThemeVariant = appearance switch
    {
        Appearance.Light => ThemeVariant.Light,
        Appearance.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };
}
