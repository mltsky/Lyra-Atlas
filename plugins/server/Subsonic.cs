using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LyraServer;

/// <summary>
/// The Subsonic API (1.16.1, with OpenSubsonic's extensions: synced lyrics, form POST), as Subsonic apps use it:
/// browsing by artists, albums, folders (Lyra's categories) and genres, lists (newest, random, by year...), search
/// (an empty search lists everything, as some apps sync that way), favorites and ratings (kept in Lyra), playlists
/// (Lyra's), pictures, lyrics, streaming (as it is, or converted) and music videos.
/// </summary>
public sealed class Subsonic
{
    private readonly Server server;
    private MusicIndex Music => server.Music;

    public Subsonic(Server server) => this.server = server;

    private sealed class Ask
    {
        private readonly Dictionary<string, List<string>> values = new(StringComparer.OrdinalIgnoreCase);

        public static async Task<Ask> ReadAsync(HttpContext context)
        {
            Ask a = new();
            foreach ((string key, Microsoft.Extensions.Primitives.StringValues v) in context.Request.Query)
                a.values[key] = v.Where(x => x != null).Select(x => x!).ToList();
            if (HttpMethods.IsPost(context.Request.Method) && context.Request.HasFormContentType)
            {
                IFormCollection form = await context.Request.ReadFormAsync();
                foreach ((string key, Microsoft.Extensions.Primitives.StringValues v) in form)
                {
                    if (!a.values.TryGetValue(key, out List<string>? list)) a.values[key] = list = new();
                    list.AddRange(v.Where(x => x != null).Select(x => x!));
                }
            }
            return a;
        }

        public string this[string key] => values.TryGetValue(key, out List<string>? v) && v.Count > 0 ? v[0] : "";
        public IReadOnlyList<string> All(string key) => values.TryGetValue(key, out List<string>? v) ? v : Array.Empty<string>();
        public int Int(string key, int fallback) => int.TryParse(this[key], out int n) ? n : fallback;
    }

    private sealed class Failure : Exception
    {
        public int Code { get; }
        public Failure(int code, string message) : base(message) => Code = code;
    }

    public async Task HandleAsync(HttpContext context)
    {
        string method = ((context.Request.RouteValues["method"] as string) ?? "").Replace(".view", "", StringComparison.OrdinalIgnoreCase);
        Ask p = await Ask.ReadAsync(context);
        string format = p["f"].ToLowerInvariant();
        try
        {
            CheckUser(p);
            Node? answer = await AnswerAsync(method, p, context);
            if (answer == null) return;   // (a file was sent)
            await Response.WriteAsync(context, answer, format, p["callback"]);
        }
        catch (Failure f)
        {
            Node root = Response.Root(ok: false);
            root["error"] = new Node { ["code"] = f.Code, ["message"] = f.Message };
            await Response.WriteAsync(context, root, format, p["callback"]);
        }
        catch (OperationCanceledException) { /* the app went away */ }
        catch (Exception ex)
        {
            Log.Write($"{method}: {ex}");
            if (context.Response.HasStarted) return;
            Node root = Response.Root(ok: false);
            root["error"] = new Node { ["code"] = 0, ["message"] = ex.Message };
            await Response.WriteAsync(context, root, format, p["callback"]);
        }
    }

