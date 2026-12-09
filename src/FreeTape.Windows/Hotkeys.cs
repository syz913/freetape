using System.Runtime.InteropServices;

namespace FreeTape.Windows;

internal sealed class Hotkeys : IRecordingShortcuts
{
    private const uint SubclassId = 1;
    private const uint HotkeyMessage = 0x0312;
    private const uint Modifiers = 0x4006; // Ctrl + Shift and no key-repeat.
    private const int PauseId = 1;
    private const int StopId = 2;
    private readonly nint window;
    private readonly SubclassCallback callback;
    private readonly Action pauseOrResume;
    private readonly Action stop;
    private readonly bool pauseRegistered;
    private readonly bool stopRegistered;

    public Hotkeys(nint window, Action pauseOrResume, Action stop)
    {
        this.window = window;
        this.pauseOrResume = pauseOrResume;
        this.stop = stop;
        callback = ProcessMessage;
        List<RecordingShortcut> registered = [];
        if (SetWindowSubclass(window, callback, SubclassId, 0))
        {
            pauseRegistered = RegisterHotKey(window, PauseId, Modifiers, 0x78); // F9
            stopRegistered = RegisterHotKey(window, StopId, Modifiers, 0x79);   // F10
            if (pauseRegistered) registered.Add(new("暂停 / 继续", "Ctrl + Shift + F9"));
            if (stopRegistered) registered.Add(new("停止录制", "Ctrl + Shift + F10"));
        }
        Registered = registered;
    }

    public IReadOnlyList<RecordingShortcut> Registered { get; }

    private nint ProcessMessage(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == HotkeyMessage)
        {
            if (wParam == PauseId) pauseOrResume();
            if (wParam == StopId) stop();
            return 0;
        }
        return DefSubclassProc(handle, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (pauseRegistered) UnregisterHotKey(window, PauseId);
        if (stopRegistered) UnregisterHotKey(window, StopId);
        RemoveWindowSubclass(window, callback, SubclassId);
    }

    private delegate nint SubclassCallback(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassCallback callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint window, SubclassCallback callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
