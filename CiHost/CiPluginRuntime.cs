using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace SmartTeachPen.CiHost;

/// <summary>
/// CI 1.x 插件的加载与初始化（与界面无关，可独立跑）。
/// 只认 STP 自带的那套 CI 1.7 运行时（plugins\CiTong\runtimes\v1\profile），
/// 自己搭 Generic Host + DI，机器上不需要装 ClassIsland。
/// </summary>
internal sealed class CiPluginRuntime
{
    private readonly string _profileDir;
    private readonly string _pluginDir;
    private readonly Action<string> _say;
    private readonly List<string> _lines = new();

    public CiPluginRuntime(string profileDir, string pluginDir, Action<string>? say = null)
    {
        _profileDir = profileDir;
        _pluginDir = pluginDir;
        _say = say ?? (_ => { });
    }

    public string Log => string.Join(Environment.NewLine, _lines);

    /// <summary>加载成功时返回插件的设置页控件（1.x 插件多为 WPF UserControl / Page），否则 null。</summary>
    public FrameworkElement? Execute(out string report)
    {
        var sb = new System.Text.StringBuilder();
        void Say(string s) { sb.AppendLine(s); _lines.Add(s); _say(s); }

        Say("运行时目录：" + _profileDir);
        Say("插件目录：" + _pluginDir);

        var core = Path.Combine(_profileDir, "ClassIsland.Core.dll");
        if (!File.Exists(core))
        {
            Say("缺少 ClassIsland.Core.dll（CI 1.x 运行时没有随插件带上）");
            report = sb.ToString();
            return null;
        }
        Say("STP 自带的 CI 1.x 插件运行环境已就绪（只截取运行环境，不含 ClassIsland 主程序，机器上不用装 CI）");

        var dlls = Directory.GetFiles(_pluginDir, "*.dll", SearchOption.TopDirectoryOnly)
            .Where(p => !IsRuntimeAssembly(Path.GetFileNameWithoutExtension(p)))
            .OrderBy(p => p)
            .ToArray();
        Say($"候选插件程序集 {dlls.Length} 个");

        foreach (var dll in dlls)
        {
            try
            {
                var alc = new CiPluginLoadContext(dll, _pluginDir, _profileDir);
                var asm = alc.LoadFromAssemblyPath(dll);
                var entry = asm.GetTypes().FirstOrDefault(IsEntrance);
                if (entry is null)
                {
                    Say($"  · {Path.GetFileName(dll)}：没有 [PluginEntrance]，跳过");
                    continue;
                }

                Say($"  · 命中入口 {entry.FullName}（{Path.GetFileName(dll)}）");
                var page = InitPlugin(entry, Say);
                report = sb.ToString();
                return page;
            }
            catch (Exception ex)
            {
                Say($"  · {Path.GetFileName(dll)} 加载失败：{ex.GetType().Name} {ex.Message}");
            }
        }

        report = sb.ToString();
        return null;
    }

