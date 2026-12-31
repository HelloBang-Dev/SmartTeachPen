using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SmartTeachPen.App;

/// <summary>
/// Edge 在线语音（微软 Edge「大声朗读」那套接口，同一个源）。
/// 好处是不用装任何语音包，中文的晓晓/云希这些神经语音比系统 SAPI 好听很多；
/// 代价是要联网，一分钟大概几百 KB。
/// 协议：wss 连上去 → 发 speech.config + ssml → 收二进制音频片 → 拼成 wav 播。
/// </summary>
public static class EdgeTts
{
    private const string TrustedToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    private const string GecVersion = "2-143.0.3650.75";
    private const string OutputFormat = "audio-24khz-48kbitrate-mono-mp3";
    private const double WinEpoch = 11644473600;
    private const string TokenPrefix = "Copyright (C) Microsoft Corporation. All rights reserved.";

    /// <summary>设置页里给人看的名字 → 微软语音 id。第一项是默认。</summary>
    public static readonly (string Label, string Id)[] VoiceTable =
    {
        ("晓晓 · 女声（默认，最自然）", "zh-CN-XiaoxiaoNeural"),
        ("晓伊 · 女声（偏年轻）", "zh-CN-XiaoyiNeural"),
        ("云希 · 男声（青年）", "zh-CN-YunxiNeural"),
        ("云扬 · 男声（播报腔）", "zh-CN-YunyangNeural"),
        ("云健 · 男声（沉稳）", "zh-CN-YunjianNeural"),
        ("晓北 · 女声（东北口音）", "zh-CN-liaoning-XiaobeiNeural"),
        ("晓妮 · 女声（陕西口音）", "zh-CN-shaanxi-XiaoniNeural")
    };

    public static List<string> Voices() => VoiceTable.Select(v => v.Label).ToList();

