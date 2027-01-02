using System.Diagnostics;

namespace SmartTeachPen.App;

/// <summary>路径约定：程序目录只读放 exe 与资源，可变数据统一在 %LOCALAPPDATA%\SmartTeachPen。</summary>
public static class AppPaths
{
    public static string BaseDir { get; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, '\\');

    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");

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

    public static void EnsureAll()
    {
        foreach (var d in new[] { Root, Data, Config, Logs, Plugins, Themes, Annotation, Screenshots })
            Directory.CreateDirectory(d);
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
        catch { /* 日志不许把主流程带崩 */ }
    }
}
