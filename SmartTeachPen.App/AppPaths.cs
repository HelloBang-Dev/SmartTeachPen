using System.Diagnostics;

namespace SmartTeachPen.App;

/// <summary>
/// 路径约定（1.1.01 起改成「便携优先」）：
/// exe 同级目录能写 → data / config / logs 就建在 exe 旁边，用户一眼能看到、直接删；
/// 放 Program Files、AppImage 只读挂载这类写不进去的位置，自动回退到 %LOCALAPPDATA%\SmartTeachPen。
/// 调试时可用环境变量 STP_HOME 直接指定根目录。
/// </summary>
public static class AppPaths
{
    public static string BaseDir { get; } =
        AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>老版本（1.1.00 及以前）固定放在这里，迁移时从这里搬。</summary>
    public static string LegacyRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");

    public static string Root { get; } = ResolveRoot();

    /// <summary>true 表示数据就在 exe 旁边（便携），false 表示回退到了用户目录。</summary>
    public static bool Portable { get; } = string.Equals(Root, BaseDir, StringComparison.OrdinalIgnoreCase);

    public static string Data => Path.Combine(Root, "data");
    public static string Config => Path.Combine(Root, "config");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Plugins => Path.Combine(Data, "plugins");
    public static string Themes => Path.Combine(Data, "themes");
    public static string Annotation => Path.Combine(Data, "annotation");
    public static string Screenshots => Path.Combine(Data, "screenshots");
    public static string WeatherCache => Path.Combine(Data, "weather.json");
    public static string ConfigFile => Path.Combine(Config, "app.json");

    public static string AppLogo => Path.Combine(BaseDir, "Assets", "AppLogo.ico");
    public static string AppExe => Environment.ProcessPath ?? Path.Combine(BaseDir, "SmartTeachPen.exe");

    private static string ResolveRoot()
    {
        var env = Environment.GetEnvironmentVariable("STP_HOME");
        if (!string.IsNullOrWhiteSpace(env))
        {
            try { return Path.GetFullPath(env); } catch { /* 非法路径就当没设 */ }
        }

        return CanWrite(BaseDir) ? BaseDir : LegacyRoot;
    }

    /// <summary>试写一个探针文件判断目录能不能写；探针立刻删除，不留痕迹。</summary>
    private static bool CanWrite(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, ".stp-write-probe");
            using (new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void EnsureAll()
    {
        foreach (var d in new[] { Root, Data, Config, Logs, Plugins, Themes, Annotation, Screenshots })
            Directory.CreateDirectory(d);
    }

    /// <summary>
    /// 从老位置搬一次数据（插件、主题、批注、配置）。只复制不删源，失败也不影响启动。
    /// 便携目录已经有 data 就不搬，避免覆盖用户后来放到 exe 旁边的资料。
    /// </summary>
    public static void MigrateLegacyIfNeeded()
    {
        try
        {
            if (string.Equals(Root, LegacyRoot, StringComparison.OrdinalIgnoreCase)) return;
            if (Directory.Exists(Data)) return;
            if (File.Exists(Path.Combine(Root, ".stp-migrated"))) return;

            var legacyData = Path.Combine(LegacyRoot, "data");
            var legacyConfig = Path.Combine(LegacyRoot, "config");
            if (!Directory.Exists(legacyData) && !Directory.Exists(legacyConfig)) return;

            if (Directory.Exists(legacyData)) CopyDir(legacyData, Data);
            if (Directory.Exists(legacyConfig)) CopyDir(legacyConfig, Config);

            File.WriteAllText(Path.Combine(Root, ".stp-migrated"), DateTime.Now.ToString("O"));
            Log.Info($"已把老数据从 {LegacyRoot} 复制到 {Root}（源目录保持不动）");
        }
        catch (Exception ex)
        {
            Log.Error("迁移老数据失败，继续用空数据启动", ex);
        }
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file);
            var target = Path.Combine(dst, rel);
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.Copy(file, target, true);
        }
    }
}

/// <summary>极简日志：追加到 logs\app-yyyyMMdd.log，出问题先看这里。</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERR ", ex is null ? message : $"{message} :: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Logs);
            var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
            lock (Gate) File.AppendAllText(Path.Combine(AppPaths.Logs, $"app-{DateTime.Now:yyyyMMdd}.log"), line);
            Debug.WriteLine(line.Trim());
        }
        catch
        {
            /* 日志不许把主流程带崩 */
        }
    }
}
