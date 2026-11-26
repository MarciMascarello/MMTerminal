using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MMTerminal.Native;

/// <summary>
/// Saves and restores where a window is, in the terms Windows itself uses (physical pixels, per monitor).
/// WPF's Left/Top are DIPs of whichever monitor the window happens to be on, so with monitors at different
/// scales a position set before the window shows lands somewhere else; SetWindowPlacement does not.
/// </summary>
public static class WindowPlacement
{
    private const int SwShowNormal = 1, SwShowMaximized = 3;
    private const uint MonitorDefaultToNull = 0;

    /// <summary>"left,top,right,bottom,maximized" of the normal (restored) bounds; null if unavailable.</summary>
    public static string? Capture(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return null;
        var r = wp.rcNormalPosition;
        var maximized = wp.showCmd == SwShowMaximized ? 1 : 0;
        return string.Join(",", new[] { r.Left, r.Top, r.Right, r.Bottom, maximized }.Select(v => v.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Puts the window back where <see cref="Capture"/> saw it — call from SourceInitialized, before it shows.
    /// Returns whether it was maximized (the caller maximizes after Show), or null when the saved place is
    /// unusable (bad text, or no monitor there anymore).
    /// </summary>
    public static bool? Restore(Window window, string? saved)
    {
        if (string.IsNullOrEmpty(saved)) return null;
        var parts = saved.Split(',');
        if (parts.Length != 5 || !parts.All(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))) return null;
        var v = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        var rect = new RECT { Left = v[0], Top = v[1], Right = v[2], Bottom = v[3] };
        if (rect.Right - rect.Left < 100 || rect.Bottom - rect.Top < 100) return null;
        // A monitor that was unplugged since: let the window open where Windows puts it.
        if (MonitorFromRect(ref rect, MonitorDefaultToNull) == IntPtr.Zero) return null;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var wp = new WINDOWPLACEMENT
        {
            length = Marshal.SizeOf<WINDOWPLACEMENT>(),
            showCmd = SwShowNormal,
            rcNormalPosition = rect,
        };
        return SetWindowPlacement(hwnd, ref wp) ? v[4] == 1 : null;
    }

    /// <summary>
    /// Makes the window cover its whole monitor (full screen), in physical pixels. WPF's own maximize of a borderless
    /// window gets the size wrong on a monitor whose scale differs from the primary one.
    /// </summary>
    public static void CoverMonitor(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info)) return;
        var r = info.rcMonitor;
        SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SwpNoZOrder | SwpFrameChanged);
    }

    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoZOrder = 0x0004, SwpFrameChanged = 0x0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);
}
