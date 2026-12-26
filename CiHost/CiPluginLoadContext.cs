using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace SmartTeachPen.CiHost;

/// <summary>
/// CI 插件加载上下文：只从插件目录与 CI 运行时 profile 里解析程序集，
/// 契约类（Microsoft.Extensions.* / System.*）交回默认上下文，避免 DI 类型身份不一致。
/// </summary>
internal sealed class CiPluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string[] _probeDirs;

    public CiPluginLoadContext(string mainAssemblyPath, params string[] probeDirs)
        : base("CiPlugin:" + Path.GetFileNameWithoutExtension(mainAssemblyPath), isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
        _probeDirs = probeDirs;
    }

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is not null &&
            (name.Name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) ||
             name.Name.StartsWith("System.", StringComparison.Ordinal) ||
             name.Name is "netstandard" or "mscorlib"))
            return null;

        var path = _resolver.ResolveAssemblyToPath(name);
        if (path is not null && File.Exists(path)) return LoadFromAssemblyPath(path);

        foreach (var dir in _probeDirs)
        {
            var candidate = Path.Combine(dir, name.Name + ".dll");
            if (File.Exists(candidate)) return LoadFromAssemblyPath(candidate);
        }

        return null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (path is not null && File.Exists(path)) return LoadUnmanagedDllFromPath(path);

        foreach (var dir in _probeDirs)
        {
            var candidate = Path.Combine(dir, unmanagedDllName);
            if (File.Exists(candidate)) return LoadUnmanagedDllFromPath(candidate);
        }

        return IntPtr.Zero;
    }
}