    public static string ResolveVoice(string label)
    {
        if (!string.IsNullOrWhiteSpace(label))
        {
            var hit = VoiceTable.FirstOrDefault(v =>
                v.Label.Equals(label, StringComparison.OrdinalIgnoreCase) ||
                v.Id.Contains(label, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(hit.Id)) return hit.Id;
        }
        return VoiceTable[0].Id;
    }

    /// <summary>
    /// 合成并播放。rate 是设置页那根 -8~8 的滑块，换算成 Edge 的百分比语速。
    /// 失败会返回 false，调用方可以退回系统 SAPI，别让人点完一句不响。
    /// </summary>
    public static async Task<bool> SpeakAsync(string text, string voiceLabel, int rate, CancellationToken token = default)
    {
        var mp3 = await SynthesizeAsync(text, ResolveVoice(voiceLabel), rate, token);
        if (mp3 is null || mp3.Length < 500) return false;

        var path = Path.Combine(Path.GetTempPath(), $"stp-edge-{Guid.NewGuid():N}.mp3");
        await File.WriteAllBytesAsync(path, mp3, token);

        // mp3 得解码，用 NAudio 的 WaveOut 播；上一句还在念就先掐掉，别叠着念
        try
        {
            Stop();
            var reader = new NAudio.Wave.Mp3FileReader(path);
            var output = new NAudio.Wave.WaveOutEvent();
            output.Init(reader);
            output.PlaybackStopped += (_, _) =>
            {
                try { output.Dispose(); } catch { }
                try { reader.Dispose(); } catch { }
                try { File.Delete(path); } catch { }
            };
            _output = output;
            _reader = reader;
            output.Play();
            Log.Info($"Edge 语音已播报：{text}（{mp3.Length / 1024} KB，{reader.TotalTime.TotalSeconds:0.0} 秒）");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Edge 语音播放失败", ex);
            try { File.Delete(path); } catch { }
            return false;
        }
    }

    private static NAudio.Wave.WaveOutEvent? _output;
    private static NAudio.Wave.Mp3FileReader? _reader;

    /// <summary>掐掉正在念的那句（新的点名 / 关窗口时用）。</summary>
    public static void Stop()
    {
        try { _output?.Stop(); } catch { }
        try { _output?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        _output = null;
        _reader = null;
    }

    public static async Task<byte[]?> SynthesizeAsync(string text, string voiceId, int rate, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
            ws.Options.SetRequestHeader("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0");
            ws.Options.SetRequestHeader("Accept-Language", "zh-CN,zh;q=0.9");

            var url = "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1" +
                      $"?TrustedClientToken={TrustedToken}&ConnectionId={Guid.NewGuid():N}" +
                      $"&Sec-MS-GEC={SecMsGec()}&Sec-MS-GEC-Version={GecVersion}";

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            await ws.ConnectAsync(new Uri(url), timeout.Token);

            var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var config =
                $"X-Timestamp:{stamp}\r\n" +
                "Content-Type:application/json; charset=utf-8\r\n" +
                "Path:speech.config\r\n\r\n" +
                "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"" +
                OutputFormat + "\"}}}}";
            await SendText(ws, config, timeout.Token);

            var requestId = Guid.NewGuid().ToString("N");
            var percent = Math.Clamp(rate, -8, 8) * 5;   // -8~8 → -40%~+40%
            var ssml =
                $"X-RequestId:{requestId}\r\n" +
                "Content-Type:application/ssml+xml\r\n" +
                $"X-Timestamp:{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}\r\n" +
                "Path:ssml\r\n\r\n" +
                "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='zh-CN'>" +
                $"<voice name='{voiceId}'>" +
                $"<prosody pitch='+0Hz' rate='{(percent >= 0 ? "+" : "")}{percent}%' volume='+0%'>" +
                Escape(text) +
                "</prosody></voice></speak>";
            await SendText(ws, ssml, timeout.Token);

            using var audio = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (ws.State == WebSocketState.Open)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close) break;

                if (result.MessageType == WebSocketMessageType.Binary)
                {
                    // 二进制帧开头是 2 字节大端「头长度」，头里必有 Path:audio，后面才是音频
                    var headerLen = result.Count >= 2 ? (buffer[0] << 8) | buffer[1] : 0;
                    var audioOffset = 2 + headerLen;
                    if (result.Count > audioOffset)
                        audio.Write(buffer, audioOffset, result.Count - audioOffset);
                }
                else
                {
                    var textFrame = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    if (textFrame.Contains("Path:turn.end")) break;
                }

                if (audio.Length > 8 * 1024 * 1024) break;   // 一句点名不可能这么长，防跑飞
            }

            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None); }
            catch { /* 已经断了就算了 */ }

            return audio.Length > 0 ? audio.ToArray() : null;
        }
        catch (Exception ex)
        {
            Log.Error("Edge 语音合成失败", ex);
            return null;
        }
    }

    /// <summary>
    /// Sec-MS-GEC 令牌（微软现在用的是 v2 格式，老的纯 SHA256 会被 403 挡回来）。
    /// 结构：&lt;8 字节校验和的十六进制&gt;-&lt;SHA256 十六进制&gt;，全大写。
    /// SHA256 的输入是「版权行 + 按 5 分钟取整的 Windows 时间（单位 100ns）+ 客户端令牌」；
    /// 校验和是用摘要前 8 字节当密钥，对同一段输入做的一轮 32 位混算。
    /// </summary>
    private static string SecMsGec()
    {
        var seconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (long)WinEpoch;
        var ticks = (seconds - seconds % 300) * 10_000_000L;   // 5 分钟 × 10^7
        var message = Encoding.ASCII.GetBytes($"{TokenPrefix}{ticks}{TrustedToken}");
        var digest = SHA256.HashData(message);
        var checksum = Checksum(message, digest);
        return $"{Convert.ToHexString(checksum)}-{Convert.ToHexString(digest)}";
    }

    private static uint Rol16(uint x) => (x << 16) | (x >> 16);

    private static uint SwapTerm(uint word, uint key, uint a, uint b, uint c)
    {
        unchecked
        {
            var sum = word * key + Rol16(word) * a;
            var product = Rol16(sum) * b;
            return Rol16(product) * c + product;
        }
    }

    private static uint MixTerm(uint value, uint[] mults)
    {
        unchecked
        {
            foreach (var m in mults) value = Rol16(value) * m;
        }
        return value;
    }

    private static byte[] Checksum(byte[] message, byte[] digest)
    {
        unchecked
        {
            var firstKey = BitConverter.ToUInt32(digest, 0) | 1u;
            var secondKey = BitConverter.ToUInt32(digest, 4) | 1u;
            var padded = new byte[(message.Length + 7) / 8 * 8];
            message.CopyTo(padded, 0);

            uint swapSum = 0, lastSwap = 0, mix = 0, mixSum = 0;
            for (var o = 0; o < padded.Length; o += 8)
            {
                var w1 = BitConverter.ToUInt32(padded, o);
                var w2 = BitConverter.ToUInt32(padded, o + 4);

                lastSwap = SwapTerm(w2, secondKey, 0xc31713db, 0x1881ce3c, 0x35bd1ec9);
                swapSum += SwapTerm(w1, firstKey, 0xef0569fb, 0x76f50f34, 0xc3efea97) + lastSwap;

                mix = MixTerm((mix + w1) * firstKey, Multi1);
                mixSum += mix;
                mix = MixTerm((mix + w2) * secondKey, Multi2);
                mixSum += mix;
            }

            var result = new byte[8];
            BitConverter.TryWriteBytes(result.AsSpan(0, 4), lastSwap ^ mix);
            BitConverter.TryWriteBytes(result.AsSpan(4, 4), swapSum ^ mixSum);
            return result;
        }
    }

    private static readonly uint[] Multi1 = { 0xcf98b111, 0x87085b9f, 0x12ceb96d, 0x257e1d83 };
    private static readonly uint[] Multi2 = { 0xa27416f5, 0xd38396ff, 0x7c932b89, 0xbfa49f69 };

    private static string Escape(string text) => text
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
        .Replace("'", "&apos;").Replace("\"", "&quot;");

    private static Task SendText(ClientWebSocket ws, string text, CancellationToken token) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, token);
}
