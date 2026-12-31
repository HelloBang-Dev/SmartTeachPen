using System.Runtime.InteropServices;

namespace SmartTeachPen.App;

/// <summary>只包用到的几个 Win32 调用，别的一概不碰。</summary>
internal static class NativeMethods
{
    public static readonly IntPtr HwndTopmost = new(-1);
    public static readonly IntPtr HwndNotTopmost = new(-2);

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
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return "";
        var sb = new System.Text.StringBuilder(256);
        var n = GetClassName(h, sb, 256);
        return n > 0 ? sb.ToString(0, n) : "";
    }

    /// <summary>把窗口压到最顶层组里的最上面。</summary>
    public static void BringToTop(IntPtr hwnd) =>
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);

    /// <summary>把窗口请出最顶层组：从此它压不住任何置顶窗（比如设置页）。</summary>
    public static void MakeNotTopmost(IntPtr hwnd) =>
        SetWindowPos(hwnd, HwndNotTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);

    /// <summary>鼠标穿透：打开后这一层的点击会落到下面的窗口。</summary>
    public static void SetClickThrough(IntPtr hwnd, bool on)
    {
        var ex = GetWindowLong(hwnd, GwlExStyle);
        var next = on ? ex | WsExTransparent | WsExLayered : ex & ~WsExTransparent;
        if (next != ex) SetWindowLong(hwnd, GwlExStyle, next);
    }
}

