using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtpcVideo;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// What a soundtrack is for, found online from its album's name: the game, movie, show or anime, its year, studio,
/// description, cover and franchise; and a franchise's own description, year and picture. The sources follow Playnite's
/// metadata extensions for games (IGDB, Steam, SteamGridDB) and Media Center's for movies and shows (TMDB, TVmaze,
/// AniList; the same web helpers, MetadataService), with Wikipedia and Wikidata (no key) filling what is missing,
/// above all the franchise. Sources that need a key are skipped without one.
/// </summary>
public static partial class SoundtrackInfoLookup
{
    /// <param name="Background">Wide art (IGDB artwork, Steam's or SteamGridDB's hero, TMDB backdrop, AniList banner), for the page's background.</param>
    /// <param name="FranchiseArt">Art of its franchise found with it (TMDB's collection poster), used for the franchise.</param>
    /// <param name="Edited">Changed by hand (it wins over the songs' tags).</param>
    public sealed record TitleInfo(string Title, string Kind, string Year, string Franchise, string Description, string Cover, string Source, string Studio,
        string Background = "", string FranchiseArt = "", bool Edited = false, bool NoFranchise = false);   // NoFranchise: "Not part of a franchise" (never given one)

    public sealed record FranchiseInfo(string Name, string Description, string Year, string Cover, string Source, string Background = "");

    /// <summary>The keys and choices (empty key: that source is skipped), and the sources of each group in the order chosen.</summary>
    public sealed record Options
    {
        public string IgdbId { get; init; } = "";
        public string IgdbSecret { get; init; } = "";
        public string SteamGridDb { get; init; } = "";
        public string Rawg { get; init; } = "";
        public string SsDevId { get; init; } = "";
        public string SsDevPassword { get; init; } = "";
        public string SsUser { get; init; } = "";
        public string SsPassword { get; init; } = "";
        public string Tmdb { get; init; } = "";
        public string Tvdb { get; init; } = "";
        public string TvdbPin { get; init; } = "";
        public string Fanart { get; init; } = "";
        public string Omdb { get; init; } = "";
        public bool Covers { get; init; } = true;
        public bool Descriptions { get; init; } = true;
        /// <summary>Where downloaded pictures go (soundtrack_art).</summary>
        public string ArtDir { get; init; } = "";
        /// <summary>Where the downloaded lists live (LaunchBox's database, GameTDB's titles).</summary>
        public string DataDir { get; init; } = "";
        /// <summary>Each group's sources ("games", "movies", "shows", "anime", "franchises"), in order; the ones turned off left out.</summary>
        public Dictionary<string, string[]> Order { get; init; } = new();

