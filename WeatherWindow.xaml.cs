using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SmartTeachPen.Controls;
using SmartTeachPen.Services;

namespace SmartTeachPen;

public partial class WeatherWindow : Window
{
    private bool _busy;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>首次加载完成（离屏出图用）。</summary>
    public Task ReadyTask => _ready.Task;

    public WeatherWindow()
    {
        InitializeComponent();
        CityText.Text = AppSettings.Current.WeatherCity;
        BigIcon.Pack = AppSettings.Current.WeatherIconPack;
        ApplyThemeResources();
        Loaded += async (_, _) =>
        {
            await LoadAsync();
            _ready.TrySetResult();
        };
        ContentRendered += (_, _) => Anim.WindowIn(this, 0.95, 190);   // 天气卡从主栏一侧弹出
    }

    private void ApplyThemeResources()
    {
        if (TryFindResource("MdOnSurface") is Brush onSurface) BigIcon.IconBrush = onSurface;
    }

    /// <summary>贴着主栏左侧弹出。</summary>
    public void PlaceNear(Window owner)
    {
        var wa = SystemParameters.WorkArea;
        Left = Math.Max(wa.Left + 8, owner.Left - Width - 10);
        UpdateLayout();
        var h = ActualHeight > 10 ? ActualHeight : 420;
        Top = Math.Max(wa.Top + 8, owner.Top + owner.ActualHeight - h);
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        RefreshButton.IsEnabled = false;
        UpdateText.Text = "正在获取…";
        try
        {
            var city = AppSettings.Current.WeatherCity;
            CityText.Text = city;
            var (data, err) = await WeatherService.FetchAsync(city);
            if (data is null)
            {
                UpdateText.Text = err;
                return;
            }
            Render(data);
        }
        finally
        {
            _busy = false;
            RefreshButton.IsEnabled = true;
        }
    }

    public void Render(WeatherService.WeatherNow w)
    {
        CityText.Text = w.City;
        BigIcon.Condition = w.Code;
        BigIcon.Pack = AppSettings.Current.WeatherIconPack;
        TempText.Text = WeatherService.TempText(w.Temp);
        CondText.Text = w.Text;
        FeelsText.Text = $"体感 {WeatherService.TempText(w.Feels)}";
        HumidityText.Text = $"湿度 {w.Humidity}%";
        AqiText.Text = string.IsNullOrEmpty(WeatherService.AirQualityText(w.Aqi)) || w.Aqi <= 0
            ? "空气 —"
            : $"空气 {WeatherService.AirQualityText(w.Aqi)} {w.Aqi}";
        UpdateText.Text = $"更新于 {w.UpdateTime:HH:mm}";

        if (!string.IsNullOrWhiteSpace(w.Alert))
        {
            AlertBar.Visibility = Visibility.Visible;
            AlertText.Text = "⚠ " + w.Alert;
        }
        else AlertBar.Visibility = Visibility.Collapsed;

        DaysPanel.Children.Clear();
        foreach (var d in w.Days.Skip(1))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var day = new TextBlock
            {
                Text = d.Date.Date == DateTime.Today.AddDays(1) ? "明天" : WeekdayText(d.Date),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            day.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurfaceVariant");
            Grid.SetColumn(day, 0);
            row.Children.Add(day);

            var icon = new WeatherIcon
            {
                Condition = d.Code, Pack = AppSettings.Current.WeatherIconPack,
                Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(icon, 1);
            row.Children.Add(icon);

            var desc = new TextBlock
            {
                Text = d.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurface");
            Grid.SetColumn(desc, 2);
            row.Children.Add(desc);

            var temp = new TextBlock
            {
                Text = $"{WeatherService.TempText(d.Low)} ~ {WeatherService.TempText(d.High)}",
                FontSize = 12, VerticalAlignment = VerticalAlignment.Center
            };
            temp.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurfaceVariant");
            Grid.SetColumn(temp, 3);
            row.Children.Add(temp);

            DaysPanel.Children.Add(row);
        }
    }

    private static string WeekdayText(DateTime d) => d.DayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日"
    };

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Window_Deactivated(object sender, EventArgs e) => Close();
}
