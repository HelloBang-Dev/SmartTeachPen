using System.Media;
using System.Text.Json;
using Avalonia.Threading;
using SmartTeachPen.Sdk;

namespace SmartTeachPen.App;

/// <summary>提醒配置：落 config\reminders.json。跟 STI 的 island.json 分开存放。</summary>
public sealed class ReminderConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>一条提醒在屏幕上停留几秒。</summary>
    public double Duration { get; set; } = 5;

    // 语音
    public bool Voice { get; set; } = true;
    public bool VoiceDefault { get; set; } = true;
    public string VoiceEngine { get; set; } = "edge";
    public string VoiceName { get; set; } = "";
    public double VoiceVolume { get; set; } = 80;
    public string VoiceTest { get; set; } = "风带来了故事的种子，时间使之发芽。";

    // 强调特效
    public bool Effect { get; set; } = true;
    public bool EffectDefault { get; set; } = true;
    public double EffectQuality { get; set; } = 80;

    // 音效
    public bool Sound { get; set; }
    public bool SoundDefault { get; set; }
    public double SoundVolume { get; set; } = 90;
    public string SoundPath { get; set; } = "";

    // 置顶
    public bool Topmost { get; set; } = true;
    public bool TopmostDefault { get; set; } = true;

    /// <summary>被用户关掉的提供方 id。</summary>
    public List<string> Off { get; set; } = new();

    /// <summary>提供方优先级顺序（拖动调整）。</summary>
    public List<string> Order { get; set; } = new();
}

/// <summary>
/// STP 统一的提醒接口：插件只登记「谁是提供方」和「什么时候发」，
/// 开关、优先级、时长、语音、强调特效、音效、置顶全在这一层统一处理。
/// 没有插件接管渲染（比如 STI 没装/停了）就弹主程序自己的横幅，功能不会跟着插件一起消失。
/// </summary>
public sealed class Reminders : IStpReminders
{
    public static readonly Reminders Instance = new();

    /// <summary>主程序自带的两个提供方：插件的页装不装都不影响提醒能用。</summary>
    private static readonly StpReminderProvider[] BuiltIn =
    {
        new("stp.system", "\uE7ED", "系统提醒", "显示由 SmartTeachPen 自身发出的提醒。"),
        new("stp.weather", "\uE9CA", "天气预警", "当有降雨或者极端天气时发出提醒。")
    };

    private readonly List<StpReminderProvider> _providers = new();
    private readonly List<Func<StpReminderEventArgs, bool>> _renderers = new();
    private readonly object _gate = new();
    private ReminderConfig _cfg = new();

    public ReminderConfig Settings => _cfg;

    public IReadOnlyList<StpReminderProvider> Providers
    {
        get
        {
            lock (_gate) return Ordered();
        }
    }

    public StpReminderOptions Options => new()
    {
        Enabled = _cfg.Enabled,
        Duration = Duration,
        Voice = _cfg.Voice,
        Effect = _cfg.Effect,
        Topmost = _cfg.Topmost
    };

    public double Duration => Math.Clamp(_cfg.Duration <= 0 ? 5 : _cfg.Duration, 1, 30);

    public event Action? Changed;

    private static string FilePath => Path.Combine(AppPaths.Config, "reminders.json");

    // ---------------- 配置 ----------------

