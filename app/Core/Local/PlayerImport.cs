using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Xml;
using Microsoft.Data.Sqlite;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Brings in what other players know about your music: ratings, loved songs, play and skip counts, the last time played, the
/// date added, and the playlists. The songs themselves are matched by their file (the player's own tags are read from the
/// files, as always). What each player keeps, and where:
/// <list type="bullet">
/// <item>iTunes / Apple Music: its library XML ("iTunes Music Library.xml", or File › Library › Export Library…);</item>
/// <item>MediaMonkey 4 and 5: its database (MM.DB, MM5.DB);</item>
/// <item>Clementine and Strawberry: their databases (clementine.db, strawberry.db);</item>
/// <item>Kodi: its music database (MyMusic*.db);</item>
/// <item>any other player (foobar2000, Winamp, AIMP, VLC…): its playlists saved as .m3u, .m3u8, .pls or .xspf files;</item>
/// <item>Jellyfin / Emby and Plex servers: through their own interfaces (the address and a key), the user's plays, favorites and playlists.</item>
/// </list>
/// A song whose path is not on this computer (a server's, another computer's) is matched by its artist, title and album.
/// Databases are copied first and read from the copy (the player may have them open).
/// </summary>
public static class PlayerImport
{
    public static readonly string[] Players = { "itunes", "mediamonkey", "clementine", "strawberry", "kodi", "jellyfin", "plex", "playlists" };

    /// <summary>The players that are servers (an address and a key in the settings, not a file).</summary>
    public static bool IsServer(string player) => player is "jellyfin" or "plex";

    /// <summary>Reads a player's library: a server through its interface, the others from their files.</summary>
    public static async Task<ImportData> ReadAsync(string player, string path, AppConfig config, CancellationToken token)
    {
        if (!IsServer(player)) return await Task.Run(() => Read(player, path, token), token).ConfigureAwait(false);
        ImportData data = player == "plex"
            ? await FromPlex(path, (config.PlexToken ?? "").Trim(), token).ConfigureAwait(false)
            : await FromJellyfin(path, (config.JellyfinKey ?? "").Trim(), (config.JellyfinUser ?? "").Trim(), token).ConfigureAwait(false);
        return Keep(player, data);
    }

