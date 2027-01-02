namespace SmartTeachPen.App;

/// <summary>
/// 语音播报。两套引擎：
/// edge —— Edge 在线神经语音（走 EdgeTts，需要联网，但比系统语音自然得多，默认给点名用）；
/// sapi —— 系统自带 SAPI（离线兜底）。
/// </summary>
public static class Tts
{
    private static readonly object Gate = new();
    private static dynamic? _voice;
    private static string? _currentVoice;
    private static List<string>? _voices;

    /// <summary>当前引擎是 edge 还是 sapi。</summary>
    public static string Engine()
    {
        try { return App.Settings.TtsEngine == "edge" ? "edge" : "sapi"; }
        catch { return "sapi"; }
    }

    public static void Speak(string text, int rate = 0, string voice = "", string engine = "", int volume = -1)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        var eng = string.IsNullOrWhiteSpace(engine) ? Engine() : (engine == "edge" ? "edge" : "sapi");

        if (eng == "edge")
        {
            Task.Run(async () =>
            {
                // ① 之前合成过这句：直接放缓存，几乎零延迟
                if (EdgeTts.TryPlayCached(text, voice, rate)) return;
                // ② 没缓存就边说边下（首字几百毫秒就出声）
                if (await EdgeTts.SpeakStreamAsync(text, voice, rate)) return;
                // ③ 实在不行走整句合成，最后退回系统语音
                if (await EdgeTts.SpeakAsync(text, voice, rate)) return;
                // 断网 / 接口抽风：退回系统语音，别让人点完一句不响
                Log.Warn("Edge 语音没合成出来，改用系统语音播这句");
                SpeakSapi(text, rate, voice, volume);
            });
            return;
        }

        SpeakSapi(text, rate, voice, volume);
    }

    /// <summary>
    /// 启动时把提醒常用句提前合成进磁盘缓存，正式播的时候直接读本地 mp3，几乎没有延迟。
    /// 后台跑，不挡启动。
    /// </summary>
    public static void WarmReminders()
    {
        if (Engine() != "edge") return;
        Task.Run(async () =>
        {
            try
            {
                var voice = App.Settings.TtsVoice;
                var rate = (int)Math.Round(App.Settings.TtsRate);
                await EdgeTts.WarmAsync(new[]
                {
                    "上课提醒。上课时间到了，请回到座位。",
                    "下课提醒。下课时间到了，记得休息一下。",
                    "放学提醒。今天的课程已经结束，请整理好物品，路上注意安全。",
                    "上课提醒。准备上课，请回到座位并保持安静，做好上课准备。",
                    "上课提醒。下节课为户外课程，请合理规划时间，做好上课准备。",
                    "提醒"
                }, voice, rate);
            }
            catch (Exception ex) { Log.Warn($"TTS 预热失败：{ex.Message}"); }
        });
    }

    private static void SpeakSapi(string text, int rate, string voice, int volume = -1)
    {
        if (!PlatformBridge.IsWindows)
        {
            PlatformUnixSpeech.Speak(text, rate, voice, volume);
            return;
        }
        Task.Run(() =>
        {
            try
            {
                lock (Gate)
                {
                    if (_voice is null)
                    {
                        var progId = Type.GetTypeFromProgID("SAPI.SpVoice");
                        if (progId is null) throw new InvalidOperationException("本机没有 SAPI");
                        _voice = Activator.CreateInstance(progId)!;
                    }

                    if (!string.IsNullOrWhiteSpace(voice) && voice != _currentVoice)
                        TrySwitch(voice);

                    _voice.Rate = Math.Clamp(rate, -10, 10);
                    if (volume >= 0) _voice.Volume = Math.Clamp(volume, 0, 100);
                    _voice.Speak(text, 1); // 1 = 异步，不阻塞
                }
            }
            catch (Exception ex)
            {
                Log.Error("TTS 失败", ex);
            }
        });
    }

    private static void TrySwitch(string voice)
    {
        try
        {
            dynamic list = _voice!.GetVoices();
            var count = (int)list.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic item = list.Item(i);
                string desc = item.GetDescription();
                if (!desc.Contains(voice, StringComparison.OrdinalIgnoreCase)) continue;
                _voice.Voice = item;
                _currentVoice = voice;
                return;
            }
        }
        catch (Exception ex) { Log.Error("切换 TTS 语音失败", ex); }
    }

    /// <summary>当前引擎可选的声音。edge 是 Edge 那几套中文神经语音；sapi 是本机装的语音包。</summary>
    public static List<string> Voices() => Voices(Engine());

    public static List<string> Voices(string engine)
    {
        if (engine == "edge") return EdgeTts.Voices();
        return SapiVoices();
    }

    private static List<string> SapiVoices()
    {
        if (!PlatformBridge.IsWindows) return PlatformUnixSpeech.Voices();
        if (_voices is not null) return _voices;
        var result = new List<string>();
        try
        {
            var progId = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (progId is null) return _voices = result;
            dynamic voice = Activator.CreateInstance(progId)!;
            dynamic list = voice.GetVoices();
            var count = (int)list.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic item = list.Item(i);
                string desc = item.GetDescription();
                result.Add(desc);
            }
        }
        catch (Exception ex) { Log.Error("枚举 TTS 语音失败", ex); }
        // 至少给一个不空的选项，界面别空着
        if (result.Count == 0) result.Add("系统默认语音");
        return _voices = result;
    }
}
