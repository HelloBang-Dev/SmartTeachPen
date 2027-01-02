using System.Runtime.InteropServices;
using Avalonia;

namespace SmartTeachPen.App;

/// <summary>只包用到的几个 Win32 调用，别的一概不碰。</summary>
internal static class NativeMethods
{
    public static readonly IntPtr HwndTopmost = new(-1);
    public static readonly IntPtr HwndNotTopmost = new(-2);
    public static readonly IntPtr HwndBottom = new(1);

    public const uint SwpNoSize = 0x0001;
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoActivate = 0x0010;

    public const int WsExTransparent = 0x20;
    public const int WsExLayered = 0x80000;

    public const int GwlExStyle = -20;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>抢前台并拿键盘焦点，批注层的 Esc 才收得到。</summary>
    public static void TakeFocus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsLinux) PlatformX11.TakeFocus(hwnd);
            else if (PlatformBridge.IsMacOS) PlatformMac.Raise(hwnd);
            return;
        }
        SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int index, int newValue);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    /// <summary>前台窗口的窗口类名（判断 PowerPoint / WPS 是不是在放映）。</summary>
    public static string ForegroundClass()
    {
        if (!PlatformBridge.IsWindows) return "";
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return "";
        var sb = new System.Text.StringBuilder(256);
        var n = GetClassName(h, sb, 256);
        return n > 0 ? sb.ToString(0, n) : "";
    }

    public delegate bool EnumWindowProc(IntPtr hwnd, IntPtr lparam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowProc cb, IntPtr lparam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT p);

    [DllImport("user32.dll")]
    public static extern uint GetMessagePos();

    /// <summary>光标所在的物理像素坐标；拿不到时返回 null。</summary>
    public static PixelPoint? Cursor()
    {
        if (PlatformBridge.IsWindows)
            return GetCursorPos(out var p) ? new PixelPoint(p.X, p.Y) : (PixelPoint?)null;
        if (PlatformBridge.IsMacOS) return PlatformMac.Cursor();
        return PlatformX11.Cursor();
    }

    /// <summary>
    /// 当前正在处理的那条鼠标/触摸消息产生时的**屏幕物理像素**坐标。
    /// 触摸没有光标，GetCursorPos 会一直是上次鼠标的位置；GetMessagePos 对鼠标、笔、手指都有效，
    /// 而且它跟窗口挪到哪儿完全无关，拖动窗口时不会形成反馈回路。
    /// </summary>
    public static PixelPoint? MessagePoint()
    {
        if (!PlatformBridge.IsWindows) return null;
        var v = GetMessagePos();
        if (v == 0xFFFFFFFF) return null;
        var x = (short)(v & 0xFFFF);
        var y = (short)((v >> 16) & 0xFFFF);
        return new PixelPoint(x, y);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>
    /// 是否正在放映：只要屏幕上有一扇铺满屏的放映窗口（PowerPoint / WPS 的 screenClass 或演讲者视图 PPFrame）就算，
    /// 不要求它是前台窗口——放映窗口常常被置顶主栏压在后面，只认前台会漏判。
    /// </summary>
    public static bool Presenting()
    {
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsMacOS) return PlatformMac.IsPresenting();
            return PlatformBridge.IsLinux && PlatformX11.IsPresenting();
        }
        var fg = ForegroundClass();
        if (fg == "screenClass" || fg == "PPFrame") return true;

        var sw = Math.Max(1, GetSystemMetrics(0));
        var sh = Math.Max(1, GetSystemMetrics(1));
        var found = false;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(256);
            var n = GetClassName(h, sb, 256);
            if (n <= 0) return true;
            var cls = sb.ToString(0, n);
            if (cls != "screenClass" && cls != "PPFrame" && !cls.Contains("screenClass", StringComparison.OrdinalIgnoreCase)) return true;
            if (!GetWindowRect(h, out var r)) return true;
            if (r.Right - r.Left >= sw * 0.9 && r.Bottom - r.Top >= sh * 0.8)
            {
                found = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>把窗口压到最顶层组里的最上面。</summary>
    public static void BringToTop(IntPtr hwnd)
    {
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsLinux) PlatformX11.SetTopmost(hwnd, true);
            else if (PlatformBridge.IsMacOS) PlatformMac.SetTopmost(hwnd, true);
            return;
        }
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>把窗口请出最顶层组：从此它压不住任何置顶窗（比如设置页）。</summary>
    public static void MakeNotTopmost(IntPtr hwnd)
    {
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsLinux) PlatformX11.SetTopmost(hwnd, false);
            else if (PlatformBridge.IsMacOS) PlatformMac.SetTopmost(hwnd, false);
            return;
        }
        SetWindowPos(hwnd, HwndNotTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>置底：先退出最顶层组，再压到同级窗口的最下面（设置页打开期间用）。</summary>
    public static void SendToBottom(IntPtr hwnd)
    {
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsLinux) PlatformX11.Lower(hwnd);
            else if (PlatformBridge.IsMacOS) PlatformMac.Lower(hwnd);
            return;
        }
        SetWindowPos(hwnd, HwndNotTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>鼠标穿透：打开后这一层的点击会落到下面的窗口。</summary>
    public static void SetClickThrough(IntPtr hwnd, bool on)
    {
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsLinux) PlatformX11.SetClickThrough(hwnd, on);
            else if (PlatformBridge.IsMacOS) PlatformMac.SetClickThrough(hwnd, on);
            return;
        }
        var ex = GetWindowLong(hwnd, GwlExStyle);
        var next = on ? ex | WsExTransparent | WsExLayered : ex & ~WsExTransparent;
        if (next != ex) SetWindowLong(hwnd, GwlExStyle, next);
    }

    /// <summary>只开点击穿透，不动 WS_EX_LAYERED：瞬时特效窗用这个，免得整窗脱离普通绘制。</summary>
    public static void SetTransparentOnly(IntPtr hwnd, bool on)
    {
        if (!PlatformBridge.IsWindows)
        {
            if (PlatformBridge.IsLinux) PlatformX11.SetClickThrough(hwnd, on);
            else if (PlatformBridge.IsMacOS) PlatformMac.SetClickThrough(hwnd, on);
            return;
        }
        var ex = GetWindowLong(hwnd, GwlExStyle);
        var next = on ? ex | WsExTransparent : ex & ~WsExTransparent;
        if (next != ex) SetWindowLong(hwnd, GwlExStyle, next);
    }
}