    private FrameworkElement? InitPlugin(Type entryType, Action<string> say)
    {
        var plugin = Activator.CreateInstance(entryType);
        say("插件实例已创建：" + entryType.FullName);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new SimpleEnvironment(_profileDir));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());

        var context = new HostBuilderContext(new Dictionary<object, object>())
        {
            Configuration = new ConfigurationBuilder().Build(),
            HostingEnvironment = new SimpleEnvironment(_profileDir)
        };

        var init = entryType.GetMethod("Initialize", BindingFlags.Public | BindingFlags.Instance,
            null, new[] { typeof(HostBuilderContext), typeof(IServiceCollection) }, null);
        if (init is null)
        {
            say("没有 Initialize(HostBuilderContext, IServiceCollection)，不是 CI 1.x 插件（2.x 是另一套运行时）");
            return null;
        }

        init.Invoke(plugin, new object[] { context, services });
        say($"Initialize 完成，注册服务 {services.Count} 个");

        foreach (var d in services)
        {
            var impl = SafeImpl(d);
            if (impl is not null && impl.Name.Contains("SettingsPage", StringComparison.Ordinal))
                say("  · 设置页：" + impl.FullName);
        }

        // 提醒 / 语音在下面统一接到 STP：提醒由 SmartTeachIsland 渲染，语音走 STP 的 TTS
        var notif = services.Count(d =>
        {
            var st = d.ServiceType.FullName ?? "";
            return st.Contains("INotification", StringComparison.Ordinal) || st.Contains("NotificationProvider", StringComparison.Ordinal);
        });
        if (notif > 0)
            say($"  · 插件注册了 {notif} 个 CI 提醒相关服务：提醒宿主换成 STP 的桥，统一由 SmartTeachIsland 渲染");

        // 提醒 / 语音都接到 STP：CI 1.x 眼里的 CI 提醒体系，其实就是 SmartTeachIsland + STP 的 TTS
        CiV1Bridge.Hook(services, _pluginDir, say);

        var provider = BuildProvider(services, say);
        return ShowFirstPage(provider, services, say);
    }

    /// <summary>建 DI 容器；CI 1.7 会注册部分 keyed 服务，容器不支持时退回“去掉 keyed 描述符”的版本。</summary>
    private static ServiceProvider? BuildProvider(IServiceCollection services, Action<string> say)
    {
        try
        {
            return services.BuildServiceProvider();
        }
        catch (InvalidOperationException ex)
        {
            say("容器构建失败（" + ex.Message + "），改用剔除 keyed 服务的容器");
            var plain = new ServiceCollection();
            IServiceCollection target = plain;
            foreach (var d in services)
            {
                try
                {
                    if (d.IsKeyedService) continue;
                    target.Add(d);
                }
                catch { }
            }
            try { return plain.BuildServiceProvider(); }
            catch (Exception ex2) { say("容器仍然失败：" + ex2.Message); return null; }
        }
    }

    /// <summary>keyed 描述符不能走 ImplementationType，改读 KeyedImplementationType；两种都安全取值。</summary>
    private static Type? SafeImpl(ServiceDescriptor d)
    {
        try
        {
            return d.IsKeyedService ? d.KeyedImplementationType : d.ImplementationType;
        }
        catch { return null; }
    }

    private static FrameworkElement? ShowFirstPage(ServiceProvider? provider, IServiceCollection services, Action<string> say)
    {
        if (provider is null) { say("容器不可用，跳过设置页"); return null; }
        var descriptor = services.FirstOrDefault(d =>
        {
            var impl = SafeImpl(d);
            return impl is not null && impl.Name.EndsWith("SettingsPage", StringComparison.Ordinal);
        });
        var pageType = descriptor is null ? null : SafeImpl(descriptor);
        if (pageType is null)
        {
            say("该插件没有注册设置页（只注册了服务/后台逻辑）");
            return null;
        }

        try
        {
            var page = ActivatorUtilities.CreateInstance(provider, pageType);
            if (page is FrameworkElement fe)
            {
                say("设置页已生成：" + pageType.Name);
                return fe;
            }
            say("设置页不是 WPF 控件：" + page.GetType().Name);
        }
        catch (Exception ex)
        {
            say("设置页实例化失败：" + ex.GetType().Name + " " + ex.Message);
            if (ex.InnerException is not null) say("  内层：" + ex.InnerException.Message);
        }
        return null;
    }

    private static bool IsEntrance(Type t) =>
        t is { IsClass: true, IsAbstract: false } &&
        t.GetCustomAttributesData().Any(a =>
        {
            var n = a.AttributeType.Name;
            return n is "PluginEntrance" or "PluginEntranceAttribute";
        });

    /// <summary>运行时自带的 CI 程序集，不算插件本体（插件自己也可能叫 ClassIsland.XXX，不能一刀切按前缀过滤）。</summary>
    private static bool IsRuntimeAssembly(string name) => name is
        "ClassIsland.Core" or "ClassIsland.Shared" or "ClassIsland.Shared.IPC" or
        "ClassIsland.PluginSdk" or "ClassIsland.Desktop" or "ClassIsland.Platforms.Abstractions";

    private sealed class SimpleEnvironment : IHostEnvironment
    {
        public SimpleEnvironment(string contentRoot) => ContentRootPath = contentRoot;
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "SmartTeachPen.CiRuntime.V1";
        public string ContentRootPath { get; set; }
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.PhysicalFileProvider(AppContext.BaseDirectory);
    }
}
