using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SmartTeachPen.App;

/// <summary>
/// 托盘右键菜单，版式对齐 ClassIsland：品牌名打头，图标 + 文字，分隔线分组。
/// 入口只做跳转：帮助 / 显示界面 / STI 三项 / 两个编辑界面 / 应用设置 / 重启 / 关闭。
/// </summary>
public sealed class TrayHost
{
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _showItem;

    private const string GlyphBrand = "\uE8F1";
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

    /// <summary>STI 设置页 id（SmartTeachIsland 插件注册的页）。</summary>
    private const string StiPage = "island";

    public TrayHost(MainWindow window)
    {
        var menu = new NativeMenu();

        // 品牌行
        var brand = Item("SmartTeachPen", GlyphBrand);
        brand.Click += (_, _) =>
        {
            window.Show();
            window.Activate();
            _showItem.IsChecked = true;
        };
        menu.Items.Add(brand);

        var help = Item("帮助 ...", GlyphHelp);
        help.Click += (_, _) => OpenDoc("https://github.com/HelloBang-Dev/SmartTeachPen#readme");
        menu.Items.Add(help);

        menu.Items.Add(new NativeMenuItemSeparator());

        // 显示界面
        _showItem = new NativeMenuItem("显示界面")
        {
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = true,
            Icon = Glyph(GlyphView)
        };
        _showItem.Click += (_, _) =>
        {
            if (window.IsVisible)
            {
                window.Hide();
                _showItem.IsChecked = false;
            }
            else
            {
                window.Show();
                window.Activate();
                _showItem.IsChecked = true;
            }
        };
        menu.Items.Add(_showItem);

        menu.Items.Add(new NativeMenuItemSeparator());

        // STI：档案 / 换课 / 临时课表
        var roster = Item("编辑档案（STI）...", GlyphList);
        roster.Click += (_, _) => window.OpenSettings(StiPage);
        menu.Items.Add(roster);

        var swap = Item("换课（STI）...", GlyphSwap);
        swap.Click += (_, _) => window.OpenSettings(StiPage);
        menu.Items.Add(swap);

        var temp = Item("临时课表（STI）...", GlyphTemp);
        temp.Click += (_, _) => window.OpenSettings(StiPage);
        menu.Items.Add(temp);

        menu.Items.Add(new NativeMenuItemSeparator());

        // 两个编辑界面
        var editStp = Item("编辑 STP 界面 ...", GlyphLayout);
        editStp.Click += (_, _) =>
        {
            window.Show();
            window.Activate();
            _showItem.IsChecked = true;
            window.OpenSettings("components");
        };
        menu.Items.Add(editStp);

        var editSti = Item("编辑 STI 界面 ...", GlyphPlugin);
        editSti.Click += (_, _) => window.OpenSettings(StiPage);
        menu.Items.Add(editSti);

        menu.Items.Add(new NativeMenuItemSeparator());

        var settings = Item("应用设置 ...", GlyphSetting);
        settings.Click += (_, _) => window.OpenSettings();
        menu.Items.Add(settings);

        menu.Items.Add(new NativeMenuItemSeparator());

        var restart = Item("重启", GlyphRestart);
        restart.Click += (_, _) => window.RestartApp();
        menu.Items.Add(restart);

        var close = Item("关闭", GlyphClose);
        close.Click += (_, _) => App.ExitApp();
        menu.Items.Add(close);

        _icon = new TrayIcon
        {
            Icon = AppIcons.Window,
            ToolTipText = $"SmartTeachPen {App.Version}",
            Menu = menu,
            IsVisible = true
        };
        _icon.Clicked += (_, _) =>
        {
            window.Show();
            window.Activate();
            _showItem.IsChecked = true;
        };

        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _icon });
    }

    private static NativeMenuItem Item(string header, string glyph) => new(header) { Icon = Glyph(glyph) };

    /// <summary>把 Fluent 图标字符画成菜单小图标（16 号，暗色菜单用白）。</summary>
    private static Bitmap Glyph(string ch)
    {
        var size = 16;
        var dpi = 96 * (Avalonia.Application.Current?.ApplicationLifetime is null ? 1 : 1);
        var bmp = new RenderTargetBitmap(new PixelSize(size, size), new Vector(dpi, dpi));
        using (var ctx = bmp.CreateDrawingContext())
        {
            var text = new FormattedText(ch, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe Fluent Icons,Segoe MDL2 Assets"), 13, Brushes.White);
            ctx.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
        }
        return bmp;
    }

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
