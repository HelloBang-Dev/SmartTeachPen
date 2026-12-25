using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SmartTeachPen.Services;

namespace SmartTeachPen;

/// <summary>半透明随机点名浮层：单击开始滚动，再单击定人；定人后停留数秒自动消失。</summary>
public partial class RollCallWindow : Window
{
    private readonly string[] _roster;
    private readonly Random _rand = new();
    private readonly DispatcherTimer _rollTimer;
    private readonly DispatcherTimer _closeTimer;
    private int _ticks;
    private bool _rolling;

    public RollCallWindow()
    {
        InitializeComponent();

        // 面板尺寸按屏幕比例：宽 ≈ 屏宽 62%，高 ≈ 宽 42%
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(wa.Width * 0.62, 1240);
        Height = Width * 0.42;
        PersonIcon.Width = Height * 0.27;
        PersonIcon.Height = Height * 0.27;

        _roster = RosterService.Load();

        _rollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _rollTimer.Tick += (_, _) =>
        {
            NameText.Text = _roster[_rand.Next(_roster.Length)];
            if (++_ticks > 22) StopRolling();
        };

        _closeTimer = new DispatcherTimer();
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            Close();
        };

        MouseRightButtonUp += (_, _) => Close();
        Show();
        Activate();
        Focus();
        Roll();
    }

    /// <summary>调试用：固定显示某个名字（不滚动）。</summary>
    public void PreviewName(string name)
    {
        _rollTimer.Stop();
        _rolling = false;
        NameText.Text = name;
    }

    private void Roll()
    {
        _closeTimer.Stop();
        _ticks = 0;
        _rolling = true;
        _rollTimer.Start();
    }

    private void StopRolling()
    {
        _rollTimer.Stop();
        _rolling = false;

        var name = _roster[_rand.Next(_roster.Length)];
        NameText.Text = name;

        var cfg = AppSettings.Current;
        if (cfg.TtsEnabled)
        {
            // 前后文留空时只念名字
            var text = cfg.PrefixText + name + cfg.SuffixText;
            _ = EdgeTts.SpeakAsync(text, cfg.TtsVoice, cfg.TtsRate, cfg.TtsEngine);
        }

        // 定人后停留 N 秒自动消失
        _closeTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, cfg.RollCallSeconds));
        _closeTimer.Start();
    }

    private void Close_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_rolling) StopRolling();
        else Roll();
    }

    private void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e) => Close();

    private void Root_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Space:
            case Key.Enter:
                if (_rolling) StopRolling(); else Roll();
                break;
        }
    }
}
