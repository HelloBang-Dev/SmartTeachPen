using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;

namespace SmartTeachPen;

/// <summary>启动公告弹窗：每次启动展示一次版本说明，纯静音（不播放任何提示音）。</summary>
public partial class WelcomeWindow : Window
{
    /// <summary>是不是用户主动关掉的（确定 / Esc / 回车），启动兜底逻辑据此决定要不要重弹。</summary>
    public bool UserClosed { get; private set; }

    public WelcomeWindow()
    {
        InitializeComponent();

        // 静音：不调用任何 SystemSounds / MediaPlayer，窗口本身也不发声
        Loaded += (_, _) =>
        {
            OkButton.Focus();
        };
        ContentRendered += (_, _) => Services.Anim.WindowIn(this, 0.97, 210);
    }

    /// <summary>调试 / 截图用：改标题与正文。</summary>
    public void SetNotice(string title, string body)
    {
        TitleText.Text = title;
        BodyText.Inlines.Clear();
        BodyText.Inlines.Add(new System.Windows.Documents.Run(body));
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => CloseByUser();

    private void CloseByUser()
    {
        UserClosed = true;
        Close();
    }

    private void Root_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape or Key.Space) CloseByUser();
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void IssuesLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { }
        e.Handled = true;
    }
}
