using System.Net.Http;
using System.Text.Json;

namespace SmartTeachPen.Services;

/// <summary>小米天气（weatherapi.market.xiaomi.com/wtr-v3）数据源。
/// 城市用内置经纬度表换算，接口本身按 latitude/longitude + 固定 appKey/sign 取数。</summary>
public static class WeatherService
{
    public sealed record DayForecast(DateTime Date, string Code, string Text, int Low, int High, int Aqi);

    public sealed record WeatherNow(
        string City, string Code, string Text, int Temp, int Feels, int Humidity, int Aqi,
        DateTime UpdateTime, IReadOnlyList<DayForecast> Days, string? Alert);

    private const string Endpoint = "https://weatherapi.market.xiaomi.com/wtr-v3/weather/all";
    private const string AppKey = "weather20151024";
    private const string Sign = "zUFJoAR2ZVrDy1vF3D07";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Linux; Android 13; MI 13) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Mobile Safari/537.36");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return c;
    }

    /// <summary>城市 → 经纬度（内置表，城级精度足够）。</summary>
    public static readonly IReadOnlyDictionary<string, (double Lat, double Lon)> Cities =
        new Dictionary<string, (double, double)>
        {
            ["北京"] = (39.9042, 116.4074), ["上海"] = (31.2304, 121.4737),
            ["天津"] = (39.0842, 117.2009), ["重庆"] = (29.5630, 106.5516),
            ["广州"] = (23.1291, 113.2644), ["深圳"] = (22.5431, 114.0579),
            ["杭州"] = (30.2741, 120.1551), ["南京"] = (32.0603, 118.7969),
            ["武汉"] = (30.5928, 114.3055), ["成都"] = (30.5728, 104.0668),
            ["西安"] = (34.3416, 108.9398), ["郑州"] = (34.7466, 113.6254),
            ["济南"] = (36.6512, 117.1201), ["青岛"] = (36.0671, 120.3826),
            ["沈阳"] = (41.8057, 123.4315), ["大连"] = (38.9140, 121.6147),
            ["长春"] = (43.8171, 125.3235), ["哈尔滨"] = (45.8038, 126.5349),
            ["石家庄"] = (38.0428, 114.5149), ["太原"] = (37.8706, 112.5489),
            ["呼和浩特"] = (40.8424, 111.7490), ["合肥"] = (31.8206, 117.2272),
            ["福州"] = (26.0745, 119.2965), ["厦门"] = (24.4798, 118.0894),
            ["南昌"] = (28.6820, 115.8579), ["长沙"] = (28.2282, 112.9388),
            ["南宁"] = (22.8170, 108.3665), ["海口"] = (20.0440, 110.1999),
            ["三亚"] = (18.2528, 109.5119), ["贵阳"] = (26.6470, 106.6302),
            ["昆明"] = (25.0389, 102.7183), ["拉萨"] = (29.6520, 91.1721),
            ["兰州"] = (36.0611, 103.8343), ["西宁"] = (36.6171, 101.7782),
            ["银川"] = (38.4872, 106.2309), ["乌鲁木齐"] = (43.8256, 87.6168),
            ["香港"] = (22.3193, 114.1694), ["澳门"] = (22.1987, 113.5439),
            ["台北"] = (25.0330, 121.5654),
            // 贵州
            ["遵义"] = (27.7256, 106.9270), ["六盘水"] = (26.5920, 104.8303),
            ["安顺"] = (26.2537, 105.9462), ["毕节"] = (27.3017, 105.2851),
            ["铜仁"] = (27.7172, 109.1910), ["凯里"] = (26.5666, 107.9816),
            ["都匀"] = (26.2583, 107.5183), ["兴义"] = (25.0881, 104.8979),
            ["仁怀"] = (27.7926, 106.4018), ["赤水"] = (28.5902, 105.6975),
            // 其他常见城市
            ["苏州"] = (31.2989, 120.5853), ["无锡"] = (31.4912, 120.3119),
            ["宁波"] = (29.8683, 121.5440), ["温州"] = (27.9938, 120.6994),
            ["东莞"] = (23.0207, 113.7518), ["佛山"] = (23.0215, 113.1214),
            ["珠海"] = (22.2707, 113.5767), ["中山"] = (22.5176, 113.3928),
            ["惠州"] = (23.1115, 114.4162), ["汕头"] = (23.3541, 116.6819),
            ["泉州"] = (24.8741, 118.6757), ["漳州"] = (24.5130, 117.6471),
            ["常州"] = (31.8107, 119.9741), ["南通"] = (31.9802, 120.8943),
            ["徐州"] = (34.2058, 117.2841), ["扬州"] = (32.3942, 119.4128),
            ["绍兴"] = (30.0303, 120.5802), ["嘉兴"] = (30.7522, 120.7500),
            ["金华"] = (29.0784, 119.6474), ["台州"] = (28.6564, 121.4208),
            ["烟台"] = (37.4638, 121.4479), ["潍坊"] = (36.7069, 119.1618),
            ["临沂"] = (35.1045, 118.3564), ["淄博"] = (36.8131, 118.0548),
            ["济宁"] = (35.4149, 116.5871), ["洛阳"] = (34.6197, 112.4540),
            ["唐山"] = (39.6304, 118.1802), ["保定"] = (38.8739, 115.4646),
            ["包头"] = (40.6574, 109.8403), ["大同"] = (40.0768, 113.3001),
            ["桂林"] = (25.2736, 110.2900), ["柳州"] = (24.3264, 109.4281),
            ["宜昌"] = (30.6919, 111.2865), ["襄阳"] = (32.0090, 112.1224),
            ["岳阳"] = (29.3571, 113.1290), ["株洲"] = (27.8274, 113.1342),
            ["绵阳"] = (31.4675, 104.6796), ["宜宾"] = (28.7667, 104.6230),
            ["大理"] = (25.6065, 100.2676), ["丽江"] = (26.8721, 100.2299),
            ["秦皇岛"] = (39.9354, 119.6005), ["张家口"] = (40.7686, 114.8869),
            ["邯郸"] = (36.6253, 114.5391), ["廊坊"] = (39.5377, 116.6836)
        };

    /// <summary>城市名 → 坐标；支持「北京市」「铜仁市」这类后缀。</summary>
    public static bool TryGetCoords(string? city, out double lat, out double lon)
    {
        lat = lon = 0;
        if (string.IsNullOrWhiteSpace(city)) return false;
        var name = city.Trim().TrimEnd('市', '区', '县', '州');
        if (Cities.TryGetValue(name, out var c)) { lat = c.Lat; lon = c.Lon; return true; }
        foreach (var kv in Cities)
        {
            if (name.Contains(kv.Key) || kv.Key.Contains(name))
            {
                lat = kv.Value.Lat; lon = kv.Value.Lon;
                return true;
            }
        }
        return false;
    }

    /// <summary>小米天气代码 → (WeatherIcon 用的条件 key, 中文描述)。</summary>
    public static (string Key, string Text) CodeInfo(int code) => code switch
    {
        0 => ("clear", "晴"),
        1 => ("partly", "多云"),
        2 => ("cloudy", "阴"),
        3 => ("rain", "阵雨"),
        4 => ("thunder", "雷阵雨"),
        5 => ("thunder", "冰雹"),
        6 => ("snow", "雨夹雪"),
        7 => ("rain", "小雨"),
        8 => ("rain", "中雨"),
        9 => ("heavyrain", "大雨"),
        10 => ("heavyrain", "暴雨"),
        11 => ("heavyrain", "大暴雨"),
        12 => ("heavyrain", "特大暴雨"),
        13 => ("snow", "阵雪"),
        14 => ("snow", "小雪"),
        15 => ("snow", "中雪"),
        16 => ("snow", "大雪"),
        17 => ("snow", "暴雪"),
        18 => ("fog", "雾"),
        19 => ("rain", "冻雨"),
        20 => ("wind", "沙尘暴"),
        21 => ("rain", "小到中雨"),
        22 => ("heavyrain", "中到大雨"),
        23 => ("heavyrain", "大到暴雨"),
        24 => ("heavyrain", "暴雨到大暴雨"),
        25 => ("heavyrain", "大暴雨到特大暴雨"),
        26 => ("snow", "小到中雪"),
        27 => ("snow", "中到大雪"),
        28 => ("snow", "大到暴雪"),
        29 => ("fog", "浮尘"),
        30 => ("wind", "扬沙"),
        31 => ("wind", "强沙尘暴"),
        32 => ("fog", "浓雾"),
        33 => ("fog", "强浓雾"),
        34 => ("fog", "中度霾"),
        35 => ("fog", "重度霾"),
        36 => ("fog", "严重霾"),
        37 => ("fog", "大雾"),
        38 => ("fog", "特强浓雾"),
        39 => ("cloudy", "无"),
        _ => ("clear", "晴")
    };

    public static string AirQualityText(int aqi) => aqi switch
    {
        <= 0 => "—",
        <= 50 => "优",
        <= 100 => "良",
        <= 150 => "轻度污染",
        <= 200 => "中度污染",
        <= 300 => "重度污染",
        _ => "严重污染"
    };

    /// <summary>取一次完整天气；失败返回 (null, 错误说明)。</summary>
    public static async Task<(WeatherNow? Data, string Error)> FetchAsync(string city, CancellationToken ct = default)
    {
        if (!TryGetCoords(city, out var lat, out var lon))
            return (null, $"城市「{city}」未收录（内置了 90 个常用城市，可先填省会）");

        var url = $"{Endpoint}?latitude={lat.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}" +
                  $"&longitude={lon.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}" +
                  $"&isLocated=true&days=7&appKey={AppKey}&sign={Sign}&isGlobal=false&locale=zh_cn";
        try
        {
            var json = await Http.GetStringAsync(url, ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var cur = root.GetProperty("current");
            int temp = ReadInt(cur, "temperature");
            var codeRaw = cur.TryGetProperty("weather", out var wEl) ? wEl.GetString() : null;
            int code = int.TryParse(codeRaw, out var cv) ? cv : 0;
            var (key, text) = CodeInfo(code);

            var update = DateTime.TryParse(cur.TryGetProperty("pubTime", out var pt) ? pt.GetString() : null,
                out var t) ? t : DateTime.Now;

            var days = new List<DayForecast>();
            if (root.TryGetProperty("forecastDaily", out var fd))
            {
                var wArr = fd.TryGetProperty("weather", out var wv) && wv.TryGetProperty("value", out var wvv)
                    ? wvv : default;
                var tArr = fd.TryGetProperty("temperature", out var tv) && tv.TryGetProperty("value", out var tvv)
                    ? tvv : default;
                var aArr = fd.TryGetProperty("aqi", out var av) && av.TryGetProperty("value", out var avv)
                    ? avv : default;

                int n = wArr.ValueKind == JsonValueKind.Array ? wArr.GetArrayLength() : 0;
                for (int i = 0; i < Math.Min(n, 7); i++)
                {
                    var item = wArr[i];
                    int dc = 0;
                    if (item.TryGetProperty("to", out var toEl) && int.TryParse(toEl.GetString(), out var parsed))
                        dc = parsed;
                    var (dk, dt) = CodeInfo(dc);

                    int low = 0, high = 0;
                    if (tArr.ValueKind == JsonValueKind.Array && tArr.GetArrayLength() > i)
                    {
                        int.TryParse(tArr[i].TryGetProperty("from", out var f) ? f.GetString() : "0", out low);
                        int.TryParse(tArr[i].TryGetProperty("to", out var tt) ? tt.GetString() : "0", out high);
                    }
                    int aqiDay = aArr.ValueKind == JsonValueKind.Array && aArr.GetArrayLength() > i
                        ? (aArr[i].ValueKind == JsonValueKind.Number ? aArr[i].GetInt32() : 0) : 0;

                    days.Add(new DayForecast(DateTime.Today.AddDays(i), dk, dt, low, high, aqiDay));
                }
            }

            string? alert = null;
            if (root.TryGetProperty("alerts", out var alerts) && alerts.ValueKind == JsonValueKind.Array
                && alerts.GetArrayLength() > 0)
            {
                var a0 = alerts[0];
                alert = a0.TryGetProperty("title", out var at) ? at.GetString() : null;
                if (string.IsNullOrWhiteSpace(alert) && a0.TryGetProperty("alertName", out var an))
                    alert = an.GetString();
            }

            int aqi = days.Count > 0 ? days[0].Aqi : 0;
            int feels = ReadInt(cur, "feelsLike");
            int humidity = ReadInt(cur, "humidity");

            return (new WeatherNow(city, key, text, temp, feels, humidity, aqi, update, days, alert), "");
        }
        catch (Exception ex)
        {
            return (null, $"天气请求失败：{ex.GetType().Name} {ex.Message}");
        }
    }

    private static int ReadInt(JsonElement parent, string prop)
    {
        if (!parent.TryGetProperty(prop, out var el)) return 0;
        if (el.ValueKind == JsonValueKind.Number) return (int)Math.Round(el.GetDouble());
        if (el.TryGetProperty("value", out var v))
        {
            if (v.ValueKind == JsonValueKind.Number) return (int)Math.Round(v.GetDouble());
            if (double.TryParse(v.GetString(), out var d)) return (int)Math.Round(d);
        }
        return 0;
    }

    /// <summary>摄氏 → 当前设置的单位显示。</summary>
    public static string TempText(int celsius)
    {
        if (AppSettings.Current.TempUnit == "F")
            return Math.Round(celsius * 9 / 5.0 + 32).ToString("0") + "°";
        return celsius + "°";
    }

    public static string UnitSymbol => AppSettings.Current.TempUnit == "F" ? "℉" : "℃";
}
