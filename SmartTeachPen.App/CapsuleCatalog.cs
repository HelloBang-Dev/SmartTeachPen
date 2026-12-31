namespace SmartTeachPen.App;

/// <summary>主栏上的一个组件：编辑模式的「组件库」条目，也是主栏实际渲染的依据。</summary>
public sealed record CapsuleDef(string Id, string Name, string Glyph, string Tip, bool AnnotateOnly = false);

/// <summary>
/// 主栏组件目录 + 顺序/显隐读写。
/// 顺序存在 app.json 的 CapsuleOrder，隐藏项在 CapsuleHidden；
/// 新版本加了组件时，老配置里没有的 id 会自动补到末尾，不会丢按钮。
/// </summary>
public static class CapsuleCatalog
{
    public const string Select = "select";
    public const string Annotate = "annotate";
    public const string Eraser = "eraser";
    public const string RollCall = "rollcall";
    public const string Tools = "tools";
    public const string Weather = "weather";

    /// <summary>组件库里的全部组件，顺序即默认顺序（跟设计稿一致：选择 / 批注 / 橡皮 / 点名 / 工具 / 天气简报）。</summary>
    public static readonly CapsuleDef[] All =
    {
        new(Select, "选择", "\uE8B0", "拖动主栏 · 点一下展开/收起收纳栏"),
        new(Annotate, "批注", "\uE70F", "批注"),
        new(Eraser, "橡皮", "\uE75C", "橡皮（面积擦）"),
        new(RollCall, "点名", "\uE77B", "随机点名"),
        new(Tools, "工具", "", "笔宽 / 橡皮大小"),
        new(Weather, "天气简报", "\uE753", "天气简报")
    };

    public static CapsuleDef? Get(string id) => All.FirstOrDefault(d => d.Id == id);

    public static List<string> DefaultOrder() => All.Select(d => d.Id).ToList();

    /// <summary>当前生效的顺序：配置里的已知 id 在前，缺的按默认顺序补到末尾。</summary>
    public static List<string> Order(AppSettings cfg)
    {
        var list = new List<string>();
        // 老配置里这两个键可能是 null（手改过 JSON），一律当空处理
        foreach (var id in cfg.CapsuleOrder ?? new List<string>())
        {
            if (id is null || Get(id) is null || list.Contains(id)) continue;
            list.Add(id);
        }
        foreach (var def in All)
            if (!list.Contains(def.Id)) list.Add(def.Id);
        return list;
    }

    public static bool Shown(AppSettings cfg, string id) => !(cfg.CapsuleHidden ?? new List<string>()).Contains(id);

    public static void Save(AppSettings cfg, IEnumerable<string> order, IEnumerable<string> hidden)
    {
        cfg.CapsuleOrder = order.Where(id => Get(id) is not null).Distinct().ToList();
        cfg.CapsuleHidden = hidden.Where(id => Get(id) is not null).Distinct().ToList();
        cfg.Save();
    }

    /// <summary>Default 预设：一键换一套排布，不立即落盘，等「完成」再存。</summary>
    public static (List<string> Order, List<string> Hidden) Preset(string key) => key switch
    {
        "lean" => (new List<string> { Select, Annotate, RollCall, Weather },
                   new List<string> { Eraser, Tools }),
        "pen" => (new List<string> { Select, Annotate, Eraser, Tools, RollCall, Weather },
                  new List<string>()),
        _ => (DefaultOrder(), new List<string>())
    };

    public static string PresetName(string key) => key switch
    {
        "lean" => "精简",
        "pen" => "批注优先",
        _ => "标准"
    };
}
