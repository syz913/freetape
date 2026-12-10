using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace FreeTape.MacOS;

internal static class MacNative
{
    internal const string Library = "libFreeTapeCapture.dylib";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static T Read<T>(nint value) => JsonSerializer.Deserialize<T>(TakeString(value), Json)
        ?? throw new IOException(L.Text("Could not read macOS capture data."));

    internal static string TakeString(nint value)
    {
        if (value == 0) return "";
        try { return Marshal.PtrToStringUTF8(value) ?? ""; }
        finally { ft_string_free(value); }
    }

    [DllImport(Library, ExactSpelling = true)] internal static extern int ft_screen_permission();
    [DllImport(Library, ExactSpelling = true)] internal static extern nint ft_displays();
    [DllImport(Library, ExactSpelling = true)] internal static extern nint ft_windows(out nint error);
    [DllImport(Library, ExactSpelling = true)] internal static extern nint ft_applications();
    [DllImport(Library, ExactSpelling = true)] internal static extern nint ft_microphones();
    [DllImport(Library, ExactSpelling = true)] private static extern void ft_string_free(nint value);

    [DllImport(Library, ExactSpelling = true)]
    internal static extern AudioHandle ft_audio_create(int kind, int pid, [MarshalAs(UnmanagedType.LPUTF8Str)] string? identifier);
    [DllImport(Library, ExactSpelling = true)] internal static extern int ft_audio_state(AudioHandle audio);
    [DllImport(Library, ExactSpelling = true)] internal static extern double ft_audio_level(AudioHandle audio);
    [DllImport(Library, ExactSpelling = true)] internal static extern nint ft_audio_error(AudioHandle audio);
    [DllImport(Library, ExactSpelling = true)] private static extern void ft_audio_release(nint audio);

    [DllImport(Library, ExactSpelling = true)]
    internal static extern MovieHandle ft_movie_create(int mode, uint display, uint window, int pid, int x, int y,
        int width, int height, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint playback, nint mic);
    [DllImport(Library, ExactSpelling = true)] internal static extern MovieState ft_movie_status(MovieHandle movie);
    [DllImport(Library, ExactSpelling = true)] internal static extern nint ft_movie_error(MovieHandle movie);
    [DllImport(Library, ExactSpelling = true)] internal static extern void ft_movie_pause(MovieHandle movie, int paused);
    [DllImport(Library, ExactSpelling = true)] internal static extern void ft_movie_stop(MovieHandle movie);
    [DllImport(Library, ExactSpelling = true)] private static extern void ft_movie_release(nint movie);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct MovieState
    {
        internal readonly double Seconds;
        internal readonly int State; // Starting, Recording, Paused, Finishing, Saved, Failed
        internal readonly int Started;
        internal readonly int Recoverable;
    }

    internal sealed class AudioHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() { ft_audio_release(handle); return true; }
    }

    internal sealed class MovieHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() { ft_movie_release(handle); return true; }
    }
}
