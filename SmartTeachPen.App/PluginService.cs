using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using SmartTeachPen.Sdk;

namespace SmartTeachPen.App;

public sealed class LoadedPlugin
{
    public required PluginManifest Manifest { get; init; }
    public required string Directory { get; init; }
    public IStpPlugin? Instance { get; set; }
    public bool Loaded => Instance is not null;
    public string? Error { get; set; }
    public System.Runtime.Loader.AssemblyLoadContext? Context { get; set; }
}

/// <summary>
/// 插件是独立 dll，放在 data\plugins\插件Id\ 下（manifest.json + 主 dll + 资源），
/// 每个插件一个可回收 AssemblyLoadContext；Avalonia 与 Sdk 由宿主共享，不重复加载。
/// </summary>
public sealed class PluginService
{
    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;

        public PluginLoadContext(string mainDll) : base(isCollectible: true)
            => _resolver = new AssemblyDependencyResolver(mainDll);

        protected override Assembly? Load(AssemblyName name)
        {
            // 宿主已经加载的（Avalonia、Contract、基础库）一律共享，避免类型身份不一致
            foreach (var asm in Default.Assemblies)
                if (string.Equals(asm.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase))
                    return null;

            var path = _resolver.ResolveAssemblyToPath(name);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }

    private sealed class PluginHost : IStpHost
    {
        private readonly LoadedPlugin _plugin;
        private readonly PluginService _owner;

        public PluginHost(LoadedPlugin plugin, PluginService owner)
        {
            _plugin = plugin;
            _owner = owner;
        }

        public string AppVersion => App.Version;

