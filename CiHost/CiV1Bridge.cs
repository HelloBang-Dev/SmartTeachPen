using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace SmartTeachPen.CiHost;

/// <summary>
/// CI 1.x 插件（跑在 SmartTeachPen.exe --cihost 这个侧进程里）跟主程序的桥：
/// 提醒、语音都用命名管道 stp.citong.notify 发回主进程——
/// 提醒由 SmartTeachIsland 按 CI 1.x 同款横幅 + 特效渲染，语音走 STP 的 TTS。
/// 说白了：CI 1.x 插件眼里的「CI 提醒体系」，在 STP 这儿就是 STI。
/// </summary>
internal static class CiV1Bridge
{
    private const string PipeName = "stp.citong.notify";

    private static string _source = "";

    /// <summary>在建容器之前调：把 CI 1.x 的语音 / 提醒宿主换成转发到 STP 的代理。</summary>
    public static void Hook(IServiceCollection services, string pluginDir, Action<string> say)
    {
        _source = Path.GetFileName(pluginDir);

        var speech = FindType("ClassIsland.Core.Abstractions.Services.SpeechService.ISpeechService");
        if (speech is not null)
        {
            RemoveAll(services, speech);
            try
            {
                var proxy = DispatchProxy.Create(speech, typeof(SpeechProxy));
                ((SpeechProxy)proxy).Source = _source;
                services.AddSingleton(speech, proxy);
                say("语音服务已改为 STP TTS（CI 1.x）");
            }
            catch (Exception ex) { say("语音代理失败：" + ex.Message); }
        }

        var host = FindType("ClassIsland.Core.Abstractions.Services.INotificationHostService");
        if (host is not null)
        {
            RemoveAll(services, host);
            try
            {
                var proxy = DispatchProxy.Create(host, typeof(NotifyProxy));
                ((NotifyProxy)proxy).Source = _source;
                services.AddSingleton(host, proxy);
                say("提醒桥已挂上（CI 1.x）：提醒交给 SmartTeachIsland 渲染");
            }
            catch (Exception ex) { say("提醒代理失败：" + ex.Message); }
        }
        else
        {
            say("这个 CI 1.x 运行时里没有 INotificationHostService，提醒桥跳过");
        }
    }

    private static Type? FindType(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(fullName, throwOnError: false);
                if (t is not null) return t;
            }
            catch { }
        }
        return null;
    }

    private static void RemoveAll(IServiceCollection services, Type serviceType)
    {
        for (var i = services.Count - 1; i >= 0; i--)
            if (services[i].ServiceType == serviceType) services.RemoveAt(i);
    }

    // ---------------- 管道 ----------------

    internal static string? Request(string json, int timeoutMs = 800)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            pipe.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(json + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, leaveOpen: true);
            var read = Task.Run(reader.ReadLine);
            return read.Wait(timeoutMs) ? read.Result : null;
        }
        catch { return null; }
    }

    internal static void Send(string json) => Task.Run(() => Request(json, 500));

    /// <summary>从 CI 1.x 的提醒内容里抠标题 / 正文（内容类型随插件不同，一律按字符串属性取）。</summary>
    internal static (string Title, string Body, int Seconds) Describe(object? request)
    {
        object? content = null;
        foreach (var name in new[] { "MaskContent", "OverlayContent" })
        {
            try
            {
                content = request?.GetType().GetProperty(name)?.GetValue(request);
                if (content is not null) break;
            }
            catch { }
        }
        if (content is null) return ("通知", "", 6);

        var texts = new List<string>();
        object? inner = null;
        try { inner = content.GetType().GetProperty("Content")?.GetValue(content); } catch { }

        if (inner is string plain) texts.Add(plain);
        else if (inner is not null)
        {
            foreach (var p in inner.GetType().GetProperties())
            {
                if (p.PropertyType != typeof(string) || p.GetIndexParameters().Length > 0) continue;
                try
                {
                    if (p.GetValue(inner) is string v && !string.IsNullOrWhiteSpace(v)) texts.Add(v);
                }
                catch { }
            }
            if (texts.Count == 0 && inner.ToString() is { } s && !string.IsNullOrWhiteSpace(s)) texts.Add(s);
        }

        var seconds = 6;
        try
        {
            if (content.GetType().GetProperty("Duration")?.GetValue(content) is TimeSpan d && d.TotalSeconds > 1)
                seconds = (int)Math.Round(d.TotalSeconds);
        }
        catch { }

        var lines = string.Join("\n", texts)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return ("通知", "", seconds);
        if (lines.Length == 1) return (lines[0], "", seconds);
        return (lines[0], string.Join(" · ", lines.Skip(1)), seconds);
    }

    internal static void CompleteNotification(object? request, int seconds)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 3, 60)));
                var cts = request?.GetType().GetProperty("CompletedTokenSource")?.GetValue(request);
                cts?.GetType().GetMethod("Cancel", Type.EmptyTypes)?.Invoke(cts, null);
            }
            catch { }
        });
    }

    // ---------------- 代理 ----------------

    public class NotifyProxy : DispatchProxy
    {
        public string Source { get; set; } = "";

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var name = method?.Name ?? "";
            try
            {
                if (name.Contains("ShowNotification", StringComparison.Ordinal) && args is { Length: > 0 })
                {
                    var (title, body, seconds) = Describe(args[0]);
                    Send(JsonSerializer.Serialize(new
                    {
                        op = "notify", kind = "通知", title, body, seconds,
                        source = Source
                    }));
                    CompleteNotification(args[0], seconds);
                    return null;
                }

                if (name.Contains("ShowChainedNotifications", StringComparison.Ordinal) && args is { Length: > 0 } &&
                    args[0] is Array chain)
                {
                    foreach (var item in chain)
                    {
                        var (title, body, seconds) = Describe(item);
                        Send(JsonSerializer.Serialize(new { op = "notify", kind = "通知", title, body, seconds, source = Source }));
                        CompleteNotification(item, seconds);
                    }
                    return null;
                }

                if (name.Contains("PullNotificationRequests", StringComparison.Ordinal))
                    return Activator.CreateInstance(method!.ReturnType);

                if (name.StartsWith("get_", StringComparison.Ordinal))
                    return Default(method!.ReturnType);

                return null;
            }
            catch { return Default(method!.ReturnType); }
        }

        private static object? Default(Type t)
            => t == typeof(void) ? null : t.IsValueType ? Activator.CreateInstance(t) : null;
    }

    public class SpeechProxy : DispatchProxy
    {
        public string Source { get; set; } = "";

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var name = method?.Name ?? "";
            try
            {
                if (name == "EnqueueSpeechQueue" && args is { Length: > 0 } && args[0] is string text &&
                    !string.IsNullOrWhiteSpace(text))
                {
                    Send(JsonSerializer.Serialize(new { op = "speak", text, source = Source }));
                    return null;
                }
                if (name == "ClearSpeechQueue") return null;
                if (name == "get_GlobalSettings") return DispatchProxy.Create(method!.ReturnType, typeof(GlobalSettingsProxy));
                if (name == "get_SpeechVolume") return 1.0;
                if (method!.ReturnType == typeof(void)) return null;
                return method.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null;
            }
            catch { return null; }
        }
    }

    public class GlobalSettingsProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == "get_SpeechVolume") return 1.0;
            if (method?.ReturnType == typeof(void)) return null;
            return method!.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }
}
