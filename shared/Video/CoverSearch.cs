using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace HtpcVideo;

/// <summary>A picture offered when choosing a cover or a backdrop by hand.</summary>
public sealed record CoverResult(string Source, string Label, string ThumbUrl, string FullUrl);

/// <summary>
/// Searches pictures for "Choose a cover…", best sources first.
/// Music: Cover Art Archive (MusicBrainz, no key), Discogs (personal token), Fanart.tv (key), TheAudioDB, Deezer, iTunes.
/// Movies and shows: TMDB (key), Fanart.tv (key), TheTVDB (key), iTunes. Wikipedia for both.
/// AllMusic is not searched: it has no public API and refuses automated requests.
/// </summary>
public static class CoverSearch
{
    public static readonly Dictionary<string, string> SourceNames = new()
    {
        ["caa"] = "Cover Art Archive (MusicBrainz)", ["discogs"] = "Discogs", ["fanart"] = "Fanart.tv", ["audiodb"] = "TheAudioDB",
        ["deezer"] = "Deezer", ["itunes"] = "iTunes", ["tmdb"] = "TMDB", ["tvdb"] = "TheTVDB", ["imdb"] = "IMDb", ["wikipedia"] = "Wikipedia",
    };

    /// <summary>Which list of sources a video uses: music (music videos, live), dvd (discs) or movies.</summary>
    public static string Category(VideoItem item) =>
        !item.IsMusic ? "movies"
        : item.EffectiveKind == VideoKind.MusicDvd || item.Parts.Any(p => p.IsDisc) ? "dvd"
        : "music";

    /// <summary>The key a source needs, when it is missing (null: it can be used).</summary>
    public static string? MissingKey(VideoSettings s, string id) => id switch
    {
        "discogs" when s.DiscogsToken.Trim().Length == 0 => "Discogs token",
        "fanart" when s.FanartKey.Trim().Length == 0 => "Fanart.tv key",
        "tmdb" when s.TmdbKey.Trim().Length == 0 => "TMDB key",
        "tvdb" when s.TvdbKey.Trim().Length == 0 => "TheTVDB key",
        "audiodb" when s.AudioDbKey.Trim().Length == 0 => "TheAudioDB key",
        _ => null,
    };

    public static async Task<List<CoverResult>> SearchAsync(VideoLibrary library, VideoItem item, string query, bool wide, CancellationToken cancel = default)
    {
        VideoSettings s = library.Settings;
        string q = Uri.EscapeDataString(query);
        string? artist = item.Artist ?? item.Songs.FirstOrDefault()?.Artist;
        string category = Category(item);
        bool music = category != "movies";
        // in the user's order: the list shows the first sources first
        List<Task<List<CoverResult>>> searches = new();
        foreach (string id in s.Sources(category))
        {
            if (!s.SourceOn(category, id) || MissingKey(s, id) != null) continue;
            switch (id)
            {
                case "caa" when !wide: searches.Add(CoverArtArchive(query, cancel)); break;
                case "discogs" when !wide: searches.Add(Discogs(s.DiscogsToken.Trim(), query, category == "dvd", cancel)); break;
                case "fanart":
                    if (music && !string.IsNullOrWhiteSpace(artist)) searches.Add(FanartMusic(s.FanartKey.Trim(), artist!, wide, cancel));
                    else if (!music && item.TmdbId != null && !item.IsSeries) searches.Add(FanartMovie(s.FanartKey.Trim(), item.TmdbId, wide, cancel));
                    break;
                case "audiodb" when music && !string.IsNullOrWhiteSpace(artist): searches.Add(AudioDb(s.AudioDbKey.Trim(), artist!, cancel)); break;
                case "deezer" when !wide: searches.Add(Deezer(q, cancel)); break;
                case "itunes":
                    if (category == "music") searches.Add(ITunes($"https://itunes.apple.com/search?term={q}&media=musicVideo&limit=10", cancel));
                    if (music && !wide) searches.Add(ITunes($"https://itunes.apple.com/search?term={q}&entity=album&limit=10", cancel));
                    if (!music || category == "dvd") searches.Add(ITunes($"https://itunes.apple.com/search?term={q}&media=movie&limit=12", cancel));
                    break;
                case "tmdb": searches.Add(Tmdb(s.TmdbKey.Trim(), q, wide, cancel)); break;
                case "tvdb": searches.Add(Tvdb(s.TvdbKey.Trim(), s.TvdbPin.Trim(), query, cancel)); break;
                case "wikipedia": searches.Add(Wikipedia(query, cancel)); break;
                case "imdb" when !wide: searches.Add(ImdbCovers(query, cancel)); break;   // posters only
            }
        }

        List<CoverResult> all = new();
        foreach (Task<List<CoverResult>> t in searches)
        {
            try { all.AddRange(await t); }
            catch (OperationCanceledException) { throw; }
            catch { /* that site did not answer */ }
        }
        return all.GroupBy(r => r.FullUrl).Select(g => g.First()).Take(80).ToList();
    }

