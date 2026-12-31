using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 编辑主界面（STP 主栏编辑模式）：左「组件库」、中「组件」、右「预览」。
/// 三栏共用一份数据：拖「组件」里的行换顺序，点组件库的卡片增减，右边的胶囊实时跟着变，
/// 「完成」才写进 app.json，主栏立刻按新排布重排。
/// </summary>
public sealed class IslandEditor : Window
{
    private readonly AppSettings _cfg;
    private readonly List<string> _order = new();
    private readonly HashSet<string> _hidden = new();
    private string? _selected;

    private StackPanel _listPanel = new();
    private StackPanel _previewStack = new();
    private Grid _content = new();
    private Border? _dragRow;
    private string? _dragId;
    private bool _dirty;

    private Palette P => StpTheme.Current;

    // 配色：深色照设计稿，浅色按同一套关系换过去，保证两边都看得清
    private Color Win => P.Dark ? Color.Parse("#FF161618") : Color.Parse("#FFF4F5F8");
    private Color Card => P.Dark ? Color.Parse("#FF1F1F22") : Color.Parse("#FFFFFFFF");
    private Color Ink => P.Dark ? Color.Parse("#FFF4F4F6") : Color.Parse("#FF15161A");
    private Color Muted => P.Dark ? Color.Parse("#FF9A9AA2") : Color.Parse("#FF6B6C74");

    public IslandEditor(AppSettings cfg)
    {
        _cfg = cfg;
        Title = "编辑主界面 · SmartTeachPen";
        Icon = AppIcons.Window;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Width = 1180;
        Height = 720;
        CanResize = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Load();
        Content = BuildShell();
        StpTheme.Changed += Rebuild;
        // 主栏和批注层都是置顶窗，编辑器必须也置顶，否则点不到、拖不动
        Activated += (_, _) =>
        {
            var h = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (h != IntPtr.Zero) NativeMethods.BringToTop(h);
        };
        Closed += (_, _) => StpTheme.Changed -= Rebuild;
    }

    private void Load()
    {
        _order.Clear();
        _order.AddRange(CapsuleCatalog.Order(_cfg));
        _hidden.Clear();
        foreach (var def in CapsuleCatalog.All)
            if (!CapsuleCatalog.Shown(_cfg, def.Id)) _hidden.Add(def.Id);
        _selected = _order.FirstOrDefault(id => !_hidden.Contains(id));
        _dirty = false;
    }

    private void Rebuild()
    {
        Content = BuildShell();
    }

    // ---------------- 骨架 ----------------

