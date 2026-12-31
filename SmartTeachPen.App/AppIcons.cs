using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SmartTeachPen.App;

/// <summary>
/// 应用图标统一出口：全部从程序内嵌资源读取，
/// 保证 exe、任务栏、标题栏、托盘、设置页、插件宿主都显示同一枚官方图标。
/// </summary>
internal static class AppIcons
{
    private static WindowIcon? _window;
    private static Bitmap? _mark;

    /// <summary>窗口 / 托盘图标（多尺寸 .ico，Windows 按 DPI 自动挑合适的那一帧）。</summary>
    public static WindowIcon Window => _window ??= LoadWindow();

    /// <summary>界面里当品牌小图用的位图（标题栏、关于页等）。</summary>
    public static Bitmap Mark => _mark ??= LoadMark();

    private static WindowIcon LoadWindow()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/AppLogo.ico"));
            return new WindowIcon(stream);
        }
        catch
        {
            return new WindowIcon(AppPaths.AppLogo);
        }
    }

    private static Bitmap LoadMark()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/logo.png"));
            return new Bitmap(stream);
        }
        catch
        {
            return new Bitmap(AppPaths.AppLogo);
        }
    }
}
