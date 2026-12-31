using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartTeachPen.App;

/// <summary>
/// 天气：走小米天气（weatherapi.market.xiaomi.com，就是小米手机天气用的那套）。
/// 先按城市名查坐标（表里没有就让小米的地理编码查），再拿坐标换 locationKey，最后取实况+今日最高最低。
/// 小米接口抽风时退回 Open-Meteo，两边都能出数，主栏那颗天气牌不会空着。
/// 结果写到 data\weather.json，STI 看板直接读这份缓存，两个组件不各拉一遍网络。
/// </summary>
public sealed class WeatherData
{
    [JsonPropertyName("city")] public string City { get; set; } = "";
    [JsonPropertyName("temp")] public double Temp { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("glyph")] public string Glyph { get; set; } = "";
    [JsonPropertyName("tmax")] public double TMax { get; set; }
    [JsonPropertyName("tmin")] public double TMin { get; set; }
    [JsonPropertyName("updated")] public DateTime Updated { get; set; }
    /// <summary>小米天气的城市 key（weathercn:101260606 这种），下次刷新直接拿来用，省一次地理查询。</summary>
    [JsonPropertyName("locationKey")] public string LocationKey { get; set; } = "";
    /// <summary>数据来源：xiaomi / open-meteo，设置页天气那块会显示。</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "";
}