    /// <summary>Where the player usually keeps its library (null: not found; then a file or folder is chosen).</summary>
    public static string? DefaultPath(string player)
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        IEnumerable<string> candidates = player switch
        {
            "itunes" => new[]
            {
                Path.Combine(music, "iTunes", "iTunes Music Library.xml"),
                Path.Combine(music, "iTunes", "iTunes Library.xml"),
                Path.Combine(music, "Apple Music", "Library.xml"),
            },
            "mediamonkey" => new[]
            {
                Path.Combine(appData, "MediaMonkey5", "MM5.DB"),
                Path.Combine(appData, "MediaMonkey", "MM.DB"),
            },
            "clementine" => new[] { Path.Combine(home, ".config", "Clementine", "clementine.db"), Path.Combine(appData, "Clementine", "clementine.db") },
            "strawberry" => new[] { Path.Combine(local, "strawberry", "strawberry", "strawberry.db"), Path.Combine(home, ".local", "share", "strawberry", "strawberry", "strawberry.db") },
            "kodi" => KodiMusicDatabases(),
            _ => Array.Empty<string>(),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static IEnumerable<string> KodiMusicDatabases()
    {
        if (HtpcVideo.KodiImport.FindUserdata() is not string userdata) return Array.Empty<string>();
        string folder = Path.Combine(userdata, "Database");
        if (!Directory.Exists(folder)) return Array.Empty<string>();
        // the newest version (MyMusic83.db over MyMusic82.db)
        return Directory.GetFiles(folder, "MyMusic*.db")
            .OrderByDescending(f => int.TryParse(new string(Path.GetFileNameWithoutExtension(f).Where(char.IsDigit).ToArray()), out int n) ? n : 0);
    }

    /// <summary>Reads one player's library. path: its file (a folder, for "playlists").</summary>
    public static ImportData Read(string player, string path, CancellationToken token)
    {
        ImportData data = player switch
        {
            "itunes" => MusicBeeSync.FromXml(path),
            "mediamonkey" => FromDatabase(path, MediaMonkey, token),
            "clementine" or "strawberry" => FromDatabase(path, Clementine, token),
            "kodi" => FromDatabase(path, Kodi, token),
            "playlists" => FromPlaylistFiles(path, token),
            _ => throw new MusicBeeSyncException("error"),
        };
        return Keep(player, data);
    }

    /// <summary>
    /// Only what the library does not read from the files themselves (the tags stay the files'); the artist, title and album
    /// go to "_artist", "_title", "_album", only to find a song by them when its path is not here.
    /// </summary>
    private static ImportData Keep(string player, ImportData data)
    {
        foreach (ImportedTrack t in data.Tracks)
            foreach (string key in t.Values.Keys.ToList())
            {
                if (key is "rating" or "love" or "play_count" or "skip_count" or "last_played" or "date_added" or "_artist" or "_title" or "_album") continue;
                if (key is "artist" or "title" or "album") t.Values["_" + key] = t.Values[key];
                t.Values.Remove(key);
            }
        CrashLog.Mark($"importar ({player}): {data.Tracks.Count} músicas, {data.Playlists.Count} playlists");
        return data;
    }

    // ---------------------------------------------------------------- databases

    private static ImportData FromDatabase(string path, Action<SqliteConnection, ImportData, CancellationToken> read, CancellationToken token)
    {
        if (!File.Exists(path)) throw new MusicBeeSyncException("import_missing");
        string copy = Path.Combine(Path.GetTempPath(), "htpc-import-" + Guid.NewGuid().ToString("N") + ".db");
        File.Copy(path, copy, overwrite: true);
        ImportData data = new() { Source = "import" };
        try
        {
            using SqliteConnection db = new($"Data Source={copy};Mode=ReadOnly;Pooling=False");
            db.Open();
            // MediaMonkey's columns use its own collation: without it, the queries fail
            db.CreateCollation("IUNICODE", (a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            read(db, data, token);
        }
        catch (SqliteException ex)
        {
            CrashLog.Mark("importar: " + ex.Message);
            throw new MusicBeeSyncException("import_unreadable");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(copy); } catch { /* temp */ }
        }
        return data;
    }

    private static HashSet<string> Columns(SqliteConnection db, string table)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        using SqliteCommand c = db.CreateCommand();
        c.CommandText = $"PRAGMA table_info(\"{table}\")";
        using SqliteDataReader r = c.ExecuteReader();
        while (r.Read()) names.Add(r.GetString(1));
        return names;
    }

    private static bool HasTable(SqliteConnection db, string table)
    {
        using SqliteCommand c = db.CreateCommand();
        c.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$n COLLATE NOCASE";
        c.Parameters.AddWithValue("$n", table);
        return c.ExecuteScalar() != null;
    }

    private static void Query(SqliteConnection db, string sql, Action<SqliteDataReader> row, CancellationToken token)
    {
        using SqliteCommand c = db.CreateCommand();
        c.CommandText = sql;
        using SqliteDataReader r = c.ExecuteReader();
        while (r.Read())
        {
            token.ThrowIfCancellationRequested();
            row(r);
        }
    }

    private static string Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "";
    private static double Number(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture);
    private static string Iso(DateTime? d) => d is DateTime v && v.Year > 1971 ? v.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : "";
    private static string Stars(double stars) => stars > 0 ? (Math.Round(Math.Clamp(stars, 0, 5) * 2) / 2).ToString("0.#", CultureInfo.InvariantCulture) : "";

    /// <summary>A path a player wrote: "file:///…" addresses, and MediaMonkey's paths without their drive (":\Music\…").</summary>
    private static string? FilePath(string raw)
    {
        raw = raw.Trim();
        if (raw.Length == 0) return null;
        if (raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return MusicBeeSync.LocationToPath(raw);
        if (raw.StartsWith(":\\", StringComparison.Ordinal))
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                string candidate = drive.Name.TrimEnd('\\').TrimEnd(':') + raw;
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }
        return raw;
    }

    // ---- MediaMonkey: Songs (SongPath, Rating 0–100, PlayCounter, SkipCount, LastTimePlayed, DateAdded as OLE dates), Playlists

    private static void MediaMonkey(SqliteConnection db, ImportData data, CancellationToken token)
    {
        if (!HasTable(db, "Songs")) throw new MusicBeeSyncException("import_unreadable");
        HashSet<string> cols = Columns(db, "Songs");
        string Col(string name) => cols.Contains(name) ? name : "NULL";
        Dictionary<long, string> idToPath = new();
        Query(db, $"SELECT ID, SongPath, {Col("Rating")}, {Col("PlayCounter")}, {Col("SkipCount")}, {Col("LastTimePlayed")}, {Col("DateAdded")}, {Col("SongTitle")}, {Col("Artist")}, {Col("Album")} FROM Songs", r =>
        {
            string raw = Text(r, 1);
            string path = FilePath(raw) ?? raw;   // not found on this computer: matched by its tags later
            if (path.Length == 0) return;
            ImportedTrack t = new() { Path = path };
            t.Values["_title"] = Text(r, 7);
            t.Values["_artist"] = Text(r, 8).Split(';')[0].Trim();
            t.Values["_album"] = Text(r, 9);
            double rating = Number(r, 2);   // 0–100 (-1: none)
            t.Values["rating"] = rating > 0 ? Stars(rating / 20.0) : "";
            t.Values["play_count"] = ((long)Number(r, 3)).ToString(CultureInfo.InvariantCulture);
            t.Values["skip_count"] = ((long)Number(r, 4)).ToString(CultureInfo.InvariantCulture);
            t.Values["last_played"] = Number(r, 5) > 1 ? Iso(DateTime.FromOADate(Number(r, 5))) : "";
            t.Values["date_added"] = Number(r, 6) > 1 ? Iso(DateTime.FromOADate(Number(r, 6))) : "";
            data.Tracks.Add(t);
            idToPath[(long)Number(r, 0)] = path;
        }, token);

        if (HasTable(db, "Playlists") && HasTable(db, "PlaylistSongs"))
        {
            Dictionary<long, ImportedPlaylist> lists = new();
            HashSet<string> pc = Columns(db, "Playlists");
            string auto = pc.Contains("IsAutoPlaylist") ? " WHERE IFNULL(IsAutoPlaylist,0)=0" : "";
            Query(db, "SELECT IDPlaylist, PlaylistName FROM Playlists" + auto, r =>
            {
                string name = Text(r, 1);
                if (name.Length > 0) lists[(long)Number(r, 0)] = new ImportedPlaylist { Name = name };
            }, token);
            HashSet<string> sc = Columns(db, "PlaylistSongs");
            string order = sc.Contains("SongOrder") ? " ORDER BY IDPlaylist, SongOrder" : "";
            Query(db, "SELECT IDPlaylist, IDSong FROM PlaylistSongs" + order, r =>
            {
                if (lists.TryGetValue((long)Number(r, 0), out ImportedPlaylist? list) && idToPath.TryGetValue((long)Number(r, 1), out string? file)) list.Files.Add(file);
            }, token);
            data.Playlists.AddRange(lists.Values.Where(l => l.Files.Count > 0));
        }
    }

    // ---- Clementine and Strawberry: songs (filename or url, rating 0–1, playcount, skipcount, lastplayed, ctime), playlists

    private static void Clementine(SqliteConnection db, ImportData data, CancellationToken token)
    {
        if (!HasTable(db, "songs")) throw new MusicBeeSyncException("import_unreadable");
        HashSet<string> cols = Columns(db, "songs");
        string location = cols.Contains("url") ? "url" : "filename";
        string Col(string name) => cols.Contains(name) ? name : "NULL";
        Dictionary<long, string> idToPath = new();
        Query(db, $"SELECT ROWID, {location}, {Col("rating")}, {Col("playcount")}, {Col("skipcount")}, {Col("lastplayed")}, {Col("ctime")}, {Col("title")}, {Col("artist")}, {Col("album")} FROM songs", r =>
        {
            string raw = r.IsDBNull(1) ? "" : r.GetValue(1) is byte[] bytes ? System.Text.Encoding.UTF8.GetString(bytes) : Text(r, 1);
            if (FilePath(raw) is not string path) return;
            ImportedTrack t = new() { Path = path };
            t.Values["_title"] = Text(r, 7);
            t.Values["_artist"] = Text(r, 8);
            t.Values["_album"] = Text(r, 9);
            double rating = Number(r, 2);   // 0–1 (-1: none)
            t.Values["rating"] = rating > 0 ? Stars(rating * 5) : "";
            t.Values["play_count"] = ((long)Math.Max(0, Number(r, 3))).ToString(CultureInfo.InvariantCulture);
            t.Values["skip_count"] = ((long)Math.Max(0, Number(r, 4))).ToString(CultureInfo.InvariantCulture);
            t.Values["last_played"] = Number(r, 5) > 0 ? Iso(DateTimeOffset.FromUnixTimeSeconds((long)Number(r, 5)).UtcDateTime) : "";
            t.Values["date_added"] = Number(r, 6) > 0 ? Iso(DateTimeOffset.FromUnixTimeSeconds((long)Number(r, 6)).UtcDateTime) : "";
            data.Tracks.Add(t);
            idToPath[(long)Number(r, 0)] = path;
        }, token);

        if (HasTable(db, "playlists") && HasTable(db, "playlist_items"))
        {
            Dictionary<long, ImportedPlaylist> lists = new();
            HashSet<string> pc = Columns(db, "playlists");
            string smart = pc.Contains("dynamic_playlist_type") ? " WHERE dynamic_playlist_type IS NULL OR dynamic_playlist_type = 0" : "";
            Query(db, "SELECT ROWID, name FROM playlists" + smart, r =>
            {
                string name = Text(r, 1);
                if (name.Length > 0) lists[(long)Number(r, 0)] = new ImportedPlaylist { Name = name };
            }, token);
            HashSet<string> ic = Columns(db, "playlist_items");
            string itemLocation = ic.Contains("url") ? "url" : ic.Contains("filename") ? "filename" : "NULL";
            string library = ic.Contains("library_id") ? "library_id" : "NULL";
            Query(db, $"SELECT playlist, {library}, {itemLocation} FROM playlist_items ORDER BY playlist, ROWID", r =>
            {
                if (!lists.TryGetValue((long)Number(r, 0), out ImportedPlaylist? list)) return;
                if (!r.IsDBNull(1) && idToPath.TryGetValue((long)Number(r, 1), out string? file)) list.Files.Add(file);
                else if (FilePath(r.IsDBNull(2) ? "" : r.GetValue(2) is byte[] b ? System.Text.Encoding.UTF8.GetString(b) : Text(r, 2)) is string own) list.Files.Add(own);
            }, token);
            data.Playlists.AddRange(lists.Values.Where(l => l.Files.Count > 0));
        }
    }

    // ---- Kodi: song (strFileName, iTimesPlayed, lastplayed, userrating 0–10, rating 0–10, dateAdded) + path (strPath)

    private static void Kodi(SqliteConnection db, ImportData data, CancellationToken token)
    {
        if (!HasTable(db, "song") || !HasTable(db, "path")) throw new MusicBeeSyncException("import_unreadable");
        HashSet<string> cols = Columns(db, "song");
        string Col(string name) => cols.Contains(name) ? "song." + name : "NULL";
        Query(db, $"SELECT path.strPath, song.strFileName, {Col("iTimesPlayed")}, {Col("lastplayed")}, {Col("userrating")}, {Col("dateAdded")} FROM song JOIN path ON song.idPath = path.idPath", r =>
        {
            string folder = Text(r, 0), file = Text(r, 1);
            if (folder.Length == 0 || file.Length == 0 || folder.Contains("://")) return;   // only files on this computer or a share
            string path = Path.Combine(folder, file);
            ImportedTrack t = new() { Path = path };
            double rating = Number(r, 4);   // 0–10
            t.Values["rating"] = rating > 0 ? Stars(rating / 2) : "";
            t.Values["play_count"] = ((long)Number(r, 2)).ToString(CultureInfo.InvariantCulture);
            t.Values["last_played"] = DateTime.TryParse(Text(r, 3), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime played) ? Iso(played) : "";
            t.Values["date_added"] = DateTime.TryParse(Text(r, 5), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime added) ? Iso(added) : "";
            data.Tracks.Add(t);
        }, token);
    }

    // ---------------------------------------------------------------- servers (Jellyfin / Emby, Plex)

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    private static async Task<JsonElement?> GetJson(string url, CancellationToken token)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("HtpcPlayer/2");
        using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) throw new MusicBeeSyncException("import_denied");
        if (!response.IsSuccessStatusCode) throw new MusicBeeSyncException("import_unreadable");
        string text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private static string Base(string address)
    {
        string url = address.Trim().TrimEnd('/');
        if (url.Length == 0) throw new MusicBeeSyncException("import_missing");
        return url.Contains("://") ? url : "http://" + url;
    }

