using System.Diagnostics;

namespace SmartTeachPen.App;

/// <summary>
/// 便携版路径约定：exe 旁边只放一个 data 文件夹，所有可变数据（配置、日志、插件、主题、批注、缓存）全在里面，
/// 桌面上不会散出 config / logs 这些目录。删掉 data，下次启动就当成全新安装，重走欢迎向导。
///
/// exe 所在目录写不进去（Program Files、AppImage 只读挂载等）时，自动回退到 %LOCALAPPDATA%\SmartTeachPen，
/// 内部结构不变。调试时可用环境变量 STP_HOME 直接把数据目录指到任意位置。
/// </summary>
public static class AppPaths
{
    public static string BaseDir { get; } =
        AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>老版本（1.1.00 及以前）固定放在这里，迁移时从这里搬。</summary>
    public static string LegacyRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");

    /// <summary>数据根，就是那个 data 文件夹本身。</summary>
    public static string Root { get; } = ResolveRoot();

    /// <summary>true 表示便携布局（数据在 exe 旁边的 data 里），false 表示回退到了用户目录。</summary>
    public static bool Portable { get; } = !string.Equals(Root, LegacyRoot, StringComparison.OrdinalIgnoreCase);

    public static string Data => Root;
    public static string Config => Path.Combine(Root, "config");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Plugins => Path.Combine(Root, "plugins");
    public static string Themes => Path.Combine(Root, "themes");
    public static string Annotation => Path.Combine(Root, "annotation");
    public static string Screenshots => Path.Combine(Root, "screenshots");
    public static string WeatherCache => Path.Combine(Root, "weather.json");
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

        return CanWrite(BaseDir) ? Path.Combine(BaseDir, "data") : LegacyRoot;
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
        foreach (var d in new[] { Root, Config, Logs, Plugins, Themes, Annotation, Screenshots })
            Directory.CreateDirectory(d);
    }

    /// <summary>
    /// 启动时的一步迁移，失败只记日志、不影响启动：
    /// 1) 上一版把 config / logs 摊在 exe 旁边，现在收进 data；
    /// 2) 更早的版本整套放在 %LOCALAPPDATA%\SmartTeachPen，便携 data 还是空的就整份复制过来（只复制，不动源）。
    /// </summary>
    public static void MigrateLegacyIfNeeded()
    {
        if (!Portable) return;

        // 1) exe 旁边的 config / logs 收进 data（旧便携布局），外层的算「正在用的」，覆盖 data 里的旧备份
        MoveInto(Path.Combine(BaseDir, "config"), Config, overwrite: true);
        MoveInto(Path.Combine(BaseDir, "logs"), Logs, overwrite: false);

        // 旧版本散落在 exe 旁边的零碎文件也一起收进来
        foreach (var name in new[] { "themes" })
            MoveInto(Path.Combine(BaseDir, name), Path.Combine(Root, name), overwrite: false);
        foreach (var name in new[] { "app.json", "students.txt", "ui.json" })
        {
            var src = Path.Combine(BaseDir, name);
            if (!File.Exists(src)) continue;
            try
            {
                Directory.CreateDirectory(Root);
                if (!File.Exists(Path.Combine(Root, name))) File.Move(src, Path.Combine(Root, name));
            }
            catch
            {
                /* 挪不动就先留着 */
            }
        }

        // 2) 老位置（LocalAppData）整套数据：只补 data 里缺的文件，绝不覆盖当前正在用的
        try
        {
            var mark = Path.Combine(Root, ".migrated");
            var oldMark = Path.Combine(BaseDir, ".stp-migrated");
            if (File.Exists(mark) || File.Exists(oldMark)) return;

            var legacyData = Path.Combine(LegacyRoot, "data");
            var legacyConfig = Path.Combine(LegacyRoot, "config");
            if (!Directory.Exists(legacyData) && !Directory.Exists(legacyConfig))
            {
                File.WriteAllText(mark, DateTime.Now.ToString("O"));
                return;
            }

            if (Directory.Exists(legacyData)) CopyMissing(legacyData, Root);
            if (Directory.Exists(legacyConfig)) CopyMissing(legacyConfig, Config);

            File.WriteAllText(mark, DateTime.Now.ToString("O"));
            Log.Info($"已把老数据从 {LegacyRoot} 补到 {Root}（只补缺，源目录保持不动）");
        }
        catch (Exception ex)
        {
            Log.Error("迁移老数据失败，继续用现有数据启动", ex);
        }
    }

    /// <summary>把 src 里的东西并进 dst，成功后删掉 src。overwrite=true 表示 src 是「正在用的」，覆盖 dst 里的同名文件。</summary>
    private static void MoveInto(string src, string dst, bool overwrite)
    {
        if (!Directory.Exists(src)) return;
        if (string.Equals(src.TrimEnd(Path.DirectorySeparatorChar), dst.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(src, file);
                var target = Path.Combine(dst, rel);
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (overwrite || !File.Exists(target)) File.Copy(file, target, true);
            }

            Directory.Delete(src, true);
        }
        catch
        {
            /* 搬不动的就先留着，不影响启动 */
        }
    }

    /// <summary>只补 dst 里没有的文件，已存在的（当前正在用的）一律不动。</summary>
    private static void CopyMissing(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file);
            var target = Path.Combine(dst, rel);
            if (File.Exists(target)) continue;
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.Copy(file, target, false);
        }
    }
}

/// <summary>极简日志：追加到 data\logs\app-yyyyMMdd.log，出问题先看这里。</summary>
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