public static class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static WeatherData? Latest { get; private set; }

    /// <summary>天气数据变了（读缓存 / 刷新成功）时通知主栏那颗天气牌重画。</summary>
    public static event Action? Changed;

    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static WeatherData? LoadCache()
    {
        try
        {
            if (!File.Exists(AppPaths.WeatherCache)) return null;
            Latest = JsonSerializer.Deserialize<WeatherData>(File.ReadAllText(AppPaths.WeatherCache), Opt);
            Changed?.Invoke();
            return Latest;
        }
        catch (Exception ex)
        {
            Log.Error("读取天气缓存失败", ex);
            return null;
        }
    }

    /// <summary>常用城市坐标，省掉一次地理编码；Open-Meteo 的中文地名检索经常空手而归。</summary>
    private static readonly Dictionary<string, (double Lat, double Lon)> CityTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["铜仁"] = (27.718, 109.191),
        ["贵阳"] = (26.647, 106.630),
        ["遵义"] = (27.725, 106.927),
        ["凯里"] = (26.583, 107.979),
        ["都匀"] = (26.259, 107.518),
        ["北京"] = (39.904, 116.407),
        ["上海"] = (31.230, 121.474),
        ["广州"] = (23.129, 113.264),
        ["深圳"] = (22.543, 114.058),
        ["成都"] = (30.573, 104.066),
        ["重庆"] = (29.563, 106.551),
        ["长沙"] = (28.228, 112.939),
        ["武汉"] = (30.593, 114.305),
        ["西安"] = (34.341, 108.940),
        ["杭州"] = (30.274, 120.155),
        ["南京"] = (32.060, 118.796),
        ["天津"] = (39.084, 117.201),
        ["昆明"] = (25.038, 102.718),
        ["南宁"] = (22.817, 108.366),
        ["南昌"] = (28.682, 115.858)
    };

    public static async Task<WeatherData?> RefreshAsync(string city, CancellationToken token = default)
    {
        // 先小米天气（跟手机天气同一个源），拿不到再退回 Open-Meteo
        var data = await RefreshXiaomiAsync(city, token);
        if (data is null) data = await RefreshOpenMeteoAsync(city, token);
        if (data is null) return null;

        Latest = data;
        Directory.CreateDirectory(AppPaths.Data);
        File.WriteAllText(AppPaths.WeatherCache, JsonSerializer.Serialize(data, Opt));
        Log.Info($"天气已更新（{data.Source}）：{data.City} {data.Temp}℃ {data.Text}");
        Changed?.Invoke();
        return data;
    }

    // ---------------- 小米天气 ----------------

    private const string MiAppKey = "weather20151024";
    private const string MiSign = "zUFJoAR2ZVrDy1vF3D07";

    /// <summary>小米天气：坐标 → locationKey → 实况 + 今日最高最低。</summary>
    private static async Task<WeatherData?> RefreshXiaomiAsync(string city, CancellationToken token)
    {
        try
        {
            var (lat, lon) = await CoordsAsync(city, token);

            // 1) 坐标换 locationKey（同一个城市名会被小米落到区县，比如铜仁 → 碧江区）
            var geoUrl = "https://weatherapi.market.xiaomi.com/wtr-v3/location/city/geo" +
                         $"?latitude={Inv(lat)}&longitude={Inv(lon)}&appKey={MiAppKey}&sign={MiSign}&locale=zh_cn";
            using var geoDoc = JsonDocument.Parse(await MiGet(geoUrl, token));
            if (geoDoc.RootElement.ValueKind != JsonValueKind.Array || geoDoc.RootElement.GetArrayLength() == 0)
            {
                Log.Warn($"小米天气：定位不到 {city}");
                return null;
            }
            var place = geoDoc.RootElement[0];
            var locationKey = place.TryGetProperty("locationKey", out var lk) ? lk.GetString() ?? "" : "";
            var areaName = place.TryGetProperty("name", out var nm) ? nm.GetString() ?? city : city;
            if (string.IsNullOrEmpty(locationKey)) return null;

            // 2) 实况 + 今日
            var url = "https://weatherapi.market.xiaomi.com/wtr-v3/weather/all" +
                      $"?latitude={Inv(lat)}&longitude={Inv(lon)}" +
                      $"&locationKey={Uri.EscapeDataString(locationKey)}&days=2" +
                      $"&appKey={MiAppKey}&sign={MiSign}&isGlobal=false&locale=zh_cn";
            using var doc = JsonDocument.Parse(await MiGet(url, token));
            var root = doc.RootElement;

            var current = root.GetProperty("current");
            var temp = Num(current.GetProperty("temperature").GetProperty("value"));
            var code = (int)Num(current.GetProperty("weather"));

            var tmax = temp;
            var tmin = temp;
            if (root.TryGetProperty("forecastDaily", out var daily) &&
                daily.TryGetProperty("temperature", out var dt) &&
                dt.TryGetProperty("value", out var values) && values.GetArrayLength() > 0)
            {
                var today = values[0];
                if (today.TryGetProperty("from", out var from)) tmax = Num(from);
                if (today.TryGetProperty("to", out var to)) tmin = Num(to);
            }

            return new WeatherData
            {
                City = areaName,
                Temp = Math.Round(temp),
                Text = MiDescribe(code),
                Glyph = MiGlyph(code),
                TMax = Math.Round(tmax),
                TMin = Math.Round(tmin),
                Updated = DateTime.Now,
                LocationKey = locationKey,
                Source = "xiaomi"
            };
        }
        catch (Exception ex)
        {
            Log.Error("小米天气拉取失败", ex);
            return null;
        }
    }

    private static async Task<string> MiGet(string url, CancellationToken token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var res = await Http.SendAsync(req, token);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(token);
    }

    private static string Inv(double v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>小米接口里数字有的是 number，有的是字符串（"1" / "9"），统一成一个数。</summary>
    private static double Num(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.String => double.TryParse(e.GetString(), out var v) ? v : 0,
        _ => 0
    };

    /// <summary>城市名 → 坐标：先用表，查不到让 Open-Meteo 的地理编码补。</summary>
    private static async Task<(double Lat, double Lon)> CoordsAsync(string city, CancellationToken token)
    {
        if (CityTable.TryGetValue(city.Trim(), out var known)) return known;
        var geo = await Http.GetStringAsync(
            $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=zh&format=json",
            token);
        using var doc = JsonDocument.Parse(geo);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            throw new InvalidOperationException($"找不到城市 {city}（可以在设置里换成常用城市名）");
        var first = results[0];
        return (first.GetProperty("latitude").GetDouble(), first.GetProperty("longitude").GetDouble());
    }

    /// <summary>小米天气代码 → 中文（跟手机天气下拉的一致）。</summary>
    public static string MiDescribe(int code) => code switch
    {
        0 => "晴",
        1 => "多云",
        2 => "阴",
        3 => "阵雨",
        4 => "雷阵雨",
        5 => "雷阵雨伴冰雹",
        6 => "雨夹雪",
        7 => "小雨",
        8 => "中雨",
        9 => "大雨",
        10 => "暴雨",
        11 => "大暴雨",
        12 => "特大暴雨",
        13 => "阵雪",
        14 => "小雪",
        15 => "中雪",
        16 => "大雪",
        17 => "暴雪",
        18 => "雾",
        19 => "冻雨",
        20 => "沙尘暴",
        21 => "小到中雨",
        22 => "中到大雨",
        23 => "大到暴雨",
        24 => "暴雨到大暴雨",
        25 => "大暴雨到特大暴雨",
        26 => "小到中雪",
        27 => "中到大雪",
        28 => "大到暴雪",
        29 => "浮尘",
        30 => "扬沙",
        31 => "强沙尘暴",
        32 => "浓雾",
        33 => "强浓雾",
        34 => "中度霾",
        35 => "重度霾",
        36 => "严重霾",
        37 => "大雾",
        38 => "特强浓雾",
        _ => "阴晴不定"
    };

    public static string MiGlyph(int code) => code switch
    {
        0 => "\uE706",                                  // 晴
        1 or 2 => "\uE707",                             // 多云 / 阴
        3 or 4 or 5 => "\uE9CE",                        // 阵雨 / 雷
        6 or 19 => "\uE9D0",                            // 雨夹雪 / 冻雨
        7 or 8 or 9 or 10 or 11 or 12 or 21 or 22 or 23 or 24 or 25 => "\uE9CF",  // 各种雨
        13 or 14 or 15 or 16 or 17 or 26 or 27 or 28 => "\uE9C8",                 // 各种雪
        18 or 32 or 33 or 37 or 38 => "\uE9CA",         // 雾
        20 or 29 or 30 or 31 => "\uE9CB",               // 沙尘
        34 or 35 or 36 => "\uE9CA",                     // 霾
        _ => "\uE708"
    };

    // ---------------- Open-Meteo（兜底） ----------------

    private static async Task<WeatherData?> RefreshOpenMeteoAsync(string city, CancellationToken token)
    {
        try
        {
            var (lat, lon) = await CoordsAsync(city, token);

            var url = "https://api.open-meteo.com/v1/forecast" +
                      $"?latitude={Inv(lat)}" +
                      $"&longitude={Inv(lon)}" +
                      "&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min" +
                      "&timezone=Asia%2FShanghai&forecast_days=1";
            var json = await Http.GetStringAsync(url, token);
            using var doc = JsonDocument.Parse(json);
            var current = doc.RootElement.GetProperty("current");
            var daily = doc.RootElement.GetProperty("daily");

            var code = current.GetProperty("weather_code").GetInt32();
            return new WeatherData
            {
                City = city,
                Temp = Math.Round(current.GetProperty("temperature_2m").GetDouble()),
                Text = Describe(code),
                Glyph = Glyph(code),
                TMax = Math.Round(daily.GetProperty("temperature_2m_max")[0].GetDouble()),
                TMin = Math.Round(daily.GetProperty("temperature_2m_min")[0].GetDouble()),
                Updated = DateTime.Now,
                Source = "open-meteo"
            };
        }
        catch (Exception ex)
        {
            Log.Error("Open-Meteo 天气也失败了", ex);
            return null;
        }
    }

    /// <summary>WMO 天气代码 → 中文描述。</summary>
    public static string Describe(int code) => code switch
    {
        0 => "晴",
        1 => "晴间多云",
        2 => "多云",
        3 => "阴",
        45 or 48 => "雾",
        51 or 53 or 55 => "毛毛雨",
        56 or 57 => "冻雨",
        61 or 63 or 65 => "雨",
        66 or 67 => "冻雨",
        71 or 73 or 75 => "雪",
        77 => "雪粒",
        80 or 81 or 82 => "阵雨",
        85 or 86 => "阵雪",
        95 => "雷阵雨",
        96 or 99 => "雷雨冰雹",
        _ => "阴晴不定"
    };

    /// <summary>Segoe Fluent Icons 里对应的一枚天气图标。</summary>
    public static string Glyph(int code) => code switch
    {
        0 => "\uE706",                      // 太阳
        1 or 2 => "\uE707",                 // 晴间多云
        3 => "\uE708",                      // 云
        45 or 48 => "\uE9CA",
        51 or 53 or 55 or 56 or 57 => "\uE9D0",
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "\uE9CF",
        71 or 73 or 75 or 77 or 85 or 86 => "\uE9C8",
        95 or 96 or 99 => "\uE9CE",
        _ => "\uE708"
    };
}