        public string DataDirectory
        {
            get
            {
                var dir = Path.Combine(_plugin.Directory, "data");
                System.IO.Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public string StpDataDirectory => AppPaths.Data;

        public bool IsDark => App.Settings.Dark;

        public string Accent => App.Settings.Accent;

        public void Toast(string message) => App.Capsule?.ShowToast(message);

        public void Speak(string text) => Tts.Speak(text);

        public void Speak(string text, string engine, string voice, double rate) =>
            Tts.Speak(text, (int)Math.Round(rate), voice ?? "", engine ?? "");

        public IStpReminders Reminders => SmartTeachPen.App.Reminders.Instance;

        public void SetTheme(string variant)
        {
            App.Settings.Dark = string.Equals(variant, "dark", StringComparison.OrdinalIgnoreCase);
            App.Settings.Save();
            App.ApplyTheme();
        }

        public void PickFile(string filter, string title, Action<string?> then) => App.PickFileAsync(filter, title, then);

        public string InstallPluginPackage(string filePath) => _owner.InstallPackage(filePath);

        public string InstallCiPackage(string filePath) => _owner.InstallCiPackage(filePath);
    }

    public List<LoadedPlugin> Plugins { get; } = new();

    /// <summary>硬规定：每个插件自己的设置菜单最多两个，超出的丢掉并记日志，别让导航被一个插件撑爆。</summary>
    public const int MaxSettingsPagesPerPlugin = 2;

    public IEnumerable<StpSettingsPage> SettingsPages =>
        SettingsPagesByPlugin.Select(x => x.Page);

    /// <summary>带插件名的设置页：设置窗导航里按插件分组，每个插件一块自己的菜单（最多两项）。</summary>
    public IEnumerable<(string Plugin, StpSettingsPage Page)> SettingsPagesByPlugin =>
        Plugins.Where(p => p.Loaded).SelectMany(PagesOf);

    /// <summary>取某个插件要挂的设置页：自己声明的按 MaxSettingsPagesPerPlugin 截断，转发页不计名额。</summary>
    private static IEnumerable<(string, StpSettingsPage)> PagesOf(LoadedPlugin plugin)
    {
        if (plugin.Instance is not IStpSettingsPlugin s) yield break;

        StpSettingsPage[] list;
        try
        {
            list = s.GetSettingsPages()?.ToArray() ?? Array.Empty<StpSettingsPage>();
        }
        catch (Exception ex)
        {
            Log.Warn($"插件 {plugin.Manifest.Name} 取设置页失败：{ex.GetType().Name} {ex.Message}");
            yield break;
        }

        var own = 0;
        var dropped = new List<string>();
        foreach (var page in list)
        {
            if (page is null) continue;
            if (!page.Forwarded)
            {
                if (own >= MaxSettingsPagesPerPlugin)
                {
                    dropped.Add(page.Title);
                    continue;
                }
                own++;
            }
            yield return (plugin.Manifest.Name, page);
        }

        if (dropped.Count > 0)
            Log.Warn($"插件 {plugin.Manifest.Name} 设置菜单超限：已挂 {own} 个，忽略 {dropped.Count} 个（{string.Join("、", dropped)}）");
    }

    public IEnumerable<StpCapsuleItem> CapsuleItems =>
        Plugins.Where(p => p.Loaded).SelectMany(p => p.Instance is IStpCapsulePlugin c ? c.GetCapsuleItems() : Array.Empty<StpCapsuleItem>());

    public void LoadAll()
    {
        Directory.CreateDirectory(AppPaths.Plugins);
        // 不清空列表：导入包时可能已经先加载过某个插件，再整轮扫一遍会出两个实例
        foreach (var dir in Directory.GetDirectories(AppPaths.Plugins))
            LoadDir(dir);

        // 插件自带的设置页要立刻出现在设置窗导航里：设置窗常常比插件早开一步，
        // 不刷一次导航的话「插件」分组下面永远是空的，得关掉重开才看得见
        if (Plugins.Any(p => p.Loaded)) SettingsChanged?.Invoke();
    }

    /// <summary>插件的设置页/主栏项发生变化时通知宿主（设置窗重建导航）。</summary>
    public event Action? SettingsChanged;

    /// <summary>加载一个插件目录，失败记进 Error 不算崩。</summary>
    private LoadedPlugin? LoadDir(string dir)
    {
        var manifestFile = Path.Combine(dir, "manifest.json");
        if (!File.Exists(manifestFile)) return null;

            PluginManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PluginManifest>(
                File.ReadAllText(manifestFile),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new PluginManifest();
        }
        catch (Exception ex)
        {
            Log.Error($"manifest 解析失败：{manifestFile}", ex);
            return null;
        }

        if (string.IsNullOrWhiteSpace(manifest.Id)) manifest.Id = Path.GetFileName(dir);
        if (string.IsNullOrWhiteSpace(manifest.Name)) manifest.Name = manifest.Id;
        if (string.IsNullOrWhiteSpace(manifest.Entry)) return null;

        // 同一个 id 已经在跑就直接跳过，整轮扫描不会把插件装出两个实例
        if (Plugins.Any(p => p.Manifest.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase)))
            return null;

        var dllPath = Path.Combine(dir, manifest.Entry);
        var item = new LoadedPlugin { Manifest = manifest, Directory = dir };

        try
        {
            if (!File.Exists(dllPath)) throw new FileNotFoundException("插件主 dll 不存在", dllPath);
            if (MajorOf(manifest.ApiVersion) > MajorOf(StpApi.Version))
                throw new InvalidOperationException($"插件接口 {manifest.ApiVersion} 高于宿主 {StpApi.Version}");

            var ctx = new PluginLoadContext(dllPath);
            var asm = ctx.LoadFromAssemblyPath(dllPath);
            var type = asm.GetTypes().FirstOrDefault(t =>
                typeof(IStpPlugin).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
                ?? throw new InvalidOperationException("找不到实现 IStpPlugin 的类型");

            var instance = (IStpPlugin)Activator.CreateInstance(type)!;
            instance.OnLoad(new PluginHost(item, this));
            item.Instance = instance;
            item.Context = ctx;
            Log.Info($"插件已加载：{manifest.Name} {manifest.Version}（{manifest.Id}）");
            // 插件都加载完（含 STI）就把主题色推过去；早于 STI 加载时这次是空转，ApplyTheme 还会再推
            IslandBridge.SyncAccent();
        }
        catch (Exception ex)
        {
            item.Error = ex.Message;
            // 把真正缺的类型/成员写进日志，裁剪版排查插件兼容问题全靠这行
            var detail = ex switch
            {
                System.Reflection.ReflectionTypeLoadException rtle =>
                    string.Join(" | ", rtle.LoaderExceptions.Select(e => e?.Message ?? "null")),
                _ => (ex.InnerException ?? ex).ToString()
            };
            Log.Error($"插件加载失败：{manifest.Id} :: {ex.GetType().Name} :: {detail}", ex);
        }

        Plugins.Add(item);
        return item;
    }

    /// <summary>把一个已加载的插件卸下来（导入新版本包之前用）。</summary>
    private void UnloadOne(string id)
    {
        var old = Plugins.FirstOrDefault(p => p.Manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (old is null) return;
        try { if (old.Loaded) old.Instance!.OnUnload(); } catch (Exception ex) { Log.Error($"插件卸载异常：{id}", ex); }
        try { old.Context?.Unload(); } catch { }
        Plugins.Remove(old);
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>
    /// 装一个 .stpspi（zip）：解到 data\plugins\插件Id、卸掉同名旧版本、装完立刻加载。
    /// 包不合法就抛异常，消息直接给用户看。
    /// </summary>
    public string InstallPackage(string filePath)
    {
        if (!File.Exists(filePath)) throw new FileNotFoundException("插件包不存在", filePath);

        var temp = Path.Combine(Path.GetTempPath(), "stp-pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            System.IO.Compression.ZipFile.ExtractToDirectory(filePath, temp, true);

            var root = temp;
            if (!File.Exists(Path.Combine(root, "manifest.json")))
            {
                var hit = Directory.GetDirectories(temp)
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, "manifest.json")));
                if (hit is null) throw new InvalidOperationException("插件包里没有 manifest.json");
                root = hit;
            }

            var manifest = JsonSerializer.Deserialize<PluginManifest>(
                File.ReadAllText(Path.Combine(root, "manifest.json")),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new PluginManifest();

            var id = string.IsNullOrWhiteSpace(manifest.Id) ? Path.GetFileName(root) : manifest.Id;
            if (string.IsNullOrWhiteSpace(manifest.Entry)) throw new InvalidOperationException("manifest 里没有 entry（主 dll 文件名）");

            var target = Path.Combine(AppPaths.Plugins, id);
            UnloadOne(id);
            Directory.CreateDirectory(AppPaths.Plugins);

            // 旧目录能删就删，dll 还被占着就原地覆盖
            try
            {
                if (Directory.Exists(target)) Directory.Delete(target, true);
            }
            catch { }

            CopyDir(root, target);
            Log.Info($"导入插件包：{manifest.Name} {manifest.Version}（{id}）");

            LoadDir(target);
            App.Capsule?.RefreshLayout();
            return id;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    /// <summary>装一个 .cipx：丢进 data\ciplugins，由 CI通 载入。</summary>
    public string InstallCiPackage(string filePath)
    {
        if (!File.Exists(filePath)) throw new FileNotFoundException("插件包不存在", filePath);
        if (!filePath.EndsWith(".cipx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("这不是 .cipx 插件包");

        var dir = Path.Combine(AppPaths.Data, "ciplugins");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, Path.GetFileName(filePath));
        File.Copy(filePath, target, true);
        Log.Info($"导入 CI 插件包：{Path.GetFileName(filePath)}");
        return target;
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, dir)));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dst, Path.GetRelativePath(src, file));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to, true);
            }
            catch (IOException ex) { Log.Warn($"覆盖文件失败（可能正被占用）：{Path.GetFileName(file)} {ex.Message}"); }
        }
    }

    public void Shutdown()
    {
        foreach (var p in Plugins.Where(p => p.Loaded))
        {
            try { p.Instance!.OnUnload(); } catch (Exception ex) { Log.Error($"插件卸载异常：{p.Manifest.Id}", ex); }
            try { p.Context?.Unload(); } catch { /* 回收失败无所谓，进程要退了 */ }
        }
    }

    private static int MajorOf(string? version) =>
        int.TryParse((version ?? "1").Split('.')[0], out var v) ? v : 1;
}

