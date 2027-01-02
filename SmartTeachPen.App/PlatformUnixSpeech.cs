using System.Diagnostics;
using System.Text;

namespace SmartTeachPen.App;

/// <summary>
/// Linux/macOS 的系统语音。Linux 优先 speech-dispatcher（spd-say，能排队、与桌面音量联动），
/// 没有就退 espeak-ng；macOS 用系统 say。都不需要额外依赖，装了什么用什么。
/// </summary>
internal static class PlatformUnixSpeech
{
    private static readonly object Gate = new();
    private static bool _warned;

    internal static void Speak(string text, int rate, string voice, int volume)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Task.Run(() =>
        {
            lock (Gate)
            {
                try
                {
                    if (PlatformBridge.IsMacOS) SpeakMac(text, rate, voice);
                    else SpeakLinux(text, rate, voice);
                }
                catch (Exception ex)
                {
                    if (!_warned) { _warned = true; Log.Warn($"系统语音不可用：{ex.Message}"); }
                }
            }
        });
    }

    private static void SpeakMac(string text, int rate, string voice)
    {
        // SAPI 的 -10..10 映射到 say 的约 90..330 字/分钟
        var wpm = Math.Clamp(180 + rate * 15, 90, 330);
        var args = new List<string> { "-r", wpm.ToString() };
        if (!string.IsNullOrWhiteSpace(voice)) { args.Add("-v"); args.Add(voice); }
        args.Add(text);
        Run("/usr/bin/say", args.ToArray());
    }

    private static void SpeakLinux(string text, int rate, string voice)
    {
        if (Has("spd-say"))
        {
            // spd-say 的 -50..50 是语速，-100..100 是音量
            var args = new List<string> { "-r", Math.Clamp(rate * 4, -50, 50).ToString() };
            if (!string.IsNullOrWhiteSpace(voice)) { args.Add("-l"); args.Add(VoiceToLang(voice)); }
            args.Add(text);
            if (Run("/usr/bin/spd-say", args.ToArray())) return;
            if (Run("/usr/bin/spd-say", args.Skip(2).ToArray())) return;
        }
        if (Has("espeak-ng"))
        {
            var args = new List<string> { "-s", Math.Clamp(160 + rate * 15, 80, 450).ToString() };
            if (!string.IsNullOrWhiteSpace(voice) && !voice.Contains("默认", StringComparison.Ordinal))
                args.AddRange(new[] { "-v", voice });
            args.Add(text);
            Run("/usr/bin/espeak-ng", args.ToArray());
            return;
        }
        if (!_warned) { _warned = true; Log.Warn("没找到 spd-say 或 espeak-ng，系统语音不可用（可装 speech-dispatcher）"); }
    }

    private static string VoiceToLang(string voice)
    {
        // 语音名里带 zh / en 之类就直接当语言用，否则按中文
        var v = voice.Trim();
        if (v.Contains("zh", StringComparison.OrdinalIgnoreCase) || v.Contains("中文", StringComparison.Ordinal)
            || v.Contains("普通话", StringComparison.Ordinal) || v.Contains("粤", StringComparison.Ordinal))
            return "zh";
        if (v.Contains("en", StringComparison.OrdinalIgnoreCase)) return "en";
        return "zh";
    }

    private static bool Run(string file, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return false;
            p.WaitForExit(30000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    private static bool Has(string name)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        foreach (var d in dirs)
        {
            try { if (File.Exists(Path.Combine(d, name))) return true; } catch { }
        }
        return name switch
        {
            "spd-say" => File.Exists("/usr/bin/spd-say"),
            "espeak-ng" => File.Exists("/usr/bin/espeak-ng"),
            _ => false
        };
    }

    /// <summary>可选语音列表：macOS 解析 say -v ?，Linux 解析 espeak-ng --voices。</summary>
    internal static List<string> Voices()
    {
        var list = new List<string>();
        try
        {
            if (PlatformBridge.IsMacOS)
            {
                foreach (var line in Output("/usr/bin/say", "-v", "?"))
                {
                    var name = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                    if (name.Length > 0 && !list.Contains(name)) list.Add(name);
                }
            }
            else
            {
                foreach (var line in Output("/usr/bin/espeak-ng", "--voices"))
                {
                    var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (cols.Length < 4 || cols[1] != "zh") continue;
                    var name = cols[^1];
                    if (!list.Contains(name)) list.Add(name);
                }
            }
        }
        catch { }
        if (list.Count == 0) list.Add("系统默认语音");
        return list;
    }

    private static List<string> Output(string file, params string[] args)
    {
        var result = new List<string>();
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return result;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            foreach (var line in text.Split('\n'))
            {
                var t = line.Trim('\r', ' ', '\t');
                if (t.Length > 0) result.Add(t);
            }
        }
        catch { }
        return result;
    }
}
