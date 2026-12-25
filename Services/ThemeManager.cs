using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace SmartTeachPen.Services;

public enum ThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2
}

/// <summary>MD3 深/亮主题切换与持久化。</summary>
public static class ThemeManager
{
    private static readonly string SettingsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");
    private static readonly string SettingsFile = Path.Combine(SettingsDir, "ui.json");

    public static ThemeMode Mode { get; private set; } = ThemeMode.System;

    public static event EventHandler? ThemeChanged;

    public static bool IsDark => Mode switch
    {
        ThemeMode.Light => false,
        ThemeMode.Dark => true,
        _ => SystemPrefersDark()
    };

    public static void Initialize()
    {
        Mode = Load();
        Swap(IsDark);
        SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (Mode != ThemeMode.System) return;
            Swap(IsDark);
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        };
    }

    public static void Apply(ThemeMode mode, bool persist = true)
    {
        Mode = mode;
        Swap(IsDark);
        if (persist) Save(mode);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void Swap(bool dark)
    {
        var app = Application.Current;
        if (app is null) return;

        var dicts = app.Resources.MergedDictionaries;
        for (int i = dicts.Count - 1; i >= 0; i--)
        {
            var src = dicts[i].Source?.OriginalString;
            if (src is not null && src.Contains("Themes/Md3.", StringComparison.OrdinalIgnoreCase))
                dicts.RemoveAt(i);
        }

        dicts.Insert(0, new ResourceDictionary
        {
            Source = new Uri(dark ? "Themes/Md3.Dark.xaml" : "Themes/Md3.Light.xaml", UriKind.Relative)
        });
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    private static ThemeMode Load()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return ThemeMode.System;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            if (doc.RootElement.TryGetProperty("theme", out var t) &&
                Enum.TryParse<ThemeMode>(t.GetString(), true, out var mode))
                return mode;
        }
        catch { /* 配置损坏则回落跟随系统 */ }
        return ThemeMode.System;
    }

    private static void Save(ThemeMode mode)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { theme = mode.ToString() }));
        }
        catch { /* 写配置失败不阻塞界面 */ }
    }
}
