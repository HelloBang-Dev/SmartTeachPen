using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace SmartTeachPen.Services;

/// <summary>微软 Edge 朗读（readaloud）接口的极简 TTS：合成 mp3 后本地播放。</summary>
/// <remarks>
/// 点名场景对延迟极敏感，这里做了三层优化：
/// 1) 音频缓存：同一句话只合成一次，之后直接播本地文件（毫秒级）；
/// 2) 中转 / 直连并发竞速：谁先出音频用谁，输的一路立刻取消；
/// 3) 本机 SAPI 常驻线程：离线兜底不再每次新建合成器。
/// </remarks>
public static class EdgeTts
{
    private const string TrustedToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";

    public static readonly (string Id, string Name)[] Voices =
    {
        ("zh-CN-XiaoxiaoNeural", "晓晓 · 女声"),
        ("zh-CN-YunxiNeural", "云希 · 男声"),
        ("zh-CN-XiaoyiNeural", "晓伊 · 女声"),
        ("zh-CN-YunjianNeural", "云健 · 男声")
    };

    // 在线合成一旦失败就暂时跳过，避免每次点名都白等超时（5 分钟后再试）
    private static bool _onlineDown;
    private static DateTime _onlineDownAt;

    private static bool OnlineAllowed =>
        !_onlineDown || DateTime.Now - _onlineDownAt > TimeSpan.FromMinutes(5);

    private static string CacheDir
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SmartTeachPen", "Cache", "tts");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    // ---------- 对外入口 ----------
    /// <summary>合成并播放。engine：auto=Edge 优先、失败退系统；edge=仅 Edge；system=仅系统。</summary>
    public static async Task<bool> SpeakAsync(string text, string voice = "zh-CN-XiaoxiaoNeural",
        double rate = 1.0, string engine = "auto")
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        var useEdge = engine is "auto" or "edge";
        var useLocal = engine is "auto" or "system";

        // 1) 命中缓存：直接播，几乎零延迟
        if (useEdge)
        {
            var cached = CachePath(text, voice, rate);
            if (File.Exists(cached) && await PlayFileAsync(cached, keep: true)) return true;
        }

        // 2) 中转与直连并发竞速
        if (useEdge && OnlineAllowed)
        {
            var audio = await SynthFastAsync(text, voice, rate);
            if (audio is { Length: > 512 })
            {
                SaveCache(text, voice, rate, audio);
                if (await PlayBytesAsync(audio)) return true;
            }
            else
            {
                _onlineDown = true;
                _onlineDownAt = DateTime.Now;
            }
        }

