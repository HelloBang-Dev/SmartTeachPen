namespace SmartTeachPen.App;

/// <summary>
/// 平台差异的唯一判定口。Windows 上走原生 Win32（置顶、穿透、GDI 抓屏、键盘钩子、EDID 测屏），
/// 其它平台统一走 Avalonia 自带能力或降级路径，缺功能只在日志里提示一次，不抛异常。
/// </summary>
public static class PlatformBridge
{
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsMacOS => OperatingSystem.IsMacOS();
    public static bool IsLinux => OperatingSystem.IsLinux();

    public static string Name => IsWindows ? "Windows" : IsMacOS ? "macOS" : IsLinux ? "Linux" : "Unknown";

    /// <summary>完整原生能力的平台（置顶、点击穿透、GDI 抓屏、全局按键钩子、EDID、注册表）。</summary>
    public static bool HasNativeDesktop => IsWindows;

    /// <summary>跨进程同步对象的名字前缀：Windows 用 Local\ 做会话隔离，Unix 上名字里不允许反斜杠。</summary>
    public static string Scope => IsWindows ? @"Local\" : "";

    private static readonly HashSet<string> Warned = new(StringComparer.Ordinal);

    /// <summary>同一个功能只在日志里提示一次，免得每帧刷屏。</summary>
    public static void Unsupported(string feature)
    {
        lock (Warned)
        {
            if (!Warned.Add(feature)) return;
        }
        try { Log.Info($"[platform] {feature} 在 {Name} 上不可用，已降级跳过"); } catch { }
    }
}
