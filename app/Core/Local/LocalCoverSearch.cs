using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Album covers from the internet for the tag editor (iTunes in several countries, Deezer, MusicBrainz/Cover Art Archive,
/// TheAudioDB, Wikipedia), the same sources and messages as the MusicBee plugin's search.
/// </summary>
public sealed class LocalCoverSearch
{
    private const int MaxPerSource = 6;
    private static readonly string[] AllSources = { "itunes", "deezer", "musicbrainz", "audiodb", "wikipedia" };
    private static readonly string[] ItunesCountries = { "us", "jp", "kr", "tw", "br", "gb" };

    private static readonly HttpClient Http = CreateClient();

    private sealed record Candidate(string Source, string Title, string Artist, string Year, string SizeHint, string PreviewUrl, string[] FullUrls)
    {
        public string Id { get; set; } = "";
    }

    private readonly ConcurrentDictionary<string, Candidate> candidates = new();
    private int counter;

    private static HttpClient CreateClient()
    {
        HttpClient c = new() { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("HtpcPlayer/1.1 (local music player)");
        return c;
    }

    public bool Has(string id) => candidates.ContainsKey(id);

    public void Start(string artist, string album, IReadOnlyList<string> wanted, Action<object> emit)
    {
        List<string> sources = wanted.Where(s => AllSources.Contains(s)).Distinct().ToList();
        if (sources.Count == 0) sources.AddRange(AllSources);
        if (candidates.Count > 300) candidates.Clear();
        string requestId = "cs" + Interlocked.Increment(ref counter);
        emit(new Dictionary<string, object?> { ["type"] = "cover_search_started", ["request_id"] = requestId, ["sources"] = sources });

        List<Task> tasks = sources.Select(source => Task.Run(() => RunSource(requestId, source, artist, album, emit))).ToList();
        _ = Task.WhenAll(tasks).ContinueWith(_ =>
            emit(new Dictionary<string, object?> { ["type"] = "cover_search_done", ["request_id"] = requestId }));
    }

    private async Task RunSource(string requestId, string source, string artist, string album, Action<object> emit)
    {
        List<Dictionary<string, object?>> results = new();
        string? failure = null;
        try
        {
            List<Candidate> found = source switch
            {
                "itunes" => await Itunes(artist, album),
                "deezer" => await Deezer(artist, album),
                "audiodb" => await AudioDb(artist, album),
                "wikipedia" => await Wikipedia(artist, album),
                _ => await MusicBrainz(artist, album),
            };
            int index = 0;
            foreach (Candidate c in found)
            {
                if (results.Count >= MaxPerSource) break;
                try
                {
                    byte[] raw = await Http.GetByteArrayAsync(c.PreviewUrl);
                    byte[] preview = CoverFinder.ResizeToJpeg(raw, 300);
                    c.Id = requestId + "-" + source + "-" + index++;
                    candidates[c.Id] = c;
                    results.Add(new()
                    {
                        ["id"] = c.Id, ["source"] = c.Source, ["title"] = c.Title, ["artist"] = c.Artist, ["year"] = c.Year,
                        ["size_hint"] = c.SizeHint, ["preview"] = Convert.ToBase64String(preview),
                    });
                }
                catch { /* no usable preview */ }
            }
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        Dictionary<string, object?> m = new()
        {
            ["type"] = "cover_candidates", ["request_id"] = requestId, ["source"] = source, ["candidates"] = results,
        };
        if (failure != null) m["error"] = failure;
        emit(m);
    }

    /// <summary>Downloads the full picture of a result (tells the app how it went). Null: it failed.</summary>
    public async Task<byte[]?> DownloadAsync(string id, Action<object> emit)
    {
        if (!candidates.TryGetValue(id, out Candidate? c)) return null;
        string lastError = "download_failed";
        foreach (string url in c.FullUrls)
        {
            try
            {
                byte[] bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
                if (bytes.Length > 20 * 1024 * 1024) { lastError = "too_large"; continue; }
                (int Width, int Height)? size = CoverFinder.Measure(bytes);
                if (size == null) { lastError = "not_an_image"; continue; }
                int w = size.Value.Width, h = size.Value.Height;
                emit(new Dictionary<string, object?> { ["type"] = "cover_downloaded", ["candidate_id"] = id, ["width"] = w, ["height"] = h, ["bytes"] = bytes.Length });
                return bytes;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }
        emit(new Dictionary<string, object?> { ["type"] = "cover_apply_failed", ["candidate_id"] = id, ["error"] = lastError });
        return null;
    }

    // ================================================================ sources

    private static async Task<JsonElement> GetJson(string url)
    {
        string text = await Http.GetStringAsync(url).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private static string S(JsonElement e, string name) => e.Str(name) ?? "";

    private static async Task<List<Candidate>> Itunes(string artist, string album)
    {
        string term = (artist + " " + album).Trim();
        List<Candidate> list = new();
        HashSet<string> seen = new();
        foreach (string country in ItunesCountries)
        {
            JsonElement root;
            try
            {
                root = await GetJson("https://itunes.apple.com/search?media=music&entity=album&limit=6&country=" + country + "&term=" + Uri.EscapeDataString(term));
            }
            catch
            {
                continue;
            }
            foreach (JsonElement r in root.Arr("results"))
            {
                string art = S(r, "artworkUrl100");
                if (art.Length == 0 || !seen.Add(art.Replace("100x100bb", ""))) continue;
                string release = S(r, "releaseDate");
                list.Add(new Candidate("itunes", S(r, "collectionName"), S(r, "artistName"), release.Length >= 4 ? release[..4] : "", "1200x1200",
                    art.Replace("100x100bb", "300x300bb"), new[] { art.Replace("100x100bb", "1200x1200bb"), art.Replace("100x100bb", "600x600bb") }));
            }
            if (list.Count >= MaxPerSource) break;
        }
        return list;
    }

    private static async Task<List<Candidate>> Deezer(string artist, string album)
    {
        List<string> queries = new();
        if (artist.Length > 0 && album.Length > 0) queries.Add("artist:\"" + artist.Replace("\"", " ") + "\" album:\"" + album.Replace("\"", " ") + "\"");
        queries.Add((artist + " " + album).Trim());
        List<Candidate> list = new();
        foreach (string q in queries)
        {
            JsonElement root = await GetJson("https://api.deezer.com/search/album?limit=8&q=" + Uri.EscapeDataString(q));
            foreach (JsonElement r in root.Arr("data"))
            {
                string xl = S(r, "cover_xl"), big = S(r, "cover_big"), medium = S(r, "cover_medium");
                if (xl.Length == 0 && big.Length == 0) continue;
                string name = r.Obj("artist") is JsonElement a ? S(a, "name") : "";
                list.Add(new Candidate("deezer", S(r, "title"), name, "", "1000x1000", medium.Length > 0 ? medium : big,
                    new[] { xl.Length > 0 ? xl : big, big }));
            }
            if (list.Count > 0) break;
        }
        return list;
    }

    private static async Task<List<Candidate>> AudioDb(string artist, string album)
    {
        List<Candidate> list = new();
        if (artist.Length == 0 || album.Length == 0) return list;
        JsonElement root = await GetJson("https://www.theaudiodb.com/api/v1/json/2/searchalbum.php?s=" + Uri.EscapeDataString(artist) + "&a=" + Uri.EscapeDataString(album));
        foreach (JsonElement r in root.Arr("album"))
        {
            string hq = S(r, "strAlbumThumbHQ"), thumb = S(r, "strAlbumThumb");
            string full = hq.Length > 0 ? hq : thumb;
            if (full.Length == 0) continue;
            list.Add(new Candidate("audiodb", S(r, "strAlbum"), S(r, "strArtist"), S(r, "intYearReleased"), "",
                thumb.Length > 0 ? thumb + "/preview" : full, hq.Length > 0 && thumb.Length > 0 ? new[] { hq, thumb } : new[] { full }));
        }
        return list;
    }

    private static async Task<List<Candidate>> Wikipedia(string artist, string album)
    {
        List<Candidate> list = new();
        if (album.Length == 0) return list;
        foreach (string lang in WikiLanguages(artist + " " + album))
        {
            JsonElement root;
            try
            {
                root = await GetJson("https://" + lang + ".wikipedia.org/w/api.php?action=query&format=json&generator=search&gsrlimit=4"
                                     + "&gsrsearch=" + Uri.EscapeDataString(album + " " + artist + " album")
                                     + "&prop=pageimages&piprop=thumbnail&pithumbsize=1000");
            }
            catch
            {
                continue;
            }
            if (root.Obj("query") is not JsonElement query || query.Obj("pages") is not JsonElement pages) continue;
            foreach (JsonProperty page in pages.EnumerateObject())
            {
                string title = S(page.Value, "title");
                if (title.IndexOf(album, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string thumb = page.Value.Obj("thumbnail") is JsonElement t ? S(t, "source") : "";
                if (thumb.Length == 0) continue;
                list.Add(new Candidate("wikipedia", title, artist, "", "", Regex.Replace(thumb, @"/\d+px-", "/300px-"), new[] { thumb }));
            }
            if (list.Count >= MaxPerSource) break;
        }
        return list;
    }

    private static IEnumerable<string> WikiLanguages(string text)
    {
        yield return "en";
        bool kana = text.Any(ch => ch is >= '぀' and <= 'ヿ');
        bool hangul = text.Any(ch => ch is >= '가' and <= '힯');
        bool han = text.Any(ch => ch is >= '一' and <= '鿿');
        if (kana) yield return "ja";
        if (hangul) yield return "ko";
        if (han)
        {
            yield return "zh";
            if (!kana) yield return "ja";
        }
    }

    private static async Task<List<Candidate>> MusicBrainz(string artist, string album)
    {
        StringBuilder q = new();
        if (album.Length > 0) q.Append("releasegroup:\"").Append(album.Replace("\"", " ")).Append('"');
        if (album.Length > 0 && artist.Length > 0) q.Append(" AND ");
        if (artist.Length > 0) q.Append("artist:\"").Append(artist.Replace("\"", " ")).Append('"');
        JsonElement root = await GetJson("https://musicbrainz.org/ws/2/release-group/?fmt=json&limit=8&query=" + Uri.EscapeDataString(q.ToString()));
        List<Candidate> list = new();
        foreach (JsonElement r in root.Arr("release-groups"))
        {
            string id = S(r, "id");
            if (id.Length == 0) continue;
            List<string> names = new();
            foreach (JsonElement credit in r.Arr("artist-credit"))
            {
                string n = S(credit, "name");
                if (n.Length == 0 && credit.Obj("artist") is JsonElement a) n = S(a, "name");
                if (n.Length > 0) names.Add(n);
            }
            string type = S(r, "primary-type"), date = S(r, "first-release-date");
            string baseUrl = "https://coverartarchive.org/release-group/" + id + "/";
            list.Add(new Candidate("musicbrainz", S(r, "title") + (type.Length > 0 ? " [" + type + "]" : ""), string.Join(", ", names),
                date.Length >= 4 ? date[..4] : "", "1200x1200", baseUrl + "front-250",
                new[] { baseUrl + "front-1200", baseUrl + "front-500", baseUrl + "front" }));
        }
        return list;
    }
}
