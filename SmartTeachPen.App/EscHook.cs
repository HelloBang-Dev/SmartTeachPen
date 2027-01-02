using System.Runtime.InteropServices;

namespace SmartTeachPen.App;

/// <summary>
/// 全局 Esc。批注层是 Topmost 且常常不持有键盘焦点（主栏要压在它上面），
/// 光靠窗口 KeyDown 收不到 Esc，所以批注期间挂一个低级键盘钩子兜底。
/// </summary>
public sealed class EscHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int VkEscape = 0x1B;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    private IntPtr _handle;
    private HookProc? _proc;

    public event Action? Esc;

    public bool Installed => _handle != IntPtr.Zero;

    public void Install()
    {
        if (_handle != IntPtr.Zero) return;
        if (!PlatformBridge.IsWindows) { PlatformBridge.Unsupported("全局 Esc 钩子（依赖原生窗口焦点走 KeyDown）"); return; }
        _proc = Callback;
        _handle = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
        if (_handle == IntPtr.Zero) Log.Info("Esc 钩子安装失败：" + Marshal.GetLastWin32Error());
    }

    public void Uninstall()
    {
        if (_handle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_handle);
            _handle = IntPtr.Zero;
        }
        _proc = null;
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && wParam == WmKeyDown && Marshal.ReadInt32(lParam) == VkEscape)
                Esc?.Invoke();
        }
        catch
        {
            // 钩子里绝不能把异常抛回系统
        }
        return CallNextHookEx(_handle, nCode, wParam, lParam);
    }

    public void Dispose() => Uninstall();
}
