using System.Diagnostics;
using System.Security.Principal;
using Avalonia.Threading;
using Microsoft.Win32;

namespace SmartTeachPen.App;

/// <summary>一条 PPT 环境体检结果。</summary>
public enum PptState { Ok, Warn, Bad }

public sealed record PptCheck(string Name, PptState State, string Detail);

/// <summary>
/// PPT 环境体检与一键修复。
/// 依据 Inkeys 知识库那四篇（COM 注册损坏 / Office 非要管理员 / Flash 控件 / pptx 视频卡顿）：
/// 教室机上放映按钮点了没反应，九成是这四件事之一，所以把判断直接做进应用主体，别让老师自己去翻注册表。
/// </summary>
public static class PptEnv
{
    private const string OfficeProgId = "PowerPoint.Application";
    private const string WpsProgId = "KWPP.Application";
    private const string FlashClsid = "{D27CDB6E-AE6D-11CF-96B8-444553540000}";

    /// <summary>当前进程是不是管理员。</summary>
    public static bool IsElevated
    {
        get
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    /// <summary>体检四项：Office COM / WPS COM / 管理员运行标志 / Flash 控件。</summary>
    public static List<PptCheck> Scan()
    {
        if (!PlatformBridge.IsWindows) return new();
        var list = new List<PptCheck>();

        var office = ProbeCom(OfficeProgId);
        list.Add(new PptCheck("PowerPoint COM", office.Ok ? PptState.Ok : PptState.Bad, office.Detail));

        var wps = ProbeCom(WpsProgId);
        list.Add(new PptCheck("WPS 演示 COM", wps.Ok ? PptState.Ok : PptState.Warn, wps.Detail));

        var layers = LayerEntries();
        var user = layers.Count(x => x.Hive == "HKCU");
        var machine = layers.Count(x => x.Hive == "HKLM");
        list.Add(new PptCheck("以管理员运行的标志",
            layers.Count == 0 ? PptState.Ok : (user > 0 ? PptState.Bad : PptState.Warn),
            layers.Count == 0
                ? "没有 RUNASADMIN 残留，Office 能以普通权限启动"
                : $"发现 {layers.Count} 条 RUNASADMIN（当前用户 {user} 条 · 本机 {machine} 条）"));

        var flash = ProbeFlash();
        list.Add(new PptCheck("Flash 控件", flash.Ok ? PptState.Ok : PptState.Warn, flash.Detail));

        return list;
    }

    /// <summary>只读一行摘要，塞进诊断信息用。</summary>
    public static string Summary()
    {
        try
        {
            return string.Join(" · ", Scan().Select(c => $"{c.Name} {(c.State == PptState.Ok ? "OK" : c.State == PptState.Warn ? "注意" : "异常")}"));
        }
        catch (Exception ex)
        {
            return $"PPT 体检失败：{ex.GetType().Name} {ex.Message}";
        }
    }

    // ---------------- COM ----------------

    private static (bool Ok, string Detail) ProbeCom(string progId)
    {
        try
        {
            var type = Type.GetTypeFromProgID(progId);
            if (type is null) return (false, $"ProgID {progId} 没注册（系统里读不到这个 COM）");

            var clsid = type.GUID.ToString("B").ToUpperInvariant();
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\LocalServer32");
            var raw = key?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(raw)) return (false, $"{progId} 有 CLSID 但 LocalServer32 是空的，注册表被写坏了");

            var exe = NormalizeExe(raw!);
            if (string.IsNullOrWhiteSpace(exe)) return (false, $"{progId} 的 LocalServer32 读不出 exe 路径：{raw}");
            if (!File.Exists(exe)) return (false, $"{progId} 指向的 {Path.GetFileName(exe)} 已经不在磁盘上（残留注册）");

            var bit = exe.Contains("Program Files (x86)", StringComparison.OrdinalIgnoreCase) ? "32 位" : "64 位";
            return (true, $"{Path.GetFileName(exe)} · {bit} · {exe}");
        }
        catch (Exception ex)
        {
            return (false, $"读取 {progId} 失败：{ex.GetType().Name} {ex.Message}");
        }
    }

    /// <summary>
    /// LocalServer32 里存的是命令行，例如
    /// "C:\Program Files\Microsoft Office\Root\Office16\POWERPNT.EXE" /AUTOMATION，
    /// 直接当路径用会得到 "… /AUTOMATION"，所以先把 exe 那段摘出来。
    /// </summary>
    private static string NormalizeExe(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            return end > 1 ? s[1..end] : s.Trim('"');
        }

