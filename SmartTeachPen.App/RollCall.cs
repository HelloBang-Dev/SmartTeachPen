using System.Reflection;

namespace SmartTeachPen.App;

/// <summary>
/// 名单抽取器。浮窗和 STI 顶栏两条展示渠道共用一份名单与「这一轮抽过谁」，
/// 这样「一轮内不重复」在两个渠道之间不会各算一套。
/// </summary>
public sealed class NamePicker
{
    public List<string> All { get; } = new();
    public HashSet<string> Used { get; } = new();

    private string _loaded = "";

    public void Set(IEnumerable<string> names)
    {
        All.Clear();
        Used.Clear();
        All.AddRange(names);
    }

    public void EnsureLoaded(string path)
    {
        if (string.Equals(_loaded, path ?? "", StringComparison.OrdinalIgnoreCase) && All.Count > 0) return;
        _loaded = path ?? "";
        All.Clear();
        Used.Clear();
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            Add(File.ReadAllText(path));
        }
        catch (Exception ex) { Log.Error("读取名单失败", ex); }
    }

    public void Add(string text)
    {
        var parts = text.Split(new[] { '\r', '\n', ',', '，', ';', '；', '\t', ' ' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        All.Clear();
        Used.Clear();
        All.AddRange(parts.Distinct());
    }

    /// <summary>抽一位；返回 null 表示没名单或这一轮已经抽完。</summary>
    public string? Pick(bool noRepeat)
    {
        if (All.Count == 0) return null;
        var pool = noRepeat ? All.Where(n => !Used.Contains(n)).ToList() : All.ToList();
        if (pool.Count == 0) return null;
        var name = pool[Random.Shared.Next(pool.Count)];
        Used.Add(name);
        return name;
    }
}

/// <summary>
/// 把点名结果画进 STI 顶栏那一条（不弹窗口、不另起一行）。
/// STI 是进程内插件，主程序不引用它的工程，这里反射拿到插件实例上的顶栏窗口，直接调它的 Flash。
/// </summary>
public static class RollCallBridge
{
    /// <summary>STI 装没装、顶栏开没开。</summary>
    public static bool Ready => Bar() is not null;

    private static object? Bar()
    {
        try
        {
            foreach (var p in App.Plugins.Plugins)
            {
                var inst = p.Instance;
                if (inst is null) continue;
                var t = inst.GetType();
                if (t.FullName != "SmartTeachIsland.IslandPlugin") continue;
                return t.GetField("_bar", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(inst);
            }
        }
        catch (Exception ex) { Log.Error("STI 顶栏取不到", ex); }
        return null;
    }

    /// <summary>推到顶栏；顶栏此刻没开着返回 false，交给调用方回落浮窗。</summary>
    public static bool Push(string title, string message, string glyph, double seconds)
    {
        try
        {
            var bar = Bar();
            if (bar is null)
            {
                Log.Info("STI 点名：顶栏没开着，回落浮窗");
                return false;
            }
            var flash = bar.GetType().GetMethod("Flash",
                new[] { typeof(string), typeof(string), typeof(string), typeof(double) });
            if (flash is null)
            {
                Log.Info("STI 点名：顶栏没有 Flash 入口，回落浮窗");
                return false;
            }
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                try { flash.Invoke(bar, new object[] { title, message, glyph, seconds }); }
                catch (Exception ex) { Log.Error("STI 点名渲染失败", ex); }
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("STI 点名入口取不到", ex);
            return false;
        }
    }
}
