using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace HtpcVideo;

/// <summary>
/// Anime and East-Asian titles:
///   • AniList (no key): anime series and movies, with English, romaji and native (日本語) titles, posters, banners, scores,
///     the seasons as a chain of sequels, and the MyAnimeList id;
///   • Jikan (MyAnimeList, no key): episode titles;
///   • TMDB and Wikipedia are searched in the title's own language when it is written in Japanese, Korean or Chinese
///     (see MetadataService.TmdbSearchAsync and WikipediaAsync).
/// </summary>
public sealed partial class MetadataService
{
    private const string AniListUrl = "https://graphql.anilist.co";

    private const string MediaFields = @"id idMal format episodes seasonYear averageScore genres bannerImage
        title { romaji english native } description(asHtml: false) coverImage { extraLarge large }
        startDate { year } relations { edges { relationType node { id format episodes } } }";

    private readonly Dictionary<string, Dictionary<int, (string? Title, string? Native)>> jikanEpisodes = new();
    private DateTime lastJikan = DateTime.MinValue;

    // ================================================================ AniList

    private async Task<JsonElement?> AniListAsync(string query, object variables, CancellationToken cancel)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { query, variables });
            using HttpRequestMessage request = new(HttpMethod.Post, AniListUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            using HttpResponseMessage response = await Http.SendAsync(request, cancel);
            if ((int)response.StatusCode == 429)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), cancel);   // too many requests: wait and try once more
                using HttpRequestMessage again = new(HttpMethod.Post, AniListUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                using HttpResponseMessage second = await Http.SendAsync(again, cancel);
                if (!second.IsSuccessStatusCode) return null;
                using JsonDocument d2 = JsonDocument.Parse(await second.Content.ReadAsStringAsync(cancel));
                return d2.RootElement.TryGetProperty("data", out JsonElement data2) ? data2.Clone() : null;
            }
            if (!response.IsSuccessStatusCode) return null;
            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            return doc.RootElement.TryGetProperty("data", out JsonElement data) ? data.Clone() : null;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<JsonElement>> AniListSearchAsync(string search, CancellationToken cancel)
    {
        JsonElement? data = await AniListAsync(
            "query ($search: String) { Page(perPage: 10) { media(search: $search, type: ANIME, sort: SEARCH_MATCH) { " + MediaFields + " } } }",
            new { search }, cancel);
        List<JsonElement> list = new();
        if (data is JsonElement d && d.TryGetProperty("Page", out JsonElement page) && page.TryGetProperty("media", out JsonElement media) && media.ValueKind == JsonValueKind.Array)
            list.AddRange(media.EnumerateArray());
        return list;
    }

    private async Task<JsonElement?> AniListByIdAsync(string id, CancellationToken cancel)
    {
        if (!int.TryParse(id, out int number)) return null;
        JsonElement? data = await AniListAsync("query ($id: Int) { Media(id: $id, type: ANIME) { " + MediaFields + " } }", new { id = number }, cancel);
        return data is JsonElement d && d.TryGetProperty("Media", out JsonElement m) && m.ValueKind == JsonValueKind.Object ? m : null;
    }

    private static (string Title, string? Native, string? Romaji) AniTitles(JsonElement m)
    {
        if (!m.TryGetProperty("title", out JsonElement t)) return ("", null, null);
        string? english = Str(t, "english"), romaji = Str(t, "romaji"), native = Str(t, "native");
        return (english ?? romaji ?? native ?? "", native, romaji);
    }

    /// <summary>The best search result: same title in any of its spellings, the wanted kind (series or movie), then AniList's order.</summary>
    private static JsonElement? AniBest(List<JsonElement> results, string query, bool movie)
    {
        if (results.Count == 0) return null;
        string want = Simplify(query);
        int Score(JsonElement m)
        {
            (string title, string? native, string? romaji) = AniTitles(m);
            int s = 0;
            if (Simplify(title) == want || Simplify(native ?? "") == want || Simplify(romaji ?? "") == want) s += 6;
            string format = Str(m, "format") ?? "";
            bool isMovie = format == "MOVIE";
            if (isMovie == movie) s += 3;
            if (!movie && format is "TV" or "TV_SHORT" or "ONA") s += 1;
            return s;
        }
        return results.Select((m, i) => (m, i)).OrderByDescending(x => Score(x.m)).ThenBy(x => x.i).First().m;
    }

    private async Task<bool> ApplyAniListAsync(JsonElement m, VideoItem item, CancellationToken cancel)
    {
        (string title, string? native, string? _) = AniTitles(m);
        item.AnilistId = Str(m, "id");
        item.MalId ??= Str(m, "idMal");
        if (!item.Locked && title.Length > 0) item.Title = title;
        item.OriginalTitle ??= native;
        if (m.TryGetProperty("startDate", out JsonElement sd)) item.Year ??= (int?)Num(sd, "year");
        item.Plot ??= CleanDescription(Str(m, "description"));
        if (item.Rating == null && Num(m, "averageScore") is double score and > 0) { item.Rating = Math.Round(score / 10, 1); item.RatingSource = "AniList"; }
        if (item.Genres.Count == 0 && m.TryGetProperty("genres", out JsonElement g) && g.ValueKind == JsonValueKind.Array)
            item.Genres = g.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
        if (item.Poster == null && CoverUrl(m) is string cover) item.Poster = await DownloadAsync(cover, item.Id + "-poster", cancel);
        if (item.Fanart == null && Str(m, "bannerImage") is string banner) item.Fanart = await DownloadAsync(banner, item.Id + "-fanart", cancel);
        return true;
    }

    private static string? CoverUrl(JsonElement m) =>
        m.TryGetProperty("coverImage", out JsonElement c) && c.ValueKind == JsonValueKind.Object ? Str(c, "extraLarge") ?? Str(c, "large") : null;

    private static string? CleanDescription(string? text)
    {
        string? t = StripHtml(text);
        if (t == null) return null;
        int source = t.IndexOf("(Source:", StringComparison.OrdinalIgnoreCase);
        if (source > 40) t = t[..source].Trim();
        return t;
    }

    /// <summary>An anime movie (or a Japanese title TMDB did not find).</summary>
    private async Task<bool> AniListMovieAsync(VideoItem item, bool requireExact, CancellationToken cancel)
    {
        if (!S.UseAniList) return false;
        JsonElement? m = item.AnilistId != null ? await AniListByIdAsync(item.AnilistId, cancel) : null;
        if (m == null)
        {
            List<JsonElement> found = await AniListSearchAsync(item.OriginalTitle ?? item.Title, cancel);
            m = AniBest(found, item.OriginalTitle ?? item.Title, movie: true);
            if (m is JsonElement best && requireExact)
            {
                (string t, string? n, string? r) = AniTitles(best);
                string want = Simplify(item.OriginalTitle ?? item.Title);
                if (Simplify(t) != want && Simplify(n ?? "") != want && Simplify(r ?? "") != want) m = null;
            }
        }
        return m is JsonElement media && await ApplyAniListAsync(media, item, cancel);
    }

    /// <summary>The show: AniList's first season (the folder or file name may be romaji, English or Japanese).</summary>
    private async Task AnimeShowAsync(VideoShow show, VideoItem sample, CancellationToken cancel)
    {
        show.Anime = true;
        if (S.UseAniList)
        {
            JsonElement? m = show.AnilistId != null ? await AniListByIdAsync(show.AnilistId, cancel) : null;
            if (m == null)
            {
                List<JsonElement> found = await AniListSearchAsync(show.Name, cancel);
                m = AniBest(found, show.Name, movie: false);
            }
            if (m is JsonElement media)
            {
                (string title, string? native, string? _) = AniTitles(media);
                show.AnilistId = Str(media, "id");
                show.MalId = Str(media, "idMal");
                if (!show.NamesByHand)
                {
                    show.DisplayName = title;
                    show.OriginalName = native;
                }
                if (media.TryGetProperty("startDate", out JsonElement sd)) show.Year ??= (int?)Num(sd, "year");
                show.Plot ??= CleanDescription(Str(media, "description"));
                if (show.Rating == null && Num(media, "averageScore") is double score and > 0) show.Rating = Math.Round(score / 10, 1);
                if (show.Genres.Count == 0 && media.TryGetProperty("genres", out JsonElement g) && g.ValueKind == JsonValueKind.Array)
                    show.Genres = g.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
                string key = "show-" + VideoLibrary.MakeId(show.Name);
                if (show.Poster == null && CoverUrl(media) is string cover) show.Poster = await DownloadAsync(cover, key + "-poster", cancel);
                if (show.Fanart == null && Str(media, "bannerImage") is string banner) show.Fanart = await DownloadAsync(banner, key + "-fanart", cancel);
            }
        }
        if (show.AnilistId == null)
        {
            // not on AniList: TMDB / TVmaze like any show
            await ScrapeShowAsync(show, sample, cancel);
        }
        show.Scraped = true;
    }

    /// <summary>
    /// The episode: AniList has one entry per season (linked as sequels), so season 2 is found by following the sequels.
    /// Episodes numbered from the start of the whole show ("episode 30" of a 24-episode first season) move on to the next season.
    /// </summary>
    private async Task AnimeEpisodeAsync(VideoShow show, VideoItem item, List<string> sources, CancellationToken cancel)
    {
        if (item.Episode == null) return;
        if (show.AnilistId == null)
        {
            await ScrapeEpisodeAsync(show, item, sources, cancel);
            return;
        }
        int season = Math.Max(1, item.Season ?? 1);
        int episode = item.Episode.Value;
        JsonElement? media = await AniListByIdAsync(show.AnilistId, cancel);
        for (int hop = 0; media is JsonElement m && hop < 12; hop++)
        {
            int? count = (int?)Num(m, "episodes");
            bool wanted = season <= 1 && (count == null || episode <= count);
            if (wanted) break;
            if (season <= 1 && count != null) episode -= count.Value;   // numbered from the start of the show
            else season--;
            string? sequel = Sequel(m);
            media = sequel != null ? await AniListByIdAsync(sequel, cancel) : null;
        }
        if (media is not JsonElement seasonMedia) return;

        sources.Add("AniList");
        string? seasonCover = CoverUrl(seasonMedia);
        if (item.Poster == null && seasonCover != null)
            item.Poster = await DownloadAsync(seasonCover, "anilist-" + Str(seasonMedia, "id") + "-poster", cancel);
        item.Poster ??= show.Poster;
        if (item.Rating == null && Num(seasonMedia, "averageScore") is double score and > 0) { item.Rating = Math.Round(score / 10, 1); item.RatingSource = "AniList"; }
        item.AnilistId = Str(seasonMedia, "id");
        item.MalId = Str(seasonMedia, "idMal");

        if (item.MalId != null)
        {
            Dictionary<int, (string? Title, string? Native)> titles = await JikanEpisodesAsync(item.MalId, cancel);
            if (titles.TryGetValue(episode, out var t))
            {
                item.EpisodeTitle ??= t.Title;
                item.OriginalTitle ??= t.Native;
                sources.Add("MyAnimeList");
            }
        }
    }

    private static string? Sequel(JsonElement m)
    {
        if (!m.TryGetProperty("relations", out JsonElement r) || !r.TryGetProperty("edges", out JsonElement edges)) return null;
        foreach (JsonElement e in edges.EnumerateArray())
        {
            if (Str(e, "relationType") != "SEQUEL" || !e.TryGetProperty("node", out JsonElement node)) continue;
            if (Str(node, "format") is "TV" or "TV_SHORT" or "ONA" or "OVA") return Str(node, "id");
        }
        return null;
    }

    /// <summary>Episode titles from MyAnimeList (through Jikan), kept for the session. Jikan allows about 3 requests a second.</summary>
    private async Task<Dictionary<int, (string? Title, string? Native)>> JikanEpisodesAsync(string malId, CancellationToken cancel)
    {
        if (jikanEpisodes.TryGetValue(malId, out var known)) return known;
        Dictionary<int, (string?, string?)> list = new();
        for (int page = 1; page <= 10; page++)
        {
            TimeSpan wait = TimeSpan.FromMilliseconds(450) - (DateTime.Now - lastJikan);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            lastJikan = DateTime.Now;
            using JsonDocument? doc = await GetJsonAsync($"https://api.jikan.moe/v4/anime/{malId}/episodes?page={page}", cancel);
            if (doc == null || !doc.RootElement.TryGetProperty("data", out JsonElement data)) break;
            foreach (JsonElement e in data.EnumerateArray())
                if (int.TryParse(Str(e, "mal_id"), out int n)) list[n] = (Str(e, "title"), Str(e, "title_japanese"));
            bool more = doc.RootElement.TryGetProperty("pagination", out JsonElement p) && p.TryGetProperty("has_next_page", out JsonElement h) && h.ValueKind == JsonValueKind.True;
            if (!more) break;
        }
        jikanEpisodes[malId] = list;
        return list;
    }

    private async Task<List<MatchCandidate>> AniListCandidatesAsync(string query, bool tv, CancellationToken cancel)
    {
        List<MatchCandidate> list = new();
        foreach (JsonElement m in await AniListSearchAsync(query, cancel))
        {
            (string title, string? native, string? _) = AniTitles(m);
            int? year = m.TryGetProperty("startDate", out JsonElement sd) ? (int?)Num(sd, "year") : null;
            bool series = Str(m, "format") != "MOVIE";
            list.Add(new MatchCandidate("AniList", Str(m, "id") ?? "", title, year, CleanDescription(Str(m, "description")), CoverUrl(m), series, native));
        }
        return list;
    }

    /// <summary>TMDB's language code for a title written in an East-Asian script.</summary>
    private static string? TmdbLanguageFor(string? text) => NameParser.ScriptLanguage(text) switch
    {
        "ja" => "ja-JP",
        "ko" => "ko-KR",
        "zh" => "zh-CN",
        "th" => "th-TH",
        _ => null,
    };
}