    // ================================================================ artists' pictures (the music library's artist photos and backgrounds)

    /// <summary>The sources of artists' pictures, in their default order.</summary>
    public static readonly string[] ArtistSources = { "audiodb", "deezer", "apple", "fanart", "discogs", "wikipedia", "kpopwiki", "jpopwiki", "generasia" };

    public static readonly Dictionary<string, string> ArtistSourceNames = new()
    {
        ["audiodb"] = "TheAudioDB", ["deezer"] = "Deezer", ["apple"] = "Apple Music / iTunes", ["fanart"] = "Fanart.tv", ["discogs"] = "Discogs",
        ["wikipedia"] = "Wikipedia", ["kpopwiki"] = "Kpop Wiki (Fandom)", ["jpopwiki"] = "J-Pop Wiki (Fandom)", ["generasia"] = "generasia (J-pop, K-pop)",
    };

    /// <summary>
    /// Photos (or, wide, backgrounds) of an artist from the sources in the given order, the ones switched on. Fanart.tv and
    /// Discogs need their key / token (left out without it); TheAudioDB works with its public key.
    /// </summary>
    public static async Task<List<CoverResult>> ArtistPicturesAsync(string artist, bool wide, IEnumerable<string> order, Func<string, bool> on,
        string audioDbKey, string fanartKey, string discogsToken, CancellationToken cancel = default)
    {
        List<Task<List<CoverResult>>> searches = new();
        foreach (string id in order.Where(on))
        {
            switch (id)
            {
                case "audiodb": searches.Add(AudioDbArtist(audioDbKey.Trim().Length > 0 ? audioDbKey.Trim() : "123", artist, wide, cancel)); break;
                case "deezer": searches.Add(DeezerArtist(artist, cancel)); break;   // square photos: as backgrounds they are cropped
                case "apple": searches.Add(AppleArtist(artist, wide, cancel)); break;
                case "kpopwiki": searches.Add(WikiImages("https://kpop.fandom.com/api.php", "Kpop Wiki", artist, 8, cancel)); break;
                case "jpopwiki": searches.Add(WikiImages("https://jpop.fandom.com/api.php", "J-Pop Wiki", artist, 8, cancel)); break;
                case "generasia": searches.Add(WikiImages("https://www.generasia.com/w/api.php", "generasia", artist, 8, cancel)); break;
                case "fanart" when fanartKey.Trim().Length > 0: searches.Add(FanartMusic(fanartKey.Trim(), artist, wide, cancel, artistOnly: true)); break;
                // square photos as well, cropped when they are used as a background: the same sources either way
                case "discogs" when discogsToken.Trim().Length > 0: searches.Add(DiscogsArtist(discogsToken.Trim(), artist, cancel)); break;
                case "wikipedia":
                    searches.Add(Wikipedia(artist, cancel));
                    // the pictures on the artist's page, in the artist's own language too (ja / ko / zh)
                    string lang = NameParser.ScriptLanguage(artist) ?? "en";
                    searches.Add(WikiImages($"https://{lang}.wikipedia.org/w/api.php", "Wikipedia", artist, 6, cancel));
                    break;
            }
        }
        List<CoverResult> all = new();
        foreach (Task<List<CoverResult>> t in searches)
        {
            try { all.AddRange(await t); }
            catch (OperationCanceledException) { throw; }
            catch { /* that site did not answer */ }
        }
        return all.GroupBy(r => r.FullUrl).Select(g => g.First()).Take(40).ToList();
    }

