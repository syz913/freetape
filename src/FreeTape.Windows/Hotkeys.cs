using System.Runtime.InteropServices;

namespace FreeTape.Windows;

internal sealed class Hotkeys : IRecordingShortcuts
{
    private const uint SubclassId = 1;
    private const uint HotkeyMessage = 0x0312;
    private readonly nint window;
    private readonly SubclassCallback callback;
    private readonly Action[] actions;
    private readonly bool attached;
    private readonly Dictionary<ShortcutAction, ShortcutChord> active = [];
    private bool disposed;

    public Hotkeys(nint window, Action openSetup, Action pauseOrResume, Action stop, ShortcutBindings bindings)
    {
        this.window = window;
        actions = [openSetup, pauseOrResume, stop];
        callback = ProcessMessage;
        attached = SetWindowSubclass(window, callback, SubclassId, 0);
        if (!attached) return;
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            if (bindings.For(action) is { } chord && chord.IsValid()) Register(action, chord);
        }
    }

    public bool CanConfigure => attached && !disposed;

    public IReadOnlyList<RecordingShortcut> Registered => active.OrderBy(entry => entry.Key)
        .Select(entry => new RecordingShortcut(ShortcutBindings.Label(entry.Key), entry.Value.ToString())).ToArray();

    public string? Apply(ShortcutBindings bindings)
    {
        if (!CanConfigure) return L.Text("Global shortcuts are unavailable. Use the floating controls instead.");
        var requested = Enum.GetValues<ShortcutAction>().Select(action => (Action: action, Chord: bindings.For(action)))
            .Where(entry => entry.Chord is not null).ToDictionary(entry => entry.Action, entry => entry.Chord!);
        if (requested.Values.Any(chord => !chord.IsValid())) return L.Text("One of the shortcuts is not supported.");
        if (requested.Values.Distinct().Count() != requested.Count) return L.Text("Assign a different shortcut to each action.");

        var removed = active.Where(entry => !requested.TryGetValue(entry.Key, out var chord) || chord != entry.Value).ToArray();
        foreach (var (action, _) in removed) Unregister(action);
        List<ShortcutAction> added = [];
        foreach (var (action, chord) in requested)
        {
            if (active.ContainsKey(action)) continue;
            if (Register(action, chord))
            {
                added.Add(action);
                continue;
            }
            foreach (var key in added) Unregister(key);
            var restored = true;
            foreach (var (previousAction, previousChord) in removed)
                restored &= Register(previousAction, previousChord);
            return L.Format("{0} is in use or reserved by the system. ", chord) + (restored ? L.Text("Previous shortcuts were kept.") : L.Text("Some previous shortcuts could not be restored."));
        }
        return null;
    }

    private static int Id(ShortcutAction action) => (int)action + 1;

    private bool Register(ShortcutAction action, ShortcutChord chord)
    {
        uint modifiers = 0x4000; // MOD_NOREPEAT
        if (chord.Modifiers.HasFlag(ShortcutModifiers.Alt)) modifiers |= 1;
        if (chord.Modifiers.HasFlag(ShortcutModifiers.Ctrl)) modifiers |= 2;
        if (chord.Modifiers.HasFlag(ShortcutModifiers.Shift)) modifiers |= 4;
        if (!RegisterHotKey(window, Id(action), modifiers, (uint)chord.KeyCode)) return false;
        active.Add(action, chord);
        return true;
    }

    private void Unregister(ShortcutAction action)
    {
        UnregisterHotKey(window, Id(action));
        active.Remove(action);
    }

    private nint ProcessMessage(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == HotkeyMessage && wParam >= 1 && wParam <= (nuint)actions.Length && active.ContainsKey((ShortcutAction)((int)wParam - 1)))
        {
            actions[(int)wParam - 1]();
            return 0;
        }
        return DefSubclassProc(handle, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var action in active.Keys.ToArray()) Unregister(action);
        if (attached) RemoveWindowSubclass(window, callback, SubclassId);
    }

    private delegate nint SubclassCallback(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassCallback callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint window, SubclassCallback callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
