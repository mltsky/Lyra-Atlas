using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// "Find the right game (movie, show, franchise)…": every site's results for a name, to choose from, like the Media Center's
/// "Fix the match". A result is only a name, a year and a line about it until it is chosen; then its details and pictures
/// are fetched (as when one is found by itself) and kept as chosen by hand.
/// </summary>
public static partial class SoundtrackInfoLookup
{
    /// <summary>A site's result: what is shown in the list, and how its full details are fetched once it is chosen.</summary>
    public sealed record Candidate(string Source, string Title, string Year, string Kind, string About, Func<CancellationToken, Task<TitleInfo?>> Resolve);

    /// <summary>A franchise result (Wikipedia's article, IGDB's franchise, TMDB's collection); its pictures are addresses until kept.</summary>
    public sealed record FranchiseCandidate(string Source, string Name, string Year, string About, Func<CancellationToken, Task<FranchiseInfo?>> Resolve);

    private const int PerSite = 6;

    // ================================================================ titles

    /// <summary>The results of every site of this kind (games, movies, shows, anime) that is set up, in the order chosen.</summary>
    public static async Task<List<Candidate>> TitleCandidates(string query, string group, Options o, CancellationToken token)
    {
        query = query.Trim();
        if (query.Length < 2) return new();
        string[] sources = o.Use(group).Where(s => Identifies(s) && Missing(s, o).Length == 0).ToArray();
        List<Task<List<Candidate>>> asks = sources.Select(s => SafeCandidates(s, group, query, o, token)).ToList();
        asks.Add(SafeCandidates("wikipedia", group, query, o, token));
        List<Candidate>[] all = await Task.WhenAll(asks).ConfigureAwait(false);
        // each site's own order (their best first), the sites in the order chosen; the same title and year once per site
        return all.SelectMany(list => list).DistinctBy(c => c.Source + "\u0001" + c.Title.ToLowerInvariant() + "\u0001" + c.Year).ToList();
    }