    public void Load()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(FilePath))
                    _cfg = JsonSerializer.Deserialize<ReminderConfig>(File.ReadAllText(FilePath)) ?? new ReminderConfig();
                else
                    _cfg = new ReminderConfig();
            }
            catch (Exception ex)
            {
                Log.Warn($"提醒配置读取失败：{ex.Message}");
                _cfg = new ReminderConfig();
            }

            _cfg.Off ??= new List<string>();
            _cfg.Order ??= new List<string>();

            // 内置提供方每次启动都补齐，顺序表里缺谁就补到末尾
            foreach (var p in BuiltIn) AddProviderLocked(p);
            NormalizeOrderLocked();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Config);
            lock (_gate) NormalizeOrderLocked();
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_cfg,
                new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        catch (Exception ex) { Log.Warn($"提醒配置写入失败：{ex.Message}"); }
        Changed?.Invoke();
    }

    /// <summary>改一处设置就落盘并通知插件刷新。</summary>
    public void Set(Action<ReminderConfig> change)
    {
        change(_cfg);
        Save();
    }

    private void NormalizeOrderLocked()
    {
        // 已登记的提供方一个不落、也不留已经消失的
        var ids = _providers.Select(p => p.Id).ToList();
        _cfg.Order.RemoveAll(id => !ids.Any(x => x.Equals(id, StringComparison.OrdinalIgnoreCase)));
        foreach (var id in ids)
            if (!_cfg.Order.Any(x => x.Equals(id, StringComparison.OrdinalIgnoreCase)))
                _cfg.Order.Add(id);
    }

    private List<StpReminderProvider> Ordered()
    {
        var result = new List<StpReminderProvider>();
        foreach (var id in _cfg.Order)
        {
            var p = _providers.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (p is not null && !result.Contains(p)) result.Add(p);
        }
        foreach (var p in _providers)
            if (!result.Contains(p)) result.Add(p);
        return result;
    }

    // ---------------- 提供方 ----------------

    public void RegisterProvider(StpReminderProvider provider)
    {
        if (string.IsNullOrWhiteSpace(provider.Id)) return;
        bool added;
        lock (_gate) added = AddProviderLocked(provider);
        if (added) Save();
        else Changed?.Invoke();
    }

    private bool AddProviderLocked(StpReminderProvider provider)
    {
        var old = _providers.FirstOrDefault(p => p.Id.Equals(provider.Id, StringComparison.OrdinalIgnoreCase));
        if (old is not null)
        {
            // 同一个 id 再登记一次就以最新文案为准（插件版本更新后描述会变）
            if (old != provider) _providers[_providers.IndexOf(old)] = provider;
            return false;
        }
        _providers.Add(provider);
        if (!_cfg.Order.Any(x => x.Equals(provider.Id, StringComparison.OrdinalIgnoreCase)))
            _cfg.Order.Add(provider.Id);
        return true;
    }

    public void RegisterRenderer(Func<StpReminderEventArgs, bool> render)
    {
        lock (_gate)
        {
            _renderers.Remove(render);
            _renderers.Add(render);
        }
    }

    public void UnregisterRenderer(Func<StpReminderEventArgs, bool> render)
    {
        lock (_gate) _renderers.Remove(render);
    }

    public bool IsOn(string providerId) =>
        _cfg.Enabled && !_cfg.Off.Any(x => x.Equals(providerId, StringComparison.OrdinalIgnoreCase));

    public bool IsOnDirect(string providerId) =>
        !_cfg.Off.Any(x => x.Equals(providerId, StringComparison.OrdinalIgnoreCase));

    public void SetOn(string providerId, bool on)
    {
        _cfg.Off.RemoveAll(x => x.Equals(providerId, StringComparison.OrdinalIgnoreCase));
        if (!on) _cfg.Off.Add(providerId);
        Save();
    }

    public void SetAllOn(bool on)
    {
        _cfg.Off.Clear();
        if (!on) _cfg.Off.AddRange(_providers.Select(p => p.Id));
        Save();
    }

    /// <summary>把某个提供方插到第 insertBefore 个之前（拖动排序用；等于 list.Count 就是放末尾）。</summary>
    public void MoveTo(string providerId, int insertBefore)
    {
        var order = Ordered().Select(p => p.Id).ToList();
        var from = order.FindIndex(x => x.Equals(providerId, StringComparison.OrdinalIgnoreCase));
        if (from < 0) return;
        insertBefore = Math.Clamp(insertBefore, 0, order.Count);
        if (insertBefore == from || insertBefore == from + 1) return;
        var id = order[from];
        order.RemoveAt(from);
        if (insertBefore > from) insertBefore--;
        order.Insert(Math.Clamp(insertBefore, 0, order.Count), id);
        _cfg.Order = order;
        Save();
    }

    public void Move(string providerId, int delta)
    {
        var order = Ordered().Select(p => p.Id).ToList();
        var from = order.FindIndex(x => x.Equals(providerId, StringComparison.OrdinalIgnoreCase));
        var to = from + delta;
        if (from < 0 || to < 0 || to >= order.Count) return;
        (order[from], order[to]) = (order[to], order[from]);
        _cfg.Order = order;
        Save();
    }

    public void ResetOrder()
    {
        // 主程序自带的排前面，插件登记的按登记先后
        _cfg.Order = BuiltIn.Select(b => b.Id)
            .Concat(_providers.Select(p => p.Id).Where(id => BuiltIn.All(b => !b.Id.Equals(id, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        Save();
    }

    // ---------------- 发提醒 ----------------

    public void Fire(string providerId, string title, string message)
    {
        if (!_cfg.Enabled) return;
        if (!IsOnDirect(providerId)) return;

        var p = Providers.FirstOrDefault(x => x.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase));
        var ev = new StpReminderEventArgs
        {
            Provider = providerId,
            Title = title,
            Message = message ?? "",
            Glyph = p?.Glyph ?? "\uE7ED",
            Duration = Duration
        };
        Log.Info($"提醒：{providerId} · {title}");
        Play(ev);
    }

    private void Play(StpReminderEventArgs ev)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_cfg.Voice) Speak(ev);
                if (_cfg.Sound) PlaySound();
                if (_cfg.Effect) ScreenRipple.Play();

                var handled = false;
                Func<StpReminderEventArgs, bool>[] list;
                lock (_gate) list = _renderers.ToArray();
                foreach (var render in list)
                {
                    try
                    {
                        if (render(ev)) { handled = true; break; }
                    }
                    catch (Exception ex) { Log.Error("提醒渲染器出错", ex); }
                }

                // 没有插件接管就自己弹横幅：提醒不依赖任何插件
                if (!handled) ReminderBanner.Show(ev, _cfg.Topmost);
            }
            catch (Exception ex) { Log.Error("提醒播放失败", ex); }
        });
    }

    /// <summary>念一条提醒（标题 + 正文），引擎 / 说话人 / 音量按提醒页里的设置。</summary>
    public void Speak(StpReminderEventArgs ev)
    {
        var line = string.IsNullOrWhiteSpace(ev.Message) ? ev.Title : $"{ev.Title}。{ev.Message}";
        line = line.Replace("\r", " ").Replace("\n", " ").Trim();
        if (line.Length == 0) return;
        var engine = _cfg.VoiceEngine == "sapi" ? "sapi" : "edge";
        var voice = engine == "sapi" || !string.IsNullOrWhiteSpace(_cfg.VoiceName) ? _cfg.VoiceName : "";
        Tts.Speak(line, 0, voice, engine, (int)Math.Round(Math.Clamp(_cfg.VoiceVolume, 0, 100)));
    }

    public void SpeakText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var engine = _cfg.VoiceEngine == "sapi" ? "sapi" : "edge";
        Tts.Speak(text, 0, _cfg.VoiceName, engine, (int)Math.Round(Math.Clamp(_cfg.VoiceVolume, 0, 100)));
    }

    private void PlaySound()
    {
        var file = _cfg.SoundPath;
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) return;
        if (!PlatformBridge.IsWindows)
        {
            PlatformUnixAudio.Play(file);
            return;
        }
        try
        {
            Task.Run(() =>
            {
                try { new SoundPlayer(file).Play(); }
                catch (Exception ex) { Log.Warn($"提醒音效播放失败：{ex.Message}"); }
            });
        }
        catch (Exception ex) { Log.Warn($"提醒音效播放失败：{ex.Message}"); }
    }

    /// <summary>设置页「试一条提醒」用。</summary>
    public void Test(string providerId = "stp.system")
    {
        var p = Providers.FirstOrDefault(x => x.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase))
                ?? Providers.FirstOrDefault();
        Fire(p?.Id ?? "stp.system", p?.Title ?? "提醒", "这是一条测试提醒。");
    }
}
