using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmartTeachPen.App;

/// <summary>
/// 设置页读写 SmartTeachIsland 的 island.json 的桥。
/// 插件目录按 manifest id 找；改了文件插件自己会热加载，不用重启。
/// </summary>
public static class IslandBridge
{
    public const string PluginId = "ink.kina.stp.island";

    /// <summary>组件 id：时钟 / 天气 / 课表。</summary>
    public static readonly string[] Components = { "clock", "weather", "timetable" };

    public static string? ConfigPath
    {
        get
        {
            var dir = App.Plugins.Plugins
                .FirstOrDefault(p => string.Equals(p.Manifest.Id, PluginId, StringComparison.OrdinalIgnoreCase))
                ?.Directory;
            return dir is null ? null : Path.Combine(dir, "data", "island.json");
        }
    }

    public static bool Available => ConfigPath is not null;

    public static JsonObject Load()
    {
        var path = ConfigPath;
        if (path is null) return new JsonObject { ["Order"] = new JsonArray(Components.Select(c => (JsonNode)c!).ToArray()) };
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject obj)
                return obj;
        }
        catch (Exception ex)
        {
            Log.Warn("读取 island.json 失败：" + ex.Message);
        }

        var fresh = new JsonObject
        {
            ["ShowClock"] = true,
            ["ShowWeather"] = true,
            ["ShowTimetable"] = true,
            ["FontScale"] = 1.0,
            ["Hour24"] = true,
            ["ShowSeconds"] = false,
            ["ShowDate"] = true,
            ["Order"] = new JsonArray(Components.Select(c => (JsonNode)c!).ToArray())
        };
        return fresh;
    }

    public static bool Bool(JsonObject cfg, string key, bool fallback)
        => cfg[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    public static double Number(JsonObject cfg, string key, double fallback)
        => cfg[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : fallback;

    /// <summary>组件顺序：只认三块已知组件，去重后把漏掉的补齐。</summary>
    public static string[] Order(JsonObject cfg)
    {
        var list = new List<string>();
        if (cfg["Order"] is JsonArray arr)
            foreach (var node in arr)
                if (node is JsonValue v && v.TryGetValue<string>(out var s) && Components.Contains(s) && !list.Contains(s))
                    list.Add(s);
        foreach (var id in Components)
            if (!list.Contains(id)) list.Add(id);
        return list.ToArray();
    }

    /// <summary>读一份、改一份、写回去。插件监听到文件变化会当场重排看板。</summary>
    public static JsonObject Edit(Action<JsonObject> mutate)
    {
        var cfg = Load();
        mutate(cfg);
        Save(cfg);
        return cfg;
    }

    public static void Save(JsonObject cfg)
    {
        var path = ConfigPath;
        if (path is null) return;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, cfg.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
        }
        catch (Exception ex)
        {
            Log.Error("写入 island.json 失败", ex);
        }
    }

    public static void Set(string key, JsonNode? value) => Edit(cfg => cfg[key] = value);

    /// <summary>
    /// 把主程序的主题色推给 STI 插件（进程内插件，主程序不引用它的工程，只能走反射）。
    /// STI 的顶栏提醒进度线、图标底、提醒强调波纹都用 StiAccent，同步之后
    /// 主栏 / 点名浮窗 / 点名波纹 / STI 顶栏 / STI 提醒波纹是同一个颜色。
    /// </summary>
    public static void SyncAccent()
    {
        try
        {
            var color = StpTheme.Parse(App.Settings.Accent, Avalonia.Media.Color.Parse("#4C8DFF"));
            foreach (var p in App.Plugins.Plugins)
            {
                var inst = p.Instance;
                if (inst is null) continue;
                var t = inst.GetType().Assembly.GetType("SmartTeachIsland.StiAccent");
                if (t?.GetProperty("Value", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static) is not { } prop)
                    continue;
                prop.SetValue(null, color);
                if (!_logged)
                {
                    _logged = true;
                    Log.Info($"STI 主题色已同步：{App.Settings.Accent}");
                }
            }
        }
        catch (Exception ex) { Log.Error("同步 STI 主题色失败", ex); }
    }

    private static bool _logged;
}