    private static async Task<List<CoverResult>> AudioDbArtist(string key, string artist, bool wide, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://www.theaudiodb.com/api/v1/json/{Uri.EscapeDataString(key)}/search.php?s={Uri.EscapeDataString(artist)}", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("artists", out JsonElement artists) || artists.ValueKind != JsonValueKind.Array) return list;
        // the wide ones first for a background, then the photos (cropped), so the source has something either way
        string[] fields = wide
            ? new[] { "strArtistFanart", "strArtistFanart2", "strArtistFanart3", "strArtistFanart4", "strArtistWideThumb", "strArtistThumb", "strArtistCutout" }
            : new[] { "strArtistThumb", "strArtistCutout", "strArtistClearart" };
        foreach (JsonElement a in artists.EnumerateArray().Take(1))
            foreach (string field in fields)
                if (MetadataService.Str(a, field) is string url && url.StartsWith("http"))
                    list.Add(new CoverResult("TheAudioDB", MetadataService.Str(a, "strArtist") ?? artist, url + "/preview", url));
        return list;
    }

    /// <summary>Apple Music (through the iTunes search): the artist's page, and its picture (any size, by its address).</summary>
    private static async Task<List<CoverResult>> AppleArtist(string artist, bool wide, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://itunes.apple.com/search?term={Uri.EscapeDataString(artist)}&entity=musicArtist&limit=3", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("results", out JsonElement results)) return list;
        foreach (JsonElement r in results.EnumerateArray())
        {
            string? link = MetadataService.Str(r, "artistLinkUrl");
            if (link == null) continue;
            int q = link.IndexOf('?');
            if (q > 0) link = link[..q];
            byte[]? page = await MetadataService.GetBytesAsync(link, cancel);
            if (page == null) continue;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(System.Text.Encoding.UTF8.GetString(page),
                "<meta\\s+property=\"og:image\"\\s+content=\"([^\"]+)\"");
            if (!m.Success) continue;
            string url = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            int slash = url.LastIndexOf('/');
            if (slash < 0 || !url.Contains("mzstatic")) continue;
            string root = url[..slash];
            list.Add(new CoverResult("Apple Music", MetadataService.Str(r, "artistName") ?? artist, root + "/400x400bb.jpg", root + (wide ? "/2400x1350cw.jpg" : "/1500x1500bb.jpg")));
        }
        return list;
    }

