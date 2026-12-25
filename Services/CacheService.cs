using System.Diagnostics;
using System.IO;

namespace SmartTeachPen.Services;

/// <summary>本地缓存与日志：真实统计占用、真实清理、按保留天数裁剪日志。</summary>
public static class CacheService
{
    public static string Root =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");

    public static string CacheDir => Path.Combine(Root, "Cache");
    public static string LogDir => Path.Combine(Root, "logs");
    public static string CachePathDisplay => @"%LOCALAPPDATA%\SmartTeachPen\Cache";

    public static long GetSize()
    {
        long total = 0;
        total += DirSize(CacheDir);
        total += DirSize(LogDir);
        total += TempTtsSize();
        return total;
    }

    private static long DirSize(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
        }
        catch { return 0; }
    }

    private static long TempTtsSize()
    {
        try
        {
            return Directory.EnumerateFiles(Path.GetTempPath(), "stp_tts_*")
                .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
        }
        catch { return 0; }
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / 1024d / 1024 / 1024:0.0} GB",
        >= 1024L * 1024 => $"{bytes / 1024d / 1024:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0.0} KB",
        _ => $"{bytes} B"
    };

    /// <summary>清空缓存目录（含导出图、临时音频）。返回释放的字节数与删除文件数。</summary>
    public static (int Files, long Bytes) Clean()
    {
        var before = GetSize();
        int count = 0;

        foreach (var dir in new[] { CacheDir })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToArray())
                {
                    try { File.Delete(f); count++; } catch { }
                }
            }
            catch { }
        }

        try
        {
            foreach (var f in Directory.EnumerateFiles(Path.GetTempPath(), "stp_tts_*").ToArray())
            {
                try { File.Delete(f); count++; } catch { }
            }
        }
        catch { }

        var after = GetSize();
        return (count, Math.Max(0, before - after));
    }

    /// <summary>按保留天数删除旧日志，0 表示永久保留。返回删除数量。</summary>
    public static int PruneLogs(int keepDays)
    {
        if (keepDays <= 0) return 0;
        var removed = 0;
        try
        {
            if (!Directory.Exists(LogDir)) return 0;
            var limit = DateTime.Now.AddDays(-keepDays);
            foreach (var f in Directory.EnumerateFiles(LogDir, "*.log", SearchOption.AllDirectories).ToArray())
            {
                try
                {
                    if (File.GetLastWriteTime(f) < limit) { File.Delete(f); removed++; }
                }
                catch { }
            }
        }
        catch { }
        return removed;
    }

    public static void OpenCacheFolder()
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{CacheDir}\"") { UseShellExecute = true });
        }
        catch { }
    }

    /// <summary>崩溃日志落盘（受“崩溃日志”开关控制）。</summary>
    public static void WriteCrashLog(string text)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            File.AppendAllText(Path.Combine(LogDir, "crash.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + text + Environment.NewLine + Environment.NewLine);
        }
        catch { }
    }
}
