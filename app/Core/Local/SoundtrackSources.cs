using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtpcVideo;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// The sites a soundtrack's title is looked up on, and where its pictures come from, grouped by kind and in the order the user
/// chose (Settings › Tags and files › Soundtrack sources).
///   Games: IGDB, SteamGridDB, LaunchBox Games Database (its downloaded database), ScreenScraper, RAWG, Steam, GameTDB.
///   Movies and shows (Media Center's sources): TMDB, TheTVDB, Fanart.tv, OMDb, TVmaze, iTunes, IMDb.
///   Anime: AniList, MyAnimeList (Jikan), TheTVDB, TMDB, Fanart.tv.
///   Wikipedia for all. IGN is not used: it has no public API.
/// </summary>
public static partial class SoundtrackInfoLookup
{
    public static readonly Dictionary<string, string[]> DefaultSources = new()
    {
        ["games"] = new[] { "steamgriddb", "igdb", "launchbox", "screenscraper", "rawg", "steam", "gametdb", "wikipedia" },
        ["movies"] = new[] { "tmdb", "fanart", "tvdb", "omdb", "itunes", "imdb", "wikipedia" },
        ["shows"] = new[] { "tmdb", "tvdb", "fanart", "tvmaze", "omdb", "itunes", "imdb", "wikipedia" },
        ["anime"] = new[] { "anilist", "mal", "tvdb", "tmdb", "fanart", "wikipedia" },
        // a franchise: its own pages first (IGDB's franchises, TMDB's collections), then every game, movie, show and anime site by its name
        ["franchises"] = new[] { "igdb", "tmdb", "steamgriddb", "launchbox", "screenscraper", "rawg", "steam", "gametdb", "fanart", "tvdb", "omdb", "tvmaze", "anilist", "mal", "itunes", "imdb", "wikipedia" },
    };

    public static readonly string[] SourceGroups = { "games", "movies", "shows", "anime", "franchises" };

    public static readonly Dictionary<string, string> SourceNames = new()
    {
        ["igdb"] = "IGDB", ["steamgriddb"] = "SteamGridDB", ["launchbox"] = "LaunchBox", ["screenscraper"] = "ScreenScraper",
        ["rawg"] = "RAWG", ["steam"] = "Steam", ["gametdb"] = "GameTDB", ["wikipedia"] = "Wikipedia", ["tmdb"] = "TMDB",
        ["fanart"] = "Fanart.tv", ["tvdb"] = "TheTVDB", ["omdb"] = "OMDb", ["itunes"] = "iTunes", ["imdb"] = "IMDb",
        ["tvmaze"] = "TVmaze", ["anilist"] = "AniList", ["mal"] = "MyAnimeList",
    };

    /// <summary>
    /// A group's sources in the order chosen (the ones added in a new version at the end); without includeOff, the ones turned
    /// off ("games:rawg") are left out.
    /// </summary>
    public static string[] Ordered(string group, IReadOnlyDictionary<string, List<string>>? order, ICollection<string>? off, bool includeOff = false)
    {
        string[] all = DefaultSources.GetValueOrDefault(group) ?? Array.Empty<string>();
        List<string> list = order != null && order.TryGetValue(group, out List<string>? saved) ? saved.Where(all.Contains).Distinct().ToList() : new();
        list.AddRange(all.Where(id => !list.Contains(id)));
        return list.Where(id => includeOff || off == null || !off.Contains(group + ":" + id)).ToArray();
    }

    /// <summary>The sources that can tell what an album is for (the others only have pictures).</summary>
    private static bool Identifies(string source) => source is "igdb" or "rawg" or "screenscraper" or "launchbox" or "steam"
        or "tmdb" or "tvdb" or "omdb" or "tvmaze" or "anilist" or "mal";

