using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SmartTeachPen.Services;

/// <summary>更新检查：读 GitHub Releases（稳定版取最新正式版，预览版取最新一条）。</summary>
public static class UpdateService
{
    public const string CurrentVersion = "1.0.01";
    private const string RepoApi = "https://api.github.com/repos/HelloBang-Dev/SmartTeachPen/releases";

    public sealed record Result(bool HasUpdate, string Latest, string Url, string? Error);

    public static async Task<Result> CheckAsync(string channel)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SmartTeachPen", CurrentVersion));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            var json = await http.GetStringAsync(RepoApi);
            using var doc = JsonDocument.Parse(json);

            string? tag = null, url = null;
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                var draft = rel.TryGetProperty("draft", out var d) && d.GetBoolean();
                if (draft) continue;

                var pre = rel.TryGetProperty("prerelease", out var p) && p.GetBoolean();
                if (channel == "stable" && pre) continue;

                tag = rel.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
                url = rel.TryGetProperty("html_url", out var u) ? u.GetString() : null;
                break;
            }

            if (string.IsNullOrWhiteSpace(tag))
                return new Result(false, CurrentVersion, "https://github.com/HelloBang-Dev/SmartTeachPen/releases", "暂无可用的发布版本");

            var latest = tag!.TrimStart('v', 'V');
            var newer = Compare(latest, CurrentVersion) > 0;
            return new Result(newer, latest, url ?? "https://github.com/HelloBang-Dev/SmartTeachPen/releases", null);
        }
        catch (Exception ex)
        {
            return new Result(false, CurrentVersion, "https://github.com/HelloBang-Dev/SmartTeachPen/releases", ex.Message);
        }
    }

    private static int Compare(string a, string b)
    {
        static int[] Parts(string s) => s.Split('.', '-')
            .Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();

        var pa = Parts(a);
        var pb = Parts(b);
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var x = i < pa.Length ? pa[i] : 0;
            var y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }
}