    /// <summary>
    /// A MediaWiki site (Wikipedia, Fandom's Kpop and J-Pop wikis, generasia): the artist's page, then the pictures on it
    /// (photos only: no logos, icons, flags or drawings), with a small version of each.
    /// </summary>
    private static async Task<List<CoverResult>> WikiImages(string api, string source, string artist, int max, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? search = await MetadataService.GetJsonAsync($"{api}?action=query&format=json&list=search&srlimit=2&srsearch={Uri.EscapeDataString(artist)}", cancel);
        if (search == null || !search.RootElement.TryGetProperty("query", out JsonElement q) || !q.TryGetProperty("search", out JsonElement hits)) return list;
        foreach (JsonElement hit in hits.EnumerateArray().Take(1))
        {
            string? title = MetadataService.Str(hit, "title");
            if (title == null) continue;
            using JsonDocument? images = await MetadataService.GetJsonAsync(
                $"{api}?action=query&format=json&generator=images&gimlimit=40&titles={Uri.EscapeDataString(title)}&prop=imageinfo&iiprop=url|size|mime&iiurlwidth=420", cancel);
            if (images == null || !images.RootElement.TryGetProperty("query", out JsonElement iq) || !iq.TryGetProperty("pages", out JsonElement pages)) continue;
            foreach (JsonProperty page in pages.EnumerateObject())
            {
                string name = MetadataService.Str(page.Value, "title") ?? "";
                if (System.Text.RegularExpressions.Regex.IsMatch(name, "(?i)logo|icon|flag|signature|symbol|\\.svg|\\.gif|commons-|wiki|placeholder")) continue;
                if (!page.Value.TryGetProperty("imageinfo", out JsonElement info) || info.ValueKind != JsonValueKind.Array || info.GetArrayLength() == 0) continue;
                JsonElement ii = info[0];
                string? url = MetadataService.Str(ii, "url"), thumb = MetadataService.Str(ii, "thumburl");
                string mime = MetadataService.Str(ii, "mime") ?? "";
                int w = ii.TryGetProperty("width", out JsonElement we) && we.TryGetInt32(out int wv) ? wv : 0;
                int h = ii.TryGetProperty("height", out JsonElement he) && he.TryGetInt32(out int hv) ? hv : 0;
                if (url == null || !(mime is "image/jpeg" or "image/png" or "image/webp") || w < 300 || h < 300) continue;
                list.Add(new CoverResult(source, title, thumb ?? url, url));
                if (list.Count >= max) return list;
            }
        }
        return list;
    }

    private static async Task<List<CoverResult>> DeezerArtist(string artist, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://api.deezer.com/search/artist?q={Uri.EscapeDataString(artist)}&limit=6", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out JsonElement data)) return list;
        foreach (JsonElement r in data.EnumerateArray())
        {
            string? big = MetadataService.Str(r, "picture_xl"), small = MetadataService.Str(r, "picture_big");
            if (big == null || big.Contains("/images/artist//")) continue;   // no real photo
            list.Add(new CoverResult("Deezer", MetadataService.Str(r, "name") ?? artist, small ?? big, big));
        }
        return list;
    }

    private static async Task<List<CoverResult>> DiscogsArtist(string token, string artist, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync(
            $"https://api.discogs.com/database/search?type=artist&q={Uri.EscapeDataString(artist)}&per_page=8&token={Uri.EscapeDataString(token)}", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("results", out JsonElement results)) return list;
        foreach (JsonElement r in results.EnumerateArray())
        {
            string? full = MetadataService.Str(r, "cover_image"), thumb = MetadataService.Str(r, "thumb");
            if (full == null || full.Contains("spacer.gif")) continue;
            list.Add(new CoverResult("Discogs", MetadataService.Str(r, "title") ?? artist, thumb ?? full, full));
        }
        return list;
    }

    // ================================================================ music

    /// <summary>MusicBrainz release groups (albums, DVDs, singles) → their front covers on the Cover Art Archive.</summary>
    private static async Task<List<CoverResult>> CoverArtArchive(string query, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync(
            $"https://musicbrainz.org/ws/2/release-group/?query={Uri.EscapeDataString(query)}&fmt=json&limit=12", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("release-groups", out JsonElement groups)) return list;
        List<(string Id, string Label)> found = new();
        foreach (JsonElement g in groups.EnumerateArray())
        {
            string? id = MetadataService.Str(g, "id");
            if (id == null) continue;
            string who = g.TryGetProperty("artist-credit", out JsonElement credit) && credit.ValueKind == JsonValueKind.Array && credit.GetArrayLength() > 0
                ? MetadataService.Str(credit[0], "name") ?? "" : "";
            found.Add((id, (who.Length > 0 ? who + " – " : "") + (MetadataService.Str(g, "title") ?? "")));
        }
        // only the ones that really have a cover (the archive answers 404 for the others)
        var checks = found.Select(async f =>
        {
            using JsonDocument? art = await MetadataService.GetJsonAsync($"https://coverartarchive.org/release-group/{f.Id}", cancel);
            if (art == null || !art.RootElement.TryGetProperty("images", out JsonElement images)) return (CoverResult?)null;
            foreach (JsonElement img in images.EnumerateArray())
            {
                if (!(img.TryGetProperty("front", out JsonElement front) && front.ValueKind == JsonValueKind.True)) continue;
                string? full = MetadataService.Str(img, "image");
                string? thumb = img.TryGetProperty("thumbnails", out JsonElement th) ? MetadataService.Str(th, "500") ?? MetadataService.Str(th, "large") : null;
                if (full != null) return new CoverResult("Cover Art Archive", f.Label, thumb ?? full, full);
            }
            return null;
        }).ToList();
        foreach (var c in checks)
        {
            try
            {
                if (await c is CoverResult r) list.Add(r);
            }
            catch (OperationCanceledException) { throw; }
            catch { /* ignore */ }
        }
        return list;
    }

