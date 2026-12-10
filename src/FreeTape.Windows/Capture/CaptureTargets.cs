using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;

namespace FreeTape.Capture;

internal static class CaptureTargets
{
    public static IReadOnlyList<DisplayTarget> Displays()
    {
        List<DisplayTarget> displays = [];
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) return true;
            var bounds = info.Monitor;
            int width = bounds.Right - bounds.Left;
            int height = bounds.Bottom - bounds.Top;
            bool primary = (info.Flags & 1) != 0;
            var label = L.Format("Display {0}  ·  {1} × {2}{3}", displays.Count + 1, width, height, primary ? L.Text(" (primary)") : "");
            displays.Add(new DisplayTarget(info.DeviceName, label, bounds.Left, bounds.Top, width, height, primary));
            return true;
        }, 0);
        return displays;
    }

    public static IReadOnlyList<WindowTarget> Windows()
    {
        List<WindowTarget> windows = [];
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || window == GetShellWindow() || IsIconic(window)) return true;
            GetWindowThreadProcessId(window, out uint pid);
            if (pid == 0 || pid == Environment.ProcessId) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var title = new StringBuilder(512);
            if (GetWindowText(window, title, title.Capacity) == 0) return true;
            try
            {
                using var process = Process.GetProcessById((int)pid);
                windows.Add(new WindowTarget(window, (int)pid, process.ProcessName, title.ToString()));
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    public static IReadOnlyList<ApplicationTarget> Applications(IReadOnlyList<WindowTarget> windows)
    {
        Dictionary<int, ApplicationTarget> applications = [];
        foreach (var window in windows)
            applications.TryAdd(window.ProcessId, new ApplicationTarget(window.ProcessId, window.ProcessName,
                $"{window.Title} ({window.ProcessName})", window.Title));
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (endpoint)
                {
                    var sessions = endpoint.AudioSessionManager.Sessions;
                    for (int index = 0; index < sessions.Count; index++)
                    {
                        using var session = sessions[index];
                        var pid = (int)session.GetProcessID;
                        if (pid <= 0 || pid == Environment.ProcessId || applications.ContainsKey(pid)) continue;
                        try
                        {
                            using var process = Process.GetProcessById(pid);
                            var name = string.IsNullOrWhiteSpace(session.DisplayName) || session.DisplayName.StartsWith('@')
                                ? process.ProcessName : session.DisplayName;
                            applications.Add(pid, new ApplicationTarget(pid, process.ProcessName, name, null));
                        }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                    }
                }
            }
        }
        catch (System.Runtime.InteropServices.COMException) { }
        return applications.Values.OrderBy(application => application.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static bool IsValid(WindowTarget window) => IsWindow(window.Handle) && !IsIconic(window.Handle) &&
        GetWindowThreadProcessId(window.Handle, out uint processId) != 0 && processId == window.ProcessId;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
    private delegate bool MonitorEnumProc(nint monitor, nint dc, nint bounds, nint parameter);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnumProc callback, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