    private static async Task<List<Candidate>> SafeCandidates(string source, string group, string query, Options o, CancellationToken token)
    {
        try { return await CandidatesFrom(source, group, query, o, token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark(source + " (results): " + ex.Message); return new(); }
    }

    private static string KindOfGroup(string group) => group switch { "movies" => "Movie", "shows" => "TV", "anime" => "Anime", _ => "Game" };

    private static Candidate Ready(TitleInfo t) =>
        new(t.Source, t.Title, t.Year, t.Kind, Short(t.Description), _ => Task.FromResult<TitleInfo?>(t));

    private static string Short(string text)
    {
        text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return text.Length > 140 ? text[..140].TrimEnd() + "…" : text;
    }

    private static async Task<List<Candidate>> CandidatesFrom(string source, string group, string query, Options o, CancellationToken token)
    {
        List<Candidate> list = new();
        switch (source)
        {
            case "igdb":
                {
                    string q = query.Replace("\"", "");
                    JsonElement? found = await IgdbQuery("games", $"search \"{q}\"; fields name,first_release_date,summary,cover.image_id,artworks.image_id,screenshots.image_id,franchise.name,franchises.name,collection.name,collections.name,involved_companies.company.name,involved_companies.developer,platforms.abbreviation; limit 10;", o, token).ConfigureAwait(false);
                    if (found is JsonElement games && games.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement g in games.EnumerateArray().Take(PerSite + 2))
                            if (IgdbInfo(g, query) is TitleInfo t)
                            {
                                string platforms = string.Join(", ", g.Arr("platforms").Select(p => p.Str("abbreviation") ?? "").Where(p => p.Length > 0).Take(3));
                                list.Add(Ready(t) with { About = string.Join(" · ", new[] { platforms, Short(t.Description) }.Where(x => x.Length > 0)) });
                            }
                    break;
                }
            case "rawg":
                {
                    JsonElement? search = await Get($"https://api.rawg.io/api/games?key={Uri.EscapeDataString(o.Rawg)}&page_size={PerSite}&search={Uri.EscapeDataString(query)}", token).ConfigureAwait(false);
                    foreach (JsonElement g in search?.Arr("results") ?? Enumerable.Empty<JsonElement>())
                    {
                        string id = g.Str("id") ?? "", name = g.Str("name") ?? "", background = g.Str("background_image") ?? "";
                        string platforms = string.Join(", ", g.Arr("platforms").Select(p => p.Obj("platform")?.Str("name") ?? "").Where(p => p.Length > 0).Take(3));
                        list.Add(new Candidate("RAWG", name, Year(g.Str("released")), "Game", platforms, async t =>
                        {
                            JsonElement? details = await Get($"https://api.rawg.io/api/games/{id}?key={Uri.EscapeDataString(o.Rawg)}", t).ConfigureAwait(false);
                            string studio = details?.Arr("developers").Select(d => d.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
                            return new TitleInfo(name, "Game", Year(g.Str("released")), "", details?.Str("description_raw") ?? "", "", "RAWG", studio, background);
                        }));
                    }
                    break;
                }
            case "steam":
                {
                    JsonElement? search = await Get("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(query), token).ConfigureAwait(false);
                    foreach (JsonElement item in (search?.Arr("items") ?? Enumerable.Empty<JsonElement>()).Where(i => (i.Str("type") ?? "app") == "app").Take(PerSite))
                    {
                        string id = item.Str("id") ?? "", name = item.Str("name") ?? "";
                        list.Add(new Candidate("Steam", name, "", "Game", "", t => SteamApp(id, name, t)));
                    }
                    break;
                }
            case "launchbox":
                foreach (LaunchBoxDb.Game g in LaunchBoxDb.Search(o.DataDir, query, 0.35, PerSite) ?? new List<LaunchBoxDb.Game>())
                {
                    LaunchBoxDb.Game game = g;
                    list.Add(new Candidate("LaunchBox", g.Name, g.Year, "Game", string.Join(" · ", new[] { g.Platform, g.Developer }.Where(x => x.Length > 0)),
                        _ => Task.FromResult<TitleInfo?>(LaunchBoxInfo(game, o))));
                }
                break;
            case "tmdb" when group == "movies":
                {
                    JsonElement? search = await Get(TmdbUrl("search/movie?query=" + Uri.EscapeDataString(query), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
                    foreach (JsonElement r in (search?.Arr("results") ?? Enumerable.Empty<JsonElement>()).Take(PerSite))
                    {
                        string id = r.Str("id") ?? "";
                        list.Add(new Candidate("TMDB", r.Str("title") ?? "", Year(r.Str("release_date")), "Movie", Short(r.Str("overview") ?? ""), t => TmdbMovie(id, o, t)));
                    }
                    break;
                }
            case "tmdb":
                {
                    JsonElement? search = await Get(TmdbUrl("search/tv?query=" + Uri.EscapeDataString(query), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
                    foreach (JsonElement r in (search?.Arr("results") ?? Enumerable.Empty<JsonElement>()).Take(PerSite))
                    {
                        string cover = r.Str("poster_path") is { Length: > 0 } p ? "https://image.tmdb.org/t/p/w500" + p : "";
                        string backdrop = r.Str("backdrop_path") is { Length: > 0 } b ? "https://image.tmdb.org/t/p/w1280" + b : "";
                        list.Add(Ready(new TitleInfo(r.Str("name") ?? "", group == "anime" ? "Anime" : "TV", Year(r.Str("first_air_date")), "", r.Str("overview") ?? "", cover, "TMDB", "", backdrop)));
                    }
                    break;
                }
            case "tvmaze":
                {
                    JsonElement? search = await Get("https://api.tvmaze.com/search/shows?q=" + Uri.EscapeDataString(query), token).ConfigureAwait(false);
                    if (search is JsonElement results && results.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement hit in results.EnumerateArray().Take(PerSite))
                        {
                            if (hit.Obj("show") is not JsonElement s) continue;
                            string studio = s.Obj("network")?.Str("name") ?? s.Obj("webChannel")?.Str("name") ?? "";
                            list.Add(Ready(new TitleInfo(s.Str("name") ?? "", "TV", Year(s.Str("premiered")), "", Plain(s.Str("summary")), s.Obj("image")?.Str("original") ?? "", "TVmaze", studio)));
                        }
                    break;
                }
            case "anilist":
                {
                    string body = JsonSerializer.Serialize(new
                    {
                        query = "query ($s: String) { Page(perPage: 8) { media(search: $s, type: ANIME, sort: SEARCH_MATCH) { title { romaji english native } startDate { year } description(asHtml: false) coverImage { extraLarge large } bannerImage format studios(isMain: true) { nodes { name } } } } }",
                        variables = new { s = query },
                    });
                    using JsonDocument? doc = await HtpcVideo.MetadataService.SendJsonAsync(System.Net.Http.HttpMethod.Post, "https://graphql.anilist.co", token, null, body).ConfigureAwait(false);
                    foreach (JsonElement m in (doc?.RootElement.Obj("data")?.Obj("Page")?.Arr("media") ?? Enumerable.Empty<JsonElement>()).Take(PerSite))
                    {
                        string title = m.Obj("title")?.Str("english") ?? m.Obj("title")?.Str("romaji") ?? "";
                        string year = m.Obj("startDate")?.Num("year") is double y && y > 0 ? ((int)y).ToString(CultureInfo.InvariantCulture) : "";
                        string cover = m.Obj("coverImage")?.Str("extraLarge") ?? m.Obj("coverImage")?.Str("large") ?? "";
                        string studio = m.Obj("studios")?.Arr("nodes").Select(n => n.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
                        list.Add(Ready(new TitleInfo(title, m.Str("format") == "MOVIE" ? "Movie" : "Anime", year, "", Plain(m.Str("description")), cover, "AniList", studio, m.Str("bannerImage") ?? "")));
                    }
                    break;
                }
            case "wikipedia":
                {
                    string kind = KindOfGroup(group);
                    string suffix = kind switch { "Game" => " video game", "Movie" => " film", "Anime" => " anime", _ => " TV series" };
                    JsonElement? search = await Get("https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=5&srsearch=" + Uri.EscapeDataString(query + suffix), token).ConfigureAwait(false);
                    foreach (JsonElement r in search?.Obj("query")?.Arr("search") ?? Enumerable.Empty<JsonElement>())
                    {
                        string page = r.Str("title") ?? "";
                        if (page.Length == 0) continue;
                        list.Add(new Candidate("Wikipedia", page, "", kind, Short(Plain(r.Str("snippet"))), t => WikipediaPage(page, kind, t)));
                    }
                    break;
                }
            default:
                // the other sites tell only their best result for a name
                if (await Identify(source, group, query, 0.3, o, token).ConfigureAwait(false) is TitleInfo one) list.Add(Ready(one));
                break;
        }
        return list.Where(c => c.Title.Length > 0).ToList();
    }

    /// <summary>A game from IGDB's answer (null when it has no name).</summary>
    private static TitleInfo? IgdbInfo(JsonElement g, string query)
    {
        if (g.ValueKind != JsonValueKind.Object || (g.Str("name") ?? "").Length == 0) return null;
        static string Name(JsonElement? e) => e?.Str("name") ?? "";
        string franchise = Name(g.Obj("franchise"));
        if (franchise.Length == 0) franchise = g.Arr("franchises").Select(f => f.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
        if (franchise.Length == 0) franchise = Name(g.Obj("collection"));
        if (franchise.Length == 0) franchise = g.Arr("collections").Select(f => f.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
        long when = (long)g.Num("first_release_date");
        string year = when > 0 ? DateTimeOffset.FromUnixTimeSeconds(when).Year.ToString(CultureInfo.InvariantCulture) : "";
        string cover = g.Obj("cover")?.Str("image_id") is { Length: > 0 } id ? $"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/{id}.jpg" : "";
        string studio = g.Arr("involved_companies").Where(c => c.Bool("developer")).Select(c => c.Obj("company")?.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
        string art = g.Arr("artworks").Concat(g.Arr("screenshots")).Select(a => a.Str("image_id") ?? "").FirstOrDefault(x => x.Length > 0) is { Length: > 0 } artId
            ? $"https://images.igdb.com/igdb/image/upload/t_1080p/{artId}.jpg" : "";
        return new TitleInfo(g.Str("name") ?? query, "Game", year, franchise, g.Str("summary") ?? "", cover, "IGDB", studio, art);
    }

    private static async Task<TitleInfo?> SteamApp(string id, string name, CancellationToken token)
    {
        JsonElement? details = await Get($"https://store.steampowered.com/api/appdetails?l=english&appids={id}", token).ConfigureAwait(false);
        JsonElement data = details?.Obj(id)?.Obj("data") ?? default;
        string studio = data.ValueKind == JsonValueKind.Object
            ? data.Arr("developers").Select(d => d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "").FirstOrDefault(n => n.Length > 0) ?? "" : "";
        string cover = $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/library_600x900_2x.jpg";
        if (await HtpcVideo.MetadataService.GetBytesAsync(cover, token).ConfigureAwait(false) == null) cover = data.ValueKind == JsonValueKind.Object ? data.Str("header_image") ?? "" : "";
        string hero = $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/library_hero.jpg";
        return data.ValueKind != JsonValueKind.Object
            ? new TitleInfo(name, "Game", "", "", "", cover, "Steam", "", hero)
            : new TitleInfo(data.Str("name") ?? name, "Game", Year(data.Obj("release_date")?.Str("date")), "", Plain(data.Str("short_description")), cover, "Steam", studio, hero);
    }

    private static TitleInfo LaunchBoxInfo(LaunchBoxDb.Game g, Options o)
    {
        List<LaunchBoxDb.Image> images = LaunchBoxDb.Images(o.DataDir, g.Id);
        string cover = images.FirstOrDefault(i => i.Type.StartsWith("Box - Front", StringComparison.OrdinalIgnoreCase))?.File ?? "";
        string background = images.FirstOrDefault(i => i.Type == "Fanart - Background")?.File ?? "";
        return new TitleInfo(g.Name, "Game", g.Year, "", "", cover.Length > 0 ? LaunchBoxDb.ImageUrl(cover) : "", "LaunchBox", g.Developer,
            background.Length > 0 ? LaunchBoxDb.ImageUrl(background) : "");
    }

    /// <summary>A TMDB movie by its id: its collection is the franchise.</summary>
    private static async Task<TitleInfo?> TmdbMovie(string id, Options o, CancellationToken token)
    {
        JsonElement? movie = await Get(TmdbUrl("movie/" + id, o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
        if (movie is not JsonElement m) return null;
        string franchise = Regex.Replace(m.Obj("belongs_to_collection")?.Str("name") ?? "", @"\s+(Collection|Coleção|Colección)$", "");
        string studio = m.Arr("production_companies").Select(c => c.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
        string cover = m.Str("poster_path") is { Length: > 0 } p ? "https://image.tmdb.org/t/p/w500" + p : "";
        string backdrop = m.Str("backdrop_path") is { Length: > 0 } b ? "https://image.tmdb.org/t/p/w1280" + b : "";
        string collectionArt = m.Obj("belongs_to_collection")?.Str("poster_path") is { Length: > 0 } cp ? "https://image.tmdb.org/t/p/w500" + cp : "";
        return new TitleInfo(m.Str("title") ?? "", "Movie", Year(m.Str("release_date")), franchise, m.Str("overview") ?? "", cover, "TMDB", studio, backdrop, collectionArt);
    }

    /// <summary>A Wikipedia article chosen by its name: its summary, picture, and Wikidata's kind, year and franchise.</summary>
    private static async Task<TitleInfo?> WikipediaPage(string page, string kind, CancellationToken token)
    {
        JsonElement? summary = await Get("https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(page.Replace(' ', '_')), token).ConfigureAwait(false);
        if (summary is not JsonElement s) return null;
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
        return new TitleInfo(Regex.Replace(page, @"\s*\(.*\)$", ""), found, year, franchise, s.Str("extract") ?? "", cover, "Wikipedia", "");
    }

    /// <summary>
    /// A result that was chosen: what Wikipedia knows fills what it lacks (its franchise, year, description), then its pictures
    /// are fetched and kept, as for one found by itself.
    /// </summary>
    public static async Task<TitleInfo> FinishChosen(TitleInfo found, Options o, CancellationToken token)
    {
        if (found.Source != "Wikipedia" && (found.Franchise.Length == 0 || found.Year.Length == 0 || found.Description.Length == 0))
        {
            TitleInfo? wiki = null;
            try { wiki = await Wikipedia(found.Title, found.Kind, 0.8, token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("wikipedia: " + ex.Message); }
            if (wiki != null)
                found = found with
                {
                    Franchise = found.Franchise.Length > 0 ? found.Franchise : wiki.Franchise,
                    Year = found.Year.Length > 0 ? found.Year : wiki.Year,
                    Description = found.Description.Length > 0 ? found.Description : wiki.Description,
                    Cover = found.Cover.Length > 0 ? found.Cover : wiki.Cover,
                };
        }
        return await Finish(found, o, token).ConfigureAwait(false);
    }

    /// <summary>The descriptions and pictures as the settings say: the pictures in the order of its kind's sites, downloaded.</summary>
    private static async Task<TitleInfo> Finish(TitleInfo found, Options o, CancellationToken token)
    {
        if (!o.Descriptions) found = found with { Description = "" };
        if (!o.Covers) return found with { Cover = "", Background = "" };
        (List<string> covers, List<string> wides) = await PicturesInOrder(found, o, token).ConfigureAwait(false);
        string cover = await SaveFirst(covers, "title-" + found.Title, o.ArtDir, token).ConfigureAwait(false);
        string background = await SaveFirst(wides, "title-bg-" + found.Title, o.ArtDir, token).ConfigureAwait(false);
        return found with { Cover = cover, Background = background };
    }

    // ================================================================ franchises

    /// <summary>Wikipedia's articles, IGDB's franchises and series, and TMDB's movie collections for a name.</summary>
    public static async Task<List<FranchiseCandidate>> FranchiseCandidates(string query, Options o, CancellationToken token)
    {
        query = query.Trim();
        if (query.Length < 2) return new();
        List<Task<List<FranchiseCandidate>>> asks = new() { SafeFranchise("wikipedia", query, o, token) };
        foreach (string source in o.Use("franchises").Where(s => s is "igdb" or "tmdb" && Missing(s, o).Length == 0)) asks.Add(SafeFranchise(source, query, o, token));
        List<FranchiseCandidate>[] all = await Task.WhenAll(asks).ConfigureAwait(false);
        return all.SelectMany(l => l).Where(c => c.Name.Length > 0).ToList();
    }

    private static async Task<List<FranchiseCandidate>> SafeFranchise(string source, string query, Options o, CancellationToken token)
    {
        try { return await FranchiseFrom(source, query, o, token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark(source + " (franchise results): " + ex.Message); return new(); }
    }

    private static async Task<List<FranchiseCandidate>> FranchiseFrom(string source, string query, Options o, CancellationToken token)
    {
        List<FranchiseCandidate> list = new();
        switch (source)
        {
            case "wikipedia":
                {
                    JsonElement? search = await Get("https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=6&srsearch=" + Uri.EscapeDataString(query + " franchise"), token).ConfigureAwait(false);
                    foreach (JsonElement r in search?.Obj("query")?.Arr("search") ?? Enumerable.Empty<JsonElement>())
                    {
                        string page = r.Str("title") ?? "";
                        if (page.Length == 0) continue;
                        list.Add(new FranchiseCandidate("Wikipedia", page, "", Short(Plain(r.Str("snippet"))), async t =>
                        {
                            JsonElement? summary = await Get("https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(page.Replace(' ', '_')), t).ConfigureAwait(false);
                            if (summary is not JsonElement s) return null;
                            string year = "";
                            if (s.Str("wikibase_item") is { Length: > 0 } item && await Entity(item, t).ConfigureAwait(false) is JsonElement e) year = ClaimYear(e.Obj("claims") ?? default, "P571");
                            string picture = s.Obj("originalimage")?.Str("source") ?? s.Obj("thumbnail")?.Str("source") ?? "";
                            return new FranchiseInfo(page, s.Str("extract") ?? "", year, picture, "Wikipedia");
                        }));
                    }
                    break;
                }
            case "igdb":
                {
                    string q = query.Replace("\"", "");
                    foreach (string endpoint in new[] { "franchises", "collections" })
                    {
                        JsonElement? found = await IgdbQuery(endpoint, $"fields name,games.name,games.first_release_date,games.total_rating_count,games.cover.image_id,games.artworks.image_id; where name ~ *\"{q}\"*; limit 6;", o, token).ConfigureAwait(false);
                        if (found is not JsonElement hits || hits.ValueKind != JsonValueKind.Array) continue;
                        foreach (JsonElement hit in hits.EnumerateArray())
                        {
                            List<JsonElement> games = hit.Arr("games").OrderByDescending(g => g.Num("total_rating_count")).ToList();
                            long first = games.Select(g => (long)g.Num("first_release_date")).Where(t => t > 0).DefaultIfEmpty(0).Min();
                            string year = first > 0 ? DateTimeOffset.FromUnixTimeSeconds(first).Year.ToString(CultureInfo.InvariantCulture) : "";
                            string coverId = games.Select(g => g.Obj("cover")?.Str("image_id") ?? "").FirstOrDefault(x => x.Length > 0) ?? "";
                            string artId = games.SelectMany(g => g.Arr("artworks")).Select(a => a.Str("image_id") ?? "").FirstOrDefault(x => x.Length > 0) ?? "";
                            string known = string.Join(", ", games.Take(3).Select(g => g.Str("name") ?? "").Where(n => n.Length > 0));
                            string name = hit.Str("name") ?? "";
                            FranchiseInfo info = new(name, "", year,
                                coverId.Length > 0 ? $"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/{coverId}.jpg" : "", "IGDB",
                                artId.Length > 0 ? $"https://images.igdb.com/igdb/image/upload/t_1080p/{artId}.jpg" : "");
                            list.Add(new FranchiseCandidate("IGDB", name, year, known, _ => Task.FromResult<FranchiseInfo?>(info)));
                        }
                    }
                    break;
                }
            case "tmdb":
                {
                    JsonElement? search = await Get(TmdbUrl("search/collection?query=" + Uri.EscapeDataString(query), o), token, TmdbBearer(o) ? o.Tmdb : null).ConfigureAwait(false);
                    foreach (JsonElement r in (search?.Arr("results") ?? Enumerable.Empty<JsonElement>()).Take(PerSite))
                    {
                        string name = Regex.Replace(r.Str("name") ?? "", @"\s+(Collection|Coleção|Colección)$", "");
                        FranchiseInfo info = new(name, r.Str("overview") ?? "", "",
                            r.Str("poster_path") is { Length: > 0 } p ? "https://image.tmdb.org/t/p/w500" + p : "", "TMDB",
                            r.Str("backdrop_path") is { Length: > 0 } b ? "https://image.tmdb.org/t/p/w1280" + b : "");
                        list.Add(new FranchiseCandidate("TMDB", name, "", Short(info.Description), _ => Task.FromResult<FranchiseInfo?>(info)));
                    }
                    break;
                }
        }
        return list;
    }

    /// <summary>A franchise result chosen for the library's franchise <paramref name="name"/>: its pictures downloaded and kept.</summary>
    public static async Task<FranchiseInfo> FinishFranchise(string name, FranchiseInfo chosen, Options o, CancellationToken token)
    {
        string description = o.Descriptions ? chosen.Description : "";
        string cover = "", background = "";
        if (o.Covers)
        {
            if (chosen.Cover.StartsWith("http", StringComparison.OrdinalIgnoreCase)) cover = await Save(chosen.Cover, "franchise-" + name, o.ArtDir, token).ConfigureAwait(false);
            if (chosen.Background.StartsWith("http", StringComparison.OrdinalIgnoreCase)) background = await Save(chosen.Background, "franchise-bg-" + name, o.ArtDir, token).ConfigureAwait(false);
        }
        return new FranchiseInfo(name, description, chosen.Year, cover, chosen.Source, background);
    }
}
