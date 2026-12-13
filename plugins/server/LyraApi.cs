using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LyraServer;

/// <summary>
/// Lyra's own API (/lyra/v1/...), for Lyra's own apps: what the server has, and the videos — Lyra's music videos and
/// concerts, Atlas' films, shows and anime — with their information, pictures and streams. The same sign-in as the
/// Subsonic API (u and p, or u, t and s), or the "Authorization: Basic" header. Answers are JSON.
///
///   GET /lyra/v1/info
///   GET /lyra/v1/works?composer=&amp;form=&amp;query=   · GET /lyra/v1/works/{id}   (classical works, by part and movement)
///   GET /lyra/v1/videos?library=music|atlas&amp;kind=Movie&amp;show=...&amp;offset=0&amp;count=100&amp;query=...
///   GET /lyra/v1/videos/{id}
///   GET /lyra/v1/videos/{id}/stream?part=0      (ranges: seeking)
///   GET /lyra/v1/videos/{id}/stream?part=0&amp;convert=1&amp;start=95.5&amp;height=720&amp;audio=-1
///       (H.264 + AAC in MPEG-TS, made while it's sent: for players that can't play the file; seeking asks again)
///   GET /lyra/v1/videos/{id}/probe?part=0       (its length, its subtitle files)
///   GET /lyra/v1/videos/{id}/subtitle?part=0&amp;i=0
///   GET /lyra/v1/videos/{id}/poster?size=600 · /fanart?size=1280
/// </summary>
public sealed class LyraApi
{
    private readonly Server server;
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };

    public LyraApi(Server server) => this.server = server;

    public async Task HandleAsync(HttpContext context)
    {
        if (!SignedIn(context))
        {
            context.Response.StatusCode = 401;
            context.Response.Headers.WWWAuthenticate = "Basic realm=\"Lyra\"";
            return;
        }
        string path = ((context.Request.RouteValues["path"] as string) ?? "").Trim('/');
        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        IQueryCollection q = context.Request.Query;
        int Int(string key, int fallback) => int.TryParse(q[key], out int n) ? n : fallback;

        if (parts.Length == 1 && parts[0] == "info")
        {
            await WriteJson(context, new
            {
                name = server.Settings.Name, server = "lyra", version = "1.0.0", app = server.Settings.AppVersion,
                music = new { songs = server.Music.SongCount, albums = server.Music.AlbumCount, artists = server.Music.ArtistCount },
                videos = new
                {
                    music = server.Videos.All.Count(v => v.IsMusic),
                    atlas = server.Videos.All.Count(v => !v.IsMusic),
                },
                subsonic = "/rest", transcoding = new[] { "opus", "mp3" },
            });
            return;
        }
        if (parts.Length >= 1 && parts[0] == "works")
        {
            await WorksAsync(context, parts, q);
            return;
        }
        if (parts.Length >= 1 && parts[0] == "videos")
        {
            if (parts.Length == 1)
            {
                string library = q["library"].ToString(), kind = q["kind"].ToString(), show = q["show"].ToString(), query = q["query"].ToString();
                IEnumerable<Video> pool = server.Videos.All.Where(v =>
                    (library.Length == 0 || v.Library == library) && (kind.Length == 0 || v.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                    && (show.Length == 0 || v.Show.Equals(show, StringComparison.OrdinalIgnoreCase))
                    && MusicIndex.Matches(query, v.Title, v.OriginalTitle, v.Artist, v.Show));
                List<Video> list = pool.OrderBy(v => v.Show).ThenBy(v => v.Season).ThenBy(v => v.Episode).ThenBy(v => v.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                int offset = Math.Max(0, Int("offset", 0)), count = Math.Clamp(Int("count", 500), 1, 5000);
                await WriteJson(context, new { total = list.Count, offset, videos = list.Skip(offset).Take(count).Select(Brief).ToList() });
                return;
            }
            Video? v = server.Videos.Get(parts[1]);
            if (v == null) { context.Response.StatusCode = 404; return; }
            if (parts.Length == 2)
            {
                await WriteJson(context, Full(v));
                return;
            }
            switch (parts[2])
            {
                case "stream":
                {
                    int part = Int("part", v.PlayableParts.FirstOrDefault(-1));
                    if (!v.PlayableParts.Contains(part)) { context.Response.StatusCode = 404; return; }
                    string file = v.Parts[part].Path;
                    // convert=1: converted while watched (a phone that can't play it as it is), from start= seconds
                    if (q["convert"] == "1")
                    {
                        double start = double.TryParse(q["start"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sec) ? Math.Max(0, sec) : 0;
                        await server.Media.SendLiveVideoAsync(context, file, start, Int("height", 1080), Int("audio", -1));
                        return;
                    }
                    server.StreamChanged(1, "Lyra");
                    try { await Results.File(file, MediaFiles.ContentType(Path.GetExtension(file).TrimStart('.')), enableRangeProcessing: true).ExecuteAsync(context); }
                    finally { server.StreamChanged(-1, ""); }
                    return;
                }
                case "probe":
                {
                    // what a phone needs to play it: its length (shown when it's converted), and its subtitle files
                    int part = Int("part", v.PlayableParts.FirstOrDefault(-1));
                    if (!v.PlayableParts.Contains(part)) { context.Response.StatusCode = 404; return; }
                    string file = v.Parts[part].Path;
                    List<string> subtitles = MediaFiles.SubtitlesBeside(file);
                    string stem = Path.GetFileNameWithoutExtension(file);
                    await WriteJson(context, new
                    {
                        durationMs = await server.Media.DurationAsync(file),
                        container = Path.GetExtension(file).TrimStart('.').ToLowerInvariant(),
                        subtitles = subtitles.Select((f, i) =>
                        {
                            string middle = Path.GetFileNameWithoutExtension(f);
                            middle = middle.Length > stem.Length ? middle[stem.Length..].Trim('.', ' ', '_', '-') : "";
                            return new { index = i, label = middle.Length > 0 ? middle : Path.GetExtension(f).TrimStart('.').ToUpperInvariant(), format = Path.GetExtension(f).TrimStart('.').ToLowerInvariant() };
                        }).ToList(),
                    });
                    return;
                }
                case "subtitle":
                {
                    int part = Int("part", v.PlayableParts.FirstOrDefault(-1));
                    if (!v.PlayableParts.Contains(part)) { context.Response.StatusCode = 404; return; }
                    List<string> subtitles = MediaFiles.SubtitlesBeside(v.Parts[part].Path);
                    int index = Int("i", 0);
                    if (index < 0 || index >= subtitles.Count) { context.Response.StatusCode = 404; return; }
                    string sub = subtitles[index];
                    string type = Path.GetExtension(sub).ToLowerInvariant() switch { ".vtt" => "text/vtt", ".srt" => "application/x-subrip", _ => "text/x-ssa" };
                    await Results.File(sub, type + "; charset=utf-8").ExecuteAsync(context);
                    return;
                }
                case "poster":
                case "fanart":
                {
                    string picture = parts[2] == "poster" ? v.Poster : v.Fanart;
                    byte[]? bytes = server.Media.Picture(v.Id + ":" + parts[2], () => MediaFiles.FileBytes(picture), server.Media.CoverSize(Int("size", 0)));
                    if (bytes == null) { context.Response.StatusCode = 404; return; }
                    context.Response.ContentType = MediaFiles.PictureType(bytes);
                    context.Response.Headers.CacheControl = "public, max-age=604800";
                    await context.Response.Body.WriteAsync(bytes);
                    return;
                }
            }
        }
        context.Response.StatusCode = 404;
    }

    // ---------------------------------------------------------------- classical works

    /// <summary>What a kind of work's levels are called: its parts (part | act) and pieces (movement | number | song).</summary>
    private static (string Section, string Item) Nouns(string form) => (
        form is "opera" or "ballet" ? "act" : "part",
        form is "opera" or "ballet" or "passion" or "oratorio" or "cantata" ? "number" : form == "song" ? "song" : "movement");

    private sealed record WorkGroup(string Id, string Composer, string Title, string Form, List<Song> Songs);

    private List<WorkGroup> Works() => server.Music.Songs.Where(s => s.Work.Length > 0)
        .GroupBy(s => (s.Composer + "\u0001" + s.Work).ToLowerInvariant())
        .Select(g =>
        {
            Song first = g.First();
            string form = g.Select(s => s.Form).FirstOrDefault(f => f.Length > 0) ?? "other";
            return new WorkGroup(MusicIndex.IdOf("wk-", g.Key), first.Composer, first.Work, form, g.ToList());
        })
        .OrderBy(w => w.Composer, StringComparer.CurrentCultureIgnoreCase).ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    /// <summary>
    ///   GET /lyra/v1/works?composer=…&amp;form=opera&amp;query=…   the works (composer, title, kind, recordings, parts)
    ///   GET /lyra/v1/works/{id}                                each recording's songs, by part (act), in order
    /// </summary>
    private async Task WorksAsync(HttpContext context, string[] parts, IQueryCollection q)
    {
        List<WorkGroup> works = Works();
        if (parts.Length == 1)
        {
            string composer = q["composer"].ToString(), form = q["form"].ToString(), query = q["query"].ToString();
            var list = works.Where(w => (composer.Length == 0 || w.Composer.Equals(composer, StringComparison.OrdinalIgnoreCase))
                    && (form.Length == 0 || w.Form == form) && MusicIndex.Matches(query, w.Title, w.Composer))
                .Select(w =>
                {
                    (string sectionNoun, string itemNoun) = Nouns(w.Form);
                    return new
                    {
                        id = w.Id, composer = w.Composer, title = w.Title, form = w.Form, sectionNoun, itemNoun,
                        recordings = w.Songs.Select(s => s.AlbumId).Distinct().Count(),
                        sections = w.Songs.Select(s => s.Section).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        coverArt = w.Songs[0].AlbumId,
                    };
                }).ToList();
            await WriteJson(context, new { total = list.Count, works = list });
            return;
        }
        WorkGroup? work = works.FirstOrDefault(w => w.Id == parts[1]);
        if (work == null) { context.Response.StatusCode = 404; return; }
        (string sNoun, string iNoun) = Nouns(work.Form);
        await WriteJson(context, new
        {
            id = work.Id, composer = work.Composer, title = work.Title, form = work.Form, sectionNoun = sNoun, itemNoun = iNoun,
            recordings = work.Songs.GroupBy(s => s.AlbumId).Select(g =>
            {
                List<Song> songs = g.OrderBy(s => s.Disc).ThenBy(s => s.Track).ToList();
                Album? album = server.Music.GetAlbum(g.Key);
                return new
                {
                    albumId = g.Key, album = album?.Name ?? songs[0].Album, artist = album?.Artist ?? songs[0].AlbumArtist, year = album?.Year ?? 0,
                    // the parts in order, each with its pieces ("" = a work without parts)
                    sections = songs.GroupBy(s => s.Section, StringComparer.OrdinalIgnoreCase).Select(sec => new
                    {
                        name = sec.Key,
                        songs = sec.Select(s => new { id = s.Id, number = s.Movement > 0 ? s.Movement : (int?)null, name = s.MovementName.Length > 0 ? s.MovementName : s.Title, track = s.Track, disc = s.Disc }).ToList(),
                    }).ToList(),
                };
            }).ToList(),
        });
    }

    private static object Brief(Video v) => new
    {
        id = v.Id, library = v.Library, kind = v.Kind, title = v.Title, originalTitle = Nullable(v.OriginalTitle), artist = Nullable(v.Artist),
        year = v.Year > 0 ? v.Year : (int?)null, show = Nullable(v.Show), season = v.Season > 0 ? v.Season : (int?)null,
        episode = v.Episode > 0 ? v.Episode : (int?)null, episodeTitle = Nullable(v.EpisodeTitle), collection = Nullable(v.Collection),
        runtimeMin = v.RuntimeMin > 0 ? v.RuntimeMin : (int?)null, rating = v.Rating > 0 ? v.Rating : (double?)null,
        hasPoster = v.Poster.Length > 0, hasFanart = v.Fanart.Length > 0, playable = v.Playable, watched = v.Watched, favorite = v.Favorite,
        resumeMs = v.ResumeMs > 0 ? v.ResumeMs : (long?)null, added = v.Added == DateTime.MinValue ? null : Response.Iso(v.Added),
    };

    private object Full(Video v) => new
    {
        video = Brief(v), plot = Nullable(v.Plot), director = Nullable(v.Director), genres = v.Genres, cast = v.Cast,
        parts = v.Parts.Select((p, i) => new { index = i, label = p.Label, playable = v.PlayableParts.Contains(i), kind = p.Source }).ToList(),
        songs = v.SongUrls.Select(u => MusicIndex.IdOf("tr-", u)).Where(id => server.Music.GetSong(id) != null).ToList(),
    };

    private static string? Nullable(string text) => text.Length == 0 ? null : text;

    private static async Task WriteJson(HttpContext context, object value)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(value, Options));
    }

    /// <summary>The same user and password as the Subsonic API's (query: u + p or t + s; or Basic).</summary>
    private bool SignedIn(HttpContext context)
    {
        string user = context.Request.Query["u"].ToString(), password = context.Request.Query["p"].ToString();
        string token = context.Request.Query["t"].ToString(), salt = context.Request.Query["s"].ToString();
        string header = context.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string pair = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
                int colon = pair.IndexOf(':');
                if (colon > 0) { user = pair[..colon]; password = pair[(colon + 1)..]; }
            }
            catch { /* not Basic */ }
        }
        if (!string.Equals(user, server.Settings.User, StringComparison.OrdinalIgnoreCase)) return false;
        if (token.Length > 0 && salt.Length > 0)
            return string.Equals(Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(server.Settings.Password + salt))), token, StringComparison.OrdinalIgnoreCase);
        if (password.StartsWith("enc:", StringComparison.OrdinalIgnoreCase))
        {
            try { password = Encoding.UTF8.GetString(Convert.FromHexString(password[4..])); } catch { return false; }
        }
        return password.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(server.Settings.Password));
    }
}
