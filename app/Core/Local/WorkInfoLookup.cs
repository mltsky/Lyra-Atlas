using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// What is known about a classical work, for its page in the library: when it was composed, its catalogue number and key,
/// and a short description. The catalogue number and key come from the title first ("Symphony No. 5 in C minor, Op. 67");
/// the dates from MusicBrainz (the composer relation) or Wikidata (inception); the description from Wikipedia, in the
/// app's language when it has the article, else in English. (Rate Your Music has no public interface, so it is not used.)
/// </summary>
public static class WorkInfoLookup
{
    public sealed record WorkInfo(string Composed, string Catalog, string Key, string Description, string Source, string Premiere);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        HttpClient c = new() { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Lyra/" + LocalBridge.EngineVersion + " ( https://github.com/htpc-player )");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    private static readonly Regex CatalogPattern = new(
        @"\b(Op(?:us)?\.?\s*posth\.?|Op(?:us)?\.?\s*\d+[a-z]?(?:\s*,?\s*No\.?\s*\d+)?|BWV\s*\d+[a-z]?|K(?:V)?\.?\s*\d+[a-z]?|D\.?\s*\d+|RV\s*\d+|HWV\s*\d+|Hob\.?\s*[IVXL]+[:/]\s*\d+|S\.?\s*\d+|WoO\s*\d+|BB\s*\d+|L\.?\s*\d+|TrV\s*\d+|Sz\.?\s*\d+|FP\s*\d+|M\.?\s*\d+)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex KeyPattern = new(
        @"\bin\s+([A-G](?:[\s-]?(?:flat|sharp)|♭|♯|b(?=\s))?\s+(?:major|minor))\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The catalogue number in a work's title ("Op. 67", "BWV 1007", "K. 525"), or "".</summary>
    public static string CatalogOf(string title) => CatalogPattern.Match(title) is { Success: true } m ? Regex.Replace(m.Value, @"\s+", " ") : "";

    /// <summary>The key in a work's title ("C minor", "E-flat major"), or "".</summary>
    public static string KeyOf(string title) => KeyPattern.Match(title) is { Success: true } m ? m.Groups[1].Value : "";

    private static int Year(string? date) =>
        date != null && Regex.Match(date, @"(\d{4})") is { Success: true } m && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ? y : 0;

    private static string Span(int from, int to) => from > 0 && to > 0 && to != from ? $"{from}–{to}" : from > 0 ? from.ToString(CultureInfo.InvariantCulture) : to > 0 ? to.ToString(CultureInfo.InvariantCulture) : "";

    public static async Task<WorkInfo> Find(string composer, string title, string language, CancellationToken token)
    {
        string catalog = CatalogOf(title), key = KeyOf(title), composed = "", description = "", source = "", premiere = "";
        MusicBrainzLookup.WorkFacts? mb = null;
        try { mb = await MusicBrainzLookup.Work(composer, title, token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("obra (MusicBrainz): " + ex.Message); }

        if (mb != null)
        {
            composed = Span(Year(mb.Begin), Year(mb.End));
            if (key.Length == 0) key = mb.Key;
            source = "MusicBrainz";
        }

        if (mb is { Wikidata.Length: > 0 })
        {
            try
            {
                JsonElement? entity = await Json($"https://www.wikidata.org/wiki/Special:EntityData/{mb.Wikidata}.json", token).ConfigureAwait(false);
                JsonElement? item = entity?.Obj("entities")?.Obj(mb.Wikidata);
                if (item is JsonElement e)
                {
                    JsonElement claims = e.Obj("claims") ?? default;
                    if (composed.Length == 0) composed = Span(ClaimYear(claims, "P571"), ClaimYear(claims, "P582"));
                    int first = ClaimYear(claims, "P1191");
                    if (first > 0) premiere = first.ToString(CultureInfo.InvariantCulture);
                    if (catalog.Length == 0 && ClaimText(claims, "P528") is { Length: > 0 } code) catalog = code;
                    // the article: in the app's language when there is one, else in English
                    JsonElement links = e.Obj("sitelinks") ?? default;
                    foreach (string lang in new[] { language, "en" }.Distinct())
                    {
                        string? page = links.ValueKind == JsonValueKind.Object ? links.Obj(lang.Split('-')[0] + "wiki")?.Str("title") : null;
                        if (string.IsNullOrEmpty(page)) continue;
                        JsonElement? summary = await Json($"https://{lang.Split('-')[0]}.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(page.Replace(' ', '_'))}", token).ConfigureAwait(false);
                        description = summary?.Str("extract") ?? "";
                        if (description.Length > 0) { source = "Wikipedia"; break; }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("obra (Wikidata): " + ex.Message); }
        }
        return new WorkInfo(composed, catalog, key, description, source, premiere);
    }

    private static async Task<JsonElement?> Json(string url, CancellationToken token)
    {
        using HttpResponseMessage response = await Http.GetAsync(url, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        string text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>The year of a Wikidata time claim ("+1804-00-00T00:00:00Z" → 1804), 0 when there is none.</summary>
    private static int ClaimYear(JsonElement claims, string property)
    {
        if (claims.ValueKind != JsonValueKind.Object) return 0;
        foreach (JsonElement claim in claims.Arr(property))
        {
            string? time = claim.Obj("mainsnak")?.Obj("datavalue")?.Obj("value")?.Str("time");
            int y = Year(time?.TrimStart('+'));
            if (y > 0) return y;
        }
        return 0;
    }

    private static string ClaimText(JsonElement claims, string property)
    {
        if (claims.ValueKind != JsonValueKind.Object) return "";
        foreach (JsonElement claim in claims.Arr(property))
        {
            JsonElement? value = claim.Obj("mainsnak")?.Obj("datavalue");
            if (value?.Str("value") is { Length: > 0 } text) return text;
        }
        return "";
    }
}
