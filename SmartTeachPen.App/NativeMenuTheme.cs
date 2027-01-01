using System;
using System.Runtime.InteropServices;

namespace SmartTeachPen.App;

/// <summary>
/// 让 Win32 托盘菜单跟随 STP 的暗色外观（uxtheme 未文档化序数，失败就退回系统默认）。
/// </summary>
internal static class NativeMenuTheme
{
    [DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();

    public static void Apply(bool dark)
    {
        try
        {
            // 0 = 跟随系统，1 = 允许暗色，2 = 强制暗色
            SetPreferredAppMode(dark ? 2 : 0);
            FlushMenuThemes();
        }
        catch { }
    }
}