    /// <summary>Discogs releases and masters (needs a personal access token).</summary>
    private static async Task<List<CoverResult>> Discogs(string token, string query, bool dvd, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        AuthenticationHeaderValue auth = new("Discogs", "token=" + token);
        foreach (string type in dvd ? new[] { "release", "master" } : new[] { "master", "release" })
        {
            string format = dvd && type == "release" ? "&format=DVD" : "";
            using JsonDocument? doc = await MetadataService.SendJsonAsync(HttpMethod.Get,
                $"https://api.discogs.com/database/search?q={Uri.EscapeDataString(query)}&type={type}{format}&per_page=12", cancel, auth, null);
            if (doc == null || !doc.RootElement.TryGetProperty("results", out JsonElement results)) continue;
            foreach (JsonElement r in results.EnumerateArray())
            {
                string? full = MetadataService.Str(r, "cover_image"), thumb = MetadataService.Str(r, "thumb");
                if (full == null || full.Contains("spacer.gif")) continue;
                list.Add(new CoverResult("Discogs", MetadataService.Str(r, "title") ?? query, string.IsNullOrEmpty(thumb) ? full : thumb, full));
            }
        }
        return list;
    }

    /// <summary>The artist on MusicBrainz → Fanart.tv album covers, CD art and artist pictures.</summary>
    private static async Task<List<CoverResult>> FanartMusic(string key, string artist, bool wide, CancellationToken cancel, bool artistOnly = false)
    {
        List<CoverResult> list = new();
        string? mbid = await ArtistMbidAsync(artist, cancel);
        if (mbid == null) return list;
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://webservice.fanart.tv/v3/music/{mbid}?api_key={Uri.EscapeDataString(key)}", cancel);
        if (doc == null) return list;
        JsonElement root = doc.RootElement;
        void Add(JsonElement array, string label)
        {
            foreach (JsonElement p in array.EnumerateArray())
                if (MetadataService.Str(p, "url") is string url)
                    list.Add(new CoverResult("Fanart.tv", label, url.Replace("/fanart/", "/preview/"), url));
        }
        if (wide)
        {
            if (root.TryGetProperty("artistbackground", out JsonElement bg)) Add(bg, artist);
            if (root.TryGetProperty("musicbanner", out JsonElement banner)) Add(banner, artist);
        }
        else
        {
            if (!artistOnly && root.TryGetProperty("albums", out JsonElement albums) && albums.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty album in albums.EnumerateObject())
                {
                    if (album.Value.TryGetProperty("albumcover", out JsonElement covers)) Add(covers, artist);
                    if (album.Value.TryGetProperty("cdart", out JsonElement cds)) Add(cds, artist + " (CD)");
                }
            if (root.TryGetProperty("artistthumb", out JsonElement thumbs)) Add(thumbs, artist);
        }
        return list;
    }

