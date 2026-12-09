using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>One YouTube search result, with what the music-video matching needs.</summary>
public sealed record YtCandidate(
    string Id,
    string Title,
    string Channel = "",
    double Seconds = 0,
    long Views = 0,
    bool ArtistChannel = false,   // the "official artist channel" note (♪ badge)
    bool Verified = false,
    int Rank = 0)                 // YouTube's own order (0 = first)
{
    public string Thumb => "https://i.ytimg.com/vi/" + Id + "/mqdefault.jpg";
}

/// <summary>
/// Searches YouTube without opening a page: reads the results page's data (ytInitialData) over HTTP.
/// Faster than loading the page in the browser, and gives the channel, length, views and badges of every result.
/// </summary>
public static class YoutubeSearch
{
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        HttpClientHandler handler = new() { AutomaticDecompression = DecompressionMethods.All, UseCookies = false };
        HttpClient http = new(handler) { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        // skips the cookie consent page (Europe) that would come instead of the results
        http.DefaultRequestHeaders.Add("Cookie", "SOCS=CAI; CONSENT=YES+1");
        return http;
    }

    /// <summary>Up to 20 videos for the text (only videos: no channels, playlists or shorts). Empty when it fails.</summary>
    public static async Task<List<YtCandidate>> SearchAsync(string query, string language, CancellationToken token = default)
    {
        try
        {
            string url = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query) + "&sp=EgIQAQ%253D%253D";
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept-Language", language + ",en;q=0.8");
            using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new List<YtCandidate>();
            string html = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return Parse(html);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            CrashLog.Write("busca no YouTube", ex);
            return new List<YtCandidate>();
        }
    }

    /// <summary>Reads the results out of the page's "ytInitialData" object.</summary>
    public static List<YtCandidate> Parse(string html)
    {
        List<YtCandidate> found = new();
        int at = html.IndexOf("ytInitialData", StringComparison.Ordinal);
        if (at < 0) return found;
        int start = html.IndexOf('{', at);
        int end = start < 0 ? -1 : html.IndexOf(";</script>", start, StringComparison.Ordinal);
        if (start < 0 || end < 0) return found;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(html.AsMemory(start, end - start));
            HashSet<string> seen = new();
            Walk(doc.RootElement, found, seen, 0);
        }
        catch (JsonException)
        {
            // the page changed: the caller falls back to reading the page in the browser
        }
        return found;
    }

    private static void Walk(JsonElement e, List<YtCandidate> found, HashSet<string> seen, int depth)
    {
        if (found.Count >= 20 || depth > 40) return;
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in e.EnumerateObject())
            {
                if (p.Name == "videoRenderer" && p.Value.ValueKind == JsonValueKind.Object)
                {
                    if (Read(p.Value, found.Count) is YtCandidate c && seen.Add(c.Id)) found.Add(c);
                }
                else if (p.Name is not ("adSlotRenderer" or "reelShelfRenderer" or "shelfRenderer" or "promotedSparklesWebRenderer"))
                    Walk(p.Value, found, seen, depth + 1);
                if (found.Count >= 20) return;
            }
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in e.EnumerateArray())
            {
                Walk(item, found, seen, depth + 1);
                if (found.Count >= 20) return;
            }
        }
    }

    private static YtCandidate? Read(JsonElement v, int rank)
    {
        string id = Str(v, "videoId");
        if (id.Length != 11) return null;
        string title = Text(v, "title");
        if (title.Length == 0) return null;
        string channel = Text(v, "ownerText");
        if (channel.Length == 0) channel = Text(v, "longBylineText");

        double seconds = 0;
        string length = Text(v, "lengthText");
        if (length.Length > 0) seconds = ParseLength(length);
        else if (v.TryGetProperty("badges", out JsonElement live) && live.ToString().Contains("LIVE", StringComparison.Ordinal)) return null;   // a live stream

        long views = 0;
        string viewText = Text(v, "viewCountText");
        string digits = Regex.Replace(viewText, "[^0-9]", "");
        if (digits.Length > 0 && digits.Length < 15) views = long.Parse(digits);

        bool artist = false, verified = false;
        if (v.TryGetProperty("ownerBadges", out JsonElement badges))
        {
            string all = badges.ToString();
            artist = all.Contains("VERIFIED_ARTIST", StringComparison.Ordinal) || all.Contains("OFFICIAL_ARTIST", StringComparison.Ordinal);
            verified = all.Contains("VERIFIED", StringComparison.Ordinal);
        }
        return new YtCandidate(id, title, channel, seconds, views, artist, verified, rank);
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>A YouTube text field: { simpleText } or { runs: [ { text } ] }.</summary>
    private static string Text(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out JsonElement t) || t.ValueKind != JsonValueKind.Object) return "";
        if (t.TryGetProperty("simpleText", out JsonElement simple)) return simple.GetString() ?? "";
        if (t.TryGetProperty("runs", out JsonElement runs) && runs.ValueKind == JsonValueKind.Array)
            return string.Concat(runs.EnumerateArray().Select(r => Str(r, "text")));
        return "";
    }

    /// <summary>"3:45" / "1:02:03" → seconds.</summary>
    public static double ParseLength(string text)
    {
        double total = 0;
        foreach (string part in text.Trim().Split(':'))
        {
            if (!int.TryParse(part, out int n)) return 0;
            total = total * 60 + n;
        }
        return total;
    }
}