    private static string SourceId(string name) =>
        SourceNames.FirstOrDefault(kv => kv.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key ?? name.ToLowerInvariant();

    private static string GroupOfHint(string hint) => hint switch { "movies" => "movies", "anime" => "anime", "shows" => "shows", _ => "games" };

    /// <summary>The group of a kind of title: Game → games, Movie → movies, TV → shows, Anime → anime ("" → games).</summary>
    public static string GroupOfKind(string kind) => kind switch { "Movie" => "movies", "TV" => "shows", "Anime" => "anime", _ => "games" };

    /// <summary>What a source still needs: "key" (a key or login not typed in), "download" (LaunchBox's database), or "".</summary>
    public static string Missing(string source, Options o) => source switch
    {
        "igdb" when o.IgdbId.Length == 0 || o.IgdbSecret.Length == 0 => "key",
        "steamgriddb" when o.SteamGridDb.Length == 0 => "key",
        "rawg" when o.Rawg.Length == 0 => "key",
        "screenscraper" when o.SsDevId.Length == 0 || o.SsDevPassword.Length == 0 => "key",
        "tmdb" when o.Tmdb.Length == 0 => "key",
        "tvdb" when o.Tvdb.Length == 0 => "key",
        "fanart" when o.Fanart.Length == 0 => "key",
        "omdb" when o.Omdb.Length == 0 => "key",
        "launchbox" when !LaunchBoxDb.Ready(o.DataDir) => "download",
        _ => "",
    };

    private static async Task<TitleInfo?> Identify(string source, string group, string query, double need, Options o, CancellationToken token) => source switch
    {
        "igdb" => await Igdb(query, need, o, token).ConfigureAwait(false),
        "rawg" => await Rawg(query, need, o, token).ConfigureAwait(false),
        "screenscraper" => (await ScreenScraper(query, need, o, token).ConfigureAwait(false)).Info,
        "launchbox" => LaunchBoxFind(query, need, o),
        "steam" => await Steam(query, need, token).ConfigureAwait(false),
        "tmdb" when group == "movies" => await Tmdb(query, need, o, token).ConfigureAwait(false),
        "tmdb" => await TmdbShow(query, need, o, token).ConfigureAwait(false) is { } show ? show with { Kind = group == "anime" ? "Anime" : "TV" } : null,
        "tvdb" => (await Tvdb(query, group == "movies" ? "movie" : "series", need, o, token).ConfigureAwait(false)).Info is { } t
            ? t with { Kind = group switch { "movies" => "Movie", "anime" => "Anime", _ => "TV" } } : null,
        "omdb" => await Omdb(query, group == "movies" ? "movie" : "series", need, o, token).ConfigureAwait(false),
        "tvmaze" => await TvMaze(query, need, token).ConfigureAwait(false),
        "anilist" => await AniList(query, need, token).ConfigureAwait(false),
        "mal" => (await Jikan(query, need, token).ConfigureAwait(false)).Info,
        _ => null,
    };

    // ================================================================ pictures: every source's candidates

    private static CoverResult Pic(string source, string label, string thumb, string full) => new(SourceNames.GetValueOrDefault(source, source), label, thumb, full);

    /// <summary>A source's pictures for a title: covers (tall) and wide ones (backgrounds, artworks, screenshots), best first.</summary>
    private static async Task<(List<CoverResult> Covers, List<CoverResult> Wides)> ArtFrom(string source, string title, string kind, Options o, CancellationToken token)
    {
        List<CoverResult> covers = new(), wides = new();
        const double need = 0.55;   // pictures to choose from: looser than the automatic lookup
        switch (source)
        {
            case "igdb":
            {
                string q = title.Replace("\"", "");
                JsonElement? list = await IgdbQuery("games", $"search \"{q}\"; fields name,first_release_date,cover.image_id,artworks.image_id,screenshots.image_id; limit 6;", o, token).ConfigureAwait(false);
                if (list is not JsonElement games || games.ValueKind != JsonValueKind.Array) break;
                foreach (JsonElement g in games.EnumerateArray().Where(g => Likeness(g.Str("name") ?? "", title) >= need).OrderByDescending(g => Likeness(g.Str("name") ?? "", title)).Take(3))
                {
                    string name = g.Str("name") ?? title;
                    string I(string size, string id) => $"https://images.igdb.com/igdb/image/upload/{size}/{id}.jpg";
                    if (g.Obj("cover")?.Str("image_id") is { Length: > 0 } c) covers.Add(Pic(source, name, I("t_cover_big", c), I("t_cover_big_2x", c)));
                    foreach (string a in g.Arr("artworks").Select(x => x.Str("image_id") ?? "").Where(x => x.Length > 0).Take(6))
                        wides.Add(Pic(source, name + " · artwork", I("t_screenshot_med", a), I("t_1080p", a)));
                    foreach (string a in g.Arr("screenshots").Select(x => x.Str("image_id") ?? "").Where(x => x.Length > 0).Take(4))
                        wides.Add(Pic(source, name + " · screenshot", I("t_screenshot_med", a), I("t_1080p", a)));
                }
                break;
            }
            case "steamgriddb":
            {
                if (await SteamGridId(title, o.SteamGridDb, token).ConfigureAwait(false) is not string id) break;
                JsonElement? grids = await Get($"https://www.steamgriddb.com/api/v2/grids/game/{id}?dimensions=600x900,342x482,660x930", token, o.SteamGridDb).ConfigureAwait(false);
                foreach (JsonElement g in grids?.Arr("data").Take(16) ?? Enumerable.Empty<JsonElement>())
                    if (g.Str("url") is { Length: > 0 } url) covers.Add(Pic(source, "grid", g.Str("thumb") ?? url, url));
                JsonElement? heroes = await Get($"https://www.steamgriddb.com/api/v2/heroes/game/{id}", token, o.SteamGridDb).ConfigureAwait(false);
                foreach (JsonElement h in heroes?.Arr("data").Take(12) ?? Enumerable.Empty<JsonElement>())
                    if (h.Str("url") is { Length: > 0 } url) wides.Add(Pic(source, "hero", h.Str("thumb") ?? url, url));
                break;
            }
            case "launchbox":
            {
                if (LaunchBoxDb.Search(o.DataDir, title, need, 3) is not { Count: > 0 } hits) break;
                foreach (LaunchBoxDb.Game g in hits)
                    foreach (LaunchBoxDb.Image image in LaunchBoxDb.Images(o.DataDir, g.Id))
                    {
                        string url = LaunchBoxDb.ImageUrl(image.File);
                        string label = $"{g.Name} · {image.Type}" + (image.Region.Length > 0 ? $" ({image.Region})" : "");
                        if (image.Type.StartsWith("Box - Front", StringComparison.OrdinalIgnoreCase) || image.Type == "Steam Poster") covers.Add(Pic(source, label, url, url));
                        else wides.Add(Pic(source, label, url, url));
                    }
                break;
            }
            case "screenscraper":
            {
                (_, List<CoverResult> c, List<CoverResult> w) = await ScreenScraper(title, need, o, token).ConfigureAwait(false);
                covers.AddRange(c);
                wides.AddRange(w);
                break;
            }
            case "rawg":
            {
                JsonElement? search = await Get($"https://api.rawg.io/api/games?key={Uri.EscapeDataString(o.Rawg)}&page_size=5&search={Uri.EscapeDataString(title)}", token).ConfigureAwait(false);
                foreach (JsonElement g in search?.Arr("results").Where(g => Likeness(g.Str("name") ?? "", title) >= need).Take(2) ?? Enumerable.Empty<JsonElement>())
                {
                    string name = g.Str("name") ?? title;
                    if (g.Str("background_image") is { Length: > 0 } bg) wides.Add(Pic(source, name, RawgThumb(bg), bg));
                    foreach (string shot in g.Arr("short_screenshots").Select(x => x.Str("image") ?? "").Where(x => x.Length > 0 && x != g.Str("background_image")).Take(6))
                        wides.Add(Pic(source, name + " · screenshot", RawgThumb(shot), shot));
                }
                break;
            }
            case "steam":
            {
                JsonElement? search = await Get("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(title), token).ConfigureAwait(false);
                foreach (JsonElement app in search?.Arr("items").Where(i => Likeness(i.Str("name") ?? "", title) >= need).Take(2) ?? Enumerable.Empty<JsonElement>())
                {
                    string id = app.Str("id") ?? "", name = app.Str("name") ?? title;
                    string Asset(string file) => $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/{file}";
                    covers.Add(Pic(source, name, Asset("library_600x900.jpg"), Asset("library_600x900_2x.jpg")));
                    wides.Add(Pic(source, name + " · hero", Asset("library_hero.jpg"), Asset("library_hero.jpg")));
                    JsonElement? details = await Get($"https://store.steampowered.com/api/appdetails?l=english&appids={id}", token).ConfigureAwait(false);
                    foreach (JsonElement shot in details?.Obj(id)?.Obj("data")?.Arr("screenshots").Take(6) ?? Enumerable.Empty<JsonElement>())
                        if (shot.Str("path_full") is { Length: > 0 } full) wides.Add(Pic(source, name + " · screenshot", shot.Str("path_thumbnail") ?? full, full));
                }
                break;
            }
            case "gametdb":
                foreach ((string platform, string id, string name) in await GameTdb.Search(o.DataDir, title, 0.8, 4, token).ConfigureAwait(false))
                    foreach (string url in GameTdb.CoverUrls(platform, id))
                        covers.Add(Pic(source, $"{name} ({GameTdb.PlatformName(platform)})", url, url));
                break;
            case "tmdb":
            {
                string type = kind == "Movie" ? "movie" : "tv";
                foreach (string id in await TmdbIds(title, type, need, o, token).ConfigureAwait(false))
                {
                    JsonElement? images = await Get(TmdbUrl($"{type}/{id}/images?include_image_language=en,null", o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
                    foreach (JsonElement p in images?.Arr("posters").Take(12) ?? Enumerable.Empty<JsonElement>())
                        if (p.Str("file_path") is { Length: > 0 } f) covers.Add(Pic(source, p.Str("iso_639_1") ?? "poster", "https://image.tmdb.org/t/p/w342" + f, "https://image.tmdb.org/t/p/w780" + f));
                    foreach (JsonElement b in images?.Arr("backdrops").Take(12) ?? Enumerable.Empty<JsonElement>())
                        if (b.Str("file_path") is { Length: > 0 } f) wides.Add(Pic(source, "backdrop", "https://image.tmdb.org/t/p/w300" + f, "https://image.tmdb.org/t/p/w1280" + f));
                }
                break;
            }
            case "tvdb":
            {
                (_, List<CoverResult> c, List<CoverResult> w) = await Tvdb(title, kind == "Movie" ? "movie" : "series", need, o, token, pictures: true).ConfigureAwait(false);
                covers.AddRange(c);
                wides.AddRange(w);
                break;
            }
            case "fanart":
            {
                string? path = null;
                if (kind == "Movie") path = (await TmdbIds(title, "movie", need, o, token).ConfigureAwait(false)).FirstOrDefault() is string tmdbId ? "movies/" + tmdbId : null;
                else if (await TvdbId(title, o, token).ConfigureAwait(false) is string tvdbId) path = "tv/" + tvdbId;
                if (path == null) break;
                JsonElement? art = await Get($"https://webservice.fanart.tv/v3/{path}?api_key={Uri.EscapeDataString(o.Fanart)}", token).ConfigureAwait(false);
                if (art is not JsonElement a) break;
                foreach (string field in new[] { "movieposter", "tvposter" })
                    foreach (JsonElement p in a.Arr(field).Take(12))
                        if (p.Str("url") is { Length: > 0 } url) covers.Add(Pic(source, "poster", FanartPreview(url), url));
                foreach (string field in new[] { "moviebackground", "showbackground" })
                    foreach (JsonElement b in a.Arr(field).Take(12))
                        if (b.Str("url") is { Length: > 0 } url) wides.Add(Pic(source, "background", FanartPreview(url), url));
                break;
            }
            case "omdb":
                if (await Omdb(title, kind == "Movie" ? "movie" : "series", need, o, token).ConfigureAwait(false) is { Cover.Length: > 0 } om)
                    covers.Add(Pic(source, om.Title, om.Cover, om.Cover));
                break;
            case "itunes":
            {
                string media = kind == "Movie" ? "media=movie" : "media=tvShow&entity=tvSeason";
                JsonElement? found = await Get($"https://itunes.apple.com/search?term={Uri.EscapeDataString(title)}&{media}&limit=10", token).ConfigureAwait(false);
                foreach (JsonElement r in found?.Arr("results") ?? Enumerable.Empty<JsonElement>())
                {
                    string name = r.Str("trackName") ?? r.Str("collectionName") ?? "";
                    if (Likeness(name, title) < need || r.Str("artworkUrl100") is not { Length: > 0 } art) continue;
                    covers.Add(Pic(source, name, art.Replace("100x100bb", "300x300bb"), art.Replace("100x100bb", "1000x1000bb")));
                }
                break;
            }
            case "imdb":
                foreach (Imdb.Hit h in (await Imdb.SearchAsync(title, token).ConfigureAwait(false)).Where(h => h.Image != null && Likeness(h.Title, title) >= need).Take(6))
                    covers.Add(Pic(source, h.Title + (h.Year != null ? $" ({h.Year})" : ""), Imdb.Sized(h.Image!, 300), Imdb.Sized(h.Image!, 1000)));
                break;
            case "tvmaze":
            {
                JsonElement? show = await Get("https://api.tvmaze.com/singlesearch/shows?q=" + Uri.EscapeDataString(title), token).ConfigureAwait(false);
                if (show is not JsonElement s || Likeness(s.Str("name") ?? "", title) < need) break;
                JsonElement? images = await Get($"https://api.tvmaze.com/shows/{s.Str("id")}/images", token).ConfigureAwait(false);
                if (images is not JsonElement list || list.ValueKind != JsonValueKind.Array) break;
                foreach (JsonElement i in list.EnumerateArray())
                {
                    JsonElement? res = i.Obj("resolutions");
                    string full = res?.Obj("original")?.Str("url") ?? "", thumb = res?.Obj("medium")?.Str("url") ?? full;
                    if (full.Length == 0) continue;
                    if (i.Str("type") == "poster") covers.Add(Pic(source, "poster", thumb, full));
                    else if (i.Str("type") == "background") wides.Add(Pic(source, "background", thumb, full));
                }
                break;
            }
            case "anilist":
                if (await AniList(title, need, token).ConfigureAwait(false) is { } ani)
                {
                    if (ani.Cover.Length > 0) covers.Add(Pic(source, ani.Title, ani.Cover, ani.Cover));
                    if (ani.Background.Length > 0) wides.Add(Pic(source, ani.Title + " · banner", ani.Background, ani.Background));
                }
                break;
            case "mal":
                covers.AddRange((await Jikan(title, need, token).ConfigureAwait(false)).Covers);
                break;
            case "wikipedia":
                if (await Wikipedia(title, kind, need, token).ConfigureAwait(false) is { Cover.Length: > 0 } wiki)
                    covers.Add(Pic(source, wiki.Title, wiki.Cover, wiki.Cover));
                break;
        }
        return (covers, wides);
    }

    /// <summary>
    /// Every picture of a title the sources of its kind have, in their order (the ones on, with their keys): for the gallery
    /// (album, title options › Pictures… › Choose a cover / a background).
    /// </summary>
    public static async Task<List<CoverResult>> SearchArtAsync(string title, string kind, bool wide, Options o, CancellationToken token = default)
    {
        string[] sources = o.Use(GroupOfKind(kind)).Where(s => Missing(s, o).Length == 0).ToArray();
        Task<(List<CoverResult> Covers, List<CoverResult> Wides)>[] tasks = sources.Select(s => ArtFrom(s, title, kind, o, token)).ToArray();
        List<CoverResult> all = new();
        foreach (var t in tasks)
        {
            try { (List<CoverResult> c, List<CoverResult> w) = await t.ConfigureAwait(false); all.AddRange(wide ? w : c); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { CrashLog.Mark("art search: " + ex.Message); }
        }
        return all.GroupBy(r => r.FullUrl).Select(g => g.First()).Take(90).ToList();
    }

    /// <summary>A franchise's pictures from its sources (IGDB's games of the franchise, TMDB's collection, SteamGridDB, Wikipedia).</summary>
    public static async Task<List<CoverResult>> SearchFranchiseArtAsync(string name, bool wide, Options o, CancellationToken token = default)
    {
        List<CoverResult> all = new();
        foreach (string source in o.Use("franchises").Where(s => Missing(s, o).Length == 0))
        {
            try
            {
                (List<CoverResult> c, List<CoverResult> w) = await FranchiseArtFrom(source, name, o, token).ConfigureAwait(false);
                all.AddRange(wide ? w : c);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { CrashLog.Mark("franchise art search: " + ex.Message); }
        }
        return all.GroupBy(r => r.FullUrl).Select(g => g.First()).Take(90).ToList();
    }

    private static async Task<(List<CoverResult> Covers, List<CoverResult> Wides)> FranchiseArtFrom(string source, string name, Options o, CancellationToken token)
    {
        List<CoverResult> covers = new(), wides = new();
        switch (source)
        {
            case "igdb":
            {
                string q = name.Replace("\"", "");
                foreach (string endpoint in new[] { "franchises", "collections" })
                {
                    JsonElement? list = await IgdbQuery(endpoint, $"fields name,games.name,games.total_rating_count,games.cover.image_id,games.artworks.image_id; where name ~ *\"{q}\"*; limit 10;", o, token).ConfigureAwait(false);
                    if (list is not JsonElement found || found.ValueKind != JsonValueKind.Array) continue;
                    JsonElement hit = found.EnumerateArray().OrderByDescending(f => Likeness(f.Str("name") ?? "", name)).FirstOrDefault();
                    if (hit.ValueKind != JsonValueKind.Object || Likeness(hit.Str("name") ?? "", name) < 0.6) continue;
                    foreach (JsonElement g in hit.Arr("games").OrderByDescending(g => g.Num("total_rating_count")).Take(12))
                    {
                        string game = g.Str("name") ?? "";
                        if (g.Obj("cover")?.Str("image_id") is { Length: > 0 } c)
                            covers.Add(Pic(source, game, $"https://images.igdb.com/igdb/image/upload/t_cover_big/{c}.jpg", $"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/{c}.jpg"));
                        foreach (string a in g.Arr("artworks").Select(x => x.Str("image_id") ?? "").Where(x => x.Length > 0).Take(3))
                            wides.Add(Pic(source, game + " · artwork", $"https://images.igdb.com/igdb/image/upload/t_screenshot_med/{a}.jpg", $"https://images.igdb.com/igdb/image/upload/t_1080p/{a}.jpg"));
                    }
                    break;
                }
                break;
            }
            case "tmdb":
            {
                JsonElement? search = await Get(TmdbUrl("search/collection?query=" + Uri.EscapeDataString(name), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
                static string Bare(string n) => Regex.Replace(n, @"\s+(Collection|Coleção|Colección)$", "");
                JsonElement best = search?.Arr("results").OrderByDescending(r => Likeness(Bare(r.Str("name") ?? ""), name)).FirstOrDefault() ?? default;
                if (best.ValueKind != JsonValueKind.Object || Likeness(Bare(best.Str("name") ?? ""), name) < 0.6) break;
                JsonElement? images = await Get(TmdbUrl($"collection/{best.Str("id")}/images?include_image_language=en,null", o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
                foreach (JsonElement p in images?.Arr("posters").Take(12) ?? Enumerable.Empty<JsonElement>())
                    if (p.Str("file_path") is { Length: > 0 } f) covers.Add(Pic(source, "poster", "https://image.tmdb.org/t/p/w342" + f, "https://image.tmdb.org/t/p/w780" + f));
                foreach (JsonElement b in images?.Arr("backdrops").Take(12) ?? Enumerable.Empty<JsonElement>())
                    if (b.Str("file_path") is { Length: > 0 } f) wides.Add(Pic(source, "backdrop", "https://image.tmdb.org/t/p/w300" + f, "https://image.tmdb.org/t/p/w1280" + f));
                break;
            }
            case "steamgriddb":
                (covers, wides) = await ArtFrom("steamgriddb", name, "Game", o, token).ConfigureAwait(false);
                break;
            case "wikipedia":
                if (await FranchiseWiki(name, o with { Covers = false }, token).ConfigureAwait(false) is { Background.Length: > 0 } wiki)
                    covers.Add(Pic(source, name, wiki.Background, wiki.Background));
                break;
            default:
                // the other sites have no franchises: the franchise's name is looked up as a title there (its first game, movie or show)
                (covers, wides) = await ArtFrom(source, name, KindForSource(source), o, token).ConfigureAwait(false);
                break;
        }
        return (covers, wides);
    }

    /// <summary>What a site is about, for looking a franchise up there as a title.</summary>
    private static string KindForSource(string source) => source switch
    {
        "fanart" or "omdb" or "itunes" or "imdb" => "Movie",
        "tvdb" or "tvmaze" => "TV",
        "anilist" or "mal" => "Anime",
        _ => "Game",
    };

    /// <summary>
    /// A title's cover and background from one source (Pictures… › From …), saved. Problem: "key", "download" (LaunchBox's
    /// database not downloaded yet), "none" (nothing found by that name), or "".
    /// </summary>
    public static async Task<(string Cover, string Background, string Problem)> TitleArt(string title, string kind, string source, Options o, CancellationToken token)
    {
        if (Missing(source, o) is { Length: > 0 } missing) return ("", "", missing);
        (List<CoverResult> covers, List<CoverResult> wides) = await ArtFrom(source, title, kind, o, token).ConfigureAwait(false);
        string cover = await SaveFirst(covers.Select(c => c.FullUrl), "title-" + source + "-" + title, o.ArtDir, token).ConfigureAwait(false);
        string background = await SaveFirst(wides.Select(c => c.FullUrl), "title-bg-" + source + "-" + title, o.ArtDir, token).ConfigureAwait(false);
        return (cover, background, cover.Length == 0 && background.Length == 0 ? "none" : "");
    }

    /// <summary>A franchise's picture and background from one source, saved.</summary>
    public static async Task<(string Cover, string Background, string Problem)> FranchiseArt(string name, string source, Options o, CancellationToken token)
    {
        if (Missing(source, o) is { Length: > 0 } missing) return ("", "", missing);
        (List<CoverResult> covers, List<CoverResult> wides) = await FranchiseArtFrom(source, name, o, token).ConfigureAwait(false);
        string cover = await SaveFirst(covers.Select(c => c.FullUrl), "franchise-" + source + "-" + name, o.ArtDir, token).ConfigureAwait(false);
        string background = await SaveFirst(wides.Select(c => c.FullUrl), "franchise-bg-" + source + "-" + name, o.ArtDir, token).ConfigureAwait(false);
        return (cover, background, cover.Length == 0 && background.Length == 0 ? "none" : "");
    }

    // ================================================================ the sources themselves

    private static string RawgThumb(string url) =>
        url.Replace("/media/games/", "/media/resize/640/-/games/").Replace("/media/screenshots/", "/media/resize/640/-/screenshots/");

    private static string FanartPreview(string url) => url.Replace("/fanart/", "/preview/");

    private static async Task<string?> SteamGridId(string title, string key, CancellationToken token)
    {
        JsonElement? search = await Get("https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(title), token, key).ConfigureAwait(false);
        return search?.Arr("data").FirstOrDefault(g => Likeness(g.Str("name") ?? "", title) >= 0.8).Str("id");
    }

    // ---- games: RAWG (free key; rawg.io/apidocs) — names, years, developers, descriptions, wide pictures
    private static async Task<TitleInfo?> Rawg(string query, double need, Options o, CancellationToken token)
    {
        try
        {
            JsonElement? search = await Get($"https://api.rawg.io/api/games?key={Uri.EscapeDataString(o.Rawg)}&page_size=6&search={Uri.EscapeDataString(query)}", token).ConfigureAwait(false);
            JsonElement best = search?.Arr("results").OrderByDescending(g => Likeness(g.Str("name") ?? "", query)).FirstOrDefault() ?? default;
            if (best.ValueKind != JsonValueKind.Object || Likeness(best.Str("name") ?? "", query) < need) return null;
            JsonElement? details = await Get($"https://api.rawg.io/api/games/{best.Str("id")}?key={Uri.EscapeDataString(o.Rawg)}", token).ConfigureAwait(false);
            string studio = details?.Arr("developers").Select(d => d.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            return new TitleInfo(best.Str("name") ?? query, "Game", Year(best.Str("released")), "", details?.Str("description_raw") ?? "", "", "RAWG", studio,
                best.Str("background_image") ?? "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("rawg: " + ex.Message); return null; }
    }

    // ---- games: ScreenScraper (developer ID and password, and optionally your account) — retro and console games
    private static async Task<(TitleInfo? Info, List<CoverResult> Covers, List<CoverResult> Wides)> ScreenScraper(string query, double need, Options o, CancellationToken token)
    {
        List<CoverResult> covers = new(), wides = new();
        try
        {
            string E(string v) => Uri.EscapeDataString(v);
            string url = $"https://api.screenscraper.fr/api2/jeuRecherche.php?devid={E(o.SsDevId)}&devpassword={E(o.SsDevPassword)}&softname=HtpcPlayer&output=json"
                + (o.SsUser.Length > 0 ? $"&ssid={E(o.SsUser)}&sspassword={E(o.SsPassword)}" : "") + "&recherche=" + E(query);
            JsonElement? doc = await Get(url, token).ConfigureAwait(false);
            IEnumerable<JsonElement> games = doc?.Obj("response")?.Arr("jeux") ?? Enumerable.Empty<JsonElement>();
            static IEnumerable<string> Names(JsonElement g) => g.Arr("noms").Select(n => n.Str("text") ?? "").Where(n => n.Length > 0);
            double Score(JsonElement g) => Names(g).Select(n => Likeness(n, query)).DefaultIfEmpty(0).Max();
            JsonElement best = games.Where(g => g.ValueKind == JsonValueKind.Object).OrderByDescending(Score).FirstOrDefault();
            if (best.ValueKind != JsonValueKind.Object || Score(best) < need) return (null, covers, wides);
            string name = Names(best).OrderByDescending(n => Likeness(n, query)).First();
            // the world, American or European picture first
            static int RegionRank(string? r) => r switch { "wor" => 0, "us" => 1, "eu" => 2, "ss" => 3, "uk" => 4, "jp" => 6, _ => 5 };
            List<JsonElement> medias = best.Arr("medias").OrderBy(m => RegionRank(m.Str("region"))).ToList();
            foreach (JsonElement m in medias)
            {
                string type = m.Str("type") ?? "", link = m.Str("url") ?? "";
                if (link.Length == 0) continue;
                string label = name + " · " + type + (m.Str("region") is { Length: > 0 } r ? $" ({r})" : "");
                CoverResult pic = Pic("screenscraper", label, link + "&maxwidth=400", link);
                if (type is "box-2D" or "box-3D") covers.Add(pic);
                else if (type is "fanart" or "ss" or "sstitle") wides.Add(pic);
            }
            string year = best.Arr("dates").Select(d => Year(d.Str("text"))).FirstOrDefault(y => y.Length > 0) ?? "";
            string about = best.Arr("synopsis").OrderBy(s => s.Str("langue") == "en" ? 0 : 1).Select(s => s.Str("text") ?? "").FirstOrDefault(t => t.Length > 0) ?? "";
            TitleInfo info = new(name, "Game", year, "", about, covers.FirstOrDefault()?.FullUrl ?? "", "ScreenScraper",
                best.Obj("developpeur")?.Str("text") ?? "", wides.FirstOrDefault(w => w.Label.Contains("fanart"))?.FullUrl ?? "");
            return (info, covers, wides);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("screenscraper: " + ex.Message); return (null, covers, wides); }
    }

    // ---- games: the LaunchBox Games Database (downloaded once; Settings › Soundtrack sources)
    private static TitleInfo? LaunchBoxFind(string query, double need, Options o)
    {
        if (LaunchBoxDb.Search(o.DataDir, query, need, 1) is not { Count: > 0 } hits) return null;
        LaunchBoxDb.Game g = hits[0];
        List<LaunchBoxDb.Image> images = LaunchBoxDb.Images(o.DataDir, g.Id);
        string cover = images.FirstOrDefault(i => i.Type.StartsWith("Box - Front", StringComparison.OrdinalIgnoreCase))?.File ?? "";
        string background = images.FirstOrDefault(i => i.Type == "Fanart - Background")?.File ?? "";
        return new TitleInfo(g.Name, "Game", g.Year, "", "", cover.Length > 0 ? LaunchBoxDb.ImageUrl(cover) : "", "LaunchBox", g.Developer,
            background.Length > 0 ? LaunchBoxDb.ImageUrl(background) : "");
    }

    // ---- movies and shows: TheTVDB (key, and a PIN for user-supported keys; Media Center's source)
    private static string tvdbToken = "";

    private static async Task<string?> TvdbToken(Options o, CancellationToken token)
    {
        if (tvdbToken.Length > 0) return tvdbToken;
        string body = JsonSerializer.Serialize(o.TvdbPin.Length > 0 ? new { apikey = o.Tvdb, pin = o.TvdbPin } : (object)new { apikey = o.Tvdb });
        using JsonDocument? login = await MetadataService.SendJsonAsync(HttpMethod.Post, "https://api4.thetvdb.com/v4/login", token, null, body).ConfigureAwait(false);
        tvdbToken = login?.RootElement.Obj("data")?.Str("token") ?? "";
        return tvdbToken.Length > 0 ? tvdbToken : null;
    }

    private static async Task<JsonElement?> TvdbGet(string path, Options o, CancellationToken token)
    {
        if (await TvdbToken(o, token).ConfigureAwait(false) is not string bearer) return null;
        JsonElement? doc = await Get("https://api4.thetvdb.com/v4/" + path, token, bearer).ConfigureAwait(false);
        if (doc == null) tvdbToken = "";   // expired, or refused: log in again next time
        return doc;
    }

    private static async Task<string?> TvdbId(string title, Options o, CancellationToken token)
    {
        if (o.Tvdb.Length == 0) return null;
        JsonElement? search = await TvdbGet("search?type=series&limit=8&query=" + Uri.EscapeDataString(title), o, token).ConfigureAwait(false);
        JsonElement best = search?.Arr("data").OrderByDescending(r => Likeness(r.Str("name") ?? "", title)).FirstOrDefault() ?? default;
        return best.ValueKind == JsonValueKind.Object && Likeness(best.Str("name") ?? "", title) >= 0.6 ? best.Str("tvdb_id") : null;
    }

    private static async Task<(TitleInfo? Info, List<CoverResult> Covers, List<CoverResult> Wides)> Tvdb(string query, string type, double need, Options o, CancellationToken token, bool pictures = false)
    {
        List<CoverResult> covers = new(), wides = new();
        try
        {
            JsonElement? search = await TvdbGet($"search?type={type}&limit=8&query=" + Uri.EscapeDataString(query), o, token).ConfigureAwait(false);
            JsonElement best = search?.Arr("data").OrderByDescending(r => Likeness(r.Str("name") ?? "", query)).FirstOrDefault() ?? default;
            if (best.ValueKind != JsonValueKind.Object || Likeness(best.Str("name") ?? "", query) < need) return (null, covers, wides);
            string id = best.Str("tvdb_id") ?? "", name = best.Str("name") ?? query;
            string about = best.Obj("overviews")?.Str("eng") ?? best.Str("overview") ?? "";
            if (pictures && id.Length > 0)
            {
                JsonElement? art = await TvdbGet(type == "movie" ? $"movies/{id}/extended" : $"series/{id}/artworks", o, token).ConfigureAwait(false);
                // tall ones are posters, wide ones backgrounds (banners, much wider, are left out)
                foreach (JsonElement a in art?.Obj("data")?.Arr("artworks") ?? Enumerable.Empty<JsonElement>())
                {
                    string image = a.Str("image") ?? "";
                    double w = a.Num("width"), h = a.Num("height");
                    if (image.Length == 0 || w <= 0 || h <= 0) continue;
                    CoverResult pic = Pic("tvdb", name, a.Str("thumbnail") is { Length: > 0 } t ? t : image, image);
                    if (h > w * 1.2) covers.Add(pic);
                    else if (w / h is >= 1.5 and < 3 && w >= 1000) wides.Add(pic);
                }
            }
            TitleInfo info = new(name, type == "movie" ? "Movie" : "TV", best.Str("year") ?? "", "", about, best.Str("image_url") ?? "", "TheTVDB", best.Str("network") ?? "");
            return (info, covers.Take(16).ToList(), wides.Take(16).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("tvdb: " + ex.Message); return (null, covers, wides); }
    }

    // ---- movies and shows: OMDb (key; Media Center's source) — the IMDb poster
    private static async Task<TitleInfo?> Omdb(string query, string type, double need, Options o, CancellationToken token)
    {
        try
        {
            JsonElement? m = await Get($"https://www.omdbapi.com/?apikey={Uri.EscapeDataString(o.Omdb)}&type={type}&t={Uri.EscapeDataString(query)}", token).ConfigureAwait(false);
            if (m is not JsonElement r || r.Str("Response") != "True" || Likeness(r.Str("Title") ?? "", query) < need) return null;
            static string Na(string? v) => v is null or "N/A" ? "" : v;
            return new TitleInfo(r.Str("Title") ?? query, type == "movie" ? "Movie" : "TV", Year(r.Str("Year")), "", Na(r.Str("Plot")), Na(r.Str("Poster")), "OMDb", Na(r.Str("Production")));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("omdb: " + ex.Message); return null; }
    }

    // ---- anime: MyAnimeList, through Jikan (no key; Media Center's source)
    private static async Task<(TitleInfo? Info, List<CoverResult> Covers)> Jikan(string query, double need, CancellationToken token)
    {
        List<CoverResult> covers = new();
        try
        {
            JsonElement? found = await Get("https://api.jikan.moe/v4/anime?limit=6&q=" + Uri.EscapeDataString(query), token).ConfigureAwait(false);
            double Score(JsonElement a) => new[] { a.Str("title_english"), a.Str("title") }.Where(n => !string.IsNullOrEmpty(n)).Select(n => Likeness(n!, query)).DefaultIfEmpty(0).Max();
            List<JsonElement> hits = found?.Arr("data").Where(a => Score(a) >= need).OrderByDescending(Score).ToList() ?? new();
            foreach (JsonElement a in hits.Take(4))
            {
                JsonElement? jpg = a.Obj("images")?.Obj("jpg");
                if (jpg?.Str("large_image_url") is { Length: > 0 } large)
                    covers.Add(Pic("mal", a.Str("title_english") ?? a.Str("title") ?? "", jpg?.Str("image_url") ?? large, large));
            }
            if (hits.Count == 0) return (null, covers);
            JsonElement best = hits[0];
            string studio = best.Arr("studios").Select(s => s.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            string year = best.Num("year") is double y && y > 0 ? ((int)y).ToString(CultureInfo.InvariantCulture) : Year(best.Obj("aired")?.Str("from"));
            TitleInfo info = new(best.Str("title_english") ?? best.Str("title") ?? query, best.Str("type") == "Movie" ? "Movie" : "Anime", year, "",
                best.Str("synopsis") ?? "", covers.FirstOrDefault()?.FullUrl ?? "", "MyAnimeList", studio);
            return (info, covers);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("jikan: " + ex.Message); return (null, covers); }
    }

    /// <summary>TMDB's ids for a movie or a show by its name (the closest first).</summary>
    private static async Task<List<string>> TmdbIds(string title, string type, double need, Options o, CancellationToken token)
    {
        if (o.Tmdb.Length == 0) return new();
        string field = type == "movie" ? "title" : "name";
        JsonElement? search = await Get(TmdbUrl($"search/{type}?query=" + Uri.EscapeDataString(title), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
        return search?.Arr("results").Where(r => Likeness(r.Str(field) ?? "", title) >= need).OrderByDescending(r => Likeness(r.Str(field) ?? "", title))
            .Take(2).Select(r => r.Str("id") ?? "").Where(id => id.Length > 0).ToList() ?? new();
    }
}