    /// <summary>
    /// Jellyfin (and Emby): the user's songs with their plays, favorites and last plays, and their playlists. The key is an API
    /// key (Dashboard › API Keys); the user is the one named, else the first administrator.
    /// </summary>
    private static async Task<ImportData> FromJellyfin(string address, string key, string userName, CancellationToken token)
    {
        if (key.Length == 0) throw new MusicBeeSyncException("import_key");
        string root = Base(address), auth = "api_key=" + Uri.EscapeDataString(key);
        JsonElement? users = await GetJson($"{root}/Users?{auth}", token).ConfigureAwait(false);
        List<JsonElement> list = users is JsonElement u && u.ValueKind == JsonValueKind.Array ? u.EnumerateArray().ToList() : new();
        JsonElement user = list.FirstOrDefault(x => userName.Length > 0 && string.Equals(x.Str("Name"), userName, StringComparison.OrdinalIgnoreCase));
        if (user.ValueKind != JsonValueKind.Object) user = list.FirstOrDefault(x => x.Obj("Policy")?.Bool("IsAdministrator") == true);
        if (user.ValueKind != JsonValueKind.Object) user = list.FirstOrDefault();
        string uid = user.ValueKind == JsonValueKind.Object ? user.Str("Id") ?? "" : "";
        if (uid.Length == 0) throw new MusicBeeSyncException("import_unreadable");

        ImportData data = new() { Source = "jellyfin" };
        Dictionary<string, string> idToPath = new();
        for (int start = 0; ; start += 2000)
        {
            JsonElement? page = await GetJson($"{root}/Users/{uid}/Items?IncludeItemTypes=Audio&Recursive=true&Fields=Path,DateCreated&EnableUserData=true&StartIndex={start}&Limit=2000&{auth}", token).ConfigureAwait(false);
            List<JsonElement> items = page?.Arr("Items").ToList() ?? new();
            foreach (JsonElement item in items)
            {
                string path = item.Str("Path") ?? "";
                if (path.Length == 0) continue;
                ImportedTrack t = new() { Path = path };
                JsonElement? ud = item.Obj("UserData");
                t.Values["play_count"] = ((long)(ud?.Num("PlayCount") ?? 0)).ToString(CultureInfo.InvariantCulture);
                if (ud?.Bool("IsFavorite") == true) t.Values["love"] = "L";
                t.Values["last_played"] = DateTime.TryParse(ud?.Str("LastPlayedDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime played) ? Iso(played) : "";
                t.Values["date_added"] = DateTime.TryParse(item.Str("DateCreated"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime added) ? Iso(added) : "";
                double rating = ud?.Num("Rating") ?? 0;   // 0–10 when the server keeps one
                if (rating > 0) t.Values["rating"] = Stars(rating / 2);
                t.Values["_title"] = item.Str("Name") ?? "";
                t.Values["_artist"] = item.Str("AlbumArtist") ?? item.Arr("Artists").Select(a => a.GetString() ?? "").FirstOrDefault() ?? "";
                t.Values["_album"] = item.Str("Album") ?? "";
                data.Tracks.Add(t);
                if (item.Str("Id") is { Length: > 0 } id) idToPath[id] = path;
            }
            if (items.Count < 2000) break;
        }

        JsonElement? lists = await GetJson($"{root}/Users/{uid}/Items?IncludeItemTypes=Playlist&Recursive=true&{auth}", token).ConfigureAwait(false);
        foreach (JsonElement pl in lists?.Arr("Items") ?? Enumerable.Empty<JsonElement>())
        {
            string id = pl.Str("Id") ?? "", name = pl.Str("Name") ?? "";
            if (id.Length == 0 || name.Length == 0) continue;
            JsonElement? entries = await GetJson($"{root}/Playlists/{id}/Items?UserId={uid}&Fields=Path&{auth}", token).ConfigureAwait(false);
            ImportedPlaylist playlist = new() { Name = name };
            foreach (JsonElement e in entries?.Arr("Items") ?? Enumerable.Empty<JsonElement>())
                if (e.Str("Path") is { Length: > 0 } path) playlist.Files.Add(path);
                else if (e.Str("Id") is string eid && idToPath.TryGetValue(eid, out string? known)) playlist.Files.Add(known);
            if (playlist.Files.Count > 0) data.Playlists.Add(playlist);
        }
        return data;
    }

    /// <summary>Plex: every music library's songs (plays, the last play, your stars, when added) and the music playlists. The key is the X-Plex-Token.</summary>
    private static async Task<ImportData> FromPlex(string address, string plexToken, CancellationToken token)
    {
        if (plexToken.Length == 0) throw new MusicBeeSyncException("import_key");
        string root = Base(address), auth = "X-Plex-Token=" + Uri.EscapeDataString(plexToken);
        ImportData data = new() { Source = "plex" };
        static string FileOf(JsonElement m) => m.Arr("Media").SelectMany(x => x.Arr("Part")).Select(p => p.Str("file") ?? "").FirstOrDefault(f => f.Length > 0) ?? "";

        JsonElement? sections = await GetJson($"{root}/library/sections?{auth}", token).ConfigureAwait(false);
        foreach (JsonElement section in sections?.Obj("MediaContainer")?.Arr("Directory") ?? Enumerable.Empty<JsonElement>())
        {
            if (section.Str("type") != "artist" || section.Str("key") is not { Length: > 0 } key) continue;
            for (int start = 0; ; start += 2000)
            {
                JsonElement? page = await GetJson($"{root}/library/sections/{key}/all?type=10&X-Plex-Container-Start={start}&X-Plex-Container-Size=2000&{auth}", token).ConfigureAwait(false);
                List<JsonElement> tracks = page?.Obj("MediaContainer")?.Arr("Metadata").ToList() ?? new();
                foreach (JsonElement m in tracks)
                {
                    string path = FileOf(m);
                    if (path.Length == 0) continue;
                    ImportedTrack t = new() { Path = path };
                    t.Values["play_count"] = ((long)m.Num("viewCount")).ToString(CultureInfo.InvariantCulture);
                    t.Values["last_played"] = m.Num("lastViewedAt") > 0 ? Iso(DateTimeOffset.FromUnixTimeSeconds((long)m.Num("lastViewedAt")).UtcDateTime) : "";
                    t.Values["date_added"] = m.Num("addedAt") > 0 ? Iso(DateTimeOffset.FromUnixTimeSeconds((long)m.Num("addedAt")).UtcDateTime) : "";
                    double rating = m.Num("userRating");   // 0–10
                    t.Values["rating"] = rating > 0 ? Stars(rating / 2) : "";
                    t.Values["_title"] = m.Str("title") ?? "";
                    t.Values["_artist"] = m.Str("originalTitle") ?? m.Str("grandparentTitle") ?? "";
                    t.Values["_album"] = m.Str("parentTitle") ?? "";
                    data.Tracks.Add(t);
                }
                if (tracks.Count < 2000) break;
            }
        }

        JsonElement? lists = await GetJson($"{root}/playlists?playlistType=audio&{auth}", token).ConfigureAwait(false);
        foreach (JsonElement pl in lists?.Obj("MediaContainer")?.Arr("Metadata") ?? Enumerable.Empty<JsonElement>())
        {
            if (pl.Bool("smart") || pl.Str("ratingKey") is not { Length: > 0 } id || pl.Str("title") is not { Length: > 0 } name) continue;
            JsonElement? items = await GetJson($"{root}/playlists/{id}/items?{auth}", token).ConfigureAwait(false);
            ImportedPlaylist playlist = new() { Name = name };
            foreach (JsonElement m in items?.Obj("MediaContainer")?.Arr("Metadata") ?? Enumerable.Empty<JsonElement>())
                if (FileOf(m) is { Length: > 0 } file) playlist.Files.Add(file);
            if (playlist.Files.Count > 0) data.Playlists.Add(playlist);
        }
        return data;
    }

    // ---------------------------------------------------------------- playlist files (foobar2000, Winamp, AIMP, VLC…)

    private static ImportData FromPlaylistFiles(string folder, CancellationToken token)
    {
        if (!Directory.Exists(folder)) throw new MusicBeeSyncException("import_missing");
        ImportData data = new() { Source = "playlists" };
        foreach (string file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is not (".m3u" or ".m3u8" or ".pls" or ".xspf")) continue;
            try
            {
                ImportedPlaylist list = new() { Name = Path.GetFileNameWithoutExtension(file) };
                string dir = Path.GetDirectoryName(file) ?? folder;
                foreach (string entry in Entries(file, ext))
                {
                    string? path = FilePath(entry);
                    if (path == null) continue;
                    if (!Path.IsPathRooted(path) && !path.Contains("://")) path = Path.GetFullPath(Path.Combine(dir, path));
                    if (File.Exists(path)) list.Files.Add(path);
                }
                if (list.Files.Count > 0) data.Playlists.Add(list);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("importar playlist " + file + ": " + ex.Message); }
        }
        return data;
    }

    private static IEnumerable<string> Entries(string file, string ext)
    {
        if (ext == ".xspf")
        {
            XmlDocument doc = new() { XmlResolver = null };
            doc.Load(file);
            XmlNodeList? nodes = doc.SelectNodes("//*[local-name()='track']/*[local-name()='location']");
            if (nodes != null)
                foreach (XmlNode node in nodes) yield return node.InnerText;
            yield break;
        }
        // .m3u is often in the system's code page; .m3u8 always UTF-8
        System.Text.Encoding encoding = ext == ".m3u8" ? System.Text.Encoding.UTF8 : System.Text.Encoding.Latin1;
        byte[] bytes = File.ReadAllBytes(file);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) encoding = System.Text.Encoding.UTF8;
        foreach (string raw in encoding.GetString(bytes).Split('\n'))
        {
            string line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;
            if (ext == ".pls")
            {
                int eq = line.IndexOf('=');
                if (eq > 0 && line.StartsWith("File", StringComparison.OrdinalIgnoreCase)) yield return line[(eq + 1)..].Trim();
                continue;
            }
            if (line.StartsWith('#')) continue;
            yield return line;
        }
    }
}
