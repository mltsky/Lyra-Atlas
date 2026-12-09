using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HtpcVideo;

/// <summary>
/// Downloads information and pictures for the library, from (in this order):
///   1. .nfo files and pictures next to the video (Kodi style: movie.nfo, poster.jpg, fanart.jpg...), no internet;
///   2. TMDB (needs a free API key): plot, cast, posters, backdrops, collections, TV shows and episodes;
///   3. OMDb (needs a free API key): IMDb rating, plot and poster;
///   4. TVmaze (no key): TV shows and episodes;
///   5. Wikipedia (no key): a summary and a picture when nothing else found the movie;
///   6. Fanart.tv (needs a key): extra backdrops and posters.
/// What a .nfo file says wins; the internet only fills what is missing.
/// </summary>
public sealed partial class MetadataService
{
    private static readonly HttpClient Http = MakeClient();
    private readonly VideoLibrary library;
    private readonly SemaphoreSlim gate = new(1, 1);

    public MetadataService(VideoLibrary library) => this.library = library;

    private VideoSettings S => library.Settings;

    private static HttpClient MakeClient()
    {
        HttpClient c = new() { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("HTPCPlayer/1.1 (+https://github.com/)");
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return c;
    }

    /// <summary>Lines for the app's trace.log (set by the app): what the sites answered when something went wrong.</summary>
    public static Action<string>? Trace { get; set; }

    internal static void Log(string text)
    {
        try { Trace?.Invoke("informação: " + text); } catch { /* ignore */ }
    }

    /// <summary>The address without the keys in it (for the log).</summary>
    private static string Hide(string url) => System.Text.RegularExpressions.Regex.Replace(url, @"(api_key|apikey|token)=[^&]+", "$1=…");

    /// <summary>Tries the TMDB key: a message for the person who just typed it.</summary>
    public async Task<string> TestTmdbAsync(CancellationToken cancel = default)
    {
        if (S.TmdbKey.Trim().Length == 0) return "TMDB: no key";
        using JsonDocument? doc = await TmdbAsync("configuration", cancel);
        return doc != null ? "TMDB: the key works" : "TMDB refused the key. Use the \"API Key\" (32 letters) or the \"API Read Access Token\" from themoviedb.org → Settings → API.";
    }

    /// <summary>
    /// Concerts and music DVDs are often on TMDB as films: their description, year, poster and backdrop (titles are kept).
    /// </summary>
    private async Task<bool> TmdbConcertAsync(VideoItem item, CancellationToken cancel)
    {
        string artist = item.Artist ?? item.Songs.FirstOrDefault()?.Artist ?? "";
        List<string> queries = new();
        if (artist.Length > 0 && !item.Title.Contains(artist, StringComparison.OrdinalIgnoreCase)) queries.Add(artist + " " + item.Title);
        queries.Add(item.Title);
        foreach (string q in queries)
        {
            List<MatchCandidate> found = await TmdbSearchAsync(q, item.Year, tv: false, cancel);
            if (found.Count == 0) found = await TmdbSearchAsync(q, null, tv: false, cancel);
            MatchCandidate? best = Best(found, q, item.Year) ?? found.FirstOrDefault();
            if (best == null || best.Id.Length == 0) continue;
            using JsonDocument? doc = await TmdbAsync($"movie/{best.Id}?language={S.MetaLanguage}", cancel);
            if (doc == null) continue;
            JsonElement m = doc.RootElement;
            item.TmdbId ??= best.Id;
            item.Year ??= YearOf(Str(m, "release_date"));
            item.Plot ??= Empty(Str(m, "overview"));
            if (item.Rating == null && Num(m, "vote_average") is double va and > 0) { item.Rating = Math.Round(va, 1); item.RatingSource = "TMDB"; }
            if (item.Poster == null && Str(m, "poster_path") is string poster)
                item.Poster = await DownloadAsync("https://image.tmdb.org/t/p/w780" + poster, item.Id + "-poster", cancel);
            if (item.Fanart == null && Str(m, "backdrop_path") is string backdrop)
                item.Fanart = await DownloadAsync("https://image.tmdb.org/t/p/w1280" + backdrop, item.Id + "-fanart", cancel);
            Log($"TMDB: \"{q}\" → {best.Title} ({best.Year})");
            return true;
        }
        Log($"TMDB: nothing found for \"{queries[0]}\"");
        return false;
    }

    /// <summary>The first picture the picture sources find (in the order chosen in the settings), as the cover.</summary>
    private async Task PictureFromSourcesAsync(VideoItem item, List<string> sources, CancellationToken cancel)
    {
        try
        {
            string artist = item.Artist ?? item.Songs.FirstOrDefault()?.Artist ?? "";
            string query = (artist.Length > 0 && !item.Title.Contains(artist, StringComparison.OrdinalIgnoreCase) ? artist + " " : "") + item.Title;
            List<CoverResult> found = await CoverSearch.SearchAsync(library, item, query, wide: false, cancel);
            if (found.Count == 0) return;
            if (await DownloadAsync(found[0].FullUrl, item.Id + "-poster", cancel) is string file)
            {
                item.Poster = file;
                sources.Add(found[0].Source);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* no picture */ }
    }

    /// <summary>Which sources can be used now (for the settings page).</summary>
    public string SourcesSummary()
    {
        List<string> list = new();
        if (S.UseNfo) list.Add(".nfo");
        if (S.TmdbKey.Length > 0) list.Add("TMDB");
        if (S.OmdbKey.Length > 0) list.Add("OMDb");
        if (S.UseTvmaze) list.Add("TVmaze");
        if (S.UseWikipedia) list.Add("Wikipedia");
        if (S.UseImdb) list.Add("IMDb");
        if (S.FanartKey.Length > 0) list.Add("Fanart.tv");
        if (library.Mode == LibraryMode.Movies && S.UseAniList) list.Add("AniList + MyAnimeList");
        if (library.Mode == LibraryMode.Music && S.AudioDbKey.Length > 0) list.Add("TheAudioDB");
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }

    // ================================================================ whole library

    public async Task ScrapeMissingAsync(CancellationToken cancel = default)
    {
        // categories with no information looked up (Video settings → Categories) are left out
        HashSet<string> skip = new(S.SkipInfoKinds, StringComparer.OrdinalIgnoreCase);
        List<VideoItem> todo = library.Items.Where(i => !i.Scraped && !i.Locked && i.EffectiveKind != VideoKind.Other && !skip.Contains(i.EffectiveKind.ToString())).ToList();
        int done = 0;
        foreach (VideoItem item in todo)
        {
            cancel.ThrowIfCancellationRequested();
            library.RaiseProgress($"Getting information {++done}/{todo.Count}: {item.DisplayTitle}");
            await ScrapeAsync(item, force: false, cancel);
            if (done % 8 == 0)
            {
                library.Save();
                library.RaiseChanged();
            }
        }
        library.Save();
        library.RaiseChanged();
        await FramesForMissingAsync(cancel);
    }

    /// <summary>
    /// Videos still without a cover get a frame of the video as their cover (option: Pictures → Videos without a cover).
    /// Each video is tried once; a real cover found later replaces the frame.
    /// </summary>
    public async Task FramesForMissingAsync(CancellationToken cancel = default)
    {
        if (S.NoCover != "frame" || !VideoEngine.EnsureLoaded(S)) return;
        // plain video files only: discs (DVD and Blu-ray folders, .iso) are never opened in the background
        List<VideoItem> todo = library.Items.Where(i => i.Poster == null && !i.FrameTried && !i.Missing && i.Parts.Count > 0
            && i.Parts.All(p => p.Source == SourceKind.File)).ToList();
        int done = 0;
        foreach (VideoItem item in todo)
        {
            cancel.ThrowIfCancellationRequested();
            while (FrameGrabber.PlayerOpen) await Task.Delay(2000, cancel);   // a video is playing: wait
            library.RaiseProgress($"Taking a picture {++done}/{todo.Count}: {item.DisplayTitle}");
            await FrameCoverAsync(item, null, wide: false);
            item.FrameTried = true;
            if (done % 6 == 0)
            {
                library.Save();
                library.RaiseChanged();
            }
        }
        if (todo.Count > 0)
        {
            library.Save();
            library.RaiseChanged();
        }
    }

    /// <summary>A frame of the video (at <paramref name="atMs"/>, or a fifth of the way in) as its cover or backdrop.</summary>
    public async Task<bool> FrameCoverAsync(VideoItem item, long? atMs, bool wide, bool byHand = false)
    {
        if (item.Parts.Count == 0 || !VideoEngine.EnsureLoaded(S)) return false;
        Directory.CreateDirectory(VideoLibrary.ArtDir);
        string file = Path.Combine(VideoLibrary.ArtDir, item.Id + (wide ? "-fanart-frame-" : "-poster-frame-") + DateTime.Now.Ticks + ".jpg");
        if (!await FrameGrabber.GrabAsync(item.Parts[0], file, atMs)) return false;
        if (wide) item.Fanart = file;
        else
        {
            item.Poster = file;
            item.PosterIsFrame = !byHand;   // chosen by hand: it stays
        }
        return true;
    }

    /// <summary>Information for one entry (and its show). force = look again even if it was looked up before.</summary>
    public async Task ScrapeAsync(VideoItem item, bool force, CancellationToken cancel = default)
    {
        await gate.WaitAsync(cancel);
        try
        {
            if (item.Locked && !force) return;
            if (item.Extra != null)
            {
                item.Scraped = true;   // a show's extra (OVA, opening, trailer...): it shows the show's pictures
                return;
            }
            if (force)
            {
                item.Scraped = false;
                if (!item.Locked)
                {
                    item.TmdbId = null;
                    item.TvmazeId = null;
                }
            }
            // a frame made automatically is only a stand-in: the search looks for a real cover
            string? frame = item.PosterIsFrame ? item.Poster : null;
            if (frame != null) item.Poster = null;
            try
            {
                List<string> sources = new();
                if (S.UseNfo && ReadLocal(item)) sources.Add("nfo");
    
                VideoKind kind = item.EffectiveKind;
                if (item.IsMusic)
                {
                    await ScrapeMusicAsync(item, sources, cancel);
                    // concerts and DVDs: TMDB (with a key) for the description, poster and backdrop
                    if (S.TmdbKey.Trim().Length > 0 && item.EffectiveKind is VideoKind.Live or VideoKind.MusicDvd
                        && S.SourceOn(CoverSearch.Category(item), "tmdb")
                        && (item.Plot == null || item.Poster == null) && await TmdbConcertAsync(item, cancel)) sources.Add("TMDB");
                    // still no cover: the first picture from the picture sources, in the user's order
                    if (item.Poster == null) await PictureFromSourcesAsync(item, sources, cancel);
                }
                else if (kind == VideoKind.Anime && item.Show != null && item.Episode != null)
                {
                    VideoShow show = library.GetOrAddShow(item.Show);
                    if (force || !show.Scraped) await AnimeShowAsync(show, item, cancel);
                    await AnimeEpisodeAsync(show, item, sources, cancel);
                }
                else if (kind == VideoKind.Anime)
                {
                    if (await AniListMovieAsync(item, requireExact: false, cancel)) sources.Add("AniList");
                    else await ScrapeMovieAsync(item, sources, cancel);
                }
                else if (item.IsSeries && item.Show != null)
                {
                    VideoShow show = library.GetOrAddShow(item.Show);
                    if (force || !show.Scraped) await ScrapeShowAsync(show, item, cancel);
                    await ScrapeEpisodeAsync(show, item, sources, cancel);
                }
                else
                {
                    await ScrapeMovieAsync(item, sources, cancel);
                }
    
                item.MetaSource = sources.Count > 0 ? string.Join(" + ", sources.Distinct()) : null;
                item.Scraped = true;
            }
            finally
            {
                if (frame != null)
                {
                    if (item.Poster == null) item.Poster = frame;   // nothing better: the frame stays
                    else item.PosterIsFrame = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            item.Scraped = true;   // do not try again on every start
        }
        finally
        {
            gate.Release();
        }
        library.RaiseChanged();
    }

    // ================================================================ local files (.nfo, poster.jpg)

    private bool ReadLocal(VideoItem item)
    {
        bool any = false;
        VideoPart first = item.Parts[0];
        if (first.Source == SourceKind.Drive) return false;

        string folder = item.Folder;
        string baseName = first.Source is SourceKind.File or SourceKind.Iso ? Path.GetFileNameWithoutExtension(first.Path) : Path.GetFileName(folder.TrimEnd('\\'));
        string baseNoPart = Regex.Replace(baseName, NameParser.PartRx.ToString(), "").Trim();
        bool alone = CountVideos(folder) <= Math.Max(1, item.Parts.Count) || first.IsDisc;

        List<string> nfos = new()
        {
            Path.Combine(folder, baseName + ".nfo"),
            Path.Combine(folder, baseNoPart + ".nfo"),
        };
        if (!item.IsSeries && alone)
        {
            nfos.Add(Path.Combine(folder, "movie.nfo"));
            nfos.Add(Path.Combine(folder, "musicvideo.nfo"));
            nfos.Add(Path.Combine(folder, "VIDEO_TS", "VIDEO_TS.nfo"));
            nfos.Add(Path.Combine(folder, Path.GetFileName(folder.TrimEnd('\\')) + ".nfo"));
        }
        foreach (string nfo in nfos.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(nfo)) continue;
            if (ReadNfo(nfo, item)) any = true;
            break;
        }

        string? Pick(params string[] names) => names.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists);
        string[] imageExt = { ".jpg", ".png", ".jpeg", ".webp", ".tbn" };
        IEnumerable<string> Named(string stem) => imageExt.Select(e => stem + e);

        string? poster = Pick(Named(baseName + "-poster").Concat(Named(baseNoPart + "-poster")).Concat(Named(baseName)).ToArray());
        if (poster == null && item.IsSeries) poster = Pick(Named(baseName + "-thumb").ToArray());
        if (poster == null && alone && !item.IsSeries) poster = Pick(Named("poster").Concat(Named("folder")).Concat(Named("cover")).Concat(Named("movie")).ToArray());
        string? fanart = Pick(Named(baseName + "-fanart").Concat(Named(baseNoPart + "-fanart")).ToArray());
        if (fanart == null && alone && !item.IsSeries) fanart = Pick(Named("fanart").Concat(Named("backdrop")).Concat(Named("background")).ToArray());
        if (poster != null) { item.Poster = poster; any = true; }
        if (fanart != null) { item.Fanart = fanart; any = true; }
        return any;
    }

    private static int CountVideos(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", new EnumerationOptions { IgnoreInaccessible = true })
                .Count(f => VideoLibrary.VideoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) || VideoLibrary.ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Kodi .nfo (XML). Some are just an IMDb or TMDB link: that is used to find the movie.</summary>
    private static bool ReadNfo(string file, VideoItem item)
    {
        string text;
        try { text = File.ReadAllText(file); }
        catch { return false; }

        Match imdb = Regex.Match(text, @"tt\d{7,9}");
        if (imdb.Success) item.ImdbId ??= imdb.Value;
        Match tmdb = Regex.Match(text, @"themoviedb\.org/(?:movie|tv)/(\d+)");
        if (tmdb.Success) item.TmdbId ??= tmdb.Groups[1].Value;

        int start = text.IndexOf('<');
        if (start < 0) return imdb.Success || tmdb.Success;
        try
        {
            XElement root = XDocument.Parse(text[start..]).Root!;
            string? V(string name) => root.Element(name)?.Value.Trim() is { Length: > 0 } v ? v : null;

            if (V("title") is string title)
            {
                if (item.IsSeries) item.EpisodeTitle = title;
                else item.Title = title;
            }
            string? premiered = V("premiered");
            string? yearText = V("year") ?? (premiered != null && premiered.Length >= 4 ? premiered[..4] : null);
            if (int.TryParse(yearText, out int year) && year > 1880 && !item.IsSeries) item.Year = year;
            if (V("artist") is string nfoArtist) item.Artist = nfoArtist;              // musicvideo.nfo
            if (V("originaltitle") is string original && original != item.Title) item.OriginalTitle = original;
            item.Plot = V("plot") ?? V("outline") ?? item.Plot;
            item.Tagline = V("tagline") ?? item.Tagline;
            if (double.TryParse(V("rating") ?? root.Element("ratings")?.Descendants("value").FirstOrDefault()?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double rating) && rating > 0)
            {
                item.Rating = rating;
                item.RatingSource = "nfo";
            }
            List<string> genres = root.Elements("genre").Select(g => g.Value.Trim()).Where(g => g.Length > 0).ToList();
            if (genres.Count > 0) item.Genres = genres;
            item.Director = V("director") ?? item.Director;
            List<string> cast = root.Elements("actor").Select(a => a.Element("name")?.Value.Trim() ?? "").Where(a => a.Length > 0).Take(15).ToList();
            if (cast.Count > 0) item.Cast = cast;
            if (int.TryParse(V("runtime"), out int runtime) && runtime > 0) item.RuntimeMin = runtime;
            string? set = root.Element("set")?.Element("name")?.Value.Trim() ?? root.Element("set")?.Value.Trim();
            if (!string.IsNullOrWhiteSpace(set)) item.Collection = set;
            foreach (XElement id in root.Elements("uniqueid"))
            {
                string type = (string?)id.Attribute("type") ?? "";
                if (type.Equals("tmdb", StringComparison.OrdinalIgnoreCase)) item.TmdbId = id.Value.Trim();
                if (type.Equals("imdb", StringComparison.OrdinalIgnoreCase)) item.ImdbId = id.Value.Trim();
                if (type.Equals("tvmaze", StringComparison.OrdinalIgnoreCase)) item.TvmazeId = id.Value.Trim();
            }
            if (V("tmdbid") is string tid) item.TmdbId = tid;
            if (V("id") is string anyId && anyId.StartsWith("tt", StringComparison.Ordinal)) item.ImdbId = anyId;
            if (root.Elements("tag").Any()) item.Tags = item.Tags.Union(root.Elements("tag").Select(t => t.Value.Trim()).Where(t => t.Length > 0), StringComparer.OrdinalIgnoreCase).ToList();
            return true;
        }
        catch
        {
            return imdb.Success || tmdb.Success;
        }
    }

    // ================================================================ movies

    private async Task ScrapeMovieAsync(VideoItem item, List<string> sources, CancellationToken cancel)
    {
        if (S.TmdbKey.Length > 0 && await TmdbMovieAsync(item, cancel)) sources.Add("TMDB");
        if (S.OmdbKey.Length > 0 && await OmdbMovieAsync(item, cancel)) sources.Add("OMDb");
        // A Japanese title TMDB did not know is often an anime film
        if (item.Plot == null && library.Mode == LibraryMode.Movies && NameParser.ScriptLanguage(item.OriginalTitle ?? item.Title) == "ja"
            && await AniListMovieAsync(item, requireExact: true, cancel)) sources.Add("AniList");
        if (S.UseImdb && (item.ImdbId == null || item.Poster == null) && await ImdbMovieAsync(item, cancel))
        {
            sources.Add("IMDb");
            // the IMDb id now known: OMDb (rating, plot) and TMDB can read the film by it
            if (S.OmdbKey.Length > 0 && item.Plot == null && await OmdbMovieAsync(item, cancel)) sources.Add("OMDb");
            if (S.TmdbKey.Length > 0 && item.TmdbId == null && item.Plot == null && await TmdbMovieAsync(item, cancel)) sources.Add("TMDB");
        }
        if (S.UseWikipedia && (item.Plot == null || item.Poster == null) && await WikipediaAsync(item, cancel)) sources.Add("Wikipedia");
        if (S.FanartKey.Length > 0 && item.Fanart == null && await FanartAsync(item, cancel)) sources.Add("Fanart.tv");
    }

    /// <summary>IMDb (no key): the film's IMDb id, year and poster, when its title (or original title) and year match.</summary>
    private async Task<bool> ImdbMovieAsync(VideoItem item, CancellationToken cancel)
    {
        string name = SearchName(item);
        List<Imdb.Hit> hits = await Imdb.SearchAsync(name + (item.Year != null ? " " + item.Year : ""), cancel);
        if (hits.Count == 0 && item.Year != null) hits = await Imdb.SearchAsync(name, cancel);
        Imdb.Hit? hit = Imdb.Best(hits, name, item.OriginalTitle ?? item.Title, item.Year, series: false);
        if (hit == null) return false;
        item.ImdbId ??= hit.Id;
        item.Year ??= hit.Year;
        if (item.Poster == null && hit.Image != null) item.Poster = await DownloadAsync(Imdb.Sized(hit.Image, 780), item.Id + "-poster", cancel);
        return true;
    }

    private static readonly Regex BracketName = new(@"[\(\[]\s*([^\)\]]*?\p{IsBasicLatin}[^\)\]]*?)\s*[\)\]]", RegexOptions.Compiled);
    private static readonly Regex NotAName = new(@"^(\d{3,4}p|\d{4}|.*\b(bluray|blu-ray|bdrip|web|webrip|web-dl|hdtv|dvd|dvdrip|x26[45]|hevc|aac|flac|dual|audio|dub|dubbed|sub|subs|subbed|remux|uncut|eng|jpn)\b.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// "Search with translated names": in a name like 幻之光 (Maborosi) or 진격의 거인 [Attack on Titan] the name in brackets, in
    /// Latin letters, is the translated one: that is what the sites are asked for. Otherwise the name as it is.
    /// </summary>
    internal string Translated(string name, bool always = false)
    {
        if (!always && !S.SearchTranslated) return name;
        foreach (Match m in BracketName.Matches(name))
        {
            string inner = m.Groups[1].Value.Trim();
            if (inner.Length >= 2 && inner.Any(char.IsLetter) && !NotAName.IsMatch(inner)) return inner;
        }
        return name;
    }

    /// <summary>The translated name in a name (the part in brackets, in Latin letters), whatever the setting; or its folder's.</summary>
    public string TranslatedName(string name, string? folder = null)
    {
        string t = Translated(name, always: true);
        if (t == name && folder != null)
        {
            string f = Path.GetFileName(folder.TrimEnd('\\', '/'));
            string tf = Translated(f, always: true);
            if (tf != f) return tf;
        }
        return t;
    }

    /// <summary>The name a film is searched by (see <see cref="Translated"/>; its folder's name helps when the file has none).</summary>
    internal string SearchName(VideoItem item)
    {
        if (!S.SearchTranslated) return item.Title;
        string fromTitle = Translated(item.Title);
        if (fromTitle != item.Title) return fromTitle;
        string folder = Path.GetFileName(item.Folder.TrimEnd('\\', '/'));
        string fromFolder = Translated(folder);
        return fromFolder != folder ? fromFolder : item.Title;
    }

    /// <summary>The name a show is searched by: the translated one the sites gave it, when the settings ask for it.</summary>
    internal string SearchName(VideoShow show) =>
        S.SearchTranslated ? (!string.IsNullOrWhiteSpace(show.DisplayName) ? show.DisplayName! : Translated(show.Name)) : show.Name;

    private async Task<bool> TmdbMovieAsync(VideoItem item, CancellationToken cancel)
    {
        string? id = item.TmdbId;
        if (id == null && item.ImdbId != null)
        {
            using JsonDocument? found = await TmdbAsync($"find/{item.ImdbId}?external_source=imdb_id", cancel);
            if (found != null && found.RootElement.TryGetProperty("movie_results", out JsonElement mr) && mr.GetArrayLength() > 0)
                id = Str(mr[0], "id");
        }
        if (id == null)
        {
            List<MatchCandidate> results = await TmdbSearchAsync(SearchName(item), item.Year, tv: false, cancel);
            if (results.Count == 0 && item.Year != null) results = await TmdbSearchAsync(SearchName(item), null, tv: false, cancel);
            MatchCandidate? best = Best(results, SearchName(item), item.Year);
            id = best?.Id;
        }
        if (id == null) return false;

        using JsonDocument? doc = await TmdbAsync($"movie/{id}?append_to_response=credits,external_ids&language={S.MetaLanguage}", cancel);
        if (doc == null) return false;
        JsonElement m = doc.RootElement;
        item.TmdbId = id;
        if (!item.Locked || item.Title.Length == 0) item.Title = Str(m, "title") ?? item.Title;
        if (Str(m, "original_title") is string originalTitle && originalTitle != item.Title) item.OriginalTitle ??= originalTitle;
        item.Year ??= YearOf(Str(m, "release_date"));
        item.Plot ??= Empty(Str(m, "overview"));
        item.Tagline ??= Empty(Str(m, "tagline"));
        if (item.Rating == null && Num(m, "vote_average") is double va and > 0) { item.Rating = Math.Round(va, 1); item.RatingSource = "TMDB"; }
        if (item.Genres.Count == 0) item.Genres = Names(m, "genres");
        if (item.RuntimeMin == null && Num(m, "runtime") is double rt && rt > 0) item.RuntimeMin = (int)rt;
        if (m.TryGetProperty("belongs_to_collection", out JsonElement col) && col.ValueKind == JsonValueKind.Object) item.Collection ??= Str(col, "name");
        item.ImdbId ??= Empty(Str(m, "imdb_id"));
        if (m.TryGetProperty("credits", out JsonElement credits))
        {
            if (item.Cast.Count == 0 && credits.TryGetProperty("cast", out JsonElement cast))
                item.Cast = cast.EnumerateArray().Select(c => Str(c, "name") ?? "").Where(n => n.Length > 0).Take(15).ToList();
            if (item.Director == null && credits.TryGetProperty("crew", out JsonElement crew))
                item.Director = string.Join(", ", crew.EnumerateArray().Where(c => Str(c, "job") == "Director").Select(c => Str(c, "name")).Take(3)) is { Length: > 0 } d ? d : null;
        }
        if (item.Poster == null && Str(m, "poster_path") is string pp) item.Poster = await DownloadAsync("https://image.tmdb.org/t/p/w500" + pp, item.Id + "-poster", cancel);
        if (item.Fanart == null && Str(m, "backdrop_path") is string bp) item.Fanart = await DownloadAsync("https://image.tmdb.org/t/p/w1280" + bp, item.Id + "-fanart", cancel);
        return true;
    }

    private async Task<bool> OmdbMovieAsync(VideoItem item, CancellationToken cancel)
    {
        string query = item.ImdbId != null ? "i=" + item.ImdbId : "t=" + Uri.EscapeDataString(SearchName(item)) + (item.Year != null ? "&y=" + item.Year : "") + "&type=movie";
        using JsonDocument? doc = await GetJsonAsync($"https://www.omdbapi.com/?apikey={S.OmdbKey}&plot=full&{query}", cancel);
        if (doc == null || Str(doc.RootElement, "Response") != "True") return false;
        JsonElement m = doc.RootElement;
        item.ImdbId ??= Str(m, "imdbID");
        item.Year ??= YearOf(Str(m, "Year"));
        item.Plot ??= NotNa(Str(m, "Plot"));
        if (double.TryParse(NotNa(Str(m, "imdbRating")), NumberStyles.Float, CultureInfo.InvariantCulture, out double r))
        {
            item.Rating = r;   // the IMDb rating wins over TMDB's
            item.RatingSource = "IMDb";
        }
        if (item.Genres.Count == 0 && NotNa(Str(m, "Genre")) is string g) item.Genres = g.Split(',').Select(x => x.Trim()).ToList();
        item.Director ??= NotNa(Str(m, "Director"));
        if (item.Cast.Count == 0 && NotNa(Str(m, "Actors")) is string a) item.Cast = a.Split(',').Select(x => x.Trim()).ToList();
        if (item.RuntimeMin == null && NotNa(Str(m, "Runtime")) is string rt && int.TryParse(rt.Split(' ')[0], out int min)) item.RuntimeMin = min;
        if (item.Poster == null && NotNa(Str(m, "Poster")) is string p) item.Poster = await DownloadAsync(p, item.Id + "-poster", cancel);
        return true;
    }

    private async Task<bool> WikipediaAsync(VideoItem item, CancellationToken cancel)
    {
        string lang = S.MetaLanguage.Split('-')[0].ToLowerInvariant();
        string suffix = lang switch { "pt" => "filme", "es" => "película", "de" => "Film", "it" => "film", "fr" => "film", _ => "film" };
        if (lang is not ("pt" or "es" or "de" or "it" or "fr")) lang = "en";
        List<(string Lang, string Title)> tries = new();
        // Japanese, Korean and Chinese titles: that language's Wikipedia, with the title as it is written
        string native = item.OriginalTitle ?? item.Title;
        string? script = NameParser.ScriptLanguage(native);
        if (script is "ja" or "ko" or "zh")
        {
            string nativeSuffix = script switch { "ja" => "映画", "ko" => "영화", _ => "电影" };
            tries.Add((script, $"{native} ({nativeSuffix})"));
            tries.Add((script, native));
        }
        if (item.Year != null) tries.Add((lang, $"{item.Title} ({item.Year} {suffix})"));
        tries.Add((lang, $"{item.Title} ({suffix})"));
        tries.Add((lang, item.Title));
        foreach ((string wikiLang, string title) in tries)
        {
            using JsonDocument? doc = await GetJsonAsync($"https://{wikiLang}.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(title.Replace(' ', '_'))}", cancel);
            if (doc == null) continue;
            JsonElement m = doc.RootElement;
            if (Str(m, "type") == "disambiguation") continue;
            string description = (Str(m, "description") ?? "").ToLowerInvariant();
            bool looksRight = title != item.Title || script != null || description.Contains("film") || description.Contains("movie") || description.Contains("série") || description.Contains("series") || description.Contains("película");
            if (!looksRight) continue;
            item.Plot ??= Empty(Str(m, "extract"));
            string? image = m.TryGetProperty("originalimage", out JsonElement oi) ? Str(oi, "source") : m.TryGetProperty("thumbnail", out JsonElement th) ? Str(th, "source") : null;
            if (item.Poster == null && image != null) item.Poster = await DownloadAsync(image, item.Id + "-poster", cancel);
            return true;
        }
        return false;
    }

    private async Task<bool> FanartAsync(VideoItem item, CancellationToken cancel)
    {
        string? key = item.TmdbId ?? item.ImdbId;
        if (key == null) return false;
        using JsonDocument? doc = await GetJsonAsync($"https://webservice.fanart.tv/v3/movies/{key}?api_key={S.FanartKey}", cancel);
        if (doc == null) return false;
        string? Url(string name) => doc.RootElement.TryGetProperty(name, out JsonElement a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0 ? Str(a[0], "url") : null;
        bool any = false;
        if (item.Fanart == null && Url("moviebackground") is string bg) { item.Fanart = await DownloadAsync(bg, item.Id + "-fanart", cancel); any = true; }
        if (item.Poster == null && Url("movieposter") is string ps) { item.Poster = await DownloadAsync(ps, item.Id + "-poster", cancel); any = true; }
        return any;
    }

    // ================================================================ TV

    private async Task ScrapeShowAsync(VideoShow show, VideoItem sample, CancellationToken cancel)
    {
        // tvshow.nfo and poster.jpg in the show's folder (one or two levels above the episode)
        if (S.UseNfo)
        {
            string? dir = sample.Folder;
            for (int up = 0; up < 2 && dir != null; up++, dir = Path.GetDirectoryName(dir))
            {
                string nfo = Path.Combine(dir, "tvshow.nfo");
                if (File.Exists(nfo))
                {
                    VideoItem tmp = new() { Kind = VideoKind.Movie, Title = show.Name };
                    if (ReadNfo(nfo, tmp))
                    {
                        show.Plot ??= tmp.Plot;
                        show.Year ??= tmp.Year;
                        show.Rating ??= tmp.Rating;
                        if (show.Genres.Count == 0) show.Genres = tmp.Genres;
                        show.TmdbId ??= tmp.TmdbId;
                        show.ImdbId ??= tmp.ImdbId;
                        show.TvmazeId ??= tmp.TvmazeId;
                    }
                }
                foreach (string n in new[] { "poster.jpg", "poster.png", "folder.jpg", "show.jpg" })
                    if (show.Poster == null && File.Exists(Path.Combine(dir, n)) && NameParser.SeasonOfFolder(Path.GetFileName(dir)) == null) show.Poster = Path.Combine(dir, n);
                foreach (string n in new[] { "fanart.jpg", "fanart.png", "backdrop.jpg" })
                    if (show.Fanart == null && File.Exists(Path.Combine(dir, n))) show.Fanart = Path.Combine(dir, n);
            }
        }

        string showKey = "show-" + VideoLibrary.MakeId(show.Name);
        if (S.TmdbKey.Length > 0)
        {
            string? id = show.TmdbId;
            if (id == null)
            {
                List<MatchCandidate> results = await TmdbSearchAsync(SearchName(show), show.Year, tv: true, cancel);
                id = Best(results, show.Name, show.Year)?.Id;
            }
            if (id != null)
            {
                using JsonDocument? doc = await TmdbAsync($"tv/{id}?append_to_response=external_ids&language={S.MetaLanguage}", cancel);
                if (doc != null)
                {
                    JsonElement m = doc.RootElement;
                    show.TmdbId = id;
                    show.DisplayName ??= Str(m, "name");
                    if (Str(m, "original_name") is string originalName && originalName != Str(m, "name")) show.OriginalName ??= originalName;
                    show.Year ??= YearOf(Str(m, "first_air_date"));
                    show.Plot ??= Empty(Str(m, "overview"));
                    if (show.Rating == null && Num(m, "vote_average") is double va and > 0) show.Rating = Math.Round(va, 1);
                    if (show.Genres.Count == 0) show.Genres = Names(m, "genres");
                    if (m.TryGetProperty("external_ids", out JsonElement ext)) show.ImdbId ??= Empty(Str(ext, "imdb_id"));
                    if (show.Poster == null && Str(m, "poster_path") is string pp) show.Poster = await DownloadAsync("https://image.tmdb.org/t/p/w500" + pp, showKey + "-poster", cancel);
                    if (show.Fanart == null && Str(m, "backdrop_path") is string bp) show.Fanart = await DownloadAsync("https://image.tmdb.org/t/p/w1280" + bp, showKey + "-fanart", cancel);
                }
            }
        }
        if (S.UseTvmaze && (show.Plot == null || show.Poster == null || show.TvmazeId == null))
        {
            JsonElement? found = null;
            using JsonDocument? doc = show.TvmazeId != null
                ? await GetJsonAsync($"https://api.tvmaze.com/shows/{show.TvmazeId}", cancel)
                : show.ImdbId != null ? await GetJsonAsync($"https://api.tvmaze.com/lookup/shows?imdb={show.ImdbId}", cancel)
                : await GetJsonAsync($"https://api.tvmaze.com/singlesearch/shows?q={Uri.EscapeDataString(SearchName(show))}", cancel);
            if (doc != null) found = doc.RootElement;
            if (found is JsonElement m && m.ValueKind == JsonValueKind.Object)
            {
                show.TvmazeId = Str(m, "id");
                show.Year ??= YearOf(Str(m, "premiered"));
                show.Plot ??= StripHtml(Str(m, "summary"));
                if (show.Rating == null && m.TryGetProperty("rating", out JsonElement r) && Num(r, "average") is double avg) show.Rating = avg;
                if (show.Genres.Count == 0 && m.TryGetProperty("genres", out JsonElement g) && g.ValueKind == JsonValueKind.Array)
                    show.Genres = g.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
                if (show.Poster == null && m.TryGetProperty("image", out JsonElement img) && img.ValueKind == JsonValueKind.Object && (Str(img, "original") ?? Str(img, "medium")) is string url)
                    show.Poster = await DownloadAsync(url, showKey + "-poster", cancel);
            }
        }
        show.Scraped = true;
    }

    private async Task ScrapeEpisodeAsync(VideoShow show, VideoItem item, List<string> sources, CancellationToken cancel)
    {
        if (item.Season == null || item.Episode == null) return;
        if (S.TmdbKey.Length > 0 && show.TmdbId != null)
        {
            using JsonDocument? doc = await TmdbAsync($"tv/{show.TmdbId}/season/{item.Season}/episode/{item.Episode}?language={S.MetaLanguage}", cancel);
            if (doc != null)
            {
                JsonElement m = doc.RootElement;
                item.EpisodeTitle ??= Empty(Str(m, "name"));
                item.Plot ??= Empty(Str(m, "overview"));
                item.Year ??= YearOf(Str(m, "air_date"));
                if (item.Rating == null && Num(m, "vote_average") is double va and > 0) { item.Rating = Math.Round(va, 1); item.RatingSource = "TMDB"; }
                if (item.Fanart == null && Str(m, "still_path") is string sp) item.Fanart = await DownloadAsync("https://image.tmdb.org/t/p/w780" + sp, item.Id + "-still", cancel);
                sources.Add("TMDB");
            }
        }
        if (S.UseTvmaze && show.TvmazeId != null && (item.EpisodeTitle == null || item.Plot == null))
        {
            using JsonDocument? doc = await GetJsonAsync($"https://api.tvmaze.com/shows/{show.TvmazeId}/episodebynumber?season={item.Season}&number={item.Episode}", cancel);
            if (doc != null && doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                JsonElement m = doc.RootElement;
                item.EpisodeTitle ??= Empty(Str(m, "name"));
                item.Plot ??= StripHtml(Str(m, "summary"));
                item.Year ??= YearOf(Str(m, "airdate"));
                if (item.Fanart == null && m.TryGetProperty("image", out JsonElement img) && img.ValueKind == JsonValueKind.Object && Str(img, "original") is string url)
                    item.Fanart = await DownloadAsync(url, item.Id + "-still", cancel);
                sources.Add("TVmaze");
            }
        }
        item.Poster ??= show.Poster;
    }

    // ================================================================ fixing a match by hand

    /// <summary>Search results from every source that is set up (for "Fix match").</summary>
    public async Task<List<MatchCandidate>> SearchAsync(string query, int? year, bool tv, CancellationToken cancel = default)
    {
        List<MatchCandidate> all = new();
        try
        {
            if (S.TmdbKey.Length > 0) all.AddRange(await TmdbSearchAsync(query, year, tv, cancel));
            if (S.OmdbKey.Length > 0)
            {
                using JsonDocument? doc = await GetJsonAsync($"https://www.omdbapi.com/?apikey={S.OmdbKey}&s={Uri.EscapeDataString(query)}&type={(tv ? "series" : "movie")}" + (year != null ? "&y=" + year : ""), cancel);
                if (doc != null && doc.RootElement.TryGetProperty("Search", out JsonElement list))
                    foreach (JsonElement r in list.EnumerateArray().Take(8))
                        all.Add(new MatchCandidate("OMDb", Str(r, "imdbID") ?? "", Str(r, "Title") ?? "", YearOf(Str(r, "Year")), null, NotNa(Str(r, "Poster")), tv));
            }
            if (S.UseImdb)
            {
                foreach (Imdb.Hit h in (await Imdb.SearchAsync(query + (year != null ? " " + year : ""), cancel)).Where(h => tv ? h.IsSeries : h.IsMovie).Take(8))
                    all.Add(new MatchCandidate("IMDb", h.Id, h.Title, h.Year, h.Cast, h.Image != null ? Imdb.Sized(h.Image, 342) : null, tv));
            }
            if (library.Mode == LibraryMode.Movies && S.UseAniList)
                all.AddRange((await AniListCandidatesAsync(query, tv, cancel)).Where(c => c.Tv == tv || NameParser.ScriptLanguage(query) == "ja"));
            if (tv && S.UseTvmaze)
            {
                using JsonDocument? doc = await GetJsonAsync($"https://api.tvmaze.com/search/shows?q={Uri.EscapeDataString(query)}", cancel);
                if (doc != null && doc.RootElement.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement r in doc.RootElement.EnumerateArray().Take(8))
                    {
                        if (!r.TryGetProperty("show", out JsonElement s)) continue;
                        string? img = s.TryGetProperty("image", out JsonElement i) && i.ValueKind == JsonValueKind.Object ? Str(i, "medium") : null;
                        all.Add(new MatchCandidate("TVmaze", Str(s, "id") ?? "", Str(s, "name") ?? "", YearOf(Str(s, "premiered")), StripHtml(Str(s, "summary")), img, true));
                    }
            }
            if (!tv && S.UseWikipedia && all.Count == 0)
            {
                using JsonDocument? doc = await GetJsonAsync($"https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=8&srsearch={Uri.EscapeDataString(query + " film")}", cancel);
                if (doc != null && doc.RootElement.TryGetProperty("query", out JsonElement q) && q.TryGetProperty("search", out JsonElement list))
                    foreach (JsonElement r in list.EnumerateArray())
                        all.Add(new MatchCandidate("Wikipedia", Str(r, "title") ?? "", Str(r, "title") ?? "", null, StripHtml(Str(r, "snippet")), null, false));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // network problem: whatever was found
        }
        return all;
    }

    /// <summary>The user chose the right movie or show: forget the old information and use this one.</summary>
    public async Task ApplyAsync(VideoItem item, MatchCandidate c, CancellationToken cancel = default)
    {
        await gate.WaitAsync(cancel);
        try
        {
            if (c.Source == "AniList" && c.Tv && item.Show != null)
            {
                VideoShow show = library.GetOrAddShow(item.Show);
                show.AnilistId = c.Id;
                show.Poster = null; show.Fanart = null; show.Plot = null; show.Rating = null; show.Genres = new();
                show.Locked = true;
                await AnimeShowAsync(show, item, cancel);
                foreach (VideoItem ep in library.Items.Where(i => i.Show == item.Show))
                {
                    ep.Poster = null; ep.Plot = null; ep.EpisodeTitle = null; ep.OriginalTitle = null; ep.Rating = null;
                    await AnimeEpisodeAsync(show, ep, new List<string>(), cancel);
                    ep.Scraped = true;
                }
            }
            else if (c.Source == "AniList")
            {
                item.Plot = null; item.Poster = null; item.Fanart = null; item.Rating = null; item.Genres = new();
                item.AnilistId = c.Id;
                item.OriginalTitle = c.OriginalTitle;
                await AniListMovieAsync(item, requireExact: false, cancel);
                item.MetaSource = "AniList";
            }
            else if (c.Tv && item.Show != null)
            {
                VideoShow show = library.GetOrAddShow(item.Show);
                show.Plot = null; show.Poster = null; show.Fanart = null; show.Rating = null; show.Genres = new();
                show.TmdbId = c.Source == "TMDB" ? c.Id : null;
                show.TvmazeId = c.Source == "TVmaze" ? c.Id : null;
                show.ImdbId = c.Source is "OMDb" or "IMDb" ? c.Id : null;
                show.Year = c.Year;
                show.Locked = true;
                await ScrapeShowAsync(show, item, cancel);
                if (show.Poster == null && c.PosterUrl != null) show.Poster = await DownloadAsync(c.PosterUrl, "show-" + VideoLibrary.MakeId(show.Name) + "-poster", cancel);
                foreach (VideoItem ep in library.Items.Where(i => i.Show == item.Show))
                {
                    ep.Poster = null; ep.Plot = null; ep.Fanart = null; ep.Rating = null;
                    await ScrapeEpisodeAsync(show, ep, new List<string>(), cancel);
                    ep.Scraped = true;
                }
            }
            else
            {
                item.Plot = null; item.Tagline = null; item.Poster = null; item.Fanart = null; item.Rating = null; item.Genres = new();
                item.Cast = new(); item.Director = null; item.RuntimeMin = null; item.Collection = null;
                item.TmdbId = null; item.ImdbId = null;
                item.Title = c.Title;
                item.Year = c.Year;
                List<string> sources = new();
                switch (c.Source)
                {
                    case "TMDB":
                        item.TmdbId = c.Id;
                        if (await TmdbMovieAsync(item, cancel)) sources.Add("TMDB");
                        if (S.OmdbKey.Length > 0 && await OmdbMovieAsync(item, cancel)) sources.Add("OMDb");
                        break;
                    case "OMDb":
                    case "IMDb":
                        item.ImdbId = c.Id;
                        if (c.Source == "IMDb") sources.Add("IMDb");
                        if (S.TmdbKey.Length > 0 && await TmdbMovieAsync(item, cancel)) sources.Add("TMDB");
                        if (S.OmdbKey.Length > 0 && await OmdbMovieAsync(item, cancel)) sources.Add("OMDb");
                        break;
                    default:
                        item.Plot = c.Overview;
                        if (await WikipediaAsync(item, cancel)) sources.Add("Wikipedia");
                        break;
                }
                if (item.Poster == null && c.PosterUrl != null) item.Poster = await DownloadAsync(c.PosterUrl, item.Id + "-poster", cancel);
                item.MetaSource = string.Join(" + ", sources);
            }
            item.Locked = true;
            item.Scraped = true;
        }
        finally
        {
            gate.Release();
        }
        library.Save();
        library.RaiseChanged();
    }

    // ================================================================ TMDB

    private async Task<List<MatchCandidate>> TmdbSearchAsync(string query, int? year, bool tv, CancellationToken cancel)
    {
        string yearPart = year == null ? "" : tv ? "&first_air_date_year=" + year : "&year=" + year;
        // A title in Japanese, Korean or Chinese is searched in its own language (TMDB matches it against the original titles better)
        string language = TmdbLanguageFor(query) ?? S.MetaLanguage;
        using JsonDocument? doc = await TmdbAsync($"search/{(tv ? "tv" : "movie")}?query={Uri.EscapeDataString(query)}{yearPart}&include_adult=false&language={language}", cancel);
        List<MatchCandidate> list = new();
        if (doc == null || !doc.RootElement.TryGetProperty("results", out JsonElement results)) return list;
        foreach (JsonElement r in results.EnumerateArray().Take(10))
        {
            string title = Str(r, tv ? "name" : "title") ?? "";
            int? y = YearOf(Str(r, tv ? "first_air_date" : "release_date"));
            string? poster = Str(r, "poster_path") is string p ? "https://image.tmdb.org/t/p/w342" + p : null;
            string? original = Str(r, tv ? "original_name" : "original_title");
            list.Add(new MatchCandidate("TMDB", Str(r, "id") ?? "", title, y, Empty(Str(r, "overview")), poster, tv, original != title ? original : null));
        }
        return list;
    }

    private async Task<JsonDocument?> TmdbAsync(string pathAndQuery, CancellationToken cancel)
    {
        string key = S.TmdbKey.Trim();
        bool bearer = key.Length > 60 && key.Contains('.');   // a "read access token" instead of an API key
        string url = "https://api.themoviedb.org/3/" + pathAndQuery + (bearer ? "" : (pathAndQuery.Contains('?') ? "&" : "?") + "api_key=" + key);
        return await GetJsonAsync(url, cancel, bearer ? key : null);
    }

    private static MatchCandidate? Best(List<MatchCandidate> results, string title, int? year)
    {
        if (results.Count == 0) return null;
        string want = Simplify(title);
        return results.OrderByDescending(r => (Simplify(r.Title) == want || Simplify(r.OriginalTitle ?? "") == want ? 4 : 0) + (year != null && r.Year == year ? 3 : 0) + (year != null && r.Year != null && Math.Abs(r.Year.Value - year.Value) == 1 ? 1 : 0))
            .ThenBy(r => results.IndexOf(r))
            .First();
    }

    private static string Simplify(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

    // ================================================================ helpers

    internal static async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken cancel, string? bearer = null)
        => await SendJsonAsync(HttpMethod.Get, url, cancel, bearer != null ? new AuthenticationHeaderValue("Bearer", bearer) : null, null);

    /// <summary>GET or POST (JSON body) with any authorization header (Discogs uses "Discogs token=…").</summary>
    internal static async Task<JsonDocument?> SendJsonAsync(HttpMethod method, string url, CancellationToken cancel, AuthenticationHeaderValue? auth, string? jsonBody)
    {
        try
        {
            using HttpRequestMessage request = new(method, url);
            if (auth != null) request.Headers.Authorization = auth;
            if (jsonBody != null) request.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode)
            {
                Log($"{request.RequestUri?.Host} answered {(int)response.StatusCode} {response.ReasonPhrase} for {Hide(url)}");
                return null;
            }
            string text = await response.Content.ReadAsStringAsync(cancel);
            return JsonDocument.Parse(text);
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

    /// <summary>Saves a picture in the art folder and returns its path (null if it could not be downloaded).</summary>
    /// <summary>A picture's bytes (null: it couldn't be downloaded).</summary>
    public static async Task<byte[]?> GetBytesAsync(string url, CancellationToken cancel = default)
    {
        try
        {
            byte[] data = await Http.GetByteArrayAsync(url, cancel);
            return data.Length < 200 ? null : data;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> DownloadAsync(string url, string name, CancellationToken cancel)
    {
        try
        {
            Directory.CreateDirectory(VideoLibrary.ArtDir);
            string ext = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
            if (ext is not (".jpg" or ".jpeg" or ".png" or ".webp")) ext = ".jpg";
            string file = Path.Combine(VideoLibrary.ArtDir, name + ext);
            byte[] data = await Http.GetByteArrayAsync(url, cancel);
            if (data.Length < 200) return null;
            await File.WriteAllBytesAsync(file, data, cancel);
            return file;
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

    internal static string? Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out JsonElement v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    private static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d : null;

    private static List<string> Names(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => Str(x, "name") ?? "").Where(x => x.Length > 0).ToList()
            : new List<string>();

    private static int? YearOf(string? date) =>
        date != null && date.Length >= 4 && int.TryParse(date[..4], out int y) && y > 1880 ? y : null;

    private static string? Empty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? NotNa(string? s) => string.IsNullOrWhiteSpace(s) || s == "N/A" ? null : s;

    private static string? StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        string t = Regex.Replace(html, "<[^>]+>", "");
        return System.Net.WebUtility.HtmlDecode(t).Trim() is { Length: > 0 } s ? s : null;
    }
}
