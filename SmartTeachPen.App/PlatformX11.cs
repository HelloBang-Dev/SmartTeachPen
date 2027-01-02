using System.Runtime.InteropServices;
using Avalonia;

namespace SmartTeachPen.App;

/// <summary>
/// Linux 侧的 X11 原生能力：置顶、压底、点击穿透、光标取位、屏幕物理毫米、放映窗口判定。
/// Wayland 会话没有对等的窗口控制协议，所有调用会返回失败并由上层静默降级。
/// </summary>
internal static class PlatformX11
{
    private const string Lib = "libX11.so.6";
    private const string LibExt = "libXext.so.6";

    private const int ShapeInput = 2;
    private const int ShapeSet = 0;
    private const int PropModeReplace = 0;
    private const int XaAtom = 4;
    private const int XaWindow = 33;

    private static IntPtr _display;
    private static readonly object Gate = new();

    [DllImport(Lib)] private static extern IntPtr XOpenDisplay(string? name);
    [DllImport(Lib)] private static extern IntPtr XDefaultRootWindow(IntPtr d);
    [DllImport(Lib)] private static extern int XDefaultScreen(IntPtr d);
    [DllImport(Lib)] private static extern int XDisplayWidthMM(IntPtr d, int screen);
    [DllImport(Lib)] private static extern int XDisplayHeightMM(IntPtr d, int screen);
    [DllImport(Lib)] private static extern IntPtr XInternAtom(IntPtr d, string name, bool onlyIfExists);
    [DllImport(Lib)] private static extern int XChangeProperty(IntPtr d, IntPtr w, IntPtr property, IntPtr type, int format, int mode, IntPtr[] data, int nelements);
    [DllImport(Lib)] private static extern int XRaiseWindow(IntPtr d, IntPtr w);
    [DllImport(Lib)] private static extern int XLowerWindow(IntPtr d, IntPtr w);
    [DllImport(Lib)] private static extern int XFlush(IntPtr d);
    [DllImport(Lib)] private static extern int XFree(IntPtr p);
    [DllImport(Lib)] private static extern int XSetInputFocus(IntPtr d, IntPtr w, int revertTo, IntPtr time);
    [DllImport(Lib)] private static extern bool XFetchName(IntPtr d, IntPtr w, out IntPtr name);

    [DllImport(Lib)]
    private static extern bool XQueryPointer(IntPtr d, IntPtr w, out IntPtr root, out IntPtr child,
        out int rootX, out int rootY, out int winX, out int winY, out uint mask);

    [DllImport(Lib)]
    private static extern int XGetWindowProperty(IntPtr d, IntPtr w, IntPtr prop, long offset, long length,
        bool delete, IntPtr reqType, out IntPtr actualType, out int actualFormat, out nuint nitems,
        out nuint bytesAfter, out IntPtr propReturn);

    [DllImport(LibExt)]
    private static extern void XShapeCombineRectangles(IntPtr d, IntPtr dest, int destKind, int xOff, int yOff,
        IntPtr rects, int nRects, int op, int ordering);

    [DllImport(LibExt)]
    private static extern void XShapeCombineMask(IntPtr d, IntPtr dest, int destKind, int xOff, int yOff,
        IntPtr pixmap, int op);

    internal static IntPtr Display
    {
        get
        {
            if (!PlatformBridge.IsLinux) return IntPtr.Zero;
            lock (Gate)
            {
                if (_display == IntPtr.Zero)
                {
                    try { _display = XOpenDisplay(null); }
                    catch (Exception ex) { Log.Warn($"X11 连接失败（多半是 Wayland 会话）：{ex.Message}"); _display = IntPtr.Zero; }
                }
                return _display;
            }
        }
    }

    internal static bool Ready => Display != IntPtr.Zero;

    /// <summary>X11 根窗口上的光标物理坐标。</summary>
    internal static PixelPoint? Cursor()
    {
        var d = Display;
        if (d == IntPtr.Zero) return null;
        try
        {
            var root = XDefaultRootWindow(d);
            return XQueryPointer(d, root, out _, out _, out var rx, out var ry, out _, out _, out _)
                ? new PixelPoint(rx, ry)
                : null;
        }
        catch { return null; }
    }