    private static async Task<string?> ArtistMbidAsync(string artist, CancellationToken cancel)
    {
        using JsonDocument? doc = await MetadataService.GetJsonAsync(
            $"https://musicbrainz.org/ws/2/artist/?query={Uri.EscapeDataString("artist:\"" + artist + "\"")}&fmt=json&limit=1", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("artists", out JsonElement artists) || artists.GetArrayLength() == 0) return null;
        return MetadataService.Str(artists[0], "id");
    }

    private static async Task<List<CoverResult>> Deezer(string q, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://api.deezer.com/search/album?q={q}&limit=12", cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out JsonElement data)) return list;
        foreach (JsonElement r in data.EnumerateArray())
        {
            string? big = MetadataService.Str(r, "cover_xl"), small = MetadataService.Str(r, "cover_medium");
            if (big == null) continue;
            string who = r.TryGetProperty("artist", out JsonElement a) ? MetadataService.Str(a, "name") ?? "" : "";
            list.Add(new CoverResult("Deezer", (who.Length > 0 ? who + " – " : "") + (MetadataService.Str(r, "title") ?? ""), small ?? big, big));
        }
        return list;
    }

    private static async Task<List<CoverResult>> AudioDb(string key, string artist, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        string api = $"https://www.theaudiodb.com/api/v1/json/{Uri.EscapeDataString(key)}/";
        using (JsonDocument? doc = await MetadataService.GetJsonAsync(api + "search.php?s=" + Uri.EscapeDataString(artist), cancel))
        {
            if (doc != null && doc.RootElement.TryGetProperty("artists", out JsonElement artists) && artists.ValueKind == JsonValueKind.Array)
                foreach (JsonElement a in artists.EnumerateArray().Take(1))
                    foreach (string field in new[] { "strArtistThumb", "strArtistFanart", "strArtistFanart2", "strArtistFanart3", "strArtistWideThumb", "strArtistCutout" })
                        if (MetadataService.Str(a, field) is string url && url.StartsWith("http"))
                            list.Add(new CoverResult("TheAudioDB", artist, url + "/preview", url));
        }
        using (JsonDocument? doc = await MetadataService.GetJsonAsync(api + "searchalbum.php?s=" + Uri.EscapeDataString(artist), cancel))
        {
            if (doc != null && doc.RootElement.TryGetProperty("album", out JsonElement albums) && albums.ValueKind == JsonValueKind.Array)
                foreach (JsonElement a in albums.EnumerateArray().Take(20))
                    if (MetadataService.Str(a, "strAlbumThumb") is string url && url.StartsWith("http"))
                        list.Add(new CoverResult("TheAudioDB", artist + " – " + (MetadataService.Str(a, "strAlbum") ?? ""), url + "/preview", url));
        }
        return list;
    }

    private static async Task<List<CoverResult>> ITunes(string url, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync(url, cancel);
        if (doc == null || !doc.RootElement.TryGetProperty("results", out JsonElement results)) return list;
        foreach (JsonElement r in results.EnumerateArray())
        {
            string? art = MetadataService.Str(r, "artworkUrl100");
            if (art == null) continue;
            string name = MetadataService.Str(r, "trackName") ?? MetadataService.Str(r, "collectionName") ?? "";
            string who = MetadataService.Str(r, "artistName") ?? "";
            list.Add(new CoverResult("iTunes", (who.Length > 0 ? who + " – " : "") + name, art.Replace("100x100bb", "300x300bb"), art.Replace("100x100bb", "1000x1000bb")));
        }
        return list;
    }

    // ================================================================ movies and shows

    private static async Task<List<CoverResult>> ImdbCovers(string query, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        foreach (Imdb.Hit h in await Imdb.SearchAsync(query, cancel))
            if (h.Image != null)
                list.Add(new CoverResult("IMDb", h.Title + (h.Year != null ? $" ({h.Year})" : ""), Imdb.Sized(h.Image, 300), Imdb.Sized(h.Image, 1000)));
        return list;
    }

    private static async Task<List<CoverResult>> Tmdb(string key, string q, bool wide, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        bool bearer = key.Length > 60 && key.Contains('.');
        string url = $"https://api.themoviedb.org/3/search/multi?query={q}&include_adult=false" + (bearer ? "" : "&api_key=" + key);
        using JsonDocument? doc = await MetadataService.GetJsonAsync(url, cancel, bearer ? key : null);
        if (doc == null || !doc.RootElement.TryGetProperty("results", out JsonElement results)) return list;
        foreach (JsonElement r in results.EnumerateArray().Take(12))
        {
            string? path = MetadataService.Str(r, wide ? "backdrop_path" : "poster_path");
            if (path == null) continue;
            string name = MetadataService.Str(r, "title") ?? MetadataService.Str(r, "name") ?? "";
            list.Add(new CoverResult("TMDB", name, "https://image.tmdb.org/t/p/w342" + path, "https://image.tmdb.org/t/p/" + (wide ? "w1280" : "w780") + path));
        }
        return list;
    }

    private static async Task<List<CoverResult>> FanartMovie(string key, string tmdbId, bool wide, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://webservice.fanart.tv/v3/movies/{tmdbId}?api_key={Uri.EscapeDataString(key)}", cancel);
        if (doc == null) return list;
        foreach (string field in wide ? new[] { "moviebackground", "moviethumb" } : new[] { "movieposter", "moviedisc" })
            if (doc.RootElement.TryGetProperty(field, out JsonElement arr))
                foreach (JsonElement p in arr.EnumerateArray())
                    if (MetadataService.Str(p, "url") is string url)
                        list.Add(new CoverResult("Fanart.tv", MetadataService.Str(doc.RootElement, "name") ?? "", url.Replace("/fanart/", "/preview/"), url));
        return list;
    }

    private static string? tvdbToken;

    /// <summary>TheTVDB v4: log in with the key (and PIN for user-supported keys), then search.</summary>
    private static async Task<List<CoverResult>> Tvdb(string key, string pin, string query, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        if (tvdbToken == null)
        {
            string body = JsonSerializer.Serialize(pin.Length > 0 ? new Dictionary<string, string> { ["apikey"] = key, ["pin"] = pin } : new Dictionary<string, string> { ["apikey"] = key });
            using JsonDocument? login = await MetadataService.SendJsonAsync(HttpMethod.Post, "https://api4.thetvdb.com/v4/login", cancel, null, body);
            if (login != null && login.RootElement.TryGetProperty("data", out JsonElement d)) tvdbToken = MetadataService.Str(d, "token");
            if (tvdbToken == null) return list;
        }
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://api4.thetvdb.com/v4/search?query={Uri.EscapeDataString(query)}&limit=12", cancel, tvdbToken);
        if (doc == null)
        {
            tvdbToken = null;   // expired: log in again next time
            return list;
        }
        if (!doc.RootElement.TryGetProperty("data", out JsonElement data)) return list;
        foreach (JsonElement r in data.EnumerateArray())
        {
            string? full = MetadataService.Str(r, "image_url");
            if (full == null) continue;
            list.Add(new CoverResult("TheTVDB", MetadataService.Str(r, "name") ?? query, MetadataService.Str(r, "thumbnail") ?? full, full));
        }
        return list;
    }

    private static async Task<List<CoverResult>> Wikipedia(string query, CancellationToken cancel)
    {
        List<CoverResult> list = new();
        using JsonDocument? doc = await MetadataService.GetJsonAsync($"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(query.Replace(' ', '_'))}", cancel);
        if (doc == null) return list;
        JsonElement m = doc.RootElement;
        string? full = m.TryGetProperty("originalimage", out JsonElement oi) ? MetadataService.Str(oi, "source") : null;
        string? thumb = m.TryGetProperty("thumbnail", out JsonElement th) ? MetadataService.Str(th, "source") : null;
        if (full != null || thumb != null) list.Add(new CoverResult("Wikipedia", MetadataService.Str(m, "title") ?? query, thumb ?? full!, full ?? thumb!));
        return list;
    }
}