    /// <summary>The user name and password: as they are ("enc:" hex), or a token (md5 of the password and a salt).</summary>
    private void CheckUser(Ask p)
    {
        string user = p["u"];
        if (user.Length == 0) throw new Failure(10, "Required parameter is missing: u");
        bool ok = false;
        if (p["t"].Length > 0 && p["s"].Length > 0)
        {
            string expected = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(server.Settings.Password + p["s"]))).ToLowerInvariant();
            ok = string.Equals(expected, p["t"], StringComparison.OrdinalIgnoreCase);
        }
        else if (p["p"].Length > 0)
        {
            string given = p["p"];
            if (given.StartsWith("enc:", StringComparison.OrdinalIgnoreCase))
            {
                try { given = Encoding.UTF8.GetString(Convert.FromHexString(given[4..])); }
                catch { given = ""; }
            }
            ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(server.Settings.Password));
        }
        else throw new Failure(10, "Required parameter is missing: p or t and s");
        if (!ok || !string.Equals(user, server.Settings.User, StringComparison.OrdinalIgnoreCase))
            throw new Failure(40, "Wrong username or password");
    }

    private static Node With(string key, object? value)
    {
        Node root = Response.Root();
        root[key] = value;
        return root;
    }

    private async Task<Node?> AnswerAsync(string method, Ask p, HttpContext context)
    {
        switch (method)
        {
            case "ping":
                return Response.Root();
            case "getLicense":
                return With("license", new Node { ["valid"] = true, ["email"] = "lyra@localhost", ["licenseExpires"] = "2099-12-31T00:00:00.000Z" });
            case "getOpenSubsonicExtensions":
                return With("openSubsonicExtensions", new List<Node>
                {
                    new() { ["name"] = "songLyrics", ["versions"] = new[] { 1 } },
                    new() { ["name"] = "formPost", ["versions"] = new[] { 1 } },
                });
            case "getMusicFolders":
                return With("musicFolders", new Node { ["musicFolder"] = Music.Folders.Select(f => new Node { ["id"] = f.Id, ["name"] = f.Name }).ToList() });
            case "getUser":
                return With("user", new Node
                {
                    ["username"] = server.Settings.User, ["scrobblingEnabled"] = true, ["adminRole"] = false, ["settingsRole"] = false,
                    ["downloadRole"] = true, ["uploadRole"] = false, ["playlistRole"] = false, ["coverArtRole"] = true, ["commentRole"] = false,
                    ["podcastRole"] = false, ["streamRole"] = true, ["jukeboxRole"] = false, ["shareRole"] = false, ["videoConversionRole"] = false,
                    ["folder"] = Music.Folders.Select(f => f.Id).ToArray(),
                });
            case "getScanStatus":
            case "startScan":
                return With("scanStatus", new Node { ["scanning"] = Music.Scanning, ["count"] = Music.SongCount });

            case "getIndexes":
                return With("indexes", new Node
                {
                    ["lastModified"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["ignoredArticles"] = "The",
                    ["index"] = Indexed(ArtistsIn(p["musicFolderId"]), a => new Node { ["id"] = a.Id, ["name"] = a.Name, ["albumCount"] = a.Albums.Count }),
                });
            case "getArtists":
                return With("artists", new Node
                {
                    ["ignoredArticles"] = "The",
                    ["index"] = Indexed(ArtistsIn(p["musicFolderId"]), ArtistNode),
                });
            case "getMusicDirectory":
                return With("directory", Directory(p["id"]));
            case "getArtist":
            {
                Artist a = Music.GetArtist(p["id"]) ?? throw new Failure(70, "Artist not found");
                Node node = ArtistNode(a);
                node["album"] = a.Albums.Select(AlbumNode).ToList();
                return With("artist", node);
            }
            case "getAlbum":
            {
                Album a = Music.GetAlbum(p["id"]) ?? throw new Failure(70, "Album not found");
                Node node = AlbumNode(a);
                node["song"] = a.Songs.Select(SongNode).ToList();
                return With("album", node);
            }
            case "getSong":
                return With("song", SongNode(Music.GetSong(p["id"]) ?? throw new Failure(70, "Song not found")));
            case "getArtistInfo":
            case "getArtistInfo2":
                return With(method == "getArtistInfo" ? "artistInfo" : "artistInfo2", new Node());
            case "getAlbumInfo":
            case "getAlbumInfo2":
                return With("albumInfo", new Node());
            case "getGenres":
                return With("genres", new Node
                {
                    ["genre"] = Music.Songs.Where(s => s.Genre.Length > 0).GroupBy(s => s.Genre, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                        .Select(g => new Node { ["songCount"] = g.Count(), ["albumCount"] = g.Select(s => s.AlbumId).Distinct().Count(), ["value"] = g.Key })
                        .ToList(),
                });

            case "getAlbumList":
            case "getAlbumList2":
            {
                List<Album> list = AlbumList(p);
                return method == "getAlbumList"
                    ? With("albumList", new Node { ["album"] = list.Select(AlbumAsChild).ToList() })
                    : With("albumList2", new Node { ["album"] = list.Select(AlbumNode).ToList() });
            }
            case "getRandomSongs":
            {
                int size = Math.Clamp(p.Int("size", 10), 1, 500);
                IEnumerable<Song> pool = SongsIn(p["musicFolderId"]);
                if (p["genre"].Length > 0) pool = pool.Where(s => s.Genre.Equals(p["genre"], StringComparison.OrdinalIgnoreCase));
                int from = p.Int("fromYear", 0), to = p.Int("toYear", 9999);
                pool = pool.Where(s => (from == 0 && to == 9999) || (s.Year >= from && s.Year <= to));
                return With("randomSongs", new Node { ["song"] = pool.OrderBy(_ => Random.Shared.Next()).Take(size).Select(SongNode).ToList() });
            }
            case "getSongsByGenre":
            {
                int count = Math.Clamp(p.Int("count", 10), 1, 500), offset = Math.Max(0, p.Int("offset", 0));
                List<Song> found = SongsIn(p["musicFolderId"]).Where(s => s.Genre.Equals(p["genre"], StringComparison.OrdinalIgnoreCase)).Skip(offset).Take(count).ToList();
                return With("songsByGenre", new Node { ["song"] = found.Select(SongNode).ToList() });
            }
            case "getTopSongs":
            {
                int count = Math.Clamp(p.Int("count", 50), 1, 500);
                List<Song> top = Music.Songs.Where(s => s.Artist.Equals(p["artist"], StringComparison.OrdinalIgnoreCase) || s.AlbumArtist.Equals(p["artist"], StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(s => s.Favorite).ThenByDescending(s => s.Rating).Take(count).ToList();
                return With("topSongs", new Node { ["song"] = top.Select(SongNode).ToList() });
            }
            case "getSimilarSongs":
            case "getSimilarSongs2":
            {
                int count = Math.Clamp(p.Int("count", 50), 1, 500);
                string artistId = Music.GetSong(p["id"])?.ArtistId ?? Music.GetAlbum(p["id"])?.ArtistId ?? p["id"];
                string genre = Music.GetSong(p["id"])?.Genre ?? Music.GetAlbum(p["id"])?.Genre ?? Music.GetArtist(p["id"])?.Albums.FirstOrDefault()?.Genre ?? "";
                List<Song> similar = Music.Songs.Where(s => s.ArtistId != artistId && genre.Length > 0 && s.Genre.Equals(genre, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(_ => Random.Shared.Next()).Take(count).ToList();
                return With(method == "getSimilarSongs" ? "similarSongs" : "similarSongs2", new Node { ["song"] = similar.Select(SongNode).ToList() });
            }

            case "search2":
            case "search3":
                return Search(p, method == "search3");

            case "getStarred":
            case "getStarred2":
                return With(method == "getStarred" ? "starred" : "starred2", new Node
                {
                    ["artist"] = new List<Node>(),
                    ["album"] = new List<Node>(),
                    ["song"] = SongsIn(p["musicFolderId"]).Where(s => s.Favorite).Select(SongNode).ToList(),
                });
            case "star":
            case "unstar":
            {
                foreach (string id in p.All("id"))
                    if (Music.GetSong(id) is { } s)
                    {
                        s.Favorite = method == "star";
                        await server.AskAsync("set_favorite", new() { ["url"] = s.Url, ["value"] = s.Favorite });
                    }
                return Response.Root();
            }
            case "setRating":
            {
                Song s = Music.GetSong(p["id"]) ?? throw new Failure(70, "Song not found");
                s.Rating = Math.Clamp(p.Int("rating", 0), 0, 5);
                await server.AskAsync("set_rating", new() { ["url"] = s.Url, ["rating"] = s.Rating });
                return Response.Root();
            }
            case "scrobble":
            {
                if (Music.GetSong(p["id"]) is { } s && p["submission"] != "false")
                    _ = server.AskAsync("played", new() { ["url"] = s.Url }, 5);
                return Response.Root();
            }
            case "getNowPlaying":
                return With("nowPlaying", new Node());

            case "getPlaylists":
                return With("playlists", new Node { ["playlist"] = (await Playlists()).Select(pl => PlaylistNode(pl.Id, pl.Name, pl.Songs)).ToList() });
            case "getPlaylist":
            {
                (string Id, string Name, List<Song> Songs) pl = (await Playlists()).FirstOrDefault(x => x.Id == p["id"]);
                if (pl.Id == null) throw new Failure(70, "Playlist not found");
                Node node = PlaylistNode(pl.Id, pl.Name, pl.Songs);
                node["entry"] = pl.Songs.Select(SongNode).ToList();
                return With("playlist", node);
            }
            case "createPlaylist":
            case "updatePlaylist":
            case "deletePlaylist":
                throw new Failure(50, "Playlists are made in Lyra");

            case "getLyrics":
            {
                Song? s = Music.Songs.FirstOrDefault(x => MusicIndex.Fold(x.Title) == MusicIndex.Fold(p["title"])
                    && (p["artist"].Length == 0 || MusicIndex.Fold(x.Artist) == MusicIndex.Fold(p["artist"])));
                var lyrics = s == null ? null : MediaFiles.Lyrics(s);
                return With("lyrics", new Node().Put("artist", s?.Artist).Put("title", s?.Title).Put("value", lyrics?.Plain));
            }
            case "getLyricsBySongId":
            {
                Song s = Music.GetSong(p["id"]) ?? throw new Failure(70, "Song not found");
                var lyrics = MediaFiles.Lyrics(s);
                List<Node> list = new();
                if (lyrics is { } l)
                    list.Add(new Node
                    {
                        ["displayArtist"] = s.Artist, ["displayTitle"] = s.Title, ["lang"] = "xxx", ["synced"] = l.Synced, ["offset"] = 0,
                        ["line"] = l.Lines.Select(x => l.Synced ? new Node { ["start"] = x.StartMs, ["value"] = x.Text } : new Node { ["value"] = x.Text }).ToList(),
                    });
                return With("lyricsList", new Node { ["structuredLyrics"] = list });
            }

            case "getCoverArt":
                await SendPictureAsync(context, p["id"], p.Int("size", 0));
                return null;
            case "stream":
                await StreamAsync(context, p, download: false);
                return null;
            case "download":
                await StreamAsync(context, p, download: true);
                return null;
            case "getVideos":
                return With("videos", new Node
                {
                    ["video"] = server.Videos.All.Where(v => v.IsMusic && v.Playable).Select(VideoNode).ToList(),
                });
            case "getVideoInfo":
            {
                Video v = server.Videos.Get(p["id"]) ?? throw new Failure(70, "Video not found");
                return With("videoInfo", new Node { ["id"] = v.Id });
            }
            case "getPlayQueue":
                return Response.Root();
            case "savePlayQueue":
                return Response.Root();
            case "getInternetRadioStations":
                return With("internetRadioStations", new Node());
            case "getPodcasts":
                return With("podcasts", new Node());
            case "getNewestPodcasts":
                return With("newestPodcasts", new Node());
            case "getBookmarks":
                return With("bookmarks", new Node());
            case "getShares":
                return With("shares", new Node());
            case "getChatMessages":
                return With("chatMessages", new Node());
            default:
                throw new Failure(0, "Not supported by Lyra: " + method);
        }
    }

    // ---------------------------------------------------------------- lists

    private IEnumerable<Song> SongsIn(string folderId)
    {
        string category = Music.CategoryOfFolder(folderId);
        return category.Length == 0 ? Music.Songs : Music.Songs.Where(s => s.Category == category);
    }

    private IEnumerable<Album> AlbumsIn(string folderId)
    {
        string category = Music.CategoryOfFolder(folderId);
        return category.Length == 0 ? Music.Albums : Music.Albums.Where(a => a.Category == category);
    }

    private IEnumerable<Artist> ArtistsIn(string folderId)
    {
        string category = Music.CategoryOfFolder(folderId);
        return category.Length == 0 ? Music.Artists : Music.Artists.Where(a => a.Albums.Any(al => al.Category == category));
    }

    private static List<Node> Indexed(IEnumerable<Artist> artists, Func<Artist, Node> node) =>
        artists.GroupBy(a =>
        {
            string name = MusicIndex.SortName(a.Name).Trim();
            char first = name.Length > 0 ? char.ToUpperInvariant(MusicIndex.Fold(name[..1]).FirstOrDefault()) : '#';
            return char.IsLetter(first) && first < 128 ? first.ToString() : "#";
        })
        .OrderBy(g => g.Key == "#" ? "~" : g.Key, StringComparer.Ordinal)
        .Select(g => new Node { ["name"] = g.Key, ["artist"] = g.Select(node).ToList() })
        .ToList();

    private List<Album> AlbumList(Ask p)
    {
        int size = Math.Clamp(p.Int("size", 10), 1, 500), offset = Math.Max(0, p.Int("offset", 0));
        IEnumerable<Album> pool = AlbumsIn(p["musicFolderId"]);
        DateTime Added(Album a) => a.Songs.Select(s => Music.DetailsOf(s)?.Created ?? DateTime.MinValue).DefaultIfEmpty(DateTime.MinValue).Max();
        IEnumerable<Album> sorted = p["type"] switch
        {
            "random" => pool.OrderBy(_ => Random.Shared.Next()),
            "newest" or "recent" or "frequent" => pool.OrderByDescending(Added),
            "highest" => pool.OrderByDescending(a => a.Songs.Average(s => s.Rating)),
            "alphabeticalByName" => pool.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            "alphabeticalByArtist" => pool.OrderBy(a => MusicIndex.SortName(a.Artist), StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Year),
            "starred" => pool.Where(a => a.Songs.All(s => s.Favorite)),
            "byYear" => YearRange(pool, p.Int("fromYear", 0), p.Int("toYear", 9999)),
            "byGenre" => pool.Where(a => a.Genre.Equals(p["genre"], StringComparison.OrdinalIgnoreCase) || a.Songs.Any(s => s.Genre.Equals(p["genre"], StringComparison.OrdinalIgnoreCase))),
            _ => pool.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        return sorted.Skip(offset).Take(size).ToList();
    }

    private static IEnumerable<Album> YearRange(IEnumerable<Album> pool, int from, int to) =>
        from <= to
            ? pool.Where(a => a.Year >= from && a.Year <= to).OrderBy(a => a.Year)
            : pool.Where(a => a.Year >= to && a.Year <= from).OrderByDescending(a => a.Year);

    private Node Search(Ask p, bool three)
    {
        string query = p["query"].Trim().Trim('"').Trim();
        if (query == "*") query = "";
        int artistCount = Math.Clamp(p.Int("artistCount", 20), 0, 100000), artistOffset = Math.Max(0, p.Int("artistOffset", 0));
        int albumCount = Math.Clamp(p.Int("albumCount", 20), 0, 100000), albumOffset = Math.Max(0, p.Int("albumOffset", 0));
        int songCount = Math.Clamp(p.Int("songCount", 20), 0, 100000), songOffset = Math.Max(0, p.Int("songOffset", 0));
        string folder = p["musicFolderId"];
        List<Artist> artists = ArtistsIn(folder).Where(a => MusicIndex.Matches(query, a.Name)).Skip(artistOffset).Take(artistCount).ToList();
        List<Album> albums = AlbumsIn(folder).Where(a => MusicIndex.Matches(query, a.Name, a.Artist)).Skip(albumOffset).Take(albumCount).ToList();
        List<Song> songs = SongsIn(folder).Where(s => MusicIndex.Matches(query, s.Title, s.Artist, s.Album)).Skip(songOffset).Take(songCount).ToList();
        return With(three ? "searchResult3" : "searchResult2", new Node
        {
            ["artist"] = artists.Select(a => three ? ArtistNode(a) : new Node { ["id"] = a.Id, ["name"] = a.Name }).ToList(),
            ["album"] = albums.Select(a => three ? AlbumNode(a) : AlbumAsChild(a)).ToList(),
            ["song"] = songs.Select(SongNode).ToList(),
        });
    }

    private Node Directory(string id)
    {
        if (Music.GetArtist(id) is { } artist)
            return new Node { ["id"] = artist.Id, ["name"] = artist.Name, ["child"] = artist.Albums.Select(AlbumAsChild).ToList() };
        if (Music.GetAlbum(id) is { } album)
            return new Node { ["id"] = album.Id, ["parent"] = album.ArtistId, ["name"] = album.Name, ["child"] = album.Songs.Select(SongNode).ToList() };
        if (int.TryParse(id, out _))   // (a music folder: its artists)
            return new Node { ["id"] = id, ["name"] = "Music", ["child"] = ArtistsIn(id).Select(a => new Node { ["id"] = a.Id, ["isDir"] = true, ["title"] = a.Name, ["artist"] = a.Name, ["coverArt"] = a.Id }).ToList() };
        throw new Failure(70, "Directory not found");
    }

    // ---------------------------------------------------------------- elements

    private Node ArtistNode(Artist a) => new Node { ["id"] = a.Id, ["name"] = a.Name, ["coverArt"] = a.Id, ["albumCount"] = a.Albums.Count }
        .Put("starred", null);

    private Node AlbumNode(Album a)
    {
        int seconds = a.Songs.Sum(s => Music.DetailsOf(s)?.Seconds ?? 0);
        DateTime created = a.Songs.Select(s => Music.DetailsOf(s)?.Created ?? DateTime.MinValue).DefaultIfEmpty(DateTime.MinValue).Max();
        return new Node { ["id"] = a.Id, ["name"] = a.Name, ["artist"] = a.Artist, ["artistId"] = a.ArtistId, ["coverArt"] = a.Id, ["songCount"] = a.Songs.Count, ["duration"] = seconds }
            .Put("created", created == DateTime.MinValue ? DateTime.UtcNow.Date : created)
            .Put("year", a.Year).Put("genre", a.Genre);
    }

    private Node AlbumAsChild(Album a) => new Node
    {
        ["id"] = a.Id, ["parent"] = a.ArtistId, ["isDir"] = true, ["title"] = a.Name, ["album"] = a.Name, ["artist"] = a.Artist, ["coverArt"] = a.Id,
    }.Put("year", a.Year).Put("genre", a.Genre);

    private Node SongNode(Song s)
    {
        Details? d = Music.DetailsOf(s);
        Node n = new()
        {
            ["id"] = s.Id, ["parent"] = s.AlbumId, ["isDir"] = false, ["title"] = s.Title, ["album"] = s.Album, ["artist"] = s.Artist,
            ["coverArt"] = s.AlbumId, ["contentType"] = MediaFiles.ContentType(s.Suffix), ["suffix"] = s.Suffix, ["type"] = "music",
            ["mediaType"] = "song", ["isVideo"] = false, ["albumId"] = s.AlbumId, ["artistId"] = s.ArtistId,
            ["path"] = $"{s.AlbumArtist}/{s.Album}/{Path.GetFileName(s.Url)}",
        };
        n.Put("track", s.Track).Put("discNumber", s.Disc).Put("year", s.Year).Put("genre", s.Genre)
         .Put("size", d?.Size ?? 0L).Put("duration", d?.Seconds ?? 0).Put("bitRate", d?.BitRate ?? 0)
         .Put("samplingRate", d?.SampleRate ?? 0).Put("bitDepth", d?.BitDepth ?? 0)
         .Put("created", d?.Created ?? DateTime.MinValue).Put("userRating", (int)Math.Round(s.Rating))
         .Put("displayComposer", s.Composer)
         // (Lyra's own, for classical: the work, its part or act, the movement — apps that don't know them skip them)
         .Put("work", s.Work).Put("section", s.Section).Put("movementName", s.MovementName).Put("movement", s.Movement).Put("form", s.Form);
        if (s.Favorite) n["starred"] = DateTime.UtcNow;
        return n;
    }

    private static Node VideoNode(Video v) => new Node
    {
        ["id"] = v.Id, ["isDir"] = false, ["title"] = v.Title, ["isVideo"] = true, ["type"] = "video", ["mediaType"] = "video",
        ["coverArt"] = v.Id, ["suffix"] = Path.GetExtension(v.Parts[v.PlayableParts.First()].Path).TrimStart('.').ToLowerInvariant(),
        ["contentType"] = MediaFiles.ContentType(Path.GetExtension(v.Parts[v.PlayableParts.First()].Path).TrimStart('.')),
    }.Put("artist", v.Artist).Put("year", v.Year).Put("duration", v.RuntimeMin * 60)
     .Put("size", new FileInfo(v.Parts[v.PlayableParts.First()].Path).Length);

    private Node PlaylistNode(string id, string name, List<Song> songs) => new Node
    {
        ["id"] = id, ["name"] = name, ["songCount"] = songs.Count, ["duration"] = songs.Sum(s => Music.DetailsOf(s)?.Seconds ?? 0),
        ["public"] = false, ["owner"] = server.Settings.User, ["created"] = DateTime.UtcNow.Date, ["changed"] = DateTime.UtcNow.Date,
    }.Put("coverArt", songs.FirstOrDefault()?.AlbumId);

    // ---------------------------------------------------------------- Lyra's playlists (asked for, kept a minute)

    private List<(string Id, string Name, List<Song> Songs)>? playlists;
    private DateTime playlistsAt;

    private async Task<List<(string Id, string Name, List<Song> Songs)>> Playlists()
    {
        if (playlists != null && DateTime.UtcNow - playlistsAt < TimeSpan.FromMinutes(1)) return playlists;
        List<(string, string, List<Song>)> list = new();
        if (await server.AskAsync("playlists", new()) is JsonElement answer)
        {
            Dictionary<string, Song> byUrl = Music.Songs.GroupBy(s => s.Url, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (JsonElement pl in Json.Arr(answer, "playlists"))
            {
                string url = Json.Str(pl, "url"), name = Json.Str(pl, "name");
                List<Song> songs = Json.Arr(pl, "songs").Select(u => u.GetString() ?? "")
                    .Select(u => byUrl.TryGetValue(u, out Song? s) ? s : null).Where(s => s != null).Select(s => s!).ToList();
                list.Add((MusicIndex.IdOf("pl-", url), name, songs));
            }
        }
        playlists = list;
        playlistsAt = DateTime.UtcNow;
        return list;
    }

    // ---------------------------------------------------------------- files

    private async Task SendPictureAsync(HttpContext context, string id, int asked)
    {
        int size = server.Media.CoverSize(asked);
        byte[]? bytes = null;
        if (Music.GetAlbum(id) is { } album) bytes = server.Media.Picture(id, () => server.Media.AlbumPicture(album), size);
        else if (Music.GetSong(id) is { } song && Music.GetAlbum(song.AlbumId) is { } songAlbum) bytes = server.Media.Picture(song.AlbumId, () => server.Media.AlbumPicture(songAlbum), size);
        else if (Music.GetArtist(id) is { } artist)
            bytes = server.Media.Picture(id, () => MediaFiles.FileBytes(artist.Image) ?? (artist.Albums.FirstOrDefault() is { } first ? server.Media.AlbumPicture(first) : null), size);
        else if (server.Videos.Get(id) is { } video) bytes = server.Media.Picture(id, () => MediaFiles.FileBytes(video.Poster), size);
        if (bytes == null)
        {
            context.Response.StatusCode = 404;
            return;
        }
        context.Response.ContentType = MediaFiles.PictureType(bytes);
        context.Response.Headers.CacheControl = "public, max-age=604800";
        await context.Response.Body.WriteAsync(bytes);
    }

    private async Task StreamAsync(HttpContext context, Ask p, bool download)
    {
        string id = p["id"];
        string client = p["c"];
        if (server.Videos.Get(id) is { } video)
        {
            int part = video.PlayableParts.FirstOrDefault(-1);
            if (part < 0) { context.Response.StatusCode = 404; return; }
            string path = video.Parts[part].Path;
            server.StreamChanged(1, client);
            try { await Results.File(path, MediaFiles.ContentType(Path.GetExtension(path).TrimStart('.')), download ? Path.GetFileName(path) : null, enableRangeProcessing: true).ExecuteAsync(context); }
            finally { server.StreamChanged(-1, ""); }
            return;
        }
        Song s = Music.GetSong(id) ?? throw new Failure(70, "Song not found");
        if (!File.Exists(s.Url)) throw new Failure(70, "The file isn't there");
        server.StreamChanged(1, client);
        try
        {
            if (download || server.Media.AsItIs(s, p["format"], p.Int("maxBitRate", 0), out string target, out int kbps))
                await Results.File(s.Url, MediaFiles.ContentType(s.Suffix), download ? Path.GetFileName(s.Url) : null, enableRangeProcessing: true).ExecuteAsync(context);
            else
                await server.Media.SendConvertedAsync(context, s, target, kbps);
        }
        finally
        {
            server.StreamChanged(-1, "");
        }
    }
}
