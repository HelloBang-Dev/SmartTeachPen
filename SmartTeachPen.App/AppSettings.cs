using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartTeachPen.App;

public sealed class AppSettings
{
    // ---- 外观 ----
    public bool Dark { get; set; }
    public string Accent { get; set; } = "#4C8DFF";
    /// <summary>主栏缩放，0.8–1.3。</summary>
    public double Scale { get; set; } = 1.0;

    // ---- 主栏 ----
    public bool Expanded { get; set; }
    public int CapsuleX { get; set; } = -1;
    public int CapsuleY { get; set; } = -1;
    /// <summary>主栏组件顺序（「编辑主界面」里排的），空 = 用默认顺序。</summary>
    public List<string> CapsuleOrder { get; set; } = new();
    /// <summary>主栏里隐藏掉的组件 id，默认全部显示。</summary>
    public List<string> CapsuleHidden { get; set; } = new();

    /// <summary>主栏按钮下方显示文字标题（Inkeys 那种图标 + 文字）。</summary>
    public bool CapsuleLabels { get; set; } = true;

    // ---- 行为 ----
    public bool AutoStart { get; set; }
    public bool TrayHintShown { get; set; }
    public double PenWidth { get; set; } = 3.2;
    /// <summary>笔类型：hard 硬笔 / soft 软笔 / highlighter 荧光笔 / brush 刷子。</summary>
    public string PenType { get; set; } = "hard";
    public string PenColor { get; set; } = "#FFFF3B30";
    public bool Pressure { get; set; } = true;
    public double EraserRadius { get; set; } = 26;
    public bool PenSmooth { get; set; } = true;
    /// <summary>尺规：off / line（直尺）/ protractor（量角器）。</summary>
    public string RulerMode { get; set; } = "off";
    /// <summary>尺规与笔迹吸附的判定距离（像素）。</summary>
    public double RulerSnap { get; set; } = 14;

    /// <summary>超级恢复：退出批注时清空板书并留快照，下次可一键找回。</summary>
    public bool RestoreBoard { get; set; } = true;

    // ---- 课堂 ----
    public bool RollCallNoRepeat { get; set; } = true;
    public string RollCallListPath { get; set; } = "";
    /// <summary>点名结果往哪展示：overlay = 浮窗大卡片；sti = 推到 SmartTeachIsland 顶栏那一条。</summary>
    public string RollCallChannel { get; set; } = "overlay";
    /// <summary>点名结果在屏幕上停留几秒后自动收起；0 = 不自动收起，只能手动关。默认 3 秒。</summary>
    public int RollCallSeconds { get; set; } = 3;
    /// <summary>CI 同款全屏强调特效：点名时从屏幕中心扩散一圈强调色波纹。</summary>
    public bool EmphasisEffect { get; set; } = true;
    public bool TtsEnabled { get; set; } = true;
    /// <summary>sapi：系统语音；edge：Edge 在线语音（需要网络）。</summary>
    public string TtsEngine { get; set; } = "edge";
    public string TtsVoice { get; set; } = "";
    public string TtsPrefix { get; set; } = "请";
    public string TtsSuffix { get; set; } = "同学回答";
    public double TtsRate { get; set; } = 0;

    // ---- 天气 ----
    public bool WeatherEnabled { get; set; } = true;
    public string WeatherCity { get; set; } = "铜仁";
    public int WeatherRefreshMinutes { get; set; } = 30;

    // ---- 存储与更新 ----
    public string ScreenshotDir { get; set; } = "";
    public bool CheckUpdateOnStart { get; set; } = false;
    /// <summary>上次检查更新的结果：new:x.y.z / none / error:原因，空 = 还没查过。</summary>
    public string LastUpdateCheck { get; set; } = "";
    /// <summary>上次检查更新的时间（yyyy-MM-dd HH:mm:ss）。</summary>
    public string LastUpdateTime { get; set; } = "";
    public string ThemePackPath { get; set; } = "";

    // ---- 首次启动 ----
    public bool OobeDone { get; set; }

    /// <summary>已经点过「我已知晓」的预览版本号；和当前版本不一致时，启动先弹预览版提示。</summary>
    public string BetaNoticeAccepted { get; set; } = "";

    [JsonIgnore] public static string FilePath => AppPaths.ConfigFile;

    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Opt);
                if (s is not null) return s.Normalize();
            }
        }
        catch (Exception ex) { Log.Error("读取配置失败，用默认值", ex); }
        return new AppSettings();
    }

    public AppSettings Normalize()
    {
        Scale = Math.Clamp(Scale, 0.8, 1.3);
        CapsuleOrder ??= new();
        CapsuleHidden ??= new();
        PenWidth = Math.Clamp(PenWidth, 1, 24);
        EraserRadius = Math.Clamp(EraserRadius, 8, 120);
        if (string.IsNullOrWhiteSpace(Accent) || !Accent.StartsWith('#')) Accent = "#4C8DFF";
        if (string.IsNullOrWhiteSpace(PenColor) || !PenColor.StartsWith('#')) PenColor = "#FFFF3B30";
        if (RulerMode is not ("line" or "tri45" or "tri60" or "protractor" or "compass")) RulerMode = "off";
        if (TtsEngine is not ("edge")) TtsEngine = "sapi";
        if (RollCallChannel is not ("sti" or "both")) RollCallChannel = "overlay";
        TtsRate = Math.Clamp(TtsRate, -8, 8);
        WeatherRefreshMinutes = Math.Clamp(WeatherRefreshMinutes, 5, 720);
        if (string.IsNullOrWhiteSpace(WeatherCity)) WeatherCity = "铜仁";
        if (string.IsNullOrWhiteSpace(ScreenshotDir)) ScreenshotDir = AppPaths.Screenshots;
        return this;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Config);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opt));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Error("保存配置失败", ex); }
    }
}
