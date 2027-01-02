using Avalonia.Controls;

namespace SmartTeachPen.Sdk;

/// <summary>插件元信息，对应安装包里的 manifest.json。</summary>
public sealed class PluginManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>主 dll 文件名（相对插件目录）。</summary>
    public string Entry { get; set; } = "";
    /// <summary>插件实现的 STP 插件接口版本。</summary>
    public string ApiVersion { get; set; } = "1.0";
    /// <summary>设置页需要的权限声明（预留）。</summary>
    public string[]? Permissions { get; set; }
}

/// <summary>宿主提供给插件的能力。插件不许直接碰宿主的内部类型。</summary>
public interface IStpHost
{
    /// <summary>主程序版本，如 1.1.0。</summary>
    string AppVersion { get; }

    /// <summary>本插件自己的数据目录（data\plugins\插件Id\data），已创建。</summary>
    string DataDirectory { get; }

    /// <summary>STP 的 data 根目录。</summary>
    string StpDataDirectory { get; }

    /// <summary>当前是否深色。</summary>
    bool IsDark { get; }

    /// <summary>右下角气泡提示。</summary>
    void Toast(string message);

    /// <summary>用主程序的 TTS 念一句话。</summary>
    void Speak(string text);

    /// <summary>带引擎与说话人的 TTS：engine 取 "edge"（在线神经语音）或 "sapi"（系统语音），rate 为语速 -10…10。</summary>
    void Speak(string text, string engine, string voice, double rate);

    /// <summary>宿主统一的提醒接口：插件在这里登记提供方、发提醒、接管渲染。</summary>
    IStpReminders Reminders { get; }

    /// <summary>请求主程序切主题（"light" / "dark"）。</summary>
    void SetTheme(string variant);

    /// <summary>当前主题强调色，形如 #4C8DFF。</summary>
    string Accent { get; }

    /// <summary>
    /// 让用户挑一个文件（导入插件包用）。filters 形如 "stpspi" / "cipx"；取消时回调收到 null。
    /// 回调在 UI 线程触发。
    /// </summary>
    void PickFile(string filter, string title, Action<string?> then);

    /// <summary>
    /// 导入一个 STP 原生插件包（.stpspi，本质是 zip）：解压到 data\plugins\插件Id、装完立刻加载。
    /// 返回插件 id；包不合法会抛异常（消息可直接给用户看）。
    /// </summary>
    string InstallPluginPackage(string filePath);

    /// <summary>导入一个 ClassIsland 插件包（.cipx）到 data\ciplugins，返回落盘路径。</summary>
    string InstallCiPackage(string filePath);
}

/// <summary>一条提醒提供方：什么时候发由插件自己判断，怎么发由 STP 统一管。</summary>
public sealed record StpReminderProvider(string Id, string Glyph, string Title, string Description)
{
    /// <summary>这一位提供方的「基本设置」页；不给就留空，设置窗右侧不显示内容。</summary>
    public Func<Control>? BasicSettings { get; init; }

    /// <summary>这一位提供方的「高级设置」页；给了才会多出第二个标签。</summary>
    public Func<Control>? AdvancedSettings { get; init; }
}

/// <summary>STP 统一提醒设置的快照，插件只读。</summary>
public sealed class StpReminderOptions
{
    public bool Enabled { get; set; } = true;
    public double Duration { get; set; } = 5;
    public bool Voice { get; set; } = true;
    public bool Effect { get; set; } = true;
    public bool Topmost { get; set; } = true;
}

/// <summary>STP 发出来的一条提醒（已经过统一设置的开关与时长过滤）。</summary>
public sealed class StpReminderEventArgs : EventArgs
{
    public required string Provider { get; init; }
    public required string Title { get; init; }
    public string Message { get; init; } = "";
    public string Glyph { get; init; } = "\uE7ED";
    public double Duration { get; init; } = 5;
}

/// <summary>
/// STP 统一的提醒接口：提供方登记、开关与优先级、时长、语音、强调特效、音效、置顶都在宿主这一层，
/// 插件只负责「什么时候发」和「要不要把它画到自己界面上」。
/// </summary>
public interface IStpReminders
{
    /// <summary>已登记的提供方（含主程序自带的），按用户排好的优先级。</summary>
    IReadOnlyList<StpReminderProvider> Providers { get; }

    StpReminderOptions Options { get; }

    /// <summary>这一路提醒现在是否该发（总开关 + 该提供方开关）。</summary>
    bool IsOn(string providerId);

    void RegisterProvider(StpReminderProvider provider);

    /// <summary>
    /// 登记渲染器：把提醒画进自己的界面（如 STI 顶栏）。返回 true 表示已渲染，宿主不再弹自己的横幅。
    /// </summary>
    void RegisterRenderer(Func<StpReminderEventArgs, bool> render);

    /// <summary>发一条提醒。开关、语音、特效、时长都由宿主统一处理。</summary>
    void Fire(string providerId, string title, string message);

    /// <summary>提醒设置变了（开关/顺序/时长/语音/特效），插件可据此刷新界面。</summary>
    event Action? Changed;
}

/// <summary>所有 STP 原生插件都必须实现这一个。</summary>
public interface IStpPlugin
{
    /// <summary>宿主读完 manifest 后调用一次；这里不要做重活，也别碰 UI。</summary>
    void OnLoad(IStpHost host);

    /// <summary>停用/退出时调用，释放资源、停计时器。</summary>
    void OnUnload();
}

/// <summary>插件想在设置里占一页。宿主硬规定：每个插件自己的设置菜单最多两个，多出来的不再显示。</summary>
/// <param name="Id">页 Id，全插件唯一。</param>
/// <param name="Title">导航里显示的名字。</param>
/// <param name="Glyph">Segoe Fluent Icons 字形。</param>
/// <param name="CreateView">调用一次建一次界面，返回别缓存。</param>
/// <param name="Forwarded">true = 这一页是从第三方插件转发上来的（如 CI 通代 CI 插件挂的页），不占本插件两个名额。</param>
public sealed record StpSettingsPage(
    string Id,
    string Title,
    string Glyph,
    Func<Control> CreateView,
    bool Forwarded = false)
{
    /// <summary>老插件是按四个参数编的，这个重载保住二进制兼容，别删。</summary>
    public StpSettingsPage(string id, string title, string glyph, Func<Control> createView)
        : this(id, title, glyph, createView, false) { }
}

public interface IStpSettingsPlugin
{
    IEnumerable<StpSettingsPage> GetSettingsPages();
}

/// <summary>插件想在悬浮主栏上加按钮。</summary>
public sealed record StpCapsuleItem(
    string Id,
    string Glyph,
    string Tip,
    Action OnInvoke,
    bool VisibleOnlyInAnnotation = false);

public interface IStpCapsulePlugin
{
    IEnumerable<StpCapsuleItem> GetCapsuleItems();
}

/// <summary>插件想插一条自己画的东西（看板、时钟、课表都走这里）。</summary>
public sealed record StpOverlay(
    string Id,
    string Title,
    Func<Control> CreateView,
    bool DefaultVisible = true);

public interface IStpOverlayPlugin
{
    IEnumerable<StpOverlay> GetOverlays();
}

public static class StpApi
{
    /// <summary>插件接口版本。凡 ApiVersion 主版本号大于此值的插件拒绝加载。</summary>
    public const string Version = "2.0";
}
