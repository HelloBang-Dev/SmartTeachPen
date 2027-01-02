using System.Diagnostics;
using System.Text;

namespace SmartTeachPen.App;

/// <summary>
/// Linux 的 .desktop 与 macOS 的 LaunchAgent 落地：桌面快捷方式、应用菜单项、URL 协议、开机自启。
/// 这里不碰注册表，全部写用户目录下的标准文件，失败一律返回 false 不抛。
/// </summary>
internal static class PlatformUnixShortcuts
{
    private const string AppId = "smartteachpen";

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    internal static string LinuxDesktopFile => Path.Combine(Home, "Desktop", "SmartTeachPen.desktop");
    internal static string LinuxMenuFile => Path.Combine(Home, ".local", "share", "applications", $"{AppId}.desktop");
    internal static string LinuxAutoStartFile => Path.Combine(Home, ".config", "autostart", $"{AppId}.desktop");
    internal static string MacAgentFile => Path.Combine(Home, "Library", "LaunchAgents", "ink.kina.stp.smartteachpen.plist");

    /// <summary>当前平台上的「桌面快捷方式」文件位置。</summary>
    internal static string DesktopLink => PlatformBridge.IsMacOS
        ? Path.Combine(Home, "Desktop", "SmartTeachPen")     // 符号链接
        : LinuxDesktopFile;

    internal static string StartMenuLink => PlatformBridge.IsMacOS ? MacAgentFile : LinuxMenuFile;

    private static string DesktopEntry(string appExe, bool protocol)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[Desktop Entry]");
        sb.AppendLine("Type=Application");
        sb.AppendLine("Name=SmartTeachPen");
        sb.AppendLine("Comment=教学批注与课堂看板");
        sb.AppendLine($"Exec=\"{appExe}\" %u");
        sb.AppendLine("Terminal=false");
        sb.AppendLine("StartupNotify=false");
        sb.AppendLine("Categories=Education;");
        sb.AppendLine("StartupWMClass=SmartTeachPen");
        if (protocol) sb.AppendLine($"MimeType=x-scheme-handler/{ShortcutService.Scheme};");
        return sb.ToString();
    }

    private static bool Write(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            if (PlatformBridge.IsLinux) Run($"chmod +x '{path}'");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"写入 {path} 失败", ex);
            return false;
        }
    }

    internal static bool CreateDesktopShortcut(string appExe)
    {
        if (PlatformBridge.IsMacOS)
        {
            // macOS 的「桌面快捷方式」就是一个指向 .app 可执行文件的符号链接
            try
            {
                var link = DesktopLink;
                if (File.Exists(link) || Directory.Exists(link)) File.Delete(link);
                File.CreateSymbolicLink(link, appExe);
                return true;
            }
            catch (Exception ex) { Log.Error("创建 macOS 桌面链接失败", ex); return false; }
        }
        return Write(LinuxDesktopFile, DesktopEntry(appExe, protocol: true));
    }

    internal static bool CreateStartMenuShortcut(string appExe)
    {
        if (PlatformBridge.IsMacOS) return SetAutoStart(true, appExe);
        var ok = Write(LinuxMenuFile, DesktopEntry(appExe, protocol: true));
        Run($"update-desktop-database '{Path.Combine(Home, ".local", "share", "applications")}'");
        return ok;
    }

    internal static bool RemoveShortcut(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path)) File.Delete(path);
            return true;
        }
        catch (Exception ex) { Log.Error($"删除快捷方式失败：{path}", ex); return false; }
    }

    internal static bool IsUrlProtocolRegistered()
    {
        if (PlatformBridge.IsMacOS) return false; // 协议靠 Info.plist，在打包阶段完成
        try
        {
            return File.Exists(LinuxMenuFile)
                && File.ReadAllText(LinuxMenuFile).Contains($"x-scheme-handler/{ShortcutService.Scheme}", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    internal static bool RegisterUrlProtocol(string appExe)
    {
        if (PlatformBridge.IsMacOS) { PlatformBridge.Unsupported("macOS 的 URL 协议需要在 Info.plist 里声明"); return false; }
        var ok = Write(LinuxMenuFile, DesktopEntry(appExe, protocol: true));
        Run($"xdg-mime default {AppId}.desktop x-scheme-handler/{ShortcutService.Scheme}");
        return ok;
    }

    internal static bool UnregisterUrlProtocol()
    {
        if (PlatformBridge.IsMacOS) return false;
        try
        {
            if (File.Exists(LinuxMenuFile)) File.Delete(LinuxMenuFile);
            return true;
        }
        catch { return false; }
    }

    internal static bool SetAutoStart(bool on, string appExe)
    {
        if (PlatformBridge.IsMacOS)
        {
            if (!on) return RemoveShortcut(MacAgentFile);
            var plist = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                    <key>Label</key><string>ink.kina.stp.smartteachpen</string>
                    <key>ProgramArguments</key><array><string>{appExe}</string></array>
                    <key>RunAtLoad</key><true/>
                </dict>
                </plist>
                """;
            var ok = Write(MacAgentFile, plist);
            Run($"launchctl unload '{MacAgentFile}' 2>/dev/null; launchctl load '{MacAgentFile}'");
            return ok;
        }

        if (!on) return RemoveShortcut(LinuxAutoStartFile);
        return Write(LinuxAutoStartFile, DesktopEntry(appExe, protocol: false));
    }

    internal static bool IsAutoStartOn()
    {
        try
        {
            var path = PlatformBridge.IsMacOS ? MacAgentFile : LinuxAutoStartFile;
            return File.Exists(path) && new FileInfo(path).Length > 0;
        }
        catch { return false; }
    }

    private static void Run(string command)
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
            p?.WaitForExit(4000);
        }
        catch { }
    }
}