    private Control BuildShell()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("34,*,72") };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(20, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Image { Source = AppIcons.Mark, Width = 15, Height = 15, Stretch = Stretch.Uniform },
                Ui.Label("编辑主界面", 12, StpTheme.Brush(Ink), FontWeight.SemiBold),
                Ui.Label("· 左选组件、中排序、右预览", 11, StpTheme.Brush(Muted))
            }
        };
        header.Children.Add(brand);
        Grid.SetColumn(brand, 0);

        var close = new Border
        {
            Width = 42,
            Height = 38,
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Glyph("\uE711", 14, StpTheme.Brush(Muted), "关闭（不保存）")
        };
        close.PointerEntered += (_, _) => close.Background = StpTheme.Brush(P.SurfaceHover);
        close.PointerExited += (_, _) => close.Background = Brushes.Transparent;
        close.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, close)) return;
            // 先吃掉按下，标题栏的「按住拖窗」不再抢这次操作
            e.Handled = true;
            e.Pointer.Capture(close);
            close.Background = StpTheme.Brush(P.SurfaceHover);
        };
        close.PointerReleased += async (_, e) =>
        {
            e.Handled = true;
            e.Pointer.Capture(null);
            if (_dirty)
            {
                var ok = await StpDialog.Confirm(this, "不保存就关？",
                    "这次的排布还没写进配置，关掉就恢复成上次保存的样子。", "不保存", "继续编辑");
                if (!ok) return;
            }
            Close();
        };
        header.Children.Add(close);
        Grid.SetColumn(close, 2);

        header.PointerPressed += (_, e) =>
        {
            if (Ui.IsPress(e, this)) BeginMoveDrag(e);
        };
        root.Children.Add(header);

        _content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto"),
            Margin = new Thickness(18, 4, 18, 6)
        };
        var library = LibraryCard();
        _content.Children.Add(library);
        Grid.SetColumn(library, 0);

        var list = ListCard();
        list.Margin = new Thickness(0, 0, 24, 0);
        _content.Children.Add(list);
        Grid.SetColumn(list, 2);

        var preview = PreviewCard();
        preview.Margin = new Thickness(0, 0, 24, 0);
        _content.Children.Add(preview);
        Grid.SetColumn(preview, 4);

        root.Children.Add(_content);
        Grid.SetRow(_content, 1);

        var bar = BuildBottomBar();
        root.Children.Add(bar);
        Grid.SetRow(bar, 2);

        return new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = StpTheme.Brush(Win),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 12, Blur = 36, Color = P.Shadow }),
            Child = root
        };
    }

    // ---------------- 左：组件库 ----------------

    private Control LibraryCard()
    {
        var tiles = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemWidth = 246,
            ItemHeight = 126
        };
        foreach (var def in CapsuleCatalog.All)
            tiles.Children.Add(LibraryTile(def));

        var body = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                Ui.Label("组件", 20, StpTheme.Brush(Ink), FontWeight.Bold),
                tiles
            }
        };

        return new Border
        {
            Width = 542,
            CornerRadius = new CornerRadius(4),
            Background = StpTheme.Brush(Card),
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, 0xB0)),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(24, 20, 20, 20),
            Child = body
        };
    }

    /// <summary>组件库里的一张卡：点一下加进主栏，再点一下从主栏拿掉。</summary>
    private Control LibraryTile(CapsuleDef def)
    {
        var shown = !_hidden.Contains(def.Id);
        var ink = shown ? Ink : Muted;

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var grips = Grips(30, 3, P.Dark ? 0.55 : 0.30);
        grips.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(grips);
        Grid.SetColumn(grips, 0);

        var icon = IconOf(def, 22, StpTheme.Brush(ink));
        head.Children.Add(icon);
        Grid.SetColumn(icon, 1);

        if (shown)
        {
            var check = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 8, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Background = StpTheme.Brush(P.Accent),
                Child = Ui.Glyph("\uE73E", 8,
                    StpTheme.Brush(StpTheme.EnsureContrast(Color.Parse("#FFFFFFFF"), P.Accent, 4.0)))
            };
            head.Children.Add(check);
            Grid.SetColumn(check, 1);
        }

        var label = new Border
        {
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, (byte)(shown ? 0x70 : 0x30))),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new TextBlock
            {
                Text = def.Name,
                FontFamily = Ui.TextFont,
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = StpTheme.Brush(ink),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var grid = new Grid { RowDefinitions = new RowDefinitions("*,28") };
        grid.Children.Add(head);
        grid.Children.Add(label);
        Grid.SetRow(label, 1);

        var tile = new Border
        {
            Width = 236,
            Height = 116,
            CornerRadius = new CornerRadius(3),
            Background = StpTheme.Brush(shown ? StpTheme.WithAlpha(P.Accent, P.Dark ? (byte)0x10 : (byte)0x08) : Colors.Transparent),
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, (byte)(shown ? 0xC0 : 0x3C))),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = grid
        };
        ToolTip.SetTip(tile, shown ? "点一下从主栏拿掉" : "点一下加到主栏末尾");

        tile.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, tile)) return;
            if (_hidden.Contains(def.Id))
            {
                _hidden.Remove(def.Id);
                if (!_order.Contains(def.Id)) _order.Add(def.Id);
                _selected = def.Id;
            }
            else
            {
                _hidden.Add(def.Id);
            }
            _dirty = true;
            Rebuild();
        };

        return tile;
    }

    // ---------------- 中：组件（可拖排序） ----------------

    private Control ListCard()
    {
        _listPanel = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

        foreach (var id in _order.Where(id => !_hidden.Contains(id)))
        {
            var def = CapsuleCatalog.Get(id);
            if (def is null) continue;
            _listPanel.Children.Add(ListRow(def));
        }
        if (_listPanel.Children.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = "还没有组件\n点左边卡片加",
                FontFamily = Ui.TextFont,
                FontSize = 11,
                Foreground = StpTheme.Brush(Muted),
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 16)
            });
        }

        // 不套 ScrollViewer：它的滚动手势会在按下时抢指针，把行的拖动打断。
        // 组件最多六七个，装在卡片里正好，不用滚。

        // 拖动排序的收尾也挂在面板上，跟 PointerPressed 里抓的是同一个元素
        _listPanel.PointerMoved += (_, e) =>
        {
            if (_dragRow is null) return;
            MoveDragRow(e.GetPosition(_listPanel));
        };
        _listPanel.PointerReleased += (_, e) =>
        {
            if (_dragRow is null) return;
            var dragged = _dragRow;
            _dragRow = null;   // 先清空，避免 Capture(null) 触发的 CaptureLost 再走一遍
            _dragId = null;
            e.Pointer.Capture(null);
            dragged.Opacity = 1;
            SyncOrderFromList();
            _dirty = true;
            Rebuild();
        };
        _listPanel.PointerCaptureLost += (_, _) =>
        {
            if (_dragRow is null) return;
            var dragged = _dragRow;
            _dragRow = null;
            _dragId = null;
            dragged.Opacity = 1;
            SyncOrderFromList();
            Rebuild();
        };

        return new Border
        {
            Width = 118,
            CornerRadius = new CornerRadius(28),
            Background = StpTheme.Brush(P.Dark ? Color.Parse("#FF101013") : Color.Parse("#FFEDEFF4")),
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, 0x8A)),
            BorderThickness = new Thickness(1.4),
            Padding = new Thickness(4, 14),
            Child = _listPanel
        };
    }

    private Control ListRow(CapsuleDef def)
    {
        var sel = _selected == def.Id;
        var ink = sel ? P.Accent : Ink;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };

        var grips = Grips(18, 2.5, P.Dark ? 0.5 : 0.26);
        grips.Margin = new Thickness(2, 0, 0, 0);
        grid.Children.Add(grips);
        Grid.SetColumn(grips, 0);

        var icon = IconOf(def, 17, StpTheme.Brush(ink));
        grid.Children.Add(icon);
        Grid.SetColumn(icon, 1);

        var remove = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Center,
            Background = StpTheme.Brush(StpTheme.WithAlpha(Color.Parse("#FFFF453A"), 0x30)),
            Opacity = 0,
            Child = Ui.Glyph("\uE711", 7, StpTheme.Brush(Color.Parse("#FFFF6B60")), "从主栏拿掉")
        };
        grid.Children.Add(remove);
        Grid.SetColumn(remove, 2);

        var row = new Border
        {
            Height = 46,
            CornerRadius = new CornerRadius(14),
            Background = StpTheme.Brush(sel ? StpTheme.WithAlpha(P.Accent, P.Dark ? (byte)0x2E : (byte)0x1C) : Colors.Transparent),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Tag = def.Id,
            Child = grid
        };
        ToolTip.SetTip(row, $"{def.Name} · 按住上下拖动换位置");

        row.PointerEntered += (_, _) => remove.Opacity = 1;
        row.PointerExited += (_, _) => remove.Opacity = 0;

        remove.PointerPressed += (_, e) =>
        {
            // 行本身按下会抢指针去拖，移除按钮要在冒泡到行之前先吃掉这一下
            e.Handled = true;
            _hidden.Add(def.Id);
            _dragRow = null;
            _dragId = null;
            _dirty = true;
            if (_selected == def.Id) _selected = _order.FirstOrDefault(x => x != def.Id && !_hidden.Contains(x));
            Rebuild();
        };

        row.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, row)) return;
            _selected = def.Id;
            _dragRow = row;
            _dragId = def.Id;
            // 指针抓在清单面板上而不是行上：拖动时行会在面板里被搬来搬去，
            // 抓在行上会随着 Remove/Insert 丢掉捕获（表现就是「拖一下就停」）。
            e.Pointer.Capture(_listPanel);
            row.Opacity = 0.85;
            row.Background = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, P.Dark ? (byte)0x3A : (byte)0x24));
            RefreshPreview();
            RefreshListSelection();
        };

        return row;
    }

    /// <summary>拖动时按指针纵坐标在清单里换位置（只动控件，松手才写回 _order）。</summary>
    private void MoveDragRow(Point p)
    {
        if (_dragRow is null) return;
        var others = _listPanel.Children.OfType<Border>()
            .Where(b => b.Tag is string && b != _dragRow)
            .ToList();

        var index = others.Count;
        for (var i = 0; i < others.Count; i++)
        {
            if (p.Y < others[i].Bounds.Center.Y)
            {
                index = i;
                break;
            }
        }

        _listPanel.Children.Remove(_dragRow);
        index = Math.Clamp(index, 0, _listPanel.Children.Count);
        _listPanel.Children.Insert(index, _dragRow);

        // 预览里按当前控件顺序临时排一遍，拖的时候就能看到结果
        var temp = _listPanel.Children.OfType<Border>()
            .Where(b => b.Tag is string)
            .Select(b => (string)b.Tag!)
            .ToList();
        var rest = _order.Where(id => !temp.Contains(id));
        _order.Clear();
        _order.AddRange(temp);
        _order.AddRange(rest);
        RefreshPreview();
    }

    private void SyncOrderFromList()
    {
        var visible = _listPanel.Children.OfType<Border>()
            .Where(b => b.Tag is string)
            .Select(b => (string)b.Tag!)
            .ToList();
        var rest = _order.Where(id => !visible.Contains(id)).ToList();
        _order.Clear();
        _order.AddRange(visible);
        _order.AddRange(rest);
    }

    private void RefreshListSelection()
    {
        foreach (var row in _listPanel.Children.OfType<Border>().Where(b => b.Tag is string))
        {
            var sel = (string)row.Tag! == _selected;
            row.Background = StpTheme.Brush(sel
                ? StpTheme.WithAlpha(P.Accent, P.Dark ? (byte)0x2E : (byte)0x1C)
                : Colors.Transparent);
        }
    }

    // ---------------- 右：预览（就是真主栏） ----------------

    private Control PreviewCard()
    {
        _previewStack = new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RefreshPreview();

        var capsule = new Border
        {
            Width = 104,
            CornerRadius = new CornerRadius(30),
            Background = StpTheme.Brush(P.Dark ? Color.Parse("#FF0D0D10") : Color.Parse("#FFFFFFFF")),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0, 12),
            Child = _previewStack,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 22, Color = P.Shadow })
        };

        var caption = new TextBlock
        {
            Text = "点「完成」就生效",
            FontFamily = Ui.TextFont,
            FontSize = 10,
            Foreground = StpTheme.Brush(Muted),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0)
        };

        return new StackPanel
        {
            Width = 118,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { capsule, caption }
        };
    }

    private void RefreshPreview()
    {
        if (_previewStack is null) return;
        _previewStack.Children.Clear();

        foreach (var id in _order.Where(id => !_hidden.Contains(id)))
        {
            var def = CapsuleCatalog.Get(id);
            if (def is null) continue;
            _previewStack.Children.Add(PreviewItem(def));
        }

        if (_previewStack.Children.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "空",
                FontFamily = Ui.TextFont,
                FontSize = 11,
                Foreground = StpTheme.Brush(Muted),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _previewStack.Children.Add(empty);
        }

        // 底部 logo 圆牌，跟设计稿一样收在胶囊末梢
        var mark = new Border
        {
            Width = 54,
            Height = 54,
            CornerRadius = new CornerRadius(27),
            Margin = new Thickness(0, 10, 0, 0),
            Background = StpTheme.Brush(P.Dark ? Color.Parse("#FF17171B") : Color.Parse("#FFF1F2F6")),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Child = new Image
            {
                Source = AppIcons.Mark,
                Width = 26,
                Height = 26,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(mark, $"SmartTeachPen {App.Version}");
        _previewStack.Children.Add(mark);
    }

    private Control PreviewItem(CapsuleDef def)
    {
        var sel = _selected == def.Id;
        var annotate = def.Id == CapsuleCatalog.Annotate;

        // 批注在主栏里默认带底色（主功能），没选中时也留一点提示
        var bg = sel
            ? StpTheme.WithAlpha(P.Accent, P.Dark ? (byte)0x4A : (byte)0x26)
            : annotate
                ? StpTheme.WithAlpha(P.Accent, P.Dark ? (byte)0x22 : (byte)0x14)
                : Colors.Transparent;

        return new Border
        {
            Width = 68,
            Height = 46,
            CornerRadius = new CornerRadius(15),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = StpTheme.Brush(bg),
            Child = IconOf(def, 19, StpTheme.Brush(sel || annotate ? P.Accent : Ink))
        };
    }

    // ---------------- 底：工具条 ----------------

    private Control BuildBottomBar()
    {
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Chip("↺  重置视图", false, ResetView),
                Chip("◐  外观", false, () => App.Capsule?.OpenSettings("appearance")),
                Chip("≡  Default", false, ShowPresets),
                Chip("✓  完成", true, Save)
            }
        };
        return bar;
    }

    private Control Chip(string text, bool filled, Action click)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(filled ? P.Accent : P.Dark ? Color.Parse("#FF26262B") : Color.Parse("#FFFFFFFF")),
            BorderBrush = StpTheme.Brush(filled ? Colors.Transparent : P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 8),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(text, 12.5,
                StpTheme.Brush(filled
                    ? StpTheme.EnsureContrast(Color.Parse("#FFFFFFFF"), P.Accent, 4.4)
                    : Ink),
                FontWeight.SemiBold)
        };
        border.PointerEntered += (_, _) =>
        {
            if (!filled) border.Background = StpTheme.Brush(P.SurfaceHover);
        };
        border.PointerExited += (_, _) =>
        {
            if (!filled) border.Background = StpTheme.Brush(P.Dark ? Color.Parse("#FF26262B") : Color.Parse("#FFFFFFFF"));
        };
        border.PointerReleased += (_, _) => click();
        return border;
    }

    // ---------------- 动作 ----------------

    private void ResetView()
    {
        _order.Clear();
        _order.AddRange(CapsuleCatalog.Preset("standard").Order);
        _hidden.Clear();
        foreach (var id in CapsuleCatalog.Preset("standard").Hidden) _hidden.Add(id);
        _selected = CapsuleCatalog.Annotate;
        _dirty = true;
        Rebuild();
        App.Capsule?.ShowToast("已恢复默认排布，点「完成」保存");
    }

    private void ShowPresets()
    {
        var panel = new StackPanel { Spacing = 8, Width = 260 };
        panel.Children.Add(Ui.Label("Default 预设", 13, StpTheme.Brush(Ink), FontWeight.SemiBold));
        panel.Children.Add(Ui.Label("换一套现成排布，还能继续改。", 11, StpTheme.Brush(Muted)));
        foreach (var key in new[] { "standard", "lean", "pen" })
        {
            var desc = key switch
            {
                "lean" => "选择 · 批注 · 点名 · 天气，主栏最矮",
                "pen" => "批注和橡皮挨在一起，上课先拿笔",
                _ => "组件库全上，默认顺序"
            };
            var k = key;
            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = StpTheme.Brush(P.SurfaceAlt),
                Padding = new Thickness(12, 9),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        Ui.Label(CapsuleCatalog.PresetName(k), 12.5, StpTheme.Brush(Ink), FontWeight.SemiBold),
                        Ui.Label(desc, 10.5, StpTheme.Brush(Muted))
                    }
                }
            };
            row.PointerReleased += (_, _) =>
            {
                var (order, hidden) = CapsuleCatalog.Preset(k);
                _order.Clear();
                _order.AddRange(order);
                _hidden.Clear();
                foreach (var id in hidden) _hidden.Add(id);
                _selected = _order.FirstOrDefault(id => !_hidden.Contains(id));
                _dirty = true;
                CloseOverlay();
                Rebuild();
            };
            panel.Children.Add(row);
        }
        ShowOverlay(panel);
    }

    private Border? _overlay;

    private void ShowOverlay(Control body)
    {
        CloseOverlay();
        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = StpTheme.Brush(Card),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 10, Blur = 28, Color = P.Shadow }),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = body
        };
        _overlay = new Border
        {
            Background = StpTheme.Brush(Color.Parse("#66000000")),
            Child = card
        };
        _overlay.PointerReleased += (_, e) =>
        {
            if (e.Source == _overlay) CloseOverlay();
        };
        _content.Children.Add(_overlay);
        Grid.SetColumn(_overlay, 0);
        Grid.SetColumnSpan(_overlay, 3);
    }

    private void CloseOverlay()
    {
        if (_overlay is null) return;
        _content.Children.Remove(_overlay);
        _overlay = null;
    }

    private void Save()
    {
        SyncOrderFromList();
        CapsuleCatalog.Save(_cfg, _order, _hidden);
        _dirty = false;
        App.Capsule?.RefreshLayout();
        App.Capsule?.ShowToast("主栏已更新");
        Close();
    }

    // ---------------- 小零件 ----------------

    /// <summary>设计稿里每个组件前面的那两条竖线，纯装饰，表示「可以拿/可以拖」。</summary>
    private Control Grips(double height, double gap, double alpha)
    {
        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = gap,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        for (var i = 0; i < 2; i++)
        {
            stack.Children.Add(new Border
            {
                Width = 2,
                Height = height,
                CornerRadius = new CornerRadius(1),
                Background = StpTheme.Brush(StpTheme.WithAlpha(Ink, (byte)(alpha * 255)))
            });
        }
        return stack;
    }

    /// <summary>组件图标：有字形就用字形，「工具」没有合适的字形，画一把三角尺。</summary>
    private static Control IconOf(CapsuleDef def, double size, IBrush brush)
    {
        if (!string.IsNullOrEmpty(def.Glyph))
            return Ui.Glyph(def.Glyph, size, brush);

        // 工具：工具箱（跟主栏同一个矢量）
        return CapsuleIcons.Toolbox(size, brush);
    }
}




