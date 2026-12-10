using System.Text.Json;
using System.Text.Json.Serialization;

namespace FreeTape;

internal enum Appearance { System, Light, Dark }

internal sealed class Preferences
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetEnvironmentVariable("FREETAPE_SETTINGS_DIR") is { } directory && Path.IsPathFullyQualified(directory)
            ? directory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreeTape"),
        "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public CaptureMode CaptureMode { get; set; }
    public string? DisplayName { get; set; }
    public string? WindowTitle { get; set; }
    public string? WindowProcess { get; set; }
    public CaptureRegion? Region { get; set; }
    public SystemAudioMode AudioMode { get; set; } = SystemAudioMode.All;
    public string? PlaybackId { get; set; }
    public string? ApplicationName { get; set; }
    public string? ApplicationWindowTitle { get; set; }
    public bool MicrophoneEnabled { get; set; }
    public string? MicrophoneId { get; set; }
    internal static string DefaultSaveDirectory => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Movies", "FreeTape")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "FreeTape");

    public string SaveDirectory { get; set; } = DefaultSaveDirectory;
    public Appearance Appearance { get; set; }
    public UiLanguage Language { get; set; } = UiLanguage.English;
    public ShortcutBindings Shortcuts { get; set; } = new();

    public static Preferences Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath), JsonOptions) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var pending = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(pending, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(pending)) File.Delete(pending);
        }
    }
}
