using System.IO;
using System.Text.Json;

namespace SmartTeachPen.Services;

/// <summary>应用设置（点名语音、名单相关等），存 %LOCALAPPDATA%\SmartTeachPen\app.json。</summary>
public sealed class AppSettings
{
    public bool TtsEnabled { get; set; } = true;
    /// <summary>auto = 优先 Edge TTS，失败用系统 TTS；edge = 仅 Edge TTS；system = 仅系统 TTS。</summary>
    public string TtsEngine { get; set; } = "system";
    public string TtsVoice { get; set; } = "zh-CN-XiaoxiaoNeural";
    /// <summary>Edge TTS 中转服务地址（如 https://tts.kina.ink），留空则直连微软。</summary>
    public string TtsRelayUrl { get; set; } = "https://tts.kina.ink";
    public double TtsRate { get; set; } = 1.0;
    public string PrefixText { get; set; } = "";     // 播报前文本
    public string SuffixText { get; set; } = "";     // 播报后文本
    public int RollCallSeconds { get; set; } = 3;      // 点名结果停留秒数

    // ---------- 基本 ----------
    public bool AutoStart { get; set; }                 // 开机自动启动
    public bool StartInTray { get; set; }               // 启动后收起到托盘
    public bool CloseToTray { get; set; } = true;       // 关闭按钮收托盘

    // ---------- 存储 / 隐私 ----------
    public int LogRetentionDays { get; set; } = 30;     // 0 = 永久
    public bool UsageStats { get; set; }                // 匿名使用统计（仅本地）
    public bool CrashReport { get; set; } = true;       // 崩溃日志写入本地

    // ---------- 外观 ----------
    public string CapsuleSize { get; set; } = "standard"; // small | standard | large
    public bool Animations { get; set; } = true;

    // ---------- 组件 ----------
    public bool ShowCapsule { get; set; } = true;
    public bool ShowRollCall { get; set; } = true;
    public bool ShowTools { get; set; } = true;
    public bool ShowWeather { get; set; }

    // ---------- 天气（待接 API，先落配置） ----------
    public string WeatherCity { get; set; } = "铜仁";
    public bool WeatherAutoLocate { get; set; }
    public string TempUnit { get; set; } = "C";         // C | F
    public int WeatherRefreshMinutes { get; set; } = 60;
    public bool WeatherHideInClass { get; set; } = true;
    /// <summary>天气图标包：lucide（默认）| fluent | sf | text</summary>
    public string WeatherIconPack { get; set; } = "lucide";

    // ---------- 更新 ----------
    public bool AutoCheckUpdate { get; set; } = true;
    public string UpdateChannel { get; set; } = "preview"; // stable | preview

    // ---------- 本地统计 ----------
    public long RollCallCount { get; set; }
    public long AnnotateCount { get; set; }

    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");
    private static readonly string File = Path.Combine(Dir, "app.json");

    private static AppSettings? _current;
    public static AppSettings Current => _current ??= Load();

    public static AppSettings Load()
    {
        try
        {
            if (System.IO.File.Exists(File))
                return JsonSerializer.Deserialize<AppSettings>(System.IO.File.ReadAllText(File)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            _current = this;
        }
        catch { }
    }
}

