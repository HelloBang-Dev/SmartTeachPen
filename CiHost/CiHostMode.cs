using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SmartTeachPen.CiHost;

/// <summary>
/// 「不依赖已安装的 ClassIsland」运行 CI 插件的宿主：
/// SmartTeachPen.exe --cihost &lt;profileDir&gt; --ci-plugin &lt;pluginDir&gt;
/// profileDir 是 CiTong 随包带的 CI 1.7 运行时（runtimes\v1\profile），pluginDir 是 .cipx 解开的目录。
/// 复用 STP 自己的 .NET 8 + WPF，所以不用另带一个 exe，也不要求机器装 .NET。
/// </summary>
internal static class CiHostMode
{
    public static Window Run(string profileDir, string pluginDir)
    {
        PrepareResources(profileDir);
        var view = new CiHostView(profileDir, pluginDir);
        var win = new PluginHostWindow("CI通 · " + DisplayName(pluginDir), view)
        {
            Width = 1080,
            Height = 720,
            MinWidth = 720,
            MinHeight = 520
        };
        win.Show();
        return win;
    }

    /// <summary>无界面自检：加载插件、把日志写文件，用来验证「没有 CI 也能跑」。</summary>
    public static int Probe(string profileDir, string pluginDir, string logPath)
    {
        var sb = new StringBuilder();
        try
        {
            PrepareResources(profileDir);
            var rt = new CiPluginRuntime(profileDir, pluginDir, line => sb.AppendLine(line));
            var page = rt.Execute(out _);
            sb.AppendLine(page is null
                ? "结论：插件已初始化，但没有可显示的设置页控件"
                : "结论：插件已初始化，并生成设置页控件 " + page.GetType().FullName);
            File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8);
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(logPath, sb + "\n异常：" + ex, Encoding.UTF8); } catch { }
            return 1;
        }
    }

    /// <summary>
    /// 把 CI 运行时目录当私有程序集目录，并挂上插件 XAML 依赖的 MaterialDesign 资源
    /// （插件直接引用 CI 主程序 App.xaml 里的 MaterialDesign3 与 HarmonyOsSans，缺一个就 XamlParseException）。
    /// </summary>
    private static void PrepareResources(string profileDir)
    {
        profileDir = Path.GetFullPath(profileDir);
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            try
            {
                var simple = new AssemblyName(e.Name).Name;
                if (string.IsNullOrWhiteSpace(simple)) return null;
                var candidate = Path.Combine(profileDir, simple + ".dll");
                return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
            }
            catch { return null; }
        };

        var app = Application.Current;
        if (app is null) return;

        void Merge(string uri)
        {
            try
            {
                var dict = new ResourceDictionary { Source = new Uri(uri) };
                if (!app.Resources.MergedDictionaries.Contains(dict))
                    app.Resources.MergedDictionaries.Add(dict);
            }
            catch { }
        }

        Merge("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign3.Defaults.xaml");
        Merge("pack://application:,,,/MaterialDesignColors;component/Themes/Recommended/Primary/MaterialDesignColor.Indigo.xaml");

        if (!app.Resources.Contains("HarmonyOsSans"))
            app.Resources["HarmonyOsSans"] = new FontFamily("HarmonyOS Sans SC, Microsoft YaHei UI");
    }

    private static string DisplayName(string pluginDir)
    {
        try
        {
            foreach (var name in new[] { "manifest.yml", "manifest.yaml" })
            {
                var path = Path.Combine(pluginDir, name);
                if (!File.Exists(path)) continue;
                foreach (var line in File.ReadAllLines(path))
                {
                    var t = line.Trim();
                    if (!t.StartsWith("name", StringComparison.OrdinalIgnoreCase)) continue;
                    var idx = t.IndexOf(':');
                    if (idx < 0) continue;
                    var value = t[(idx + 1)..].Trim().Trim('"', '\'').Trim();
                    if (value.Length > 0) return value;
                }
            }
        }
        catch { }
        return Path.GetFileName(pluginDir);
    }
}
