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

        public PluginHost(LoadedPlugin plugin) => _plugin = plugin;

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

        public void SetTheme(string variant)
        {
            App.Settings.Dark = string.Equals(variant, "dark", StringComparison.OrdinalIgnoreCase);
            App.Settings.Save();
            App.ApplyTheme();
        }
    }

    public List<LoadedPlugin> Plugins { get; } = new();

    public IEnumerable<StpSettingsPage> SettingsPages =>
        Plugins.Where(p => p.Loaded).SelectMany(p => p.Instance is IStpSettingsPlugin s ? s.GetSettingsPages() : Array.Empty<StpSettingsPage>());

    public IEnumerable<StpCapsuleItem> CapsuleItems =>
        Plugins.Where(p => p.Loaded).SelectMany(p => p.Instance is IStpCapsulePlugin c ? c.GetCapsuleItems() : Array.Empty<StpCapsuleItem>());

    public void LoadAll()
    {
        Plugins.Clear();
        System.IO.Directory.CreateDirectory(AppPaths.Plugins);
        foreach (var dir in System.IO.Directory.GetDirectories(AppPaths.Plugins))
        {
            var manifestFile = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestFile)) continue;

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
                continue;
            }

            if (string.IsNullOrWhiteSpace(manifest.Id)) manifest.Id = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(manifest.Name)) manifest.Name = manifest.Id;
            if (string.IsNullOrWhiteSpace(manifest.Entry)) continue;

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
                instance.OnLoad(new PluginHost(item));
                item.Instance = instance;
                item.Context = ctx;
                Log.Info($"插件已加载：{manifest.Name} {manifest.Version}（{manifest.Id}）");
            }
            catch (Exception ex)
            {
                item.Error = ex.Message;
                Log.Error($"插件加载失败：{manifest.Id}", ex);
            }

            Plugins.Add(item);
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

