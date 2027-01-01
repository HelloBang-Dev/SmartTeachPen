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

    public static void Speak(string text, int rate = 0, string voice = "", string engine = "")
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        var eng = string.IsNullOrWhiteSpace(engine) ? Engine() : (engine == "edge" ? "edge" : "sapi");

        if (eng == "edge")
        {
            Task.Run(async () =>
            {
                var ok = await EdgeTts.SpeakAsync(text, voice, rate);
                if (ok) return;
                // 断网 / 接口抽风：退回系统语音，别让人点完一句不响
                Log.Warn("Edge 语音没合成出来，改用系统语音播这句");
                SpeakSapi(text, rate, voice);
            });
            return;
        }

        SpeakSapi(text, rate, voice);
    }

    private static void SpeakSapi(string text, int rate, string voice)
    {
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
