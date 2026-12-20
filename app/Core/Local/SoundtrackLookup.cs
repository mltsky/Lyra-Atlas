using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Albums from VGMdb (through vgmdb.info, its readable copy) and Discogs, for soundtracks that MusicBrainz knows little
/// about. A release found here is turned into the same shape as a MusicBrainz one (MusicBrainzLookup.Release), so the
/// review matches the songs and shows the changes the same way; it also fills the soundtrack fields (what it is for, the
/// game, movie or show). Discogs' search needs a personal token (Discogs' rule); a Discogs link works without one.
/// </summary>
public static class SoundtrackLookup
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime lastRequest = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        HttpClient c = new() { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Lyra/" + LocalBridge.EngineVersion + " +https://github.com/htpc-player");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    /// <summary>One request at a time, a second apart (both sites ask to be gentle).</summary>
    private static async Task<JsonElement?> Fetch(string url, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            TimeSpan wait = lastRequest.AddMilliseconds(1100) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, token).ConfigureAwait(false);
            lastRequest = DateTime.UtcNow;
            using HttpResponseMessage response = await Http.GetAsync(url, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException(((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
            string text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>A name in English when there is one ("names": {"en": …, "ja": …}, or "English"/"Romaji"), else the first, else "name".</summary>
    private static string NameOf(JsonElement e)
    {
        JsonElement? names = e.Obj("names") ?? e.Obj("titles");
        if (names is JsonElement n)
        {
            foreach (string key in new[] { "en", "English", "ja-latn", "Romaji", "romaji" })
                if (n.Str(key) is { Length: > 0 } v) return v.Trim();
            foreach (JsonProperty p in n.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } any) return any.Trim();
        }
        return (e.Str("name") ?? e.Str("title") ?? "").Trim();
    }

    private static string S(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";

    private static long LengthMs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        string[] parts = text.Trim().Split(':');
        long ms = 0;
        foreach (string p in parts) ms = ms * 60 + (int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0);
        return ms * 1000;
    }

    /// <summary>"Game" / "Animation" / "Live Action, Movie" → Game, Anime, Movie, TV (the Soundtrack type field).</summary>
    private static string MediumWord(string category)
    {
        string c = category.ToLowerInvariant();
        if (c.Contains("game")) return "Game";
        if (c.Contains("anim")) return "Anime";
        if (c.Contains("movie") || c.Contains("film") || c.Contains("live action")) return "Movie";
        if (c.Contains("tv") || c.Contains("drama")) return "TV";
        return "";
    }

    // ================================================================ search

    public static async Task<List<MusicBrainzLookup.Candidate>> Search(string source, string artist, string album, string discogsToken, CancellationToken token)
    {
        List<MusicBrainzLookup.Candidate> list = new();
        string query = (album.Length > 0 ? album : artist).Trim();
        if (query.Length == 0) return list;
        if (source == "vgmdb")
        {
            JsonElement? root = await Fetch("https://vgmdb.info/search/albums/" + Uri.EscapeDataString(query) + "?format=json", token).ConfigureAwait(false);
            JsonElement results = root?.Obj("results") ?? default;
            IEnumerable<JsonElement> albums = results.ValueKind == JsonValueKind.Object ? results.Arr("albums") : root?.Arr("albums") ?? Enumerable.Empty<JsonElement>();
            foreach (JsonElement a in albums.Take(15))
            {
                string link = a.Str("link") ?? "";
                string id = link.Length > 0 ? link[(link.LastIndexOf('/') + 1)..] : "";
                if (id.Length == 0) continue;
                list.Add(new MusicBrainzLookup.Candidate("vgmdb:" + id, NameOf(a), "", a.Str("release_date") ?? "", "",
                    a.Str("media_format") ?? "", 0, a.Str("catalog") ?? "", a.Str("category") ?? "", 100));
            }
            return list;
        }
        if (source == "discogs")
        {
            if (discogsToken.Length == 0) throw new InvalidOperationException("discogs_token");
            string q = artist.Length > 0 && album.Length > 0 ? $"&artist={Uri.EscapeDataString(artist)}&release_title={Uri.EscapeDataString(album)}" : "&q=" + Uri.EscapeDataString(query);
            JsonElement? root = await Fetch($"https://api.discogs.com/database/search?type=release&per_page=15{q}&token={Uri.EscapeDataString(discogsToken)}", token).ConfigureAwait(false);
            foreach (JsonElement r in root?.Arr("results") ?? Enumerable.Empty<JsonElement>())
            {
                string title = r.Str("title") ?? "";
                int dash = title.IndexOf(" - ", StringComparison.Ordinal);
                string who = dash > 0 ? title[..dash] : "", what = dash > 0 ? title[(dash + 3)..] : title;
                string format = string.Join(", ", r.Arr("format").Select(S).Where(f => f.Length > 0).Take(2));
                string label = r.Arr("label").Select(S).FirstOrDefault() ?? "";
                list.Add(new MusicBrainzLookup.Candidate("discogs:" + r.Str("id"), what, who, r.Str("year") ?? "", r.Str("country") ?? "", format, 0,
                    label + (r.Str("catno") is { Length: > 0 } cat ? " " + cat : ""), "", 100));
            }
        }
        return list;
    }

    /// <summary>A VGMdb or Discogs link (or "vgmdb:123", "discogs:123") → its id here; null when it is neither.</summary>
    public static string? IdFromLink(string text)
    {
        string t = text.Trim();
        if (Regex.Match(t, @"vgmdb\.(?:net|info)/album/(\d+)", RegexOptions.IgnoreCase) is { Success: true } v) return "vgmdb:" + v.Groups[1].Value;
        if (Regex.Match(t, @"discogs\.com/(?:[a-z-]+/)?release/(\d+)", RegexOptions.IgnoreCase) is { Success: true } d) return "discogs:" + d.Groups[1].Value;
        if (Regex.Match(t, @"^(vgmdb|discogs):(\d+)$", RegexOptions.IgnoreCase) is { Success: true } s) return s.Groups[1].Value.ToLowerInvariant() + ":" + s.Groups[2].Value;
        return null;
    }

    // ================================================================ a release

    public static async Task<MusicBrainzLookup.Release?> Get(string sourceId, CancellationToken token)
    {
        int colon = sourceId.IndexOf(':');
        if (colon < 0) return null;
        string source = sourceId[..colon], id = sourceId[(colon + 1)..];
        return source switch
        {
            "vgmdb" => await Vgmdb(id, token).ConfigureAwait(false),
            "discogs" => await Discogs(id, token).ConfigureAwait(false),
            _ => null,
        };
    }

    private static async Task<MusicBrainzLookup.Release?> Vgmdb(string id, CancellationToken token)
    {
        JsonElement? root = await Fetch($"https://vgmdb.info/album/{id}?format=json", token).ConfigureAwait(false);
        if (root is not JsonElement a) return null;
        MusicBrainzLookup.Release rel = new()
        {
            Id = "vgmdb:" + id,
            Title = NameOf(a),
            Date = a.Str("release_date") ?? "",
            Type = "Soundtrack",
        };
        List<string> composers = a.Arr("composers").Select(NameOf).Where(n => n.Length > 0).Distinct().ToList();
        rel.Artist = composers.Count > 0 ? string.Join(" & ", composers.Take(3)) : "Various Artists";
        JsonElement? label = a.Obj("label") ?? a.Obj("publisher");
        if (label is JsonElement l) rel.Label = NameOf(l);
        else if (a.Arr("labels").FirstOrDefault() is { ValueKind: JsonValueKind.Object } first) rel.Label = NameOf(first);

        int disc = 0;
        foreach (JsonElement d in a.Arr("discs"))
        {
            disc++;
            int position = 0;
            foreach (JsonElement t in d.Arr("tracks"))
            {
                position++;
                rel.Tracks.Add(new MusicBrainzLookup.MbTrack(disc, position, position.ToString(CultureInfo.InvariantCulture), NameOf(t), rel.Artist, "", LengthMs(t.Str("track_length")), ""));
            }
            string discName = d.Str("name") ?? "";
            if (discName.Length > 0 && !Regex.IsMatch(discName, @"^Disc\s*\d+$", RegexOptions.IgnoreCase)) rel.Media[disc] = (a.Str("media_format") ?? "", discName);
        }
        rel.DiscCount = Math.Max(1, disc);

        // what it is for: the product (game, anime, movie) and its kind
        string product = a.Arr("products").Select(NameOf).FirstOrDefault(n => n.Length > 0) ?? "";
        string category = a.Str("category") ?? string.Join(", ", a.Arr("categories").Select(S));
        if (product.Length > 0) rel.Extra["st_title"] = product;
        if (MediumWord(category) is { Length: > 0 } medium) rel.Extra["st_type"] = medium;
        // written for it, or gathered from songs: VGMdb's own classification says so
        if (ScoreKindOf(category) is { Length: > 0 } scoreKind) rel.Extra["score_kind"] = scoreKind;
        rel.CoverUrl = a.Str("picture_full") ?? a.Arr("covers").Select(c => c.Str("full") ?? "").FirstOrDefault(u => u.Length > 0) ?? "";
        return rel;
    }

    /// <summary>
    /// VGMdb's classification turned into the soundtrack's kind: "score" for music written for the game or film
    /// (original soundtrack, score, arrangement), "licensed" where it is songs gathered for it (vocal, insert songs,
    /// image songs, character songs). Empty when it says neither.
    /// </summary>
    private static string ScoreKindOf(string category)
    {
        string c = category.ToLowerInvariant();
        if (c.Contains("original soundtrack") || c.Contains("score") || c.Contains("arrangement") || c.Contains("original work")) return "score";
        if (c.Contains("vocal") || c.Contains("insert song") || c.Contains("image song") || c.Contains("character song") || c.Contains("compilation")) return "licensed";
        return "";
    }

    private static async Task<MusicBrainzLookup.Release?> Discogs(string id, CancellationToken token)
    {
        JsonElement? root = await Fetch($"https://api.discogs.com/releases/{id}", token).ConfigureAwait(false);
        if (root is not JsonElement r) return null;
        static string Clean(string name) => Regex.Replace(name, @"\s*\(\d+\)$", "").TrimEnd('*').Trim();   // "Joe Hisaishi (2)" → "Joe Hisaishi"
        MusicBrainzLookup.Release rel = new()
        {
            Id = "discogs:" + id,
            Title = r.Str("title") ?? "",
            Artist = string.Join(" & ", r.Arr("artists").Select(x => Clean(x.Str("name") ?? "")).Where(n => n.Length > 0)),
            Date = r.Str("released") is { Length: >= 4 } released ? released.Replace("-00", "") : r.Str("year") ?? "",
            Label = r.Arr("labels").Select(l => Clean(l.Str("name") ?? "")).FirstOrDefault() ?? "",
            Type = r.Arr("styles").Any(s => S(s).Contains("Soundtrack", StringComparison.OrdinalIgnoreCase)) ? "Soundtrack" : "Album",
        };
        rel.Genres.AddRange(r.Arr("styles").Select(S).Where(s => s.Length > 0 && !s.Contains("Soundtrack", StringComparison.OrdinalIgnoreCase)).Take(3));
        int running = 0, lastDisc = 1;
        foreach (JsonElement t in r.Arr("tracklist"))
        {
            if ((t.Str("type_") ?? "track") != "track") continue;
            string pos = t.Str("position") ?? "";
            int disc = 1, number;
            if (Regex.Match(pos, @"^(?:CD)?(\d+)[-.](\d+)$", RegexOptions.IgnoreCase) is { Success: true } m)
            {
                disc = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                number = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            }
            else
            {
                if (disc != lastDisc) running = 0;
                number = ++running;
            }
            lastDisc = disc;
            string artist = string.Join(" & ", t.Arr("artists").Select(x => Clean(x.Str("name") ?? "")).Where(n => n.Length > 0));
            rel.Tracks.Add(new MusicBrainzLookup.MbTrack(disc, number, pos, t.Str("title") ?? "", artist.Length > 0 ? artist : rel.Artist, "", LengthMs(t.Str("duration")), ""));
        }
        rel.DiscCount = Math.Max(1, rel.Tracks.Count == 0 ? 1 : rel.Tracks.Max(t => t.Disc));
        rel.CoverUrl = r.Arr("images").Where(i => i.Str("type") == "primary").Select(i => i.Str("uri") ?? "").FirstOrDefault(u => u.Length > 0)
                       ?? r.Arr("images").Select(i => i.Str("uri") ?? "").FirstOrDefault(u => u.Length > 0) ?? "";
        return rel;
    }

    /// <summary>The release's cover, downloaded (null when there is none or it fails).</summary>
    public static async Task<byte[]?> Cover(string url, CancellationToken token)
    {
        if (url.Length == 0) return null;
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(url, token).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}
