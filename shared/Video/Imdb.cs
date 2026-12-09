using System.Text.Json;

namespace HtpcVideo;

/// <summary>
/// IMDb, through the suggestions its own search box uses (no key, no account): the title, year, kind, IMDb id and poster
/// of what matches a name. The rating and the plot need OMDb (a free key), which reads them by the IMDb id found here.
/// </summary>
public static class Imdb
{
    public sealed record Hit(string Id, string Title, int? Year, string Kind, string? Image, string? Cast)
    {
        /// <summary>A film (feature, TV film, video, short), not a series.</summary>
        public bool IsMovie => Kind is "movie" or "tvMovie" or "video" or "short" or "tvSpecial";
        public bool IsSeries => Kind is "tvSeries" or "tvMiniSeries";
    }

    public static async Task<List<Hit>> SearchAsync(string query, CancellationToken cancel = default)
    {
        List<Hit> list = new();
        query = query.Trim();
        if (query.Length == 0) return list;
        char first = char.ToLowerInvariant(query[0]);
        string folder = first is >= 'a' and <= 'z' or >= '0' and <= '9' ? first.ToString() : "x";
        string url = $"https://v3.sg.media-imdb.com/suggestion/{folder}/{Uri.EscapeDataString(query)}.json?includeVideos=0";
        using JsonDocument? doc = await MetadataService.GetJsonAsync(url, cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("d", out JsonElement d) || d.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement r in d.EnumerateArray())
        {
            string? id = MetadataService.Str(r, "id");
            if (id == null || !id.StartsWith("tt", StringComparison.Ordinal)) continue;   // people and companies too: only titles
            string? image = r.TryGetProperty("i", out JsonElement i) && i.ValueKind == JsonValueKind.Object ? MetadataService.Str(i, "imageUrl") : null;
            int? year = r.TryGetProperty("y", out JsonElement y) && y.TryGetInt32(out int yy) ? yy : null;
            list.Add(new Hit(id, MetadataService.Str(r, "l") ?? "", year, MetadataService.Str(r, "qid") ?? "", image, MetadataService.Str(r, "s")));
        }
        return list;
    }

    /// <summary>A poster at a width (IMDb's pictures are resized by their address).</summary>
    public static string Sized(string url, int width)
    {
        int at = url.LastIndexOf("._V1_", StringComparison.Ordinal);
        return at < 0 ? url : url[..at] + "._V1_SX" + width + ".jpg";
    }

    /// <summary>The hit that is this film (same title, the year within one), or null.</summary>
    public static Hit? Best(List<Hit> hits, string title, string? otherTitle, int? year, bool series)
    {
        static string N(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        string a = N(title), b = otherTitle != null ? N(otherTitle) : "\u0001";
        return hits.Where(h => series ? h.IsSeries : h.IsMovie)
            .Where(h => N(h.Title) == a || N(h.Title) == b)
            .Where(h => year == null || h.Year == null || Math.Abs(h.Year.Value - year.Value) <= 1)
            .OrderBy(h => year != null && h.Year == year ? 0 : 1)
            .FirstOrDefault();
    }
}
