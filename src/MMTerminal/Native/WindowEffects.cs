using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MMTerminal.Native;

/// <summary>Window-level tweaks: whole-window opacity (including hosted WebView2 HWNDs) and a dark title bar.</summary>
internal static class WindowEffects
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x2;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int WM_STYLECHANGING = 0x007C;

    [StructLayout(LayoutKind.Sequential)]
    private struct STYLESTRUCT
    {
        public uint styleOld;
        public uint styleNew;
    }

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // Held in a static so the GC never collects the delegate while Win32 still calls it.
    private static readonly SubclassProc KeepLayeredProc = KeepLayered;
    private static readonly HashSet<IntPtr> Subclassed = new();

    /// <summary>
    /// WPF's own Window.Opacity requires AllowsTransparency, which breaks hosted HWNDs (WebView2).
    /// A layered top-level window fades everything, child HWNDs included.
    /// </summary>
    public static void SetOpacity(Window window, double opacity)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (Subclassed.Add(hwnd))
            SetWindowSubclass(hwnd, KeepLayeredProc, UIntPtr.Zero, UIntPtr.Zero);

        opacity = Math.Clamp(opacity, 0.2, 1.0);
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) == 0)
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_LAYERED));
        SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(opacity * 255), LWA_ALPHA);
    }

    /// <summary>
    /// A non-transparent WPF Window strips WS_EX_LAYERED in its own WM_STYLECHANGING handling.
    /// This subclass runs around WPF's window procedure, so it can put the bit back after WPF removed it.
    /// </summary>
    private static IntPtr KeepLayered(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData)
    {
        var result = DefSubclassProc(hWnd, msg, wParam, lParam);
        if (msg == WM_STYLECHANGING && (int)wParam == GWL_EXSTYLE)
        {
            var style = Marshal.PtrToStructure<STYLESTRUCT>(lParam);
            if ((style.styleNew & WS_EX_LAYERED) == 0)
            {
                style.styleNew |= WS_EX_LAYERED;
                Marshal.StructureToPtr(style, lParam, false);
            }
        }
        return result;
    }

    public static void UseDarkTitleBar(Window window, int captionColorBgr) => UseTitleBar(window, dark: true, captionColorBgr);

    /// <summary>Title bar in light or dark mode, painted with <paramref name="captionColorBgr"/> (COLORREF).</summary>
    public static void UseTitleBar(Window window, bool dark, int captionColorBgr)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int mode = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref mode, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColorBgr, sizeof(int));
    }
}
