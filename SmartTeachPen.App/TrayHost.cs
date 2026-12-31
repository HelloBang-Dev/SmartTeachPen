using Avalonia;
using Avalonia.Controls;

namespace SmartTeachPen.App;

/// <summary>
/// 托盘右键菜单，只放：显示/隐藏主栏、主题单项、设置、重启、退出。
/// 功能入口一律不进托盘（跟旧版约定一致）。
/// </summary>
public sealed class TrayHost
{
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _showItem;

    public TrayHost(MainWindow window)
    {
        var menu = new NativeMenu();

        _showItem = new NativeMenuItem("显示主栏")
        {
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = true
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

        var themeMenu = new NativeMenu();
        var light = new NativeMenuItem("浅色") { ToggleType = MenuItemToggleType.CheckBox, IsChecked = !App.Settings.Dark };
        var dark = new NativeMenuItem("深色") { ToggleType = MenuItemToggleType.CheckBox, IsChecked = App.Settings.Dark };
        light.Click += (_, _) => SetTheme(false, light, dark);
        dark.Click += (_, _) => SetTheme(true, light, dark);
        themeMenu.Items.Add(light);
        themeMenu.Items.Add(dark);
        menu.Items.Add(new NativeMenuItem("主题") { Menu = themeMenu });

        var settings = new NativeMenuItem("设置");
        settings.Click += (_, _) => window.OpenSettings();
        menu.Items.Add(settings);

        menu.Items.Add(new NativeMenuItemSeparator());

        var restart = new NativeMenuItem("重启");
        restart.Click += (_, _) => window.RestartApp();
        menu.Items.Add(restart);

        var exit = new NativeMenuItem("退出");
        exit.Click += (_, _) => App.ExitApp();
        menu.Items.Add(exit);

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

    private static void SetTheme(bool dark, NativeMenuItem light, NativeMenuItem darkItem)
    {
        App.Settings.Dark = dark;
        App.Settings.Save();
        App.ApplyTheme();
        light.IsChecked = !dark;
        darkItem.IsChecked = dark;
    }
}


