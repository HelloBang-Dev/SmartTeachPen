using System.Diagnostics;

namespace SmartTeachPen.App;

/// <summary>
/// Linux/macOS 的音频播放。NAudio 的输出设备只在 Windows 上有，这里改成调用系统播放器进程，
/// 按 afplay / ffplay / mpg123 / gst-play / vlc 的顺序挑一个能用的。
/// </summary>
internal static class PlatformUnixAudio
{
    private static Process? _current;
    private static readonly object Gate = new();

    internal static bool Play(string path, Action? onDone = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        Stop();
        foreach (var (file, args) in Candidates(path))
        {
            if (!File.Exists(file)) continue;
            lock (Gate)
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
                    var p = Process.Start(psi);
                    if (p is null) continue;
                    p.EnableRaisingEvents = true;
                    p.Exited += (_, _) =>
                    {
                        try { onDone?.Invoke(); } catch { }
                        try { p.Dispose(); } catch { }
                    };
                    _current = p;
                    Log.Info($"音频播放：{Path.GetFileName(file)}");
                    return true;
                }
                catch { }
            }
        }
        PlatformBridge.Unsupported("音频播放（没找到 afplay / ffplay / mpg123 / gst-play-1.0）");
        try { onDone?.Invoke(); } catch { }
        return false;
    }

    internal static void Stop()
    {
        lock (Gate)
        {
            try { _current?.Kill(true); } catch { }
            try { _current?.Dispose(); } catch { }
            _current = null;
        }
    }

    internal static bool IsPlaying
    {
        get { lock (Gate) { return _current is { HasExited: false }; } }
    }

    private static IEnumerable<(string File, string[] Args)> Candidates(string path)
    {
        if (PlatformBridge.IsMacOS)
        {
            yield return ("/usr/bin/afplay", new[] { path });
            yield break;
        }
        yield return ("/usr/bin/ffplay", new[] { "-nodisp", "-autoexit", "-loglevel", "quiet", path });
        yield return ("/usr/bin/mpg123", new[] { "-q", path });
        yield return ("/usr/bin/gst-play-1.0", new[] { "-q", path });
        yield return ("/usr/bin/cvlc", new[] { "--play-and-exit", "--quiet", path });
        yield return ("/usr/bin/pw-play", new[] { path });
    }
}
