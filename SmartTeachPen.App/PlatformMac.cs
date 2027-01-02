using System.Runtime.InteropServices;
using Avalonia;

namespace SmartTeachPen.App;

/// <summary>
/// macOS 侧的原生能力：NSWindow 层级/穿透、CG 取光标与屏幕毫米、前台 App 判定。
/// Avalonia 的 TryGetPlatformHandle().Handle 在 macOS 上就是 NSWindow 指针，直接拿来用。
/// </summary>
internal static class PlatformMac
{
    private const string Objc = "/usr/lib/libobjc.dylib";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";

    /// <summary>NSWindow 层级：盖住一切普通窗口，含全屏放映。</summary>
    private const nint ScreenSaverLevel = 1000;

    [DllImport(Objc)] private static extern IntPtr objc_getClass(string name);
    [DllImport(Objc)] private static extern IntPtr sel_registerName(string name);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void MsgVoidLong(IntPtr receiver, IntPtr sel, nint arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void MsgVoidByte(IntPtr receiver, IntPtr sel, byte arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern IntPtr MsgPtr(IntPtr receiver, IntPtr sel);

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint { public double X; public double Y; }

    [DllImport(CoreGraphics)] private static extern uint CGMainDisplayID();
    [DllImport(CoreGraphics)] private static extern int CGDisplayScreenSize(uint display, out double width, out double height);
    [DllImport(CoreGraphics)] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CoreGraphics)] private static extern CGPoint CGEventGetLocation(IntPtr ev);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr cf);

    // ── 全局 Esc：CGEventTap ────────────────────────────────────────────────
    // kCGSessionEventTap=1, kCGHeadInsertEventTap=0, kCGEventTapOptionDefault=0,
    // CGEventMaskBit(kCGEventKeyDown)=1<<10, kCGKeyboardEventKeycode=9, Escape 的 keycode=53
    private const uint SessionTap = 1;
    private const uint HeadInsert = 0;
    private const uint TapOptionDefault = 0;
    private const ulong KeyDownMask = 1UL << 10;
    private const uint KeyDownType = 10;
    private const int KeycodeField = 9;
    private const long EscapeKeycode = 53;
    private const uint Utf8Encoding = 0x08000100;

    [DllImport(CoreGraphics)]
    private static extern IntPtr CGEventTapCreate(uint tapPoint, uint place, uint options, ulong mask,
        IntPtr callback, IntPtr userInfo);

    [DllImport(CoreGraphics)] private static extern void CGEventTapEnable(IntPtr tap, bool enable);
    [DllImport(CoreGraphics)] private static extern long CGEventGetIntegerValueField(IntPtr ev, int field);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr alloc, IntPtr port, nint order);

    [DllImport(CoreFoundation)] private static extern IntPtr CFRunLoopGetCurrent();
    [DllImport(CoreFoundation)] private static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);
    [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, uint encoding);
    [DllImport(CoreFoundation)] private static extern void CFRunLoopRun();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CgEventTapCallback(IntPtr proxy, uint type, IntPtr ev, IntPtr userInfo);

    private static CgEventTapCallback? _tapCallback;
    private static IntPtr _tap;
    private static Thread? _tapThread;

    internal static bool Ready => PlatformBridge.IsMacOS;

    /// <summary>全局鼠标位置（左上为原点的像素坐标）。</summary>
    internal static PixelPoint? Cursor()
    {
        if (!Ready) return null;
        try
        {
            var ev = CGEventCreate(IntPtr.Zero);
            if (ev == IntPtr.Zero) return null;
            try
            {
                var p = CGEventGetLocation(ev);
                return new PixelPoint((int)Math.Round(p.X), (int)Math.Round(p.Y));
            }
            finally { CFRelease(ev); }
        }
        catch { return null; }
    }

    internal static (double Width, double Height) ScreenMm()
    {
        if (!Ready) return (0, 0);
        try
        {
            CGDisplayScreenSize(CGMainDisplayID(), out var w, out var h);
            return (w, h);
        }
        catch { return (0, 0); }
    }

    private static void Msg(IntPtr window, string selector, nint arg)
    {
        if (window == IntPtr.Zero) return;
        try
        {
            var sel = sel_registerName(selector);
            if (sel == IntPtr.Zero) return;
            MsgVoidLong(window, sel, arg);
        }
        catch { PlatformBridge.Unsupported(selector); }
    }

    /// <summary>NSWindow setLevel: 把自己抬到屏保之上。</summary>
    internal static void SetTopmost(IntPtr window, bool on)
    {
        if (!Ready) return;
        Msg(window, "setLevel:", on ? ScreenSaverLevel : 0);
    }

    internal static void Raise(IntPtr window)
    {
        if (!Ready || window == IntPtr.Zero) return;
        try
        {
            // makeKeyAndOrderFront: 同时抬到前面并拿键盘焦点，Esc 才能落到窗口的 KeyDown
            var sel = sel_registerName("makeKeyAndOrderFront:");
            if (sel != IntPtr.Zero) MsgVoidLong(window, sel, 0);
        }
        catch { }
    }

    /// <summary>退出最顶层层级即可，macOS 没有等价的「压到最底」语义。</summary>
    internal static void Lower(IntPtr window) => SetTopmost(window, false);

    /// <summary>setIgnoresMouseEvents: YES 之后这一层的点击会落到下面的窗口。</summary>
    internal static void SetClickThrough(IntPtr window, bool on)
    {
        if (!Ready || window == IntPtr.Zero) return;
        try
        {
            var sel = sel_registerName("setIgnoresMouseEvents:");
            if (sel == IntPtr.Zero) return;
            MsgVoidByte(window, sel, on ? (byte)1 : (byte)0);
        }
        catch { PlatformBridge.Unsupported("macOS 点击穿透"); }
    }

    /// <summary>前台应用的 bundle id，拿不到时返回空串。</summary>
    internal static string FrontmostBundleId()
    {
        if (!Ready) return "";
        try
        {
            var cls = objc_getClass("NSWorkspace");
            if (cls == IntPtr.Zero) return "";
            var workspace = MsgPtr(cls, sel_registerName("sharedWorkspace"));
            if (workspace == IntPtr.Zero) return "";
            var front = MsgPtr(workspace, sel_registerName("frontmostApplication"));
            if (front == IntPtr.Zero) return "";
            var bid = MsgPtr(front, sel_registerName("bundleIdentifier"));
            if (bid == IntPtr.Zero) return "";
            var utf8 = MsgPtr(bid, sel_registerName("UTF8String"));
            return utf8 == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(utf8) ?? "";
        }
        catch { return ""; }
    }

    internal static bool IsPresenting()
    {
        var id = FrontmostBundleId();
        return id.Equals("com.microsoft.Powerpoint", StringComparison.OrdinalIgnoreCase)
            || id.Equals("com.apple.iWork.Keynote", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 全局 Esc：装一个只监听 KeyDown 的事件 tap，跑在自己的 runloop 线程上。
    /// 首次运行要在「系统设置 › 隐私与安全性 › 辅助功能」里授权，没授权时 tap 建不出来，
    /// 这时返回 false，批注层退回「抢焦点 + 窗口 KeyDown」。
    /// </summary>
    internal static bool GrabEscape(Action onEsc)
    {
        if (!Ready) return false;
        if (_tap != IntPtr.Zero) return true;
        try
        {
            _tapCallback ??= (proxy, type, ev, info) =>
            {
                try
                {
                    if (type == KeyDownType && CGEventGetIntegerValueField(ev, KeycodeField) == EscapeKeycode)
                        onEsc();
                }
                catch { /* tap 回调里绝不能抛回系统 */ }
                return ev;
            };

            _tap = CGEventTapCreate(SessionTap, HeadInsert, TapOptionDefault, KeyDownMask,
                Marshal.GetFunctionPointerForDelegate(_tapCallback), IntPtr.Zero);
            if (_tap == IntPtr.Zero)
            {
                Log.Warn("CGEventTap 创建失败：请在「系统设置 › 隐私与安全性 › 辅助功能」里勾上 SmartTeachPen，Esc 将退回窗口级");
                return false;
            }

            var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, _tap, 0);
            var mode = CFStringCreateWithCString(IntPtr.Zero, "kCFRunLoopCommonModes", Utf8Encoding);

            _tapThread = new Thread(() =>
            {
                try
                {
                    var runLoop = CFRunLoopGetCurrent();
                    CFRunLoopAddSource(runLoop, source, mode);
                    CGEventTapEnable(_tap, true);
                    CFRunLoopRun();
                }
                catch (Exception ex) { Log.Warn($"macOS Esc tap 线程结束：{ex.Message}"); }
            })
            { IsBackground = true, Name = "stp-esc-mac" };
            _tapThread.Start();
            Log.Info("macOS 全局 Esc 已装（CGEventTap）");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"macOS 全局 Esc 安装失败：{ex.Message}");
            return false;
        }
    }

    internal static void UngrabEscape()
    {
        if (_tap == IntPtr.Zero) return;
        try { CGEventTapEnable(_tap, false); } catch { }
        _tap = IntPtr.Zero;
        _tapThread = null;
    }
}
