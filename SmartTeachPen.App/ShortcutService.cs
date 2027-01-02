using Microsoft.Win32;

namespace SmartTeachPen.App;

/// <summary>桌面快捷方式（.lnk）与开机自启，都走系统原生机制，不留自造启动项。</summary>
public static class ShortcutService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "SmartTeachPen";

    public static bool CreateDesktopShortcut()
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixShortcuts.CreateDesktopShortcut(AppPaths.AppExe);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return MakeShortcut(Path.Combine(desktop, $"{AppName}.lnk"), "SmartTeachPen 教学批注");
    }

    public static string DesktopLink => PlatformBridge.IsWindows
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk")
        : PlatformUnixShortcuts.DesktopLink;

    public static string StartMenuLink => PlatformBridge.IsWindows
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk")
        : PlatformUnixShortcuts.StartMenuLink;

    public static bool DesktopShortcutExists => File.Exists(DesktopLink);
    public static bool StartMenuShortcutExists => File.Exists(StartMenuLink);

    public static bool CreateStartMenuShortcut() => PlatformBridge.IsWindows
        ? MakeShortcut(StartMenuLink, "SmartTeachPen 教学批注")
        : PlatformUnixShortcuts.CreateStartMenuShortcut(AppPaths.AppExe);

    public static bool RemoveShortcut(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"删除快捷方式失败：{path}", ex);
            return false;
        }
    }

    private static bool MakeShortcut(string link, string description)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return false;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic sc = shell.CreateShortcut(link);
            sc.TargetPath = AppPaths.AppExe;
            sc.WorkingDirectory = AppPaths.BaseDir;
            sc.IconLocation = $"{AppPaths.AppExe},0";
            sc.Description = description;
            sc.Save();

            Log.Info($"快捷方式已创建：{link}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"创建快捷方式失败：{link}", ex);
            return false;
        }
    }

    // ── URL 协议：smartteachpen:// 交给本应用，第三方网页/应用可以直接唤起 ──────────

    public const string Scheme = "smartteachpen";
    private const string SchemeKey = $@"Software\Classes\{Scheme}";

    public static bool IsUrlProtocolRegistered()
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixShortcuts.IsUrlProtocolRegistered();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{SchemeKey}\shell\open\command");
            return key?.GetValue(null) is string;
        }
        catch { return false; }
    }

    public static bool RegisterUrlProtocol()
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixShortcuts.RegisterUrlProtocol(AppPaths.AppExe);
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(SchemeKey);
            if (root is null) return false;
            root.SetValue(null, "URL:SmartTeachPen 教学批注");
            root.SetValue("URL Protocol", string.Empty);

            using var icon = Registry.CurrentUser.CreateSubKey($@"{SchemeKey}\DefaultIcon");
            icon?.SetValue(null, $"{AppPaths.AppExe},0");

            using var cmd = Registry.CurrentUser.CreateSubKey($@"{SchemeKey}\shell\open\command");
            cmd?.SetValue(null, $"\"{AppPaths.AppExe}\" \"%1\"");

            Log.Info($"已注册 URL 协议：{Scheme}://");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("注册 URL 协议失败", ex);
            return false;
        }
    }

    public static bool UnregisterUrlProtocol()
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixShortcuts.UnregisterUrlProtocol();
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(SchemeKey, throwOnMissingSubKey: false);
            Log.Info($"已注销 URL 协议：{Scheme}://");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("注销 URL 协议失败", ex);
            return false;
        }
    }

    public static bool SetAutoStart(bool on)
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixShortcuts.SetAutoStart(on, AppPaths.AppExe);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return false;

            if (on) key.SetValue(AppName, $"\"{AppPaths.AppExe}\"");
            else key.DeleteValue(AppName, throwOnMissingValue: false);

            Log.Info($"开机自启：{(on ? "开" : "关")}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("设置开机自启失败", ex);
            return false;
        }
    }

    public static bool IsAutoStartOn()
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixShortcuts.IsAutoStartOn();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(AppName) is string;
        }
        catch { return false; }
    }
}
