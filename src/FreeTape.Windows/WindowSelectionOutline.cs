using System.Runtime.InteropServices;
using FreeTape.Capture;

namespace FreeTape.Windows;

internal sealed class WindowSelectionOutline : IWindowSelectionOutline
{
    private const string ClassName = "FreeTape.WindowSelectionOutline";
    private const uint ExStyles = 0x080800A8; // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT | TOPMOST
    private static readonly WindowProc Procedure = DefWindowProc;
    private static readonly Lazy<ushort> Class = new(RegisterClass);
    private nint handle;
    private NativeRect last;
    private int lastThickness;
    private bool visible;

    public bool Show(WindowTarget window)
    {
        if (!CaptureTargets.IsValid(window) || !IsWindowVisible(window.Handle) ||
            DwmGetWindowAttribute(window.Handle, 9, out var rect, Marshal.SizeOf<NativeRect>()) != 0 &&
            !GetWindowRect(window.Handle, out rect))
        {
            Hide();
            return false;
        }
        return Show(rect, (int)Math.Max(3, 3 * GetDpiForWindow(window.Handle) / 96));
    }

    public bool Show(DisplayTarget display, CaptureRegion? region = null)
    {
        if (region is not null && !display.Contains(region)) { Hide(); return false; }
        var width = region is null ? display.Width : region.Width & ~1;
        var height = region is null ? display.Height : region.Height & ~1;
        var left = display.X + (region?.X ?? 0);
        var top = display.Y + (region?.Y ?? 0);
        return Show(new NativeRect { Left = left, Top = top, Right = left + width, Bottom = top + height }, thickness: 4);
    }

    private bool Show(NativeRect rect, int thickness)
    {
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 2 * thickness || height <= 2 * thickness) { Hide(); return false; }
        if (handle == 0)
        {
            if (Class.Value == 0) return false;
            handle = CreateWindowEx(ExStyles, ClassName, "", 0x80000000, rect.Left, rect.Top,
                width, height, 0, 0, GetModuleHandle(null), 0);
            if (handle == 0) return false;
            SetLayeredWindowAttributes(handle, 0, 255, 2);
            // Never show a live outline that might be included in the recording.
            if (!SetWindowDisplayAffinity(handle, 0x11))
            {
                Dispose();
                return false;
            }
        }
        if (visible && last.Equals(rect) && thickness == lastThickness) return true;
        var outer = CreateRectRgn(0, 0, width, height);
        var inner = CreateRectRgn(thickness, thickness, width - thickness, height - thickness);
        var shaped = outer != 0 && inner != 0 && CombineRgn(outer, outer, inner, 4) != 0 && SetWindowRgn(handle, outer, true) != 0;
        if (inner != 0) DeleteObject(inner);
        if (!shaped)
        {
            if (outer != 0) DeleteObject(outer);
            Hide();
            return false;
        }
        // Keep the setup bar and any open menus above the already-visible outline.
        visible = SetWindowPos(handle, (nint)(-1), rect.Left, rect.Top, width, height, visible ? 0x54u : 0x50u);
        last = rect;
        lastThickness = thickness;
        return visible;
    }

    public void Hide()
    {
        if (visible) ShowWindow(handle, 0);
        visible = false;
    }

    public void Dispose()
    {
        if (handle != 0) DestroyWindow(handle);
        handle = 0;
        visible = false;
    }

    private static ushort RegisterClass()
    {
        var brush = CreateSolidBrush(0x00F59428); // RGB #2894F5, also legible on dark windows.
        var klass = new NativeClass { Proc = Procedure, Instance = GetModuleHandle(null), Background = brush, Name = ClassName };
        var atom = RegisterClassW(ref klass);
        if (atom == 0 && brush != 0) DeleteObject(brush);
        return atom;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeClass
    {
        public uint Style;
        public WindowProc Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu;
        public string Name;
    }
    private delegate nint WindowProc(nint h, uint message, nuint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern ushort RegisterClassW(ref NativeClass klass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DefWindowProc(nint h, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint ex, string klass, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out NativeRect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, uint attribute, out NativeRect rect, int size);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint h, uint affinity);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint h, nint rgn, bool redraw);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);
    [DllImport("gdi32.dll")] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int x1, int y1, int x2, int y2);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(nint dst, nint a, nint b, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
}