    internal static void SetTopmost(IntPtr w, bool on)
    {
        var d = Display;
        if (d == IntPtr.Zero || w == IntPtr.Zero) return;
        try
        {
            var state = XInternAtom(d, "_NET_WM_STATE", true);
            var above = XInternAtom(d, "_NET_WM_STATE_ABOVE", true);
            if (state == IntPtr.Zero || above == IntPtr.Zero) return;
            XChangeProperty(d, w, state, (IntPtr)XaAtom, 32, PropModeReplace,
                on ? new[] { above } : Array.Empty<IntPtr>(), on ? 1 : 0);
            XRaiseWindow(d, w);
            XFlush(d);
        }
        catch { PlatformBridge.Unsupported("X11 置顶"); }
    }

    internal static void Raise(IntPtr w)
    {
        var d = Display;
        if (d == IntPtr.Zero || w == IntPtr.Zero) return;
        try { XRaiseWindow(d, w); XFlush(d); } catch { }
    }

    /// <summary>抢键盘焦点，批注层的 Esc 才收得到（X11 没有全局钩子，靠焦点走窗口 KeyDown）。</summary>
    internal static void TakeFocus(IntPtr w)
    {
        var d = Display;
        if (d == IntPtr.Zero || w == IntPtr.Zero) return;
        try
        {
            XRaiseWindow(d, w);
            XSetInputFocus(d, w, 2 /* RevertToParent */, IntPtr.Zero /* CurrentTime */);
            XFlush(d);
        }
        catch { }
    }

    internal static void Lower(IntPtr w)
    {
        var d = Display;
        if (d == IntPtr.Zero || w == IntPtr.Zero) return;
        try
        {
            var state = XInternAtom(d, "_NET_WM_STATE", true);
            var above = XInternAtom(d, "_NET_WM_STATE_ABOVE", true);
            if (state != IntPtr.Zero && above != IntPtr.Zero)
                XChangeProperty(d, w, state, (IntPtr)XaAtom, 32, PropModeReplace, Array.Empty<IntPtr>(), 0);
            XLowerWindow(d, w);
            XFlush(d);
        }
        catch { }
    }

    /// <summary>把输入区域设成空矩形 → 点击全部穿透到下层；恢复时把输入形状还原成默认（全区域）。</summary>
    internal static void SetClickThrough(IntPtr w, bool on)
    {
        var d = Display;
        if (d == IntPtr.Zero || w == IntPtr.Zero) return;
        try
        {
            if (on)
                XShapeCombineRectangles(d, w, ShapeInput, 0, 0, IntPtr.Zero, 0, ShapeSet, 0);
            else
                XShapeCombineMask(d, w, ShapeInput, 0, 0, IntPtr.Zero, ShapeSet);
            XFlush(d);
        }
        catch { PlatformBridge.Unsupported("X11 点击穿透（需要 XShape 扩展）"); }
    }

    internal static (double Width, double Height) ScreenMm()
    {
        var d = Display;
        if (d == IntPtr.Zero) return (0, 0);
        try
        {
            var screen = XDefaultScreen(d);
            return (XDisplayWidthMM(d, screen), XDisplayHeightMM(d, screen));
        }
        catch { return (0, 0); }
    }

    /// <summary>前台/活动窗口标题里带放映特征词就当作在放映。Wayland 下拿不到活动窗口，直接 false。</summary>
    internal static bool IsPresenting()
    {
        var d = Display;
        if (d == IntPtr.Zero) return false;
        try
        {
            var root = XDefaultRootWindow(d);
            var prop = XInternAtom(d, "_NET_ACTIVE_WINDOW", true);
            if (prop == IntPtr.Zero) return false;
            if (XGetWindowProperty(d, root, prop, 0, 1, false, (IntPtr)XaWindow,
                    out _, out _, out var n, out _, out var data) != 0) return false;
            if (n == 0 || data == IntPtr.Zero) return false;
            var win = Marshal.ReadIntPtr(data);
            XFree(data);
            if (win == IntPtr.Zero) return false;
            if (!XFetchName(d, win, out var name) || name == IntPtr.Zero) return false;
            var title = Marshal.PtrToStringUTF8(name) ?? "";
            XFree(name);
            return title.Contains("Slide Show", StringComparison.OrdinalIgnoreCase)
                || title.Contains("放映", StringComparison.Ordinal)
                || title.Contains("Impress", StringComparison.OrdinalIgnoreCase)
                || title.Contains("PowerPoint", StringComparison.OrdinalIgnoreCase)
                || title.Contains("WPS 演示", StringComparison.Ordinal);
        }
        catch { return false; }
    }
}
