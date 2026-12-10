using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace FreeTape;

internal sealed class ShortcutEditor : StackPanel
{
    private readonly record struct Row(Button Key, Button Clear);
    private readonly Dictionary<ShortcutAction, Row> rows = [];
    private readonly TextBlock message = new() { Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock guidance = new() { Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
    private ShortcutBindings draft;
    private ShortcutAction? listening;

    public ShortcutEditor(ShortcutBindings bindings, IRecordingShortcuts? shortcuts, Action<ShortcutBindings> saved)
    {
        draft = bindings;
        Spacing = 8;
        Children.Add(new TextBlock { Text = L.Text("Global shortcuts"), Classes = { "section" } });
        if (shortcuts?.CanConfigure != true)
        {
            Children.Add(new TextBlock { Text = L.Text("This platform does not support custom global shortcuts."), Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            var label = L.Text(ShortcutBindings.Label(action));
            var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var key = new Button { Classes = { "quiet" }, MinWidth = 130, HorizontalAlignment = HorizontalAlignment.Stretch };
            var clear = new Button { Content = L.Text("Clear"), Classes = { "link" }, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(key, label);
            AutomationProperties.SetName(clear, L.Format("Clear {0}", label));
            Grid.SetColumn(key, 1);
            Grid.SetColumn(clear, 2);
            rows.Add(action, new Row(key, clear));
            key.Click += (_, _) => { listening = action; UpdateRows(); key.Focus(); };
            key.AddHandler(KeyDownEvent, (_, args) => ReadKey(action, args), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            key.LostFocus += (_, _) => { if (listening == action) { listening = null; UpdateRows(); } };
            clear.Click += (_, _) => { listening = null; SetChord(action, null); UpdateRows(); };
            Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 7, Children = { name, key, clear } });
        }
        guidance.Text = L.Text("Click a shortcut, then press a combination.");
        Children.Add(guidance);
        Children.Add(message);
        var reset = new Button { Content = L.Text("Restore defaults"), Classes = { "quiet" } };
        var apply = new Button { Content = L.Text("Save shortcuts"), Classes = { "primary" } };
        reset.Click += (_, _) => { draft = new(); listening = null; message.Text = null; UpdateRows(); };
        apply.Click += (_, _) =>
        {
            listening = null;
            var error = shortcuts.Apply(draft);
            if (error is null) saved(draft);
            message.Text = error ?? L.Text("Shortcuts saved.");
            UpdateRows();
        };
        Children.Add(new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 5, Children = { reset, apply } });
        var active = shortcuts.Registered.Select(item => item.Label).ToHashSet();
        if (rows.Keys.Any(action => draft.For(action) is not null && !active.Contains(ShortcutBindings.Label(action))))
            message.Text = L.Text("Some shortcuts are unavailable. Choose a different combination.");
        UpdateRows();
    }

    private void ReadKey(ShortcutAction action, KeyEventArgs args)
    {
        if (listening != action) return;
        if (args.Key == Key.Tab) return;
        args.Handled = true;
        if (args.Key == Key.Escape)
        {
            listening = null;
            UpdateRows();
            return;
        }
        if (args.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        var code = args.Key switch
        {
            >= Key.A and <= Key.Z => 'A' + (args.Key - Key.A),
            >= Key.D0 and <= Key.D9 => '0' + (args.Key - Key.D0),
            >= Key.F1 and <= Key.F12 => 0x70 + (args.Key - Key.F1),
            _ => 0
        };
        ShortcutModifiers modifiers = 0;
        if (args.KeyModifiers.HasFlag(KeyModifiers.Control)) modifiers |= ShortcutModifiers.Ctrl;
        if (args.KeyModifiers.HasFlag(KeyModifiers.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (args.KeyModifiers.HasFlag(KeyModifiers.Shift)) modifiers |= ShortcutModifiers.Shift;
        var chord = new ShortcutChord(modifiers, code);
        if (args.KeyModifiers.HasFlag(KeyModifiers.Meta) || !chord.IsValid())
        {
            message.Text = L.Text("Use Ctrl or Alt with a letter or digit, or a modifier with F1–F12.");
            return;
        }
        SetChord(action, chord);
        listening = null;
        message.Text = null;
        UpdateRows();
    }

    private void SetChord(ShortcutAction action, ShortcutChord? chord) => draft = action switch
    {
        ShortcutAction.OpenSetup => draft with { OpenSetup = chord },
        ShortcutAction.PauseResume => draft with { PauseResume = chord },
        _ => draft with { Stop = chord }
    };

    private void UpdateRows()
    {
        guidance.IsVisible = rows.Count != 0;
        foreach (var (action, row) in rows)
        {
            row.Key.Content = listening == action ? L.Text("Press keys…") : draft.For(action)?.ToString() ?? L.Text("Not set");
            row.Clear.IsEnabled = draft.For(action) is not null;
        }
    }
}
