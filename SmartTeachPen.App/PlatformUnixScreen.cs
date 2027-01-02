using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SmartTeachPen.App;

/// <summary>
/// Linux / macOS 的抓屏：调系统自带或常见截图工具抓一张全屏 PNG，再用 Avalonia 解码裁出需要的区域。
/// 这样 X11 与 Wayland 走同一条路，Wayland 下没有全局抓屏协议，靠的是这些工具自身的门户授权。
/// </summary>
internal static class PlatformUnixScreen
{
    internal static CapturedShot? Capture(PixelRect area)
    {
        if (area.Width <= 0 || area.Height <= 0) return null;
        var tmp = Path.Combine(Path.GetTempPath(), $"stp-shot-{Guid.NewGuid():N}.png");
        try
        {
            if (!Grab(tmp)) return null;
            return Cut(tmp, area);
        }
        catch (Exception ex)
        {
            Log.Warn($"抓屏失败：{ex.Message}");
            return null;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static string[] Candidates(string path) => PlatformBridge.IsMacOS
        ? new[] { $"screencapture -x -t png '{path}'" }
        : new[]
        {
            $"grim '{path}'",                          // wlroots / 纯 Wayland
            $"gnome-screenshot -f '{path}'",            // GNOME
            $"spectacle -b -n -o '{path}'",             // KDE
            $"scrot -o '{path}'",                       // X11 通用
            $"import -window root '{path}'",            // ImageMagick
            $"ksnip -f -o '{path}'",                    // 跨桌面截图工具
            $"xfce4-screenshooter -f -s '{path}'",      // XFCE
            $"gnome-screenshot -f '{path}' -d 0",
        };

    private static bool Grab(string path)
    {
        foreach (var cmd in Candidates(path))
        {
            if (Shell(cmd) && new FileInfo(path) is { Exists: true, Length: > 1024 })
                return true;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
        Log.Warn("抓屏失败：没找到可用的截图工具（grim / gnome-screenshot / spectacle / scrot / import / ksnip / xfce4-screenshooter）。"
               + " Wayland 会话还需要在系统设置 › 隐私里允许本应用录制屏幕。");
        return false;
    }

    private static bool Shell(string command)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("/bin/sh", $"-c \"{command.Replace("\"", "\\\"")}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (p is null) return false;
            if (!p.WaitForExit(8000))
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    private static CapturedShot? Cut(string path, PixelRect area)
    {
        using var bmp = new Bitmap(path);
        var pw = bmp.PixelSize.Width;
        var ph = bmp.PixelSize.Height;
        if (pw <= 0 || ph <= 0) return null;

        var stride = pw * 4;
        var src = Marshal.AllocHGlobal(stride * ph);
        try
        {
            bmp.CopyPixels(new PixelRect(0, 0, pw, ph), src, stride * ph, stride);

            var x = Math.Clamp(area.X, 0, pw - 1);
            var y = Math.Clamp(area.Y, 0, ph - 1);
            var w = Math.Min(area.Width, pw - x);
            var h = Math.Min(area.Height, ph - y);
            if (w <= 0 || h <= 0) return null;

            var outBuf = new byte[w * 4 * h];
            for (var row = 0; row < h; row++)
                Marshal.Copy(src + (y + row) * stride + x * 4, outBuf, row * w * 4, w * 4);

            // Skia 解码出来可能是 RGBA，统一成 BGRA
            if (bmp.Format is null || bmp.Format.Value != PixelFormat.Bgra8888)
            {
                for (var i = 0; i + 3 < outBuf.Length; i += 4)
                    (outBuf[i], outBuf[i + 2]) = (outBuf[i + 2], outBuf[i]);
            }

            return new CapturedShot { Bgra = outBuf, Width = w, Height = h };
        }
        finally { Marshal.FreeHGlobal(src); }
    }
}