        public string[] Use(string group) => Order.TryGetValue(group, out string[]? own) ? own : DefaultSources.GetValueOrDefault(group) ?? Array.Empty<string>();
    }

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        HttpClient c = new() { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Lyra/" + LocalBridge.EngineVersion + " (+https://github.com/htpc-player)");
        return c;
    }

    // ================================================================ what an album is about

    private static readonly Regex SoundtrackWords = new(
        @"\s*[\(\[【〔]?\s*(original\s+)?((video\s+)?game|motion\s+picture|television|tv|anime|series|movie|film)?\s*(original\s+)?(sound\s*tracks?|score|o\.?s\.?t\.?|music|soundtrack\s+album|サウンドトラック|オリジナル・?サウンドトラック)(\s+(album|collection|vol(ume)?\.?\s*\d+|\d+))?\s*[\)\]】〕]?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>"Final Fantasy VII Original Soundtrack" → "Final Fantasy VII"; "Music from the Motion Picture Inception" → "Inception".</summary>
    public static string TitleFromAlbum(string album)
    {
        string t = album.Trim();
        t = Regex.Replace(t, @"^(music\s+from\s+(and\s+inspired\s+by\s+)?(the\s+)?((video\s+)?game|motion\s+picture|film|movie|series|tv\s+series)\s*[:\-–]?\s*)", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*[\(\[]\s*(disc|cd)\s*\d+\s*[\)\]]\s*$", "", RegexOptions.IgnoreCase);
        for (int i = 0; i < 3; i++)
        {
            string before = t;
            t = SoundtrackWords.Replace(t, "");
            t = Regex.Replace(t, @"\s*[\-–—:~]\s*$", "").Trim();
            if (t == before) break;
        }
        return t.Length >= 2 ? t : album.Trim();
    }

    /// <summary>What to look for first, from the soundtrack type, the genre and the album's name: games, movies, shows, anime, or "" (anything).</summary>
    public static string HintOf(string type, string genre, string album)
    {
        string t = (type + " " + genre + " " + album).ToLowerInvariant();
        if (Regex.IsMatch(t, @"\bgames?\b|\bvgm\b|video ?game|ゲーム")) return "games";
        if (Regex.IsMatch(t, @"anime|アニメ")) return "anime";
        if (Regex.IsMatch(t, @"\btv\b|television|series|drama")) return "shows";
        if (Regex.IsMatch(t, @"\bfilm\b|movie|motion picture|cinema|映画")) return "movies";
        return "";
    }

    /// <summary>A song looks like a soundtrack: its release type, genre, album name or soundtrack tags say so.</summary>
    public static bool LooksLikeSoundtrack(string releaseType, string genre, string album, bool hasSoundtrackTags)
    {
        if (hasSoundtrackTags) return true;
        if (releaseType.Contains("soundtrack", StringComparison.OrdinalIgnoreCase)) return true;
        if (Regex.IsMatch(genre, @"soundtrack|\bost\b|video ?game music|\bvgm\b|game music|anime|film score|score\b|サウンドトラック", RegexOptions.IgnoreCase)) return true;
        return Regex.IsMatch(album, @"\bo\.?s\.?t\.?\b|sound\s*track|original\s+(game\s+|motion\s+picture\s+)?score|music\s+from\s+the\s+(motion\s+picture|game|series|film)|サウンドトラック", RegexOptions.IgnoreCase);
    }

    // ================================================================ finding a title

    public static async Task<TitleInfo?> Find(string query, string hint, Options o, CancellationToken token)
    {
        if (query.Trim().Length < 2) return null;
        bool any = hint.Length == 0;
        double need = any ? 0.85 : 0.72;   // with nothing to go by, only close names count
        TitleInfo? found = null;

        // the sources that can tell what it is, in the order chosen for its kind (games, anime, shows, movies when unknown)
        string[] groups = any ? new[] { "games", "anime", "shows", "movies" } : new[] { GroupOfHint(hint) };
        foreach (string group in groups)
        {
            foreach (string source in o.Use(group).Where(Identifies))
            {
                if (Missing(source, o).Length > 0) continue;
                try { found = await Identify(source, group, query, need, o, token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark(source + ": " + ex.Message); }
                if (found != null) break;
            }
            if (found != null) break;
        }

        // Wikipedia and Wikidata: the franchise (and everything still missing)
        TitleInfo? wiki = await Wikipedia(query, found?.Kind ?? KindOfHint(hint), need, token).ConfigureAwait(false);
        if (found == null) found = wiki;
        else if (wiki != null && Likeness(wiki.Title, found.Title) >= 0.7)
            found = found with
            {
                Franchise = found.Franchise.Length > 0 ? found.Franchise : wiki.Franchise,
                Year = found.Year.Length > 0 ? found.Year : wiki.Year,
                Description = found.Description.Length > 0 ? found.Description : wiki.Description,
                Cover = found.Cover.Length > 0 ? found.Cover : wiki.Cover,
            };
        if (found == null) return null;
        // the pictures: a source placed before the one that found it gets the first say (SteamGridDB's covers, by default);
        // what is still missing comes from the next ones
        return await Finish(found, o, token).ConfigureAwait(false);
    }

    /// <summary>The cover and background addresses for what was found, best first, following the order of its kind's sources.</summary>
    private static async Task<(List<string> Covers, List<string> Wides)> PicturesInOrder(TitleInfo found, Options o, CancellationToken token)
    {
        List<string> covers = new(), wides = new();
        string own = SourceId(found.Source);
        bool reachedOwn = false;
        int extra = 0;
        foreach (string source in o.Use(GroupOfKind(found.Kind)))
        {
            if (source == own)
            {
                reachedOwn = true;
                if (found.Cover.StartsWith("http", StringComparison.OrdinalIgnoreCase)) covers.Add(found.Cover);
                if (found.Background.StartsWith("http", StringComparison.OrdinalIgnoreCase)) wides.Add(found.Background);
                if (covers.Count > 0 && wides.Count > 0) break;
                continue;
            }
            // after its own source, only to fill what is missing; never more than three other sites
            if (covers.Count > 0 && wides.Count > 0 || extra >= 3) break;
            if (Missing(source, o).Length > 0 || source == "wikipedia") continue;
            try
            {
                (List<HtpcVideo.CoverResult> c, List<HtpcVideo.CoverResult> w) = await ArtFrom(source, found.Title, found.Kind, o, token).ConfigureAwait(false);
                covers.AddRange(c.Take(3).Select(x => x.FullUrl));
                wides.AddRange(w.Take(3).Select(x => x.FullUrl));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark(source + " art: " + ex.Message); }
            extra++;
        }
        if (!reachedOwn)
        {
            if (found.Cover.StartsWith("http", StringComparison.OrdinalIgnoreCase)) covers.Add(found.Cover);
            if (found.Background.StartsWith("http", StringComparison.OrdinalIgnoreCase)) wides.Add(found.Background);
        }
        return (covers, wides);
    }

    private static string KindOfHint(string hint) => hint switch { "games" => "Game", "movies" => "Movie", "anime" => "Anime", "shows" => "TV", _ => "" };

    private static double Likeness(string a, string b) => MusicBrainzLookup.Likeness(a, b);

    private static string Year(string? date) => date != null && Regex.Match(date, @"\d{4}") is { Success: true } m ? m.Value : "";

    private static string Plain(string? html) =>
        string.IsNullOrWhiteSpace(html) ? "" : System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"<br\s*/?>", "\n"), "<[^>]+>", "")).Trim();

    private static async Task<JsonElement?> Get(string url, CancellationToken token, string? bearer = null)
    {
        using JsonDocument? doc = await MetadataService.GetJsonAsync(url, token, bearer).ConfigureAwait(false);
        return doc?.RootElement.Clone();
    }

    // ---- games: IGDB (Playnite's own provider; needs a Twitch client ID and secret)
    private static string igdbToken = "";
    private static DateTime igdbExpires = DateTime.MinValue;

    private static async Task<string?> IgdbToken(Options o, CancellationToken token)
    {
        if (igdbToken.Length > 0 && DateTime.UtcNow < igdbExpires) return igdbToken;
        using HttpResponseMessage r = await Http.PostAsync($"https://id.twitch.tv/oauth2/token?client_id={Uri.EscapeDataString(o.IgdbId)}&client_secret={Uri.EscapeDataString(o.IgdbSecret)}&grant_type=client_credentials", null, token).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) return null;
        using JsonDocument doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        igdbToken = doc.RootElement.Str("access_token") ?? "";
        igdbExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, doc.RootElement.Num("expires_in") - 300));
        return igdbToken.Length > 0 ? igdbToken : null;
    }

    private static async Task<JsonElement?> IgdbQuery(string endpoint, string body, Options o, CancellationToken token)
    {
        if (await IgdbToken(o, token).ConfigureAwait(false) is not string bearer) return null;
        using HttpRequestMessage request = new(HttpMethod.Post, "https://api.igdb.com/v4/" + endpoint) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
        request.Headers.Add("Client-ID", o.IgdbId);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        using HttpResponseMessage r = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) return null;
        using JsonDocument doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        return doc.RootElement.Clone();
    }

    private static async Task<TitleInfo?> Igdb(string query, double need, Options o, CancellationToken token)
    {
        if (o.IgdbId.Length == 0 || o.IgdbSecret.Length == 0) return null;
        try
        {
            string q = query.Replace("\"", "");
            JsonElement? list = await IgdbQuery("games", $"search \"{q}\"; fields name,first_release_date,summary,cover.image_id,artworks.image_id,screenshots.image_id,franchise.name,franchises.name,collection.name,collections.name,involved_companies.company.name,involved_companies.developer; limit 8;", o, token).ConfigureAwait(false);
            if (list is not JsonElement games || games.ValueKind != JsonValueKind.Array) return null;
            JsonElement best = games.EnumerateArray().OrderByDescending(g => Likeness(g.Str("name") ?? "", query)).FirstOrDefault();
            if (best.ValueKind != JsonValueKind.Object || Likeness(best.Str("name") ?? "", query) < need) return null;
            string Name(JsonElement? e) => e?.Str("name") ?? "";
            string franchise = Name(best.Obj("franchise"));
            if (franchise.Length == 0) franchise = best.Arr("franchises").Select(f => f.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            if (franchise.Length == 0) franchise = Name(best.Obj("collection"));
            if (franchise.Length == 0) franchise = best.Arr("collections").Select(f => f.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            long when = (long)best.Num("first_release_date");
            string year = when > 0 ? DateTimeOffset.FromUnixTimeSeconds(when).Year.ToString(CultureInfo.InvariantCulture) : "";
            string cover = best.Obj("cover")?.Str("image_id") is { Length: > 0 } id ? $"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/{id}.jpg" : "";
            string studio = best.Arr("involved_companies").Where(c => c.Bool("developer")).Select(c => c.Obj("company")?.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            string art = best.Arr("artworks").Concat(best.Arr("screenshots")).Select(a => a.Str("image_id") ?? "").FirstOrDefault(x => x.Length > 0) is { Length: > 0 } artId
                ? $"https://images.igdb.com/igdb/image/upload/t_1080p/{artId}.jpg" : "";
            return new TitleInfo(best.Str("name") ?? query, "Game", year, franchise, best.Str("summary") ?? "", cover, "IGDB", studio, art);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("igdb: " + ex.Message); return null; }
    }

    // ---- games: Steam's store (Playnite's Universal Steam Metadata; no key)
    private static async Task<TitleInfo?> Steam(string query, double need, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(query), token).ConfigureAwait(false);
            JsonElement best = search?.Arr("items").Where(i => (i.Str("type") ?? "app") == "app").OrderByDescending(i => Likeness(i.Str("name") ?? "", query)).FirstOrDefault() ?? default;
            if (best.ValueKind != JsonValueKind.Object || Likeness(best.Str("name") ?? "", query) < need) return null;
            string id = best.Str("id") ?? "";
            JsonElement? details = await Get($"https://store.steampowered.com/api/appdetails?l=english&appids={id}", token).ConfigureAwait(false);
            JsonElement data = details?.Obj(id)?.Obj("data") ?? default;
            string year = Year(data.Obj("release_date")?.Str("date"));
            string studio = data.Arr("developers").Select(d => d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "").FirstOrDefault(n => n.Length > 0) ?? "";
            // the vertical library cover (as on Steam's library), else the store header
            string cover = $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/library_600x900_2x.jpg";
            if (await MetadataService.GetBytesAsync(cover, token).ConfigureAwait(false) == null) cover = data.Str("header_image") ?? "";
            string hero = $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/library_hero.jpg";
            return new TitleInfo(data.Str("name") ?? best.Str("name") ?? query, "Game", year, "", Plain(data.Str("short_description")), cover, "Steam", studio, hero);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("steam: " + ex.Message); return null; }
    }

    // ---- game covers: SteamGridDB (needs a key)
    private static async Task<string?> SteamGridCover(string title, string key, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get("https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(title), token, key).ConfigureAwait(false);
            string? id = search?.Arr("data").FirstOrDefault(g => Likeness(g.Str("name") ?? "", title) >= 0.8).Str("id");
            if (string.IsNullOrEmpty(id)) return null;
            JsonElement? grids = await Get($"https://www.steamgriddb.com/api/v2/grids/game/{id}?dimensions=600x900", token, key).ConfigureAwait(false);
            return grids?.Arr("data").Select(g => g.Str("url") ?? "").FirstOrDefault(u => u.Length > 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("steamgriddb: " + ex.Message); return null; }
    }

    private static async Task<string?> SteamGridHero(string title, string key, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get("https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(title), token, key).ConfigureAwait(false);
            string? id = search?.Arr("data").FirstOrDefault(g => Likeness(g.Str("name") ?? "", title) >= 0.8).Str("id");
            if (string.IsNullOrEmpty(id)) return null;
            JsonElement? heroes = await Get($"https://www.steamgriddb.com/api/v2/heroes/game/{id}", token, key).ConfigureAwait(false);
            return heroes?.Arr("data").Select(g => g.Str("url") ?? "").FirstOrDefault(u => u.Length > 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("steamgriddb: " + ex.Message); return null; }
    }

    // ---- anime: AniList (Media Center's source; no key)
    private static async Task<TitleInfo?> AniList(string query, double need, CancellationToken token)
    {
        try
        {
            string body = JsonSerializer.Serialize(new
            {
                query = "query ($s: String) { Page(perPage: 6) { media(search: $s, type: ANIME, sort: SEARCH_MATCH) { title { romaji english native } startDate { year } description(asHtml: false) coverImage { extraLarge large } bannerImage format studios(isMain: true) { nodes { name } } } } }",
                variables = new { s = query },
            });
            using JsonDocument? doc = await MetadataService.SendJsonAsync(HttpMethod.Post, "https://graphql.anilist.co", token, null, body).ConfigureAwait(false);
            if (doc == null) return null;
            JsonElement root = doc.RootElement;
            IEnumerable<JsonElement> media = root.Obj("data")?.Obj("Page")?.Arr("media") ?? Enumerable.Empty<JsonElement>();
            double Score(JsonElement m) => new[] { m.Obj("title")?.Str("english"), m.Obj("title")?.Str("romaji"), m.Obj("title")?.Str("native") }
                .Where(n => !string.IsNullOrEmpty(n)).Select(n => Likeness(n!, query)).DefaultIfEmpty(0).Max();
            JsonElement best = media.OrderByDescending(Score).FirstOrDefault();
            if (best.ValueKind != JsonValueKind.Object || Score(best) < need) return null;
            string title = best.Obj("title")?.Str("english") ?? best.Obj("title")?.Str("romaji") ?? query;
            string year = best.Obj("startDate")?.Num("year") is double y && y > 0 ? ((int)y).ToString(CultureInfo.InvariantCulture) : "";
            string cover = best.Obj("coverImage")?.Str("extraLarge") ?? best.Obj("coverImage")?.Str("large") ?? "";
            string studio = best.Obj("studios")?.Arr("nodes").Select(n => n.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            string kind = best.Str("format") == "MOVIE" ? "Movie" : "Anime";
            return new TitleInfo(title, kind, year, "", Plain(best.Str("description")), cover, "AniList", studio, best.Str("bannerImage") ?? "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("anilist: " + ex.Message); return null; }
    }

    // ---- TV: TVmaze (Media Center's source; no key)
    private static async Task<TitleInfo?> TvMaze(string query, double need, CancellationToken token)
    {
        try
        {
            JsonElement? show = await Get("https://api.tvmaze.com/singlesearch/shows?q=" + Uri.EscapeDataString(query), token).ConfigureAwait(false);
            if (show is not JsonElement s || Likeness(s.Str("name") ?? "", query) < need) return null;
            string studio = s.Obj("network")?.Str("name") ?? s.Obj("webChannel")?.Str("name") ?? "";
            return new TitleInfo(s.Str("name") ?? query, "TV", Year(s.Str("premiered")), "", Plain(s.Str("summary")), s.Obj("image")?.Str("original") ?? "", "TVmaze", studio);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("tvmaze: " + ex.Message); return null; }
    }

    // ---- movies: TMDB (Media Center's source; needs its key) — its "collection" is the franchise
    private static async Task<TitleInfo?> Tmdb(string query, double need, Options o, CancellationToken token)
    {
        if (o.Tmdb.Length == 0) return null;
        try
        {
            bool bearer = o.Tmdb.Length > 60 && o.Tmdb.Contains('.');
            string Url(string path) => "https://api.themoviedb.org/3/" + path + (bearer ? "" : (path.Contains('?') ? "&" : "?") + "api_key=" + o.Tmdb);
            JsonElement? search = await Get(Url("search/movie?query=" + Uri.EscapeDataString(query)), token, bearer ? o.Tmdb : null).ConfigureAwait(false);
            JsonElement best = search?.Arr("results").Take(8).OrderByDescending(r => Likeness(r.Str("title") ?? "", query)).FirstOrDefault() ?? default;
            if (best.ValueKind != JsonValueKind.Object || Likeness(best.Str("title") ?? "", query) < need) return null;
            JsonElement? movie = await Get(Url("movie/" + best.Str("id")), token, bearer ? o.Tmdb : null).ConfigureAwait(false);
            string franchise = Regex.Replace(movie?.Obj("belongs_to_collection")?.Str("name") ?? "", @"\s+(Collection|Coleção|Colección)$", "");
            string studio = movie?.Arr("production_companies").Select(c => c.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            string cover = best.Str("poster_path") is { Length: > 0 } p ? "https://image.tmdb.org/t/p/w500" + p : "";
            string backdrop = best.Str("backdrop_path") is { Length: > 0 } b ? "https://image.tmdb.org/t/p/w1280" + b : "";
            string collectionArt = movie?.Obj("belongs_to_collection")?.Str("poster_path") is { Length: > 0 } cp ? "https://image.tmdb.org/t/p/w500" + cp : "";
            return new TitleInfo(best.Str("title") ?? query, "Movie", Year(best.Str("release_date")), franchise, best.Str("overview") ?? "", cover, "TMDB", studio, backdrop, collectionArt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("tmdb: " + ex.Message); return null; }
    }

    // ---- anything: Wikipedia (the article, its picture) and Wikidata (what it is, its year, its franchise or series)
    private static readonly Dictionary<string, string> KindOfItem = new()
    {
        ["Q7889"] = "Game", ["Q11424"] = "Movie", ["Q5398426"] = "TV", ["Q63952888"] = "Anime", ["Q1107"] = "Anime", ["Q20650540"] = "Anime",
        ["Q202866"] = "Movie", ["Q24862"] = "Movie", ["Q526877"] = "TV", ["Q21191270"] = "TV",
    };

    private static async Task<TitleInfo?> Wikipedia(string query, string kind, double need, CancellationToken token)
    {
        try
        {
            string suffix = kind switch { "Game" => " video game", "Movie" => " film", "Anime" => " anime", "TV" => " TV series", _ => "" };
            JsonElement? search = await Get("https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=4&srsearch=" + Uri.EscapeDataString(query + suffix), token).ConfigureAwait(false);
            string? page = search?.Obj("query")?.Arr("search").Select(r => r.Str("title") ?? "")
                .FirstOrDefault(t => Likeness(Regex.Replace(t, @"\s*\(.*\)$", ""), query) >= need);
            if (string.IsNullOrEmpty(page)) return null;
            JsonElement? summary = await Get("https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(page.Replace(' ', '_')), token).ConfigureAwait(false);
            if (summary is not JsonElement s) return null;
            string description = s.Str("extract") ?? "";
            string cover = s.Obj("originalimage")?.Str("source") ?? s.Obj("thumbnail")?.Str("source") ?? "";
            string found = kind, year = "", franchise = "";
            if (s.Str("wikibase_item") is { Length: > 0 } item && await Entity(item, token).ConfigureAwait(false) is JsonElement e)
            {
                JsonElement claims = e.Obj("claims") ?? default;
                foreach (string instance in ClaimItems(claims, "P31"))
                    if (KindOfItem.TryGetValue(instance, out string? k)) { found = k; break; }
                year = ClaimYear(claims, "P577");
                string? franchiseItem = ClaimItems(claims, "P8345").FirstOrDefault() ?? ClaimItems(claims, "P179").FirstOrDefault();
                if (franchiseItem != null && await Entity(franchiseItem, token).ConfigureAwait(false) is JsonElement f)
                    franchise = f.Obj("labels")?.Obj("en")?.Str("value") ?? "";
            }
            return new TitleInfo(Regex.Replace(page, @"\s*\(.*\)$", ""), found, year, franchise, description, cover, "Wikipedia", "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("wikipedia: " + ex.Message); return null; }
    }

    private static async Task<JsonElement?> Entity(string id, CancellationToken token)
    {
        JsonElement? root = await Get($"https://www.wikidata.org/wiki/Special:EntityData/{id}.json", token).ConfigureAwait(false);
        return root?.Obj("entities")?.Obj(id);
    }

    private static IEnumerable<string> ClaimItems(JsonElement claims, string property) =>
        claims.ValueKind != JsonValueKind.Object ? Enumerable.Empty<string>()
        : claims.Arr(property).Select(c => c.Obj("mainsnak")?.Obj("datavalue")?.Obj("value")?.Str("id") ?? "").Where(x => x.Length > 0);

    private static string ClaimYear(JsonElement claims, string property) =>
        claims.ValueKind != JsonValueKind.Object ? ""
        : claims.Arr(property).Select(c => Year(c.Obj("mainsnak")?.Obj("datavalue")?.Obj("value")?.Str("time"))).Where(y => y.Length > 0).DefaultIfEmpty("").Min() ?? "";

    // ================================================================ a franchise

    /// <summary>
    /// A franchise: its description and year from Wikipedia and Wikidata; its pictures from the proper sources first. Those are
    /// the art its title came with (TMDB's collection poster), then IGDB (the cover and artwork of its best-known game), then
    /// Wikipedia's picture.
    /// </summary>
    public static async Task<FranchiseInfo?> Franchise(string name, Options o, CancellationToken token, string knownArt = "")
    {
        if (name.Trim().Length < 2) return null;
        FranchiseInfo? wiki = await FranchiseWiki(name, o with { Covers = false }, token).ConfigureAwait(false);
        wiki ??= new FranchiseInfo(name, "", "", "", "");
        string wikiPicture = wiki.Background;   // FranchiseWiki without downloading: its picture's address
        wiki = wiki with { Background = "" };
        List<string> covers = new(), wides = new(), from = new();
        string year = wiki.Year;
        int extra = 0;
        foreach (string source in o.Use("franchises"))
        {
            if (covers.Count > 0 && wides.Count > 0) break;
            if (Missing(source, o).Length > 0) continue;
            int before = covers.Count + wides.Count;
            switch (source)
            {
                case "igdb":
                    (string c, string w, string y) = await IgdbFranchiseArt(name, o, token).ConfigureAwait(false);
                    if (c.Length > 0) covers.Add(c);
                    if (w.Length > 0) wides.Add(w);
                    if (year.Length == 0) year = y;
                    break;
                case "tmdb":
                    if (knownArt.Length > 0) covers.Add(knownArt);
                    (string tc, string tw) = await TmdbCollection(name, o, token).ConfigureAwait(false);
                    if (tc.Length > 0) covers.Add(tc);
                    if (tw.Length > 0) wides.Add(tw);
                    break;
                case "steamgriddb":
                    if (await SteamGridCover(name, o.SteamGridDb, token).ConfigureAwait(false) is string grid) covers.Add(grid);
                    if (await SteamGridHero(name, o.SteamGridDb, token).ConfigureAwait(false) is string hero) wides.Add(hero);
                    break;
                case "wikipedia":
                    if (wikiPicture.Length > 0) covers.Add(wikiPicture);
                    break;
                default:
                    // a game, movie or show site: the franchise's name as a title there (three such sites at most)
                    if (extra++ >= 3) break;
                    (List<HtpcVideo.CoverResult> fc, List<HtpcVideo.CoverResult> fw) = await FranchiseArtFrom(source, name, o, token).ConfigureAwait(false);
                    if (covers.Count == 0) covers.AddRange(fc.Take(2).Select(x => x.FullUrl));
                    if (wides.Count == 0) wides.AddRange(fw.Take(2).Select(x => x.FullUrl));
                    break;
            }
            if (covers.Count + wides.Count > before) from.Add(SourceNames.GetValueOrDefault(source, source));
        }
        string cover = "", background = "";
        if (o.Covers)
        {
            cover = await SaveFirst(covers, "franchise-" + name, o.ArtDir, token).ConfigureAwait(false);
            background = await SaveFirst(wides, "franchise-bg-" + name, o.ArtDir, token).ConfigureAwait(false);
        }
        IEnumerable<string> sources = new[] { wiki.Source }.Concat(from).Where(x => x.Length > 0).Distinct();
        return wiki with { Cover = cover, Background = background, Year = year, Source = string.Join(", ", sources) };
    }

    /// <summary>IGDB's franchise (or series): the cover and artwork of its best-known game, and its first year.</summary>
    private static async Task<(string Cover, string Background, string Year)> IgdbFranchiseArt(string name, Options o, CancellationToken token)
    {
        if (o.IgdbId.Length == 0 || o.IgdbSecret.Length == 0) return ("", "", "");
        try
        {
            string q = name.Replace("\"", "");
            foreach (string endpoint in new[] { "franchises", "collections" })
            {
                JsonElement? list = await IgdbQuery(endpoint, $"fields name,games.name,games.first_release_date,games.total_rating_count,games.cover.image_id,games.artworks.image_id; where name ~ *\"{q}\"*; limit 10;", o, token).ConfigureAwait(false);
                if (list is not JsonElement found || found.ValueKind != JsonValueKind.Array) continue;
                // the closest name ("Final Fantasy", not "Final Fantasy VII Remake Project")
                JsonElement hit = found.EnumerateArray().OrderByDescending(f => Likeness(f.Str("name") ?? "", name)).FirstOrDefault();
                if (hit.ValueKind != JsonValueKind.Object || Likeness(hit.Str("name") ?? "", name) < 0.6) continue;
                List<JsonElement> games = hit.Arr("games").OrderByDescending(g => g.Num("total_rating_count")).ToList();
                string coverId = games.Select(g => g.Obj("cover")?.Str("image_id") ?? "").FirstOrDefault(x => x.Length > 0) ?? "";
                string artId = games.SelectMany(g => g.Arr("artworks")).Select(a => a.Str("image_id") ?? "").FirstOrDefault(x => x.Length > 0) ?? "";
                long first = games.Select(g => (long)g.Num("first_release_date")).Where(t => t > 0).DefaultIfEmpty(0).Min();
                return (coverId.Length > 0 ? $"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/{coverId}.jpg" : "",
                        artId.Length > 0 ? $"https://images.igdb.com/igdb/image/upload/t_1080p/{artId}.jpg" : "",
                        first > 0 ? DateTimeOffset.FromUnixTimeSeconds(first).Year.ToString(CultureInfo.InvariantCulture) : "");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("igdb franchise: " + ex.Message); }
        return ("", "", "");
    }

    private static async Task<FranchiseInfo?> FranchiseWiki(string name, Options o, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get("https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=5&srsearch=" + Uri.EscapeDataString(name + " franchise"), token).ConfigureAwait(false);
            string? page = search?.Obj("query")?.Arr("search").Select(r => r.Str("title") ?? "")
                .FirstOrDefault(t => Likeness(Regex.Replace(t, @"\s*\(.*\)$", ""), name) >= 0.8);
            if (string.IsNullOrEmpty(page)) return new FranchiseInfo(name, "", "", "", "");
            JsonElement? summary = await Get("https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(page.Replace(' ', '_')), token).ConfigureAwait(false);
            string description = o.Descriptions ? summary?.Str("extract") ?? "" : "";
            string picture = summary?.Obj("originalimage")?.Str("source") ?? summary?.Obj("thumbnail")?.Str("source") ?? "";
            string year = "";
            if (summary?.Str("wikibase_item") is { Length: > 0 } item && await Entity(item, token).ConfigureAwait(false) is JsonElement e)
                year = ClaimYear(e.Obj("claims") ?? default, "P571");
            string cover = o.Covers && picture.Length > 0 ? await Save(picture, "franchise-" + name, o.ArtDir, token).ConfigureAwait(false) : "";
            // without downloading, Background carries the picture's address (only Pictures… › Wikipedia uses it)
            return new FranchiseInfo(name, description, year, cover, "Wikipedia", o.Covers ? "" : picture);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("franchise: " + ex.Message); return null; }
    }

    private static string TmdbUrl(string path, Options o) =>
        "https://api.themoviedb.org/3/" + path + (TmdbBearer(o) ? "" : (path.Contains('?') ? "&" : "?") + "api_key=" + o.Tmdb);

    private static bool TmdbBearer(Options o) => o.Tmdb.Length > 60 && o.Tmdb.Contains('.');

    /// <summary>A show (or anime series) on TMDB: its poster and backdrop.</summary>
    private static async Task<TitleInfo?> TmdbShow(string query, double need, Options o, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get(TmdbUrl("search/tv?query=" + Uri.EscapeDataString(query), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
            JsonElement best = search?.Arr("results").Take(8).OrderByDescending(r => Likeness(r.Str("name") ?? "", query)).FirstOrDefault() ?? default;
            if (best.ValueKind != JsonValueKind.Object || Likeness(best.Str("name") ?? "", query) < need) return null;
            string cover = best.Str("poster_path") is { Length: > 0 } p ? "https://image.tmdb.org/t/p/w500" + p : "";
            string backdrop = best.Str("backdrop_path") is { Length: > 0 } b ? "https://image.tmdb.org/t/p/w1280" + b : "";
            return new TitleInfo(best.Str("name") ?? query, "TV", Year(best.Str("first_air_date")), "", best.Str("overview") ?? "", cover, "TMDB", "", backdrop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("tmdb tv: " + ex.Message); return null; }
    }

    /// <summary>A movie collection on TMDB ("Star Wars Collection"): its poster and backdrop.</summary>
    private static async Task<(string Cover, string Background)> TmdbCollection(string name, Options o, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get(TmdbUrl("search/collection?query=" + Uri.EscapeDataString(name), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
            static string Bare(string n) => Regex.Replace(n, @"\s+(Collection|Coleção|Colección)$", "");
            JsonElement best = search?.Arr("results").Take(8).OrderByDescending(r => Likeness(Bare(r.Str("name") ?? ""), name)).FirstOrDefault() ?? default;
            if (best.ValueKind != JsonValueKind.Object || Likeness(Bare(best.Str("name") ?? ""), name) < 0.6) return ("", "");
            return (best.Str("poster_path") is { Length: > 0 } p ? "https://image.tmdb.org/t/p/w500" + p : "",
                    best.Str("backdrop_path") is { Length: > 0 } b ? "https://image.tmdb.org/t/p/w1280" + b : "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("tmdb collection: " + ex.Message); return ("", ""); }
    }

    /// <summary>The first of these pictures that downloads (a site's address can be gone), saved; "" when none does.</summary>
    private static async Task<string> SaveFirst(IEnumerable<string> urls, string name, string dir, CancellationToken token)
    {
        foreach (string url in urls.Where(u => u.StartsWith("http", StringComparison.OrdinalIgnoreCase)).Distinct().Take(4))
            if (await Save(url, name, dir, token).ConfigureAwait(false) is { Length: > 0 } file) return file;
        return "";
    }

    /// <summary>A picture chosen in the gallery, saved under the title's or franchise's name (its path; "" when it failed).</summary>
    public static Task<string> SavePicked(string url, string name, Options o, CancellationToken token) => Save(url, name, o.ArtDir, token);

    /// <summary>Saves a picture in the soundtracks' art folder (its path; "" when it could not be downloaded).</summary>
    private static async Task<string> Save(string url, string name, string dir, CancellationToken token)
    {
        byte[]? data = await MetadataService.GetBytesAsync(url, token).ConfigureAwait(false);
        if (data == null) return "";
        // kept as JPEG or PNG, whatever the site sent (WebP, AVIF...): the library's tiles are read by Windows' own decoder,
        // which can't read those (the gallery could, so a chosen picture used to show there and nowhere else)
        if (SafeDecoder.ForDisk(data) is not (byte[] bytes, string ext)) { CrashLog.Mark("art: not a picture (" + url + ")"); return ""; }
        try
        {
            Directory.CreateDirectory(dir);
            string safe = Regex.Replace(name.ToLowerInvariant(), @"[^\p{L}\p{N}]+", "-").Trim('-');
            if (safe.Length > 80) safe = safe[..80];
            string file = Path.Combine(dir, safe + ext);
            // the same name with another extension (an older pick) goes, so only the new one is found
            foreach (string other in new[] { ".jpg", ".jpeg", ".png", ".webp" }.Where(e => e != ext).Select(e => Path.Combine(dir, safe + e)))
                if (File.Exists(other)) { try { File.Delete(other); } catch { } }
            await File.WriteAllBytesAsync(file, bytes, token).ConfigureAwait(false);
            return file;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("art (" + name + "): " + ex.Message); return ""; }
    }
}
