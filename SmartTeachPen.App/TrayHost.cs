using System;
using Avalonia;
using Avalonia.Controls;

namespace SmartTeachPen.App;

/// <summary>
/// 托盘：图标常驻，左键和右键都弹自己画的菜单。
/// 不再挂系统原生菜单——原生菜单的小图标会被系统缩糊、行距也不受控，
/// 两套菜单同时挂还会一次点击叠出两个。
/// </summary>
public sealed class TrayHost
{
    /// <summary>STI 设置页 id（SmartTeachIsland 插件注册的页）。</summary>
    private const string StiPage = "island";

    // 图标的字形（Segoe Fluent Icons / Segoe MDL2 Assets）
    private const string GlyphHelp = "\uE897";
    private const string GlyphView = "\uE8A7";
    private const string GlyphList = "\uE8FD";
    private const string GlyphSwap = "\uE8AB";
    private const string GlyphTemp = "\uE787";
    private const string GlyphLayout = "\uE8B3";
    private const string GlyphPlugin = "\uEA86";
    private const string GlyphSetting = "\uE713";
    private const string GlyphRestart = "\uE777";
    private const string GlyphClose = "\uE711";

    private readonly MainWindow _window;
    private readonly TrayIcon _icon;
    private TrayFlyout? _flyout;
    private bool _shown = true;

    public TrayHost(MainWindow window)
    {
        _window = window;
        _icon = new TrayIcon
        {
            Icon = AppIcons.Window,
            ToolTipText = $"SmartTeachPen {App.Version}",
            IsVisible = true
        };

        // 左键走自绘菜单；不设 TrayIcon.Menu，右键就不会再弹系统菜单
        _icon.Clicked += (_, _) => ShowMenu();

        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _icon });
    }

    /// <summary>把自绘菜单弹出来（贴屏幕右下角、压在主栏左侧）。</summary>
    public void ShowMenu(bool keepOpen = false)
    {
        _flyout?.Close();
        _flyout = new TrayFlyout(Rows(_window), keepOpen);
        _flyout.Closed += (_, _) => _flyout = null;
        _flyout.ShowNearCursor();
    }

    private void ToggleWindow()
    {
        if (_window.IsVisible)
        {
            _window.Hide();
            _shown = false;
        }
        else
        {
            _window.Show();
            _window.Activate();
            _shown = true;
        }
    }

    private void OpenStpUi()
    {
        _window.Show();
        _window.Activate();
        _shown = true;
        _window.OpenSettings("components");
    }

    /// <summary>自绘菜单的行：品牌 → 帮助 → 显示界面 → STI 三项 → 两个编辑界面 → 应用设置 → 重启 → 关闭。</summary>
    private System.Collections.Generic.List<TrayMenuRow> Rows(MainWindow window) => new()
    {
        new(GlyphHelp, "帮助", () =>
            OpenDoc("https://github.com/HelloBang-Dev/SmartTeachPen#readme")),
        new(GlyphView, "显示界面", ToggleWindow, Check: true, IsChecked: () => _shown, GapBefore: true),
        new(GlyphList, "编辑档案（STI）", () => window.OpenSettings(StiPage), GapBefore: true),
        new(GlyphSwap, "换课（STI）", () => window.OpenSettings(StiPage)),
        new(GlyphTemp, "临时课表（STI）", () => window.OpenSettings(StiPage)),
        new(GlyphLayout, "编辑 STP 界面", OpenStpUi, GapBefore: true),
        new(GlyphPlugin, "编辑 STI 界面", () => window.OpenSettings(StiPage)),
        new(GlyphPlugin, "导入插件包…", () => App.PickFileAsync("stpspi", "选择 STP 插件包（.stpspi）", path =>
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var id = App.Plugins.InstallPackage(path);
                App.Capsule?.ShowToast("已导入并启用：" + id);
            }
            catch (Exception ex)
            {
                App.Capsule?.ShowToast("导入失败：" + ex.Message);
            }
        }), GapBefore: true),
        new(GlyphSetting, "应用设置", () => window.OpenSettings(), GapBefore: true),
        new(GlyphRestart, "重启", window.RestartApp, GapBefore: true),
        new(GlyphClose, "关闭", App.ExitApp)
    };

    private static void OpenDoc(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 打不开浏览器就静默，托盘菜单不该弹错误框
        }
    }
}

