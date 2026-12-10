using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace FreeTape;

internal enum RegionAction { Confirm, Trial, Record }

internal sealed record RegionSelection(CaptureRegion Region, RegionAction Action);

internal sealed class RegionPicker : Window
{
    [Flags]
    private enum Drag { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, Move = 16, New = 32 }

    private const double InnerResizeBand = 5;
    private const double OuterResizeBand = 8;
    private const double GripSize = 9;
    private const double DragThreshold = 3;
    private readonly Dictionary<Drag, Cursor> cursors = new();
    private static readonly Drag[] GripDirections =
    [
        Drag.Left | Drag.Top, Drag.Right | Drag.Top,
        Drag.Right | Drag.Bottom, Drag.Left | Drag.Bottom
    ];
    private readonly Border[] grips = new Border[GripDirections.Length];
    private readonly DisplayTarget display;
    private readonly PixelRect screenBounds;
    private double scale;
    private readonly Canvas canvas = new() { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    private readonly Canvas overlay = new();
    private readonly Border[] shades = [new(), new(), new(), new()];
    private readonly Border outline = new() { BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(2), IsHitTestVisible = false };
    private readonly TextBlock dimensions = new() { Foreground = Brushes.White };
    private readonly Border sizeTag;
    private readonly Border actionBar;
    private readonly Border toolbar;
    private readonly Button redrawButton;
    private readonly TextBlock guidance = new() { Text = L.Text("Drag to select an area"), Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private Rect region;
    private Rect firstRegion;
    private Point anchor;
    private Drag drag;
    private bool dragging;
    private bool moved;
    private bool redraw;
    private bool fitPending;
    private Drag? currentCursor;
    private RegionSelection? selection;

    public RegionPicker(DisplayTarget display, PixelRect screenBounds, double scale, CaptureRegion? previous, bool trial)
    {
        this.display = display;
        this.screenBounds = screenBounds;
        this.scale = scale;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Title = L.Text("Select recording area");

        var shade = new SolidColorBrush(Color.FromArgb(145, 14, 25, 41));
        foreach (var part in shades)
        {
            part.Background = shade;
            part.IsHitTestVisible = false;
            canvas.Children.Add(part);
        }
        canvas.Children.Add(outline);
        for (var i = 0; i < grips.Length; i++)
        {
            var grip = new Border
            {
                Background = Brushes.White, BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2), IsHitTestVisible = false
            };
            grips[i] = grip;
            canvas.Children.Add(grip);
        }
        sizeTag = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#182634")),
            Padding = new Thickness(9, 4),
            CornerRadius = new CornerRadius(5),
            IsHitTestVisible = false,
            Child = dimensions
        };
        canvas.Children.Add(sizeTag);
        var initial = previous is not null && display.Contains(previous) ? previous : DefaultRegion(display);
        region = new Rect(initial.X / scale, initial.Y / scale, (initial.Width & ~1) / scale, (initial.Height & ~1) / scale);

        redrawButton = PickerButton(L.Text("Redraw selection"), ToggleRedraw);
        var cancel = PickerButton(L.Text("Cancel"), () => Close());
        var testButton = PickerButton(L.Text("Test 5 s"), () => Accept(RegionAction.Trial), primary: trial);
        var recordButton = PickerButton(L.Text("Record"), () => Accept(RegionAction.Record), primary: !trial);
        actionBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#182634")),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                Children =
                {
                    PickerButton(L.Text("Use region"), () => Accept(RegionAction.Confirm)),
                    trial ? recordButton : testButton,
                    trial ? testButton : recordButton
                }
            },
            IsVisible = false
        };
        overlay.Children.Add(actionBar);
        toolbar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#182634")),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    guidance,
                    redrawButton,
                    cancel
                }
            }
        };
        overlay.Children.Add(toolbar);
        Content = new Grid { Children = { canvas, overlay } };
        canvas.PointerPressed += StartDrag;
        canvas.PointerMoved += ContinueDrag;
        canvas.PointerReleased += EndDrag;
        canvas.PointerExited += (_, _) => { if (!dragging) SetCursor(Drag.None); };
        canvas.PointerCaptureLost += (_, _) =>
        {
            if (!dragging) return;
            dragging = false;
            region = firstRegion;
            SetCursor(Drag.None);
            Draw();
        };
        Closed += (_, _) =>
        {
            foreach (var cursor in cursors.Values) cursor.Dispose();
        };
        canvas.SizeChanged += (_, _) => Draw();
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                if (redraw && !dragging) ToggleRedraw();
                else Close();
            }
            else if (!args.Handled && args.Key == Key.Enter && FocusManager?.GetFocusedElement() is not Button)
            {
                args.Handled = true;
                Accept(RegionAction.Confirm);
            }
        };
        Opened += (_, _) => FitToDisplay();
        ScalingChanged += (_, _) =>
        {
            // The macOS selection stays tied to the target display's backing scale.
            if (!OperatingSystem.IsWindows() || fitPending) return;
            fitPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                fitPending = false;
                if (IsVisible) FitToDisplay();
            });
        };
    }

    public Task<RegionSelection?> PickAsync()
    {
        var result = new TaskCompletionSource<RegionSelection?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Closed += (_, _) => result.TrySetResult(selection);
        // Start on the target monitor before resizing, so Windows picks its DPI.
        if (OperatingSystem.IsWindows())
        {
            Width = Height = 1;
            Position = new PixelPoint(screenBounds.X + screenBounds.Width / 2, screenBounds.Y + screenBounds.Height / 2);
            ResizeForCurrentScale();
        }
        else
        {
            Position = screenBounds.Position;
            Width = display.Width / scale;
            Height = display.Height / scale;
        }
        Show();
        return result.Task;
    }

    private void FitToDisplay()
    {
        if (OperatingSystem.IsWindows()) ResizeForCurrentScale();
        Position = screenBounds.Position;
        Draw();
    }

    private void ResizeForCurrentScale()
    {
        var windowScale = RenderScaling;
        if (windowScale != scale)
        {
            // Preserve the same physical crop if the window receives a new DPI.
            var ratio = scale / windowScale;
            region = new Rect(region.X * ratio, region.Y * ratio, region.Width * ratio, region.Height * ratio);
            firstRegion = new Rect(firstRegion.X * ratio, firstRegion.Y * ratio, firstRegion.Width * ratio, firstRegion.Height * ratio);
            anchor = new Point(anchor.X * ratio, anchor.Y * ratio);
            scale = windowScale;
        }
        Width = display.Width / scale;
        Height = display.Height / scale;
    }

    private void StartDrag(object? sender, PointerPressedEventArgs args)
    {
        if (dragging || !args.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed) return;
        anchor = Clamp(args.GetPosition(canvas));
        firstRegion = region;
        drag = HitTestRegion(anchor);
        if (drag == Drag.None) return;
        dragging = true;
        moved = false;
        args.Pointer.Capture(canvas);
        SetCursor(drag);
        args.Handled = true;
    }

    internal static CaptureRegion DefaultRegion(DisplayTarget display)
    {
        int width = Math.Min(display.Width, Math.Max(16, (int)(display.Width * 0.6))) & ~1;
        int height = Math.Min(display.Height, Math.Max(16, (int)(display.Height * 0.6))) & ~1;
        return new CaptureRegion((display.Width - width) / 2, (display.Height - height) / 2, width, height);
    }

    private void ToggleRedraw()
    {
        if (dragging) return;
        redraw = !redraw;
        redrawButton.Content = L.Text(redraw ? "Keep current selection" : "Redraw selection");
        SetCursor(redraw ? Drag.New : Drag.None);
        Draw();
    }

    private Drag HitTestRegion(Point point)
    {
        if (redraw) return Drag.New;
        if (!region.Inflate(OuterResizeBand).Contains(point)) return Drag.None;

        // Give thin selections a usable interior as well. The outside tolerance lets
        // users grab a border without taking more space away from the move target.
        var xBand = Math.Min(InnerResizeBand, region.Width / 3);
        var yBand = Math.Min(InnerResizeBand, region.Height / 3);
        var horizontal = point.X <= region.X + xBand ? Drag.Left
            : point.X >= region.Right - xBand ? Drag.Right : Drag.None;
        var vertical = point.Y <= region.Y + yBand ? Drag.Top
            : point.Y >= region.Bottom - yBand ? Drag.Bottom : Drag.None;
        var edge = horizontal | vertical;
        return edge != Drag.None ? edge : Drag.Move;
    }

    private void SetCursor(Drag target)
    {
        if (currentCursor == target) return;
        if (!cursors.TryGetValue(target, out var cursor))
        {
            var kind = target switch
            {
                Drag.Left or Drag.Right => StandardCursorType.SizeWestEast,
                Drag.Top or Drag.Bottom => StandardCursorType.SizeNorthSouth,
                (Drag.Left | Drag.Top) or (Drag.Right | Drag.Bottom) => StandardCursorType.TopLeftCorner,
                (Drag.Right | Drag.Top) or (Drag.Left | Drag.Bottom) => StandardCursorType.TopRightCorner,
                Drag.Move => StandardCursorType.SizeAll,
                Drag.New => StandardCursorType.Cross,
                _ => StandardCursorType.Arrow
            };
            cursors[target] = cursor = new Cursor(kind);
        }
        currentCursor = target;
        canvas.Cursor = cursor;
        outline.BorderThickness = new Thickness(
            target.HasFlag(Drag.Left) ? 4 : 2,
            target.HasFlag(Drag.Top) ? 4 : 2,
            target.HasFlag(Drag.Right) ? 4 : 2,
            target.HasFlag(Drag.Bottom) ? 4 : 2);
    }

    private void ContinueDrag(object? sender, PointerEventArgs args)
    {
        var point = args.GetPosition(canvas);
        if (!dragging)
        {
            SetCursor(HitTestRegion(point));
            return;
        }
        if (drag == Drag.New) point = Clamp(point);
        var delta = point - anchor;
        if (!moved && Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold) return;
        moved = true;
        if (drag == Drag.New)
        {
            region = Edges(anchor.X, anchor.Y, point.X, point.Y);
        }
        else if (drag == Drag.Move)
        {
            region = new Rect(
                Math.Clamp(firstRegion.X + delta.X, 0, Math.Max(0, canvas.Bounds.Width - firstRegion.Width)),
                Math.Clamp(firstRegion.Y + delta.Y, 0, Math.Max(0, canvas.Bounds.Height - firstRegion.Height)),
                firstRegion.Width, firstRegion.Height);
        }
        else
        {
            var minimum = 16 / scale;
            region = Edges(
                drag.HasFlag(Drag.Left) ? Math.Clamp(firstRegion.X + delta.X, 0, Math.Max(0, firstRegion.Right - minimum)) : firstRegion.X,
                drag.HasFlag(Drag.Top) ? Math.Clamp(firstRegion.Y + delta.Y, 0, Math.Max(0, firstRegion.Bottom - minimum)) : firstRegion.Y,
                drag.HasFlag(Drag.Right) ? Math.Clamp(firstRegion.Right + delta.X, Math.Min(canvas.Bounds.Width, firstRegion.X + minimum), canvas.Bounds.Width) : firstRegion.Right,
                drag.HasFlag(Drag.Bottom) ? Math.Clamp(firstRegion.Bottom + delta.Y, Math.Min(canvas.Bounds.Height, firstRegion.Y + minimum), canvas.Bounds.Height) : firstRegion.Bottom);
        }
        Draw();
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs args)
    {
        if (!dragging || args.InitialPressMouseButton != MouseButton.Left) return;
        ContinueDrag(sender, args);
        dragging = false;
        if (!display.Contains(ToPixels())) region = firstRegion;
        else if (redraw && moved)
        {
            redraw = false;
            redrawButton.Content = L.Text("Redraw selection");
        }
        args.Pointer.Capture(null);
        SetCursor(HitTestRegion(Clamp(args.GetPosition(canvas))));
        Draw();
        args.Handled = true;
    }

    private Point Clamp(Point point) => new(Math.Clamp(point.X, 0, canvas.Bounds.Width), Math.Clamp(point.Y, 0, canvas.Bounds.Height));

    private static Rect Edges(double left, double top, double right, double bottom) =>
        new(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));

    private void Draw()
    {
        double width = canvas.Bounds.Width;
        double height = canvas.Bounds.Height;
        if (width == 0 || height == 0) return;
        var rubberBand = dragging && moved;
        var painted = redraw && !rubberBand ? default : region;
        SetBox(shades[0], 0, 0, width, painted.Y);
        SetBox(shades[1], 0, painted.Bottom, width, height - painted.Bottom);
        SetBox(shades[2], 0, painted.Y, painted.X, painted.Height);
        SetBox(shades[3], painted.Right, painted.Y, width - painted.Right, painted.Height);
        SetBox(outline, painted.X, painted.Y, painted.Width, painted.Height);
        var pixels = ToPixels();
        outline.IsVisible = sizeTag.IsVisible = (!redraw || rubberBand) && pixels.Width > 0 && pixels.Height > 0;
        dimensions.Text = $"{pixels.Width} × {pixels.Height}";
        Canvas.SetLeft(sizeTag, Math.Clamp(region.X, 0, Math.Max(0, width - 112)));
        Canvas.SetTop(sizeTag, region.Y > 30 ? region.Y - 29 : Math.Min(region.Bottom + 5, Math.Max(0, height - 26)));
        bool showActions = !redraw && !rubberBand && display.Contains(pixels);
        DrawGrips(showActions);
        toolbar.IsVisible = !rubberBand;
        actionBar.IsVisible = showActions;
        guidance.Text = !redraw ? L.Text("Drag inside to move · Drag an edge to resize") : L.Text("Drag to select an area");
        if (!rubberBand)
        {
            var viewport = new Size(width, height);
            var toolbarBox = PlaceBar(toolbar, viewport, painted, default, preferBottom: false);
            if (showActions) PlaceBar(actionBar, viewport, painted, toolbarBox, preferBottom: true);
        }
    }

    private static Rect PlaceBar(Border control, Size viewport, Rect frame, Rect otherBar, bool preferBottom)
    {
        const double gap = OuterResizeBand + 4;
        control.Measure(viewport);
        var size = control.DesiredSize;
        var maxX = Math.Max(0, viewport.Width - size.Width);
        var maxY = Math.Max(0, viewport.Height - size.Height);
        var x = Math.Clamp(preferBottom ? frame.Right - size.Width : frame.Center.X - size.Width / 2, 0, maxX);
        var y = Math.Clamp(frame.Center.Y - size.Height / 2, 0, maxY);
        var above = new Point(x, frame.Y - size.Height - gap);
        var below = new Point(x, frame.Bottom + gap);
        Point[] candidates =
        [
            new(maxX / 2, 18),
            preferBottom ? below : above,
            preferBottom ? above : below,
            new(frame.Right + gap, y),
            new(frame.X - size.Width - gap, y)
        ];
        var protectedFrame = frame.Inflate(OuterResizeBand);
        var position = new Point(x, preferBottom ? Math.Max(0, maxY - 18) : Math.Min(18, maxY));
        // On a nearly full-screen selection the bars may need to sit inside the frame.
        if (frame.Width >= size.Width + 2 * gap && frame.Height >= size.Height + 2 * gap)
        {
            var insideX = preferBottom ? frame.Right - gap - size.Width
                : Math.Clamp(x, frame.X + gap, frame.Right - gap - size.Width);
            var insideY = preferBottom ? frame.Bottom - gap - size.Height : frame.Y + gap;
            var inside = new Point(insideX, insideY);
            if (!new Rect(inside, size).Intersects(otherBar)) position = inside;
        }
        foreach (var candidate in candidates.AsSpan(preferBottom ? 1 : 0))
        {
            if (candidate.X < 0 || candidate.X > maxX || candidate.Y < 0 || candidate.Y > maxY) continue;
            var box = new Rect(candidate, size);
            if (box.Intersects(protectedFrame) || box.Intersects(otherBar)) continue;
            position = candidate;
            break;
        }
        Canvas.SetLeft(control, position.X);
        Canvas.SetTop(control, position.Y);
        return new Rect(position, size);
    }

    private void DrawGrips(bool visible)
    {
        for (var i = 0; i < grips.Length; i++)
        {
            grips[i].IsVisible = visible;
            if (!visible) continue;
            var direction = GripDirections[i];
            var x = direction.HasFlag(Drag.Left) ? region.X : region.Right;
            var y = direction.HasFlag(Drag.Top) ? region.Y : region.Bottom;
            SetBox(grips[i], x - GripSize / 2, y - GripSize / 2, GripSize, GripSize);
        }
    }

    private static void SetBox(Control control, double left, double top, double width, double height)
    {
        Canvas.SetLeft(control, left);
        Canvas.SetTop(control, top);
        control.Width = Math.Max(0, width);
        control.Height = Math.Max(0, height);
    }

    private CaptureRegion ToPixels()
    {
        // Round size independently so moving the same frame at fractional DPI cannot change its width or height.
        int width = Math.Clamp((int)Math.Round(region.Width * scale), 0, display.Width) & ~1;
        int height = Math.Clamp((int)Math.Round(region.Height * scale), 0, display.Height) & ~1;
        int x = Math.Clamp((int)Math.Round(region.X * scale), 0, display.Width - width);
        int y = Math.Clamp((int)Math.Round(region.Y * scale), 0, display.Height - height);
        return new CaptureRegion(x, y, width, height);
    }

    private static Button PickerButton(string label, Action click, bool primary = false)
    {
        var button = new Button { Content = label, Cursor = new Cursor(StandardCursorType.Arrow), Classes = { primary ? "primary" : "quiet" } };
        button.Click += (_, _) => click();
        return button;
    }

    private void Accept(RegionAction action)
    {
        var pixels = ToPixels();
        if (dragging || redraw || !display.Contains(pixels)) return;
        selection = new RegionSelection(pixels, action);
        Close();
    }
}
