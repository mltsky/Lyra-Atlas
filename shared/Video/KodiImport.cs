using System.Globalization;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace HtpcVideo;

/// <summary>One video as Kodi knows it (from its video database or from its library export).</summary>
public sealed class KodiEntry
{
    public string Type { get; set; } = "movie";   // movie | musicvideo | episode
    public List<string> Files { get; } = new();
    public string? Title, OriginalTitle, Plot, Tagline, Artist, Album, Show, Director, Set;
    public int? Year, Season, Episode, RuntimeMin;
    public double? Rating;
    public List<string> Genres { get; } = new();
    public List<string> Tags { get; } = new();
    public int PlayCount;
    public DateTime? LastPlayed, Added;
    public double ResumeSeconds;
    public string? Poster, Fanart;   // Kodi's art: a local file, an address, or its "image://" form
    public string? TmdbId, ImdbId;
}

/// <summary>What an import did.</summary>
public sealed record KodiResult(int Found, int Matched, int FoldersAdded, int Pictures, string Backup);

/// <summary>
/// Reads Kodi's video library: its database (MyVideos*.db in Kodi's userdata) or a library export (videodb.xml), with the
/// pictures Kodi already has (its own cached copies in userdata\Thumbnails, local files, or their web addresses), and the
/// folders it scans. The videos are matched to this library by their files; Kodi's information, pictures, watched marks and
/// resume points are written over theirs. The library is always backed up first.
/// </summary>
public static class KodiImport
{
    /// <summary>Kodi's userdata folder (installed or portable), or null.</summary>
    public static string? FindUserdata()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string[] candidates =
        {
            Path.Combine(appData, "Kodi", "userdata"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Kodi", "portable_data", "userdata"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"),   // Store version, below
        };
        foreach (string c in candidates.Take(2))
            if (Directory.Exists(Path.Combine(c, "Database"))) return c;
        try
        {
            // Kodi from the Microsoft Store: Packages\XBMCFoundation.Kodi_*\LocalCache\Roaming\Kodi\userdata
            foreach (string pkg in Directory.EnumerateDirectories(candidates[2], "XBMCFoundation.Kodi_*"))
            {
                string u = Path.Combine(pkg, "LocalCache", "Roaming", "Kodi", "userdata");
                if (Directory.Exists(Path.Combine(u, "Database"))) return u;
            }
        }
        catch { /* none */ }
        return null;
    }

    /// <summary>The newest video database in a userdata folder (MyVideos131.db...).</summary>
    public static string? FindDatabase(string userdata) => Newest(Path.Combine(userdata, "Database"), "MyVideos*.db");

    private static string? Newest(string folder, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(folder, pattern)
                .OrderByDescending(f => int.TryParse(new string(Path.GetFileNameWithoutExtension(f).Where(char.IsDigit).ToArray()), out int n) ? n : 0)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    // ================================================================ the database

    /// <summary>Reads Kodi's video database (opened read-only, so Kodi can stay open). folders = the folders Kodi scans.</summary>
    public static (List<KodiEntry> Entries, List<(string Path, string Content)> Folders) ReadDatabase(string dbFile)
    {
        List<KodiEntry> entries = new();
        List<(string, string)> folders = new();
        // a copy: Kodi may hold the file open (and a read-only open still needs its journal)
        string copy = Path.Combine(Path.GetTempPath(), "htpc-kodi-" + Guid.NewGuid().ToString("N") + ".db");
        File.Copy(dbFile, copy, true);
        try
        {
            using SqliteConnection db = new($"Data Source={copy};Mode=ReadOnly;Pooling=False");
            db.Open();

            Dictionary<(string, int), Dictionary<string, string>> art = new();
            Query(db, "SELECT media_id, media_type, type, url FROM art", r =>
            {
                var key = (Str(r, "media_type") ?? "", Int(r, "media_id") ?? 0);
                if (!art.TryGetValue(key, out var a)) art[key] = a = new(StringComparer.OrdinalIgnoreCase);
                if (Str(r, "type") is string t && Str(r, "url") is string u) a[t] = u;
            });
            Dictionary<(string, int), List<string>> tags = new();
            Query(db, "SELECT tag_link.media_id AS id, tag_link.media_type AS type, tag.name AS name FROM tag_link JOIN tag ON tag.tag_id = tag_link.tag_id", r =>
            {
                var key = (Str(r, "type") ?? "", Int(r, "id") ?? 0);
                if (!tags.TryGetValue(key, out var l)) tags[key] = l = new();
                if (Str(r, "name") is string n) l.Add(n);
            });

            Query(db, "SELECT * FROM movie_view", r =>
            {
                KodiEntry e = Common(r, "movie", "idMovie", art, tags);
                e.Title = Str(r, "c00");
                e.Plot = Str(r, "c01");
                e.Tagline = Str(r, "c03");
                e.RuntimeMin = Int(r, "c11") is int sec && sec > 0 ? (sec + 59) / 60 : null;
                Split(Str(r, "c14"), e.Genres);
                e.Director = Str(r, "c15")?.Split(" / ")[0];
                e.OriginalTitle = Str(r, "c16");
                e.Set = Str(r, "strSet");
                e.Year = YearOf(Str(r, "premiered")) ?? Int(r, "c07");
                entries.Add(e);
            });
            Query(db, "SELECT * FROM musicvideo_view", r =>
            {
                KodiEntry e = Common(r, "musicvideo", "idMVideo", art, tags);
                e.Title = Str(r, "c00");
                e.RuntimeMin = Int(r, "c04") is int sec && sec > 0 ? (sec + 59) / 60 : null;
                e.Director = Str(r, "c05")?.Split(" / ")[0];
                e.Plot = Str(r, "c08");
                e.Album = Str(r, "c09");
                e.Artist = Str(r, "c10")?.Split(" / ")[0];
                Split(Str(r, "c11"), e.Genres);
                e.Year = YearOf(Str(r, "premiered")) ?? Int(r, "c07");
                entries.Add(e);
            });
            Query(db, "SELECT * FROM episode_view", r =>
            {
                KodiEntry e = Common(r, "episode", "idEpisode", art, tags);
                e.Title = Str(r, "c00");
                e.Plot = Str(r, "c01");
                e.RuntimeMin = Int(r, "c09") is int sec && sec > 0 ? (sec + 59) / 60 : null;
                e.Season = Int(r, "c12");
                e.Episode = Int(r, "c13");
                e.Show = Str(r, "strTitle");
                e.Year = YearOf(Str(r, "c05"));
                // the show's poster when the episode has only a still
                if (Int(r, "idShow") is int show && art.TryGetValue(("tvshow", show), out var showArt))
                {
                    e.Poster = showArt.GetValueOrDefault("poster") ?? e.Poster;
                    e.Fanart ??= showArt.GetValueOrDefault("fanart");
                }
                entries.Add(e);
            });
            Query(db, "SELECT strPath, strContent FROM path WHERE strContent IS NOT NULL AND strContent <> ''", r =>
            {
                if (Str(r, "strPath") is string p && Str(r, "strContent") is string c) folders.Add((LocalPath(p) ?? p, c));
            });
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(copy); } catch { /* temp */ }
        }
        return (entries, folders);
    }

    private static KodiEntry Common(SqliteDataReader r, string type, string idColumn, Dictionary<(string, int), Dictionary<string, string>> art, Dictionary<(string, int), List<string>> tags)
    {
        KodiEntry e = new() { Type = type };
        AddFiles(e, Str(r, "strPath"), Str(r, "strFileName"));
        e.PlayCount = Int(r, "playCount") ?? 0;
        e.LastPlayed = Date(Str(r, "lastPlayed"));
        e.Added = Date(Str(r, "dateAdded"));
        e.ResumeSeconds = Dbl(r, "resumeTimeInSeconds") ?? 0;
        e.Rating = Dbl(r, "rating");
        string? idType = Str(r, "uniqueid_type"), id = Str(r, "uniqueid_value");
        if (id != null && idType == "tmdb") e.TmdbId = id;
        else if (id != null && (idType == "imdb" || id.StartsWith("tt"))) e.ImdbId = id;
        int media = Int(r, idColumn) ?? 0;
        if (art.TryGetValue((type, media), out var a))
        {
            e.Poster = a.GetValueOrDefault("poster") ?? a.GetValueOrDefault("thumb");
            e.Fanart = a.GetValueOrDefault("fanart");
        }
        if (tags.TryGetValue((type, media), out var t)) e.Tags.AddRange(t);
        return e;
    }

    private static void Query(SqliteConnection db, string sql, Action<SqliteDataReader> row)
    {
        try
        {
            using SqliteCommand cmd = db.CreateCommand();
            cmd.CommandText = sql;
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                try { row(r); }
                catch { /* one odd row */ }
            }
        }
        catch
        {
            // a table or view this Kodi version doesn't have
        }
    }

    private static string? Str(SqliteDataReader r, string column)
    {
        try
        {
            int i = r.GetOrdinal(column);
            if (r.IsDBNull(i)) return null;
            string s = Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)?.Trim() ?? "";
            return s.Length == 0 ? null : s;
        }
        catch { return null; }
    }

    private static int? Int(SqliteDataReader r, string column) =>
        int.TryParse(Str(r, column), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static double? Dbl(SqliteDataReader r, string column) =>
        double.TryParse(Str(r, column), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 ? v : null;

    // ================================================================ the library export (videodb.xml)

    /// <summary>Reads Kodi's "Export library" file (single file, videodb.xml).</summary>
    public static List<KodiEntry> ReadExport(string xmlFile)
    {
        XDocument doc = XDocument.Load(xmlFile);
        List<KodiEntry> entries = new();
        foreach (XElement m in doc.Descendants("movie")) entries.Add(FromXml(m, "movie"));
        foreach (XElement m in doc.Descendants("musicvideo")) entries.Add(FromXml(m, "musicvideo"));
        foreach (XElement show in doc.Descendants("tvshow"))
        {
            string? showTitle = Text(show, "title");
            string? showPoster = ShowArt(show, "poster");
            string? showFanart = ShowArt(show, "fanart");
            foreach (XElement ep in show.Descendants("episodedetails"))
            {
                KodiEntry e = FromXml(ep, "episode");
                e.Show = showTitle;
                e.Poster = showPoster ?? e.Poster;
                e.Fanart ??= showFanart;
                entries.Add(e);
            }
        }
        return entries.Where(e => e.Files.Count > 0).ToList();
    }

    private static string? ShowArt(XElement show, string type) =>
        show.Element("art")?.Element(type)?.Value.Trim().NullIfEmpty()
        ?? (type == "fanart" ? show.Element("fanart")?.Element("thumb")?.Value.Trim().NullIfEmpty()
            : show.Elements("thumb").FirstOrDefault(t => (string?)t.Attribute("aspect") == "poster")?.Value.Trim().NullIfEmpty());

    private static KodiEntry FromXml(XElement x, string type)
    {
        KodiEntry e = new() { Type = type };
        e.Title = Text(x, "title");
        e.OriginalTitle = Text(x, "originaltitle");
        e.Plot = Text(x, "plot");
        e.Tagline = Text(x, "tagline");
        e.Artist = Text(x, "artist");
        e.Album = Text(x, "album");
        e.Director = Text(x, "director");
        e.Set = x.Element("set")?.Element("name")?.Value.Trim().NullIfEmpty() ?? Text(x, "set");
        e.Year = int.TryParse(Text(x, "year"), out int y) ? y : YearOf(Text(x, "premiered") ?? Text(x, "aired"));
        e.Season = int.TryParse(Text(x, "season"), out int s) ? s : null;
        e.Episode = int.TryParse(Text(x, "episode"), out int ep) ? ep : null;
        e.RuntimeMin = int.TryParse(Text(x, "runtime"), out int rt) && rt > 0 ? rt : null;
        e.Rating = double.TryParse(x.Element("ratings")?.Elements("rating").FirstOrDefault()?.Element("value")?.Value ?? Text(x, "rating"),
            NumberStyles.Float, CultureInfo.InvariantCulture, out double rating) && rating > 0 ? rating : null;
        foreach (XElement g in x.Elements("genre")) Split(g.Value, e.Genres);
        foreach (XElement t in x.Elements("tag")) if (t.Value.Trim().Length > 0) e.Tags.Add(t.Value.Trim());
        e.PlayCount = int.TryParse(Text(x, "playcount"), out int pc) ? pc : 0;
        e.LastPlayed = Date(Text(x, "lastplayed"));
        e.Added = Date(Text(x, "dateadded"));
        e.ResumeSeconds = double.TryParse(x.Element("resume")?.Element("position")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pos) ? pos : 0;
        foreach (XElement id in x.Elements("uniqueid"))
        {
            string type2 = ((string?)id.Attribute("type") ?? "").ToLowerInvariant();
            if (type2 == "tmdb") e.TmdbId = id.Value.Trim();
            else if (type2 == "imdb") e.ImdbId = id.Value.Trim();
        }
        e.ImdbId ??= Text(x, "id") is string old && old.StartsWith("tt") ? old : null;
        e.Poster = x.Element("art")?.Element("poster")?.Value.Trim().NullIfEmpty()
            ?? x.Element("art")?.Element("thumb")?.Value.Trim().NullIfEmpty()
            ?? x.Elements("thumb").FirstOrDefault(t => (string?)t.Attribute("aspect") is "poster" or null)?.Value.Trim().NullIfEmpty();
        e.Fanart = x.Element("art")?.Element("fanart")?.Value.Trim().NullIfEmpty()
            ?? x.Element("fanart")?.Element("thumb")?.Value.Trim().NullIfEmpty();
        string? file = Text(x, "filenameandpath");
        if (file != null) AddFiles(e, null, file);
        else AddFiles(e, Text(x, "path") ?? Text(x, "basepath"), Text(x, "file") ?? Text(x, "filename"));
        return e;
    }

    private static string? Text(XElement x, string name) => x.Element(name)?.Value.Trim().NullIfEmpty();

    private static string? NullIfEmpty(this string s) => s.Length == 0 ? null : s;

    // ================================================================ paths

    /// <summary>Kodi's file field: a path, a folder + name, or "stack://a , b" for a movie in several files.</summary>
    private static void AddFiles(KodiEntry e, string? folder, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        string full = name;
        if (!name.Contains("://") && !Path.IsPathRooted(name) && folder != null) full = folder + name;
        if (full.StartsWith("stack://", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string piece in full["stack://".Length..].Split(" , "))
                if (LocalPath(piece.Replace(",,", ",")) is string p) e.Files.Add(p);
            return;
        }
        if (LocalPath(full) is string local) e.Files.Add(local);
    }

    /// <summary>A Kodi address as a Windows path (smb://server/share → \\server\share), or null for what Windows can't open.</summary>
    public static string? LocalPath(string kodi)
    {
        string p = kodi.Trim();
        if (p.StartsWith("smb://", StringComparison.OrdinalIgnoreCase))
        {
            string rest = p[6..];
            int at = rest.IndexOf('@');
            if (at >= 0 && at < rest.IndexOf('/')) rest = rest[(at + 1)..];   // user:password@server
            return @"\\" + Uri.UnescapeDataString(rest).Replace('/', '\\');
        }
        if (p.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(p[7..]).Replace('/', '\\');
        if (p.Contains("://")) return null;   // nfs://, upnp://, plugin://...
        return p;
    }

    private static string Key(string path)
    {
        string k = path.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();
        foreach (string tail in new[] { @"\video_ts\video_ts.ifo", @"\video_ts", @"\bdmv\index.bdmv", @"\bdmv" })
            if (k.EndsWith(tail)) return k[..^tail.Length];
        return k;
    }

    private static bool Inside(string path, string root)
    {
        string p = Key(path), r = Key(root);
        return p == r || p.StartsWith(r.EndsWith('\\') ? r : r + "\\", StringComparison.Ordinal);
    }

    private static void Split(string? text, List<string> into)
    {
        if (text == null) return;
        foreach (string g in text.Split(new[] { " / ", "/" }, StringSplitOptions.RemoveEmptyEntries))
            if (g.Trim().Length > 0 && !into.Contains(g.Trim(), StringComparer.OrdinalIgnoreCase)) into.Add(g.Trim());
    }

    private static int? YearOf(string? date) => date != null && date.Length >= 4 && int.TryParse(date[..4], out int y) && y > 1880 ? y : null;

    private static DateTime? Date(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime d) && d.Year > 1900 ? d : null;

    // ================================================================ applying

    /// <summary>
    /// Brings Kodi's library in. replace = the library is emptied first (folders too) and built again from Kodi's folders;
    /// otherwise Kodi's folders that aren't in the library yet are added and its information goes over the matching videos.
    /// A backup of the library is made first (Library and settings → Backups).
    /// </summary>
    public static async Task<KodiResult> ApplyAsync(VideoLibrary lib, List<KodiEntry> entries, List<(string Path, string Content)> folders,
        string? userdata, bool replace, bool addFolders, Action<string> progress, CancellationToken cancel = default)
    {
        string backup = lib.Backup(replace ? "before-kodi-replace" : "before-kodi");
        if (replace) lib.Clear();

        // Kodi's folders (the "files linked") become library folders, with their kind
        int added = 0;
        if (replace || addFolders)
        {
            foreach ((string path, string content) in folders.DistinctBy(f => f.Path.TrimEnd('\\').ToLowerInvariant()))
            {
                FolderKind? kind = KindFor(lib.Mode, content);
                if (kind == null || !Directory.Exists(path)) continue;
                string clean = path.TrimEnd('\\', '/');
                if (lib.Settings.Folders.Any(f => Inside(clean, f.Path))) continue;   // already inside a library folder
                lib.AddFolder(clean, kind.Value);
                added++;
            }
            // files Kodi knows that are outside any folder: their own folders
            foreach (KodiEntry e in entries)
            {
                foreach (string file in e.Files.Take(1))
                {
                    string? dir = Path.GetDirectoryName(file);
                    if (dir == null || !Directory.Exists(dir) || lib.Settings.Folders.Any(f => Inside(dir, f.Path))) continue;
                    FolderKind? kind = KindFor(lib.Mode, e.Type == "episode" ? "tvshows" : e.Type == "musicvideo" ? "musicvideos" : "movies");
                    if (kind == null) continue;
                    lib.AddFolder(dir, kind.Value);
                    added++;
                }
            }
            progress("Scanning the folders from Kodi…");
            await lib.ScanAsync(scrape: false, cancel);
        }

        // match by file
        Dictionary<string, VideoItem> byFile = new();
        foreach (VideoItem item in lib.Items)
        {
            foreach (VideoPart part in item.Parts) byFile.TryAdd(Key(part.Path), item);
            if (item.HasDisc) byFile.TryAdd(Key(item.Folder), item);
        }
        string? textures = userdata != null ? Newest(Path.Combine(userdata, "Database"), "Textures*.db") : null;
        int matched = 0, pictures = 0, done = 0;
        foreach (KodiEntry e in entries)
        {
            cancel.ThrowIfCancellationRequested();
            if (++done % 20 == 0) progress($"Kodi: {done}/{entries.Count}");
            VideoItem? item = e.Files.Select(f => byFile.GetValueOrDefault(Key(f))).FirstOrDefault(i => i != null);
            if (item == null) continue;
            matched++;
            Apply(item, e, lib.Mode);
            if (await Picture(e.Poster, userdata, textures, item.Id + "-poster-kodi", cancel) is string poster)
            {
                item.Poster = poster;
                item.PosterIsFrame = false;
                pictures++;
            }
            if (await Picture(e.Fanart, userdata, textures, item.Id + "-fanart-kodi", cancel) is string fanart)
            {
                item.Fanart = fanart;
                pictures++;
            }
        }
        lib.Save();
        lib.RaiseChanged();
        return new KodiResult(entries.Count, matched, added, pictures, backup);
    }

    private static FolderKind? KindFor(LibraryMode mode, string content) => (mode, content.ToLowerInvariant()) switch
    {
        (LibraryMode.Music, "musicvideos") => FolderKind.MusicVideos,
        (LibraryMode.Music, "movies") => FolderKind.MusicDvd,   // concert films and DVDs in a music library
        (LibraryMode.Movies, "movies") => FolderKind.Movies,
        (LibraryMode.Movies, "tvshows") => FolderKind.Shows,
        _ => null,
    };

    private static void Apply(VideoItem item, KodiEntry e, LibraryMode mode)
    {
        if (e.Title != null) item.Title = e.Title;
        if (e.OriginalTitle != null && e.OriginalTitle != e.Title) item.OriginalTitle = e.OriginalTitle;
        if (e.Plot != null) item.Plot = e.Plot;
        if (e.Tagline != null) item.Tagline = e.Tagline;
        if (e.Year != null) item.Year = e.Year;
        if (e.Rating != null) { item.Rating = Math.Round(e.Rating.Value, 1); item.RatingSource = "Kodi"; }
        if (e.Genres.Count > 0) item.Genres = e.Genres.ToList();
        if (e.Director != null) item.Director = e.Director;
        if (e.RuntimeMin != null) item.RuntimeMin = e.RuntimeMin;
        if (e.Set != null) item.Collection = e.Set;
        if (e.Artist != null) item.Artist = e.Artist;
        if (e.TmdbId != null) item.TmdbId = e.TmdbId;
        if (e.ImdbId != null) item.ImdbId = e.ImdbId;
        if (e.Type == "episode" && e.Show != null && e.Episode != null)
        {
            item.Show = e.Show;
            item.Season = e.Season;
            item.Episode = e.Episode;
            item.EpisodeTitle = e.Title;
        }
        if (mode == LibraryMode.Movies)
            foreach (string tag in e.Tags)
                if (!item.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) item.Tags.Add(tag);
        if (e.PlayCount > 0)
        {
            item.Watched = true;
            item.PlayCount = Math.Max(item.PlayCount, e.PlayCount);
        }
        if (e.LastPlayed != null && (item.LastPlayed == null || e.LastPlayed > item.LastPlayed)) item.LastPlayed = e.LastPlayed;
        if (e.Added != null) item.Added = e.Added.Value;
        if (e.ResumeSeconds > 30 && item.Parts.Count == 1) item.ResumeMs = (long)(e.ResumeSeconds * 1000);
        item.MetaSource = "Kodi";
        item.Scraped = true;
        item.Locked = true;   // a rescan or "get missing information" doesn't overwrite it
    }

    /// <summary>
    /// Kodi's picture as a file of this library: the file itself (local), Kodi's own cached copy (userdata\Thumbnails, found
    /// through its Textures database), or a download.
    /// </summary>
    private static async Task<string?> Picture(string? kodiUrl, string? userdata, string? textures, string name, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(kodiUrl)) return null;
        string url = kodiUrl.Trim();
        if (url.StartsWith("image://", StringComparison.OrdinalIgnoreCase))
            url = Uri.UnescapeDataString(url["image://".Length..].TrimEnd('/'));
        Directory.CreateDirectory(VideoLibrary.ArtDir);

        string? local = LocalPath(url);
        if (local != null && File.Exists(local)) return CopyIn(local, name);

        if (textures != null && userdata != null && Cached(textures, kodiUrl) is string cached)
        {
            string file = Path.Combine(userdata, "Thumbnails", cached.Replace('/', '\\'));
            if (File.Exists(file)) return CopyIn(file, name);
        }
        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return await MetadataService.DownloadAsync(url, name + "-" + DateTime.Now.Ticks, cancel);
        return null;
    }

    private static string? CopyIn(string file, string name)
    {
        try
        {
            string target = Path.Combine(VideoLibrary.ArtDir, name + "-" + DateTime.Now.Ticks + Path.GetExtension(file));
            File.Copy(file, target, true);
            return target;
        }
        catch { return null; }
    }

    private static readonly Dictionary<string, Dictionary<string, string>> TextureCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where Kodi keeps its copy of a picture (a path under userdata\Thumbnails), from its Textures database.</summary>
    private static string? Cached(string texturesDb, string url)
    {
        lock (TextureCache)
        {
            if (!TextureCache.TryGetValue(texturesDb, out var map))
            {
                map = new(StringComparer.OrdinalIgnoreCase);
                string copy = Path.Combine(Path.GetTempPath(), "htpc-kodi-tex-" + Guid.NewGuid().ToString("N") + ".db");
                try
                {
                    File.Copy(texturesDb, copy, true);
                    using SqliteConnection db = new($"Data Source={copy};Mode=ReadOnly;Pooling=False");
                    db.Open();
                    Query(db, "SELECT url, cachedurl FROM texture", r =>
                    {
                        if (Str(r, "url") is string u && Str(r, "cachedurl") is string c) map[u] = c;
                    });
                }
                catch { /* no cache */ }
                finally
                {
                    SqliteConnection.ClearAllPools();
                    try { File.Delete(copy); } catch { }
                }
                TextureCache[texturesDb] = map;
            }
            string plain = url.StartsWith("image://", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(url[8..].TrimEnd('/')) : url;
            return map.GetValueOrDefault(url) ?? map.GetValueOrDefault(plain);
        }
    }
}