        var cut = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return cut > 0 ? s[..(cut + 4)] : s;
    }

    // ---------------- 管理员运行标志 ----------------

    /// <summary>AppCompatFlags\Layers 里跟 PPT 有关的 RUNASADMIN 条目（当前用户 + 本机）。</summary>
    public static List<(string Hive, string Name, string Data)> LayerEntries()
    {
        if (!PlatformBridge.IsWindows) return new();
        var hits = new List<(string, string, string)>();
        foreach (var (hive, root, path) in new[]
        {
            ("HKCU", Registry.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"),
            ("HKLM", Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers")
        })
        {
            try
            {
                using var key = root.OpenSubKey(path);
                if (key is null) continue;
                foreach (var name in key.GetValueNames())
                {
                    if (!IsPptExe(name)) continue;
                    var data = key.GetValue(name) as string ?? "";
                    if (!data.Contains("RUNASADMIN", StringComparison.OrdinalIgnoreCase)) continue;
                    hits.Add((hive, name, data));
                }
            }
            catch { /* 读不到就跳过，别把体检带崩 */ }
        }
        return hits;
    }

    private static bool IsPptExe(string path)
    {
        var f = Path.GetFileName(path);
        return f.Equals("POWERPNT.EXE", StringComparison.OrdinalIgnoreCase)
            || f.Equals("WPP.EXE", StringComparison.OrdinalIgnoreCase)
            || f.Equals("ksolaunch.exe", StringComparison.OrdinalIgnoreCase)
            || f.Equals("wps.exe", StringComparison.OrdinalIgnoreCase)
            || f.Equals("WPSOffice.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>删掉当前用户那层的 RUNASADMIN（不需要管理员），返回删掉的条数。</summary>
    public static int RemoveUserLayers()
    {
        var removed = 0;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", writable: true);
            if (key is null) return 0;
            foreach (var name in key.GetValueNames())
            {
                if (!IsPptExe(name)) continue;
                var data = key.GetValue(name) as string ?? "";
                if (!data.Contains("RUNASADMIN", StringComparison.OrdinalIgnoreCase)) continue;
                try { key.DeleteValue(name, throwOnMissingValue: false); removed++; } catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Error("清除 RUNASADMIN 失败", ex);
        }
        return removed;
    }

    /// <summary>
    /// 本机层（HKLM）要管理员才能删。不重启整个 STP（会和正在跑的自己打架），
    /// 单独提权跑一段一次性脚本，删完父进程重扫一遍看结果。
    /// </summary>
    public static bool FixMachineLayersElevated()
    {
        try
        {
            var script = string.Join(Environment.NewLine,
                "$p = 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\AppCompatFlags\\Layers'",
                "if (Test-Path $p) {",
                "  $names = (Get-Item $p).GetValueNames()",
                "  foreach ($n in $names) {",
                "    if ($n -notmatch '(?i)(POWERPNT|WPP|ksolaunch|wps|WPSOffice)\\.exe$') { continue }",
                "    $v = (Get-ItemProperty -Path $p -Name $n).$n",
                "    if ($v -match 'RUNASADMIN') { Remove-ItemProperty -Path $p -Name $n -ErrorAction SilentlyContinue }",
                "  }",
                "}");

            var tmp = Path.Combine(Path.GetTempPath(), $"stp-ppt-fix-{Guid.NewGuid():N}.ps1");
            File.WriteAllText(tmp, script);

            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{tmp}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var p = Process.Start(psi);
            p?.WaitForExit(20000);
            try { File.Delete(tmp); } catch { }
            Log.Info($"PPT 兼容修复：本机层清理完成，剩余 {LayerEntries().Count(x => x.Hive == "HKLM")} 条");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("提权清理本机层 RUNASADMIN 失败", ex);
            return false;
        }
    }

    // ---------------- Flash ----------------

    private static (bool Ok, string Detail) ProbeFlash()
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{FlashClsid}\InprocServer32");
            var dll = (key?.GetValue(null) as string)?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dll)) return (false, "没装 Flash ActiveX，PPT 里的 Flash 动画会是黑框");
            if (!File.Exists(dll)) return (false, "Flash ActiveX 注册指向的 ocx 已丢失");
            return (true, $"Flash ActiveX 已注册 · {Path.GetFileName(dll)}");
        }
        catch (Exception ex)
        {
            return (false, $"读取 Flash 注册失败：{ex.GetType().Name} {ex.Message}");
        }
    }
}
