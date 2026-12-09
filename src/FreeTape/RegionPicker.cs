using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace FreeTape;

internal enum RegionAction { Confirm, Trial, Record }

internal sealed record RegionSelection(CaptureRegion Region, RegionAction Action);

internal sealed class RegionPicker : Window
{
    [Flags]
    private enum Drag { New = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, Move = 16 }

    private readonly DisplayTarget display;
    private readonly double scale;
    private readonly Canvas canvas = new() { Background = Brushes.Transparent };
    private readonly Border[] shades = [new(), new(), new(), new()];
    private readonly Border outline = new() { BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(2), IsHitTestVisible = false };
    private readonly TextBlock dimensions = new() { Foreground = Brushes.White };
    private readonly Border sizeTag;
    private readonly Border actionBar;
    private readonly TextBlock guidance = new() { Text = "拖拽框选录制区域", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private Rect region;
    private Rect firstRegion;
    private Point anchor;
    private Drag drag;
    private bool dragging;

    public RegionPicker(DisplayTarget display, double scale, CaptureRegion? previous)
    {
        this.display = display;
        this.scale = scale;
        Position = new PixelPoint(display.X, display.Y);
        Width = display.Width / scale;
        Height = display.Height / scale;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Title = "选择录制区域";

        var shade = new SolidColorBrush(Color.FromArgb(145, 14, 25, 41));
        foreach (var part in shades)
        {
            part.Background = shade;
            part.IsHitTestVisible = false;
            canvas.Children.Add(part);
        }
        canvas.Children.Add(outline);
        sizeTag = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#182634")),
            Padding = new Thickness(9, 4),
            CornerRadius = new CornerRadius(5),
            IsHitTestVisible = false,
            Child = dimensions
        };
        canvas.Children.Add(sizeTag);
        if (previous is not null && display.Contains(previous))
            region = new Rect(previous.X / scale, previous.Y / scale, previous.Width / scale, previous.Height / scale);

        var cancel = PickerButton("取消", () => Close(null));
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
                    PickerButton("仅确认", () => Accept(RegionAction.Confirm)),
                    PickerButton("试录 5 秒", () => Accept(RegionAction.Trial)),
                    PickerButton("开始录制", () => Accept(RegionAction.Record), primary: true)
                }
            },
            IsVisible = false
        };
        canvas.Children.Add(actionBar);
        var toolbar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#182634")),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8),
            Margin = new Thickness(0, 18, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    guidance,
                    cancel
                }
            }
        };
        Content = new Grid { Children = { canvas, toolbar } };
        canvas.PointerPressed += StartDrag;
        canvas.PointerMoved += ContinueDrag;
        canvas.PointerReleased += EndDrag;
        canvas.PointerCaptureLost += (_, _) => { dragging = false; Draw(); };
        canvas.SizeChanged += (_, _) => Draw();
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape) Close(null);
            if (args.Key == Key.Enter && args.Source is not Button)
            {
                args.Handled = true;
                Accept(RegionAction.Confirm);
            }
        };
        Opened += (_, _) => { Position = new PixelPoint(display.X, display.Y); Draw(); };
    }

    private void StartDrag(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed) return;
        anchor = Clamp(args.GetPosition(canvas));
        firstRegion = region;
        drag = HitTestRegion(anchor);
        dragging = true;
        args.Pointer.Capture(canvas);
        if (drag == Drag.New) region = new Rect(anchor, anchor);
        Draw();
    }

    private Drag HitTestRegion(Point point)
    {
        if (region.Width <= 0 || region.Height <= 0 || !region.Inflate(5).Contains(point)) return Drag.New;
        Drag edges = Drag.New;
        if (Math.Abs(point.X - region.X) <= 5) edges |= Drag.Left;
        else if (Math.Abs(point.X - region.Right) <= 5) edges |= Drag.Right;
        if (Math.Abs(point.Y - region.Y) <= 5) edges |= Drag.Top;
        else if (Math.Abs(point.Y - region.Bottom) <= 5) edges |= Drag.Bottom;
        return edges == Drag.New ? Drag.Move : edges;
    }

    private void ContinueDrag(object? sender, PointerEventArgs args)
    {
        if (!dragging) return;
        var point = Clamp(args.GetPosition(canvas));
        if (drag == Drag.New)
        {
            region = Edges(anchor.X, anchor.Y, point.X, point.Y);
        }
        else if (drag == Drag.Move)
        {
            region = new Rect(
                Math.Clamp(firstRegion.X + point.X - anchor.X, 0, Math.Max(0, canvas.Bounds.Width - firstRegion.Width)),
                Math.Clamp(firstRegion.Y + point.Y - anchor.Y, 0, Math.Max(0, canvas.Bounds.Height - firstRegion.Height)),
                firstRegion.Width, firstRegion.Height);
        }
        else
        {
            region = Edges(drag.HasFlag(Drag.Left) ? point.X : firstRegion.X,
                drag.HasFlag(Drag.Top) ? point.Y : firstRegion.Y,
                drag.HasFlag(Drag.Right) ? point.X : firstRegion.Right,
                drag.HasFlag(Drag.Bottom) ? point.Y : firstRegion.Bottom);
        }
        Draw();
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs args)
    {
        if (!dragging) return;
        ContinueDrag(sender, args);
        dragging = false;
        args.Pointer.Capture(null);
        Draw();
    }

    private Point Clamp(Point point) => new(Math.Clamp(point.X, 0, canvas.Bounds.Width), Math.Clamp(point.Y, 0, canvas.Bounds.Height));

    private static Rect Edges(double left, double top, double right, double bottom) =>
        new(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));

    private void Draw()
    {
        double width = canvas.Bounds.Width;
        double height = canvas.Bounds.Height;
        if (width == 0 || height == 0) return;
        SetBox(shades[0], 0, 0, width, region.Y);
        SetBox(shades[1], 0, region.Bottom, width, height - region.Bottom);
        SetBox(shades[2], 0, region.Y, region.X, region.Height);
        SetBox(shades[3], region.Right, region.Y, width - region.Right, region.Height);
        SetBox(outline, region.X, region.Y, region.Width, region.Height);
        var pixels = ToPixels();
        outline.IsVisible = sizeTag.IsVisible = pixels.Width > 0 && pixels.Height > 0;
        dimensions.Text = $"{pixels.Width} × {pixels.Height}";
        Canvas.SetLeft(sizeTag, Math.Clamp(region.X, 0, Math.Max(0, width - 112)));
        Canvas.SetTop(sizeTag, region.Y > 30 ? region.Y - 29 : Math.Min(region.Bottom + 5, Math.Max(0, height - 26)));
        bool showActions = !dragging && display.Contains(pixels);
        actionBar.IsVisible = showActions;
        guidance.Text = showActions ? "可以移动选区或拖动边缘" : "拖拽框选录制区域";
        if (showActions)
        {
            const double gap = 9;
            actionBar.Measure(new Size(width, height));
            var bar = actionBar.DesiredSize;
            double x = Math.Clamp(region.Right - bar.Width, 0, Math.Max(0, width - bar.Width));
            double y = region.Bottom + gap;
            if (y + bar.Height > height) y = region.Y - bar.Height - gap;
            if (y < 0) y = Math.Max(0, height - bar.Height - gap);
            Canvas.SetLeft(actionBar, x);
            Canvas.SetTop(actionBar, y);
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
        int x = Math.Clamp((int)Math.Round(region.X * scale), 0, display.Width);
        int y = Math.Clamp((int)Math.Round(region.Y * scale), 0, display.Height);
        int width = Math.Clamp((int)Math.Round(region.Right * scale) - x, 0, display.Width - x) & ~1;
        int height = Math.Clamp((int)Math.Round(region.Bottom * scale) - y, 0, display.Height - y) & ~1;
        return new CaptureRegion(x, y, width, height);
    }

    private static Button PickerButton(string label, Action click, bool primary = false)
    {
        var button = new Button { Content = label, Classes = { primary ? "primary" : "quiet" } };
        button.Click += (_, _) => click();
        return button;
    }

    private void Accept(RegionAction action)
    {
        var pixels = ToPixels();
        if (!dragging && display.Contains(pixels)) Close(new RegionSelection(pixels, action));
    }
}