        // 3) 本机 SAPI 兜底
        return useLocal && await SpeakLocalAsync(text, voice, rate);
    }

    /// <summary>预热：把名单里的名字提前合成进缓存，点名时直接出声。</summary>
    public static async Task PrewarmAsync(IEnumerable<string> names, string voice, double rate,
        string engine, int max = 12)
    {
        if (engine is "system" || !OnlineAllowed) return;

        var count = 0;
        foreach (var raw in names.Distinct())
        {
            if (count >= max) break;
            var text = raw.Trim();
            if (text.Length == 0) continue;
            if (File.Exists(CachePath(text, voice, rate))) continue;

            var audio = await SynthFastAsync(text, voice, rate);
            if (audio is not { Length: > 512 }) { _onlineDown = true; _onlineDownAt = DateTime.Now; return; }
            SaveCache(text, voice, rate, audio);
            count++;
        }
    }

    // ---------- 缓存 ----------
    private static string CachePath(string text, string voice, double rate)
    {
        var raw = $"{voice}|{rate:F2}|{text}";
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return Path.Combine(CacheDir, hash + ".mp3");
    }

    private static void SaveCache(string text, string voice, double rate, byte[] audio)
    {
        try
        {
            var path = CachePath(text, voice, rate);
            File.WriteAllBytes(path, audio);
            PruneCache();
        }
        catch { /* 缓存失败不影响播放 */ }
    }

    private static void PruneCache()
    {
        try
        {
            var files = new DirectoryInfo(CacheDir).GetFiles("*.mp3");
            if (files.Length <= 300) return;
            foreach (var f in files.OrderBy(f => f.LastWriteTime).Take(files.Length - 300))
            {
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }

    // ---------- 两路并发竞速 ----------
    private static async Task<byte[]?> SynthFastAsync(string text, string voice, double rate)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            var relay = SynthesizeViaRelayAsync(text, voice, rate, cts.Token);
            var direct = SynthesizeAsync(text, voice, rate, cts.Token);

            var pending = new List<Task<byte[]?>> { relay, direct };
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending);
                pending.Remove(done);

                byte[]? bytes = null;
                try { bytes = await done; } catch { }
                if (bytes is not { Length: > 512 }) continue;

                cts.Cancel();       // 另一路不用再等了
                return bytes;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    // ---------- 本机 SAPI（常驻线程，省掉每次初始化） ----------
    private sealed record LocalJob(string Text, string Voice, double Rate, TaskCompletionSource<bool> Tcs);

    private static readonly BlockingCollection<LocalJob> LocalQueue = new();
    private static Thread? _localThread;
    private static readonly object LocalLock = new();

    private static void EnsureLocalWorker()
    {
        lock (LocalLock)
        {
            if (_localThread is not null) return;
            _localThread = new Thread(() =>
            {
                System.Speech.Synthesis.SpeechSynthesizer? synth = null;
                try
                {
                    synth = new System.Speech.Synthesis.SpeechSynthesizer();
                    synth.SetOutputToDefaultAudioDevice();
                }
                catch { synth = null; }

                foreach (var job in LocalQueue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (synth is null)
                        {
                            synth = new System.Speech.Synthesis.SpeechSynthesizer();
                            synth.SetOutputToDefaultAudioDevice();
                        }

                        var male = job.Voice.Contains("Yun", StringComparison.OrdinalIgnoreCase);
                        var target = male ? "Kangkang" : "Huihui";
                        try
                        {
                            var match = synth.GetInstalledVoices()
                                .Select(v => v.VoiceInfo.Name)
                                .FirstOrDefault(n => n.Contains(target, StringComparison.OrdinalIgnoreCase));
                            if (match is not null) synth.SelectVoice(match);
                        }
                        catch { }

                        synth.Rate = Math.Clamp((int)Math.Round((job.Rate - 1) * 10), -10, 10);
                        synth.Speak(job.Text);
                        job.Tcs.TrySetResult(true);
                    }
                    catch
                    {
                        job.Tcs.TrySetResult(false);
                    }
                }
            })
            { IsBackground = true, Name = "stp-sapi" };
            _localThread.SetApartmentState(ApartmentState.STA);
            _localThread.Start();
        }
    }

    /// <summary>本机 SAPI 语音（离线兜底）：云希/云健走男声，其余走女声。</summary>
    public static Task<bool> SpeakLocalAsync(string text, string voice, double rate)
    {
        EnsureLocalWorker();
        var tcs = new TaskCompletionSource<bool>();
        LocalQueue.Add(new LocalJob(text, voice, rate, tcs));
        return tcs.Task;
    }

    public static List<string> GetLocalVoices()
    {
        try
        {
            using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
            return synth.GetInstalledVoices()
                .Where(v => v.Enabled)
                .Select(v => v.VoiceInfo.Name)
                .ToList();
        }
        catch { return new List<string>(); }
    }

    // ---------- 微软直连 ----------
    /// <summary>Edge 朗读接口 2024 年起要求的时间窗签名（5 分钟一档）。</summary>
    private static string SecMsGec()
    {
        const double winEpoch = 11644473600;   // 1601→1970 秒差
        var ticks = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + winEpoch) * 10_000_000d;
        ticks -= ticks % 3_000_000_000d;
        var raw = ticks.ToString("F0") + TrustedToken;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(raw)));
        return hash + ticks.ToString("F0");
    }

    private static async Task<byte[]?> SynthesizeViaRelayAsync(string text, string voice, double rate,
        CancellationToken token = default)
    {
        var baseUrl = AppSettings.Current.TtsRelayUrl;
        if (string.IsNullOrWhiteSpace(baseUrl)) return null;
        baseUrl = baseUrl.TrimEnd('/');

        var pct = (int)Math.Round((rate - 1) * 100);
        var rateStr = (pct >= 0 ? "+" + pct : pct.ToString()) + "%";
        var body = System.Text.Json.JsonSerializer.Serialize(new
        {
            text,
            voice,
            rate = rateStr,
            volume = "+0%",
            pitch = "+0Hz",
            format = "mp3"
        });

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await http.PostAsync(baseUrl + "/tts", content, token);
        if (!resp.IsSuccessStatusCode) return null;
        var bytes = await resp.Content.ReadAsByteArrayAsync(token);
        return bytes.Length > 512 ? bytes : null;
    }

    private static async Task<byte[]?> SynthesizeAsync(string text, string voice, double rate,
        CancellationToken token = default)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        ws.Options.SetRequestHeader("Pragma", "no-cache");
        ws.Options.SetRequestHeader("Cache-Control", "no-cache");
        ws.Options.SetRequestHeader("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0");

        var url = $"wss://api.msedgeservices.com/tts/cognitiveservices/websocket/v1" +
                  $"?TrustedClientToken={TrustedToken}" +
                  $"&Sec-MS-GEC={SecMsGec()}&Sec-MS-GEC-Version=1-130.0.2849.68" +
                  $"&ConnectionId={Guid.NewGuid():N}";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(3.5));
        await ws.ConnectAsync(new Uri(url), cts.Token);

        const string config =
            "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"}," +
            "\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}";
        await SendTextAsync(ws, "Content-Type:application/json; charset=utf-8\r\nPath:speech.config", config);

        var pct = (int)Math.Round((rate - 1) * 100);
        var rateStr = (pct >= 0 ? "+" + pct : pct.ToString()) + "%";
        var ssml =
            "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='zh-CN'>" +
            $"<voice name='{voice}'><prosody pitch='+0Hz' rate='{rateStr}' volume='+0%'>" +
            SecurityElement.Escape(text) +
            "</prosody></voice></speak>";

        var reqId = Guid.NewGuid().ToString("N");
        await SendTextAsync(ws,
            $"X-RequestId:{reqId}\r\nContent-Type:application/ssml+xml\r\n" +
            $"X-Timestamp:{DateTime.UtcNow:O}Z\r\nPath:ssml", ssml);

        using var audio = new MemoryStream();
        var buf = new byte[1 << 16];

        while (ws.State == WebSocketState.Open)
        {
            using var frame = new MemoryStream();
            WebSocketReceiveResult res;
            do
            {
                res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token);
                if (res.Count > 0) frame.Write(buf, 0, res.Count);
            } while (!res.EndOfMessage);

            if (res.MessageType == WebSocketMessageType.Close) break;

            var data = frame.ToArray();
            if (res.MessageType == WebSocketMessageType.Text)
            {
                var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
                if (head.Contains("Path:turn.end")) break;
                continue;
            }

            // 二进制帧：前 2 字节为大端头长度
            if (data.Length > 2)
            {
                int headerLen = (data[0] << 8) | data[1];
                int start = 2 + headerLen;
                if (data.Length > start) audio.Write(data, start, data.Length - start);
            }
        }

        try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); }
        catch { }

        return audio.ToArray();
    }

    private static async Task SendTextAsync(ClientWebSocket ws, string headers, string body)
    {
        var payload = Encoding.UTF8.GetBytes(headers + "\r\n\r\n" + body);
        await ws.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    // ---------- 播放 ----------
    private static Task<bool> PlayFileAsync(string path, bool keep)
    {
        var tcs = new TaskCompletionSource<bool>();
        var app = Application.Current;
        if (app is null) return Task.FromResult(false);

        app.Dispatcher.Invoke(() =>
        {
            var player = new MediaPlayer();
            player.MediaEnded += (_, _) =>
            {
                player.Close();
                if (!keep) TryDelete(path);
                tcs.TrySetResult(true);
            };
            player.MediaFailed += (_, _) =>
            {
                player.Close();
                if (!keep) TryDelete(path);
                tcs.TrySetResult(false);
            };
            player.Open(new Uri(path));
            player.Play();
        });

        return tcs.Task;
    }

    private static Task<bool> PlayBytesAsync(byte[] mp3)
    {
        var file = Path.Combine(Path.GetTempPath(), $"stp_tts_{Guid.NewGuid():N}.mp3");
        File.WriteAllBytes(file, mp3);
        return PlayFileAsync(file, keep: false);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    // ---------- 诊断 ----------
    /// <summary>中转连通性检测：先 /health，再真合成一次。</summary>
    public static async Task<string> CheckRelayAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "未配置中转地址，将直连微软";
        url = url.TrimEnd('/');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        try
        {
            var health = await http.GetStringAsync(url + "/health");
            var audio = await SynthesizeViaRelayAsync("SmartTeachPen 语音测试", "zh-CN-XiaoxiaoNeural", 1.0);
            return audio is null
                ? $"健康检查正常（{Shorten(health)}），但合成失败（服务端 /tts 返回错误）"
                : $"健康检查正常（{Shorten(health)}），合成 {audio.Length} 字节，可用";
        }
        catch (Exception ex)
        {
            return $"连接失败：{ex.GetType().Name} {ex.Message}";
        }
    }

    private static string Shorten(string s) => s.Length > 60 ? s[..60] + "…" : s;

    /// <summary>连通性自检：只合成不播放，返回诊断字符串。</summary>
    public static async Task<string> SelfTestAsync()
    {
        string online;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var b = await SynthFastAsync("请 张三 回答", "zh-CN-XiaoxiaoNeural", 1.0);
            online = $"bytes={b?.Length ?? 0}; ms={sw.ElapsedMilliseconds}";
        }
        catch (Exception ex)
        {
            online = $"err={ex.GetType().Name}:{ex.Message}";
        }
        return $"online={online}; local={string.Join("/", GetLocalVoices())}";
    }
}
