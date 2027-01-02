using Avalonia;
using Avalonia.Controls;

namespace SmartTeachPen.App;

/// <summary>
/// 非 Windows 的剪贴板兜底。Avalonia 11 的 IClipboard 只能稳定地搬文本（图片走的是 12 才有的 DataTransfer），
/// 而抓屏本来就先落盘成 PNG，所以这里把文件路径写进剪贴板，粘到哪里都能拿到图。
/// </summary>
internal static class PlatformClipboard
{
    internal static async void PutImageAsPath(string pngPath, Visual? anchor)
    {
        if (string.IsNullOrWhiteSpace(pngPath)) return;
        try
        {
            var top = TopLevel.GetTopLevel(anchor);
            if (top?.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(pngPath);
            Log.Info($"剪贴板写入截图路径：{pngPath}");
        }
        catch (Exception ex) { Log.Warn($"写剪贴板失败：{ex.Message}"); }
    }
}
