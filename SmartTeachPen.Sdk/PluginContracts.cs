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

/// <summary>所有 STP 原生插件都必须实现这一个。</summary>
public interface IStpPlugin
{
    /// <summary>宿主读完 manifest 后调用一次；这里不要做重活，也别碰 UI。</summary>
    void OnLoad(IStpHost host);

    /// <summary>停用/退出时调用，释放资源、停计时器。</summary>
    void OnUnload();
}

/// <summary>插件想在设置里占一页。</summary>
public sealed record StpSettingsPage(
    string Id,
    string Title,
    string Glyph,
    Func<Control> CreateView);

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
