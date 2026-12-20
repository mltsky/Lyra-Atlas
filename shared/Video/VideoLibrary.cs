using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HtpcVideo;

/// <summary>
/// The video library: the folders to scan, what was found in them (movies, episodes, DVD and Blu-ray folders, disc images,
/// discs in the drives), the information downloaded for each and where each one stopped. Saved in %AppData%\HtpcVideo,
/// so Music Player and Media Center share the same library.
/// </summary>
public sealed class VideoLibrary
{
    public static readonly string[] VideoExtensions =
    {
        ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".mpg", ".mpeg", ".m2v", ".ts", ".m2ts", ".mts", ".vob", ".webm",
        ".flv", ".ogm", ".ogv", ".divx", ".xvid", ".3gp", ".asf", ".rm", ".rmvb", ".dv", ".f4v", ".wtv", ".dvr-ms",
    };
    public static readonly string[] ImageExtensions = { ".iso", ".img", ".udf" };
    public static readonly string[] ImageExtensionsForArt = { ".jpg", ".jpeg", ".png", ".webp", ".tbn", ".gif", ".bmp" };
    public static readonly string[] DvdFileExtensions = { ".ifo", ".vob" };
    public static readonly string[] SubtitleExtensions = { ".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt", ".smi", ".sup", ".txt" };

    private static readonly string[] SkipFolders = { "VIDEO_TS", "AUDIO_TS", "BDMV", "CERTIFICATE", "AACS", "BDSVM", "$RECYCLE.BIN", "System Volume Information", ".actors", "metadata", "@eaDir" };
    private static readonly string[] ExtrasFolders = { "extras", "featurettes", "behind the scenes", "deleted scenes", "interviews", "trailers", "shorts", "scenes", "other", "bonus" };

    private sealed class Store
    {
        public List<VideoItem> Items { get; set; } = new();
        public Dictionary<string, VideoShow> Shows { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, VideoArtist> Artists { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string>? ShowJoins { get; set; }
    }

    private readonly object sync = new();
    private readonly SynchronizationContext? context;
    private List<VideoItem> items = new();
    private Dictionary<string, VideoShow> shows = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, VideoArtist> artists = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Shows joined by hand: a show's name → the show it was joined into (kept through rescans).</summary>
    private Dictionary<string, string> showJoins = new(StringComparer.OrdinalIgnoreCase);
    private int scanning;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Where this app keeps its library (Music Player and Media Center each have their own). Set before creating the library.</summary>
    public static string DataDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HtpcVideo");

    public static string ArtDir => Path.Combine(DataDir, "art");
    public static string SubtitleDir => Path.Combine(DataDir, "subtitles");
    private static string LibraryPath => Path.Combine(DataDir, "library.json");
    private static string SettingsPath => Path.Combine(DataDir, "settings.json");

    public VideoSettings Settings { get; private set; } = new();

    /// <summary>A copy of the list (safe to keep while a scan runs).</summary>
    public IReadOnlyList<VideoItem> Items { get { lock (sync) return items.ToList(); } }

    public IReadOnlyDictionary<string, VideoShow> Shows { get { lock (sync) return new Dictionary<string, VideoShow>(shows, StringComparer.OrdinalIgnoreCase); } }

    public bool IsScanning => scanning > 0;

    /// <summary>The list changed (raised on the thread that created the library, normally the interface thread).</summary>
    public event Action? Changed;

    /// <summary>Progress text while scanning or downloading information ("" when done).</summary>
    public event Action<string>? Progress;

    public MetadataService Metadata { get; }

    /// <summary>Music (Music Player: DVDs, music videos, live shows) or Movies (Media Center: movies, TV shows, anime).</summary>
    public LibraryMode Mode { get; }

    /// <summary>A scan finished (Music Player links new music videos to songs then).</summary>
    public event Action? ScanFinished;

    public VideoLibrary(string dataDir, LibraryMode mode)
    {
        DataDir = dataDir;
        Mode = mode;
        context = SynchronizationContext.Current;
        Metadata = new MetadataService(this);
        Load();
    }

    // ================================================================ saving

    private void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                Settings = JsonSerializer.Deserialize<VideoSettings>(File.ReadAllText(SettingsPath), Json) ?? new VideoSettings();
        }
        catch
        {
            Settings = new VideoSettings();
        }
        keys = MakeSharedKeys();
        keys.Pull();   // the site keys are shared with the other app (HtpcShared\keys.json)
        if (Settings.SettingsVersion < 2)
        {
            // discs now start in their own menu (clickable, like a DVD player); "ask" was the old default
            if (Settings.DiscStart == "ask") Settings.DiscStart = "menu";
            Settings.SettingsVersion = 2;
        }
        try
        {
            if (File.Exists(LibraryPath))
            {
                Store? store = JsonSerializer.Deserialize<Store>(File.ReadAllText(LibraryPath), Json);
                if (store != null)
                {
                    items = store.Items.Where(i => i.Parts.Count > 0).ToList();
                    shows = new Dictionary<string, VideoShow>(store.Shows, StringComparer.OrdinalIgnoreCase);
                    artists = new Dictionary<string, VideoArtist>(store.Artists ?? new(), StringComparer.OrdinalIgnoreCase);
                    showJoins = new Dictionary<string, string>(store.ShowJoins ?? new(), StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
            // a damaged file: start empty (the old one is kept as .bad)
            try { File.Copy(LibraryPath, LibraryPath + ".bad", true); } catch { /* ignore */ }
        }
        foreach (VideoItem drive in items.Where(i => i.Parts.Any(p => p.Source == SourceKind.Drive))) drive.Missing = true;
        ApplyShowJoins();
        AssignExtras();
    }

    // ================================================================ pictures kept in the library

    /// <summary>
    /// Every picture the library uses that lives somewhere else (a poster.jpg next to the video, a picture chosen from a
    /// folder, a cover in a music folder) is copied into the library's own pictures folder, and the library points to the
    /// copy: the pictures stay when the drive is unplugged, the folder is renamed or the file is deleted. Missing files and
    /// pictures already in the library are left alone; a copy is made once (the same file is not copied again).
    /// </summary>
    public async Task KeepPicturesAsync()
    {
        int kept = 0;
        await Task.Run(() =>
        {
            string art = Path.GetFullPath(ArtDir);
            string own = Path.GetFullPath(DataDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            try { Directory.CreateDirectory(art); } catch { return; }

            string? Keep(string? path)
            {
                if (string.IsNullOrEmpty(path) || path.Contains("://")) return path;
                try
                {
                    string full = Path.GetFullPath(path);
                    if (full.StartsWith(own, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return path;
                    string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(full.ToLowerInvariant())))[..16];
                    string copy = Path.Combine(art, "kept-" + hash + Path.GetExtension(full).ToLowerInvariant());
                    FileInfo source = new(full);
                    if (!File.Exists(copy) || new FileInfo(copy).Length != source.Length) File.Copy(full, copy, true);
                    kept++;
                    return copy;
                }
                catch
                {
                    return path;   // could not read or write: the original stays in use
                }
            }

            List<VideoItem> list;
            List<VideoShow> showList;
            List<VideoArtist> artistList;
            lock (sync)
            {
                list = items.ToList();
                showList = shows.Values.ToList();
                artistList = artists.Values.ToList();
            }
            foreach (VideoItem i in list)
            {
                string? poster = Keep(i.Poster), fanart = Keep(i.Fanart);
                lock (sync) { i.Poster = poster; i.Fanart = fanart; }
            }
            foreach (VideoShow s in showList)
            {
                string? poster = Keep(s.Poster), fanart = Keep(s.Fanart);
                Dictionary<int, string> seasons = s.SeasonPosters.ToDictionary(p => p.Key, p => Keep(p.Value) ?? p.Value);
                lock (sync) { s.Poster = poster; s.Fanart = fanart; s.SeasonPosters = seasons; }
            }
            foreach (VideoArtist a in artistList)
            {
                string? thumb = Keep(a.Thumb), fanart = Keep(a.Fanart);
                lock (sync) { a.Thumb = thumb; a.Fanart = fanart; }
            }
        }).ConfigureAwait(false);
        if (kept > 0)
        {
            Save();
            RaiseChanged();
        }
    }

    // ================================================================ shows joined by hand

    /// <summary>
    /// Two shows that are one (the same show in two folders, or named two ways: "저스티스" and "Justice"): the episodes of
    /// <paramref name="from"/> go into <paramref name="into"/>, now and after every rescan. Each episode remembers the show it
    /// came from, so they can be separated again.
    /// </summary>
    public void JoinShows(string from, string into)
    {
        if (string.Equals(from, into, StringComparison.OrdinalIgnoreCase)) return;
        lock (sync)
        {
            // what was joined into "from" goes into "into" too
            foreach (string key in showJoins.Where(j => string.Equals(j.Value, from, StringComparison.OrdinalIgnoreCase)).Select(j => j.Key).ToList())
                showJoins[key] = into;
            showJoins[from] = into;
            showJoins.Remove(into);
            if (shows.TryGetValue(from, out VideoShow? old) && shows.TryGetValue(into, out VideoShow? target))
            {
                // the show kept takes what it is missing from the other
                target.Poster ??= old.Poster;
                target.Fanart ??= old.Fanart;
                target.Plot ??= old.Plot;
                target.Year ??= old.Year;
                target.Rating ??= old.Rating;
                if (target.Genres.Count == 0) target.Genres = old.Genres;
                foreach (var p in old.SeasonPosters) target.SeasonPosters.TryAdd(p.Key, p.Value);
                foreach (var n in old.SeasonNames) target.SeasonNames.TryAdd(n.Key, n.Value);
            }
        }
        ApplyShowJoins();
        Save();
        RaiseChanged();
    }

    /// <summary>The shows joined into this one, by their own names.</summary>
    public IReadOnlyList<string> JoinedInto(string show)
    {
        lock (sync) return showJoins.Where(j => string.Equals(j.Value, show, StringComparison.OrdinalIgnoreCase)).Select(j => j.Key).ToList();
    }

    /// <summary>The shows joined into this one become separate shows again.</summary>
    public void SeparateShows(string show)
    {
        lock (sync)
        {
            foreach (string key in showJoins.Where(j => string.Equals(j.Value, show, StringComparison.OrdinalIgnoreCase)).Select(j => j.Key).ToList())
                showJoins.Remove(key);
            foreach (VideoItem i in items)
                if (i.ShowJoinedFrom != null && string.Equals(i.Show, show, StringComparison.OrdinalIgnoreCase))
                {
                    i.Show = i.ShowJoinedFrom;
                    i.ShowJoinedFrom = null;
                }
        }
        Save();
        RaiseChanged();
    }

    private void ApplyShowJoins()
    {
        if (showJoins.Count == 0) return;
        foreach (VideoItem i in items)
        {
            if (i.Show == null || !showJoins.TryGetValue(i.Show, out string? into)) continue;
            // a chain (A → B → C) ends at the last one
            for (int guard = 0; guard < 8 && showJoins.TryGetValue(into, out string? further); guard++) into = further;
            i.ShowJoinedFrom ??= i.Show;
            i.Show = into;
        }
    }

    // ================================================================ a show's extras (anime OVAs, specials, creditless openings...)

    // in the file's name (brackets left out): NCOP1, NCED, OP2, ED1, PV, CM, trailer, OVA, OAD, S1OVA, S2S03, SP1
    private static readonly Regex ExtraName = new(@"(?ix)(?<![a-z0-9])(?:(?<op>NC\s?OP\d*|OP\d+)|(?<ed>NC\s?ED\d*|ED\d+)|(?<pv>PV\d*|CM\d*|trailer|teaser|preview|promo)|(?<ova>OVA\d*|OAD\d*|S\d{1,2}\s?OVA\d*)|(?<sp>S\d{1,2}S\d{1,3}|SP\d*))(?![a-z])", RegexOptions.Compiled);
    // a folder between the library folder and the file: Specials, Extras, Bonus, Featurettes, OVA, NC, Creditless, PV...
    private static readonly Regex ExtraFolder = new(@"(?i)^(?<sp>specials?|sps?)$|^(?<extra>extras?|bonus|featurettes?|behind the scenes|deleted scenes|menus?)$|^(?<ova>ovas?|oads?)$|^(?<op>nc|creditless|ncop|nced)$|^(?<pv>pvs?|trailers?|cms?|previews?)(\s.*)?$", RegexOptions.Compiled);
    private static readonly Regex SeasonInName = new(@"(?i)(?<![a-z0-9])S(\d{1,2})(?=\s?(?:OVA|S\d|E\d))", RegexOptions.Compiled);
    private static readonly Regex SeasonFolderRx = new(@"(?i)^(?:season|temporada|saison|staffel|series)\s*(\d{1,2})$|^S(\d{1,2})$", RegexOptions.Compiled);

    private static string? KindOf(Match m) =>
        m.Groups["op"].Success ? "op" : m.Groups["ed"].Success ? "ed" : m.Groups["pv"].Success ? "pv"
        : m.Groups["ova"].Success ? "ova" : m.Groups["sp"].Success ? "special" : m.Groups["extra"].Success ? "extra" : null;

    /// <summary>
    /// TV shows and anime: files that are a show's extras, not its episodes (OVAs, specials, creditless openings and endings,
    /// trailers and promos), by their names and folders. They belong to the show (the one whose episodes are in the same
    /// folder) and to a season when one is known (S2S03, S1OVA, a "Season 2" folder), and are listed inside the show, in
    /// its "Extras" and "OVAs", instead of with the films.
    /// </summary>
    private void AssignExtras()
    {
        List<VideoItem> all = items;
        foreach (VideoItem i in all)
        {
            if (i.IsMusic || i.Locked || i.Parts.Count == 0) continue;
            VideoKind kind = i.EffectiveKind;
            if (kind is not (VideoKind.Anime or VideoKind.Episode)) { if (i.Extra != null) i.Extra = null; continue; }
            string file = Path.GetFileNameWithoutExtension(i.Parts[0].Path);
            string clean = Regex.Replace(file, @"\[[^\]]*\]|\([^)]*\)", " ");
            List<string> segments = Segments(i.Root, i.Folder);
            string? extra = ExtraName.Match(clean) is { Success: true } m ? KindOf(m) : null;
            foreach (string seg in segments)
                if (extra == null && ExtraFolder.Match(seg.Trim()) is { Success: true } f) extra = KindOf(f);
            if (extra == null)
            {
                i.Extra = null;
                continue;
            }
            i.Extra = extra;
            i.Episode = null;   // not one of the episodes

            int? season = null;
            if (SeasonInName.Match(clean) is { Success: true } sm) season = int.Parse(sm.Groups[1].Value);
            foreach (string seg in segments)
                if (season == null && SeasonFolderRx.Match(seg.Trim()) is { Success: true } sf) season = int.Parse(sf.Groups[1].Success ? sf.Groups[1].Value : sf.Groups[2].Value);
            i.Season = season ?? i.Season;

            // the show: the one whose episodes share the extra's top folder (under the library folder)
            string top = segments.Count > 0 ? Path.Combine(i.Root, segments[0]) : i.Folder;
            string? show = all.Where(e => e.Extra == null && e.IsSeries && e.Show != null && e.Folder.StartsWith(top, StringComparison.OrdinalIgnoreCase))
                .GroupBy(e => e.Show!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            i.Show = show ?? i.Show ?? (segments.Count > 0 ? segments[0] : null);
            i.Scraped = true;   // nothing to look up for an extra (it shows the show's pictures)
        }
    }

    private static List<string> Segments(string root, string folder)
    {
        if (string.IsNullOrEmpty(root) || !folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return new();
        return folder[root.Length..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    // ================================================================ backups

    public static string BackupDir => Path.Combine(DataDir, "backups");

    /// <summary>Copies the library and its settings to backups\(date)-(why); returns that folder.</summary>
    public string Backup(string why)
    {
        Save();
        SaveSettings();
        string dir = Path.Combine(BackupDir, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + " " + why);
        Directory.CreateDirectory(dir);
        if (File.Exists(LibraryPath)) File.Copy(LibraryPath, Path.Combine(dir, "library.json"), true);
        if (File.Exists(SettingsPath)) File.Copy(SettingsPath, Path.Combine(dir, "settings.json"), true);
        return dir;
    }

    /// <summary>The backups, newest first.</summary>
    public List<string> Backups()
    {
        try
        {
            return Directory.Exists(BackupDir)
                ? Directory.EnumerateDirectories(BackupDir).Where(d => File.Exists(Path.Combine(d, "library.json"))).OrderByDescending(d => d).ToList()
                : new List<string>();
        }
        catch { return new List<string>(); }
    }

    /// <summary>Deletes a backup folder (only inside the backups folder).</summary>
    public void DeleteBackup(string backupDir)
    {
        string full = Path.GetFullPath(backupDir);
        if (!full.StartsWith(Path.GetFullPath(BackupDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        try { Directory.Delete(full, recursive: true); }
        catch { /* in use */ }
    }

    /// <summary>Puts a backup back (the library as it is now is backed up too, first).</summary>
    public void Restore(string backupDir)
    {
        Backup("before-restore");
        File.Copy(Path.Combine(backupDir, "library.json"), LibraryPath, true);
        string settings = Path.Combine(backupDir, "settings.json");
        if (File.Exists(settings)) File.Copy(settings, SettingsPath, true);
        lock (sync)
        {
            items = new();
            shows = new(StringComparer.OrdinalIgnoreCase);
            artists = new(StringComparer.OrdinalIgnoreCase);
        }
        Load();
        RaiseChanged();
    }

    /// <summary>Empties the library and its folder list (for "replace with Kodi's"; a backup is made before).</summary>
    public void Clear()
    {
        lock (sync)
        {
            items = new();
            shows = new(StringComparer.OrdinalIgnoreCase);
            artists = new(StringComparer.OrdinalIgnoreCase);
        }
        Settings.Folders.Clear();
        SaveSettings();
        Save();
        RaiseChanged();
    }

    public void SaveSettings()
    {
        keys?.Push();
        WriteAtomic(SettingsPath, JsonSerializer.Serialize(Settings, Json));
    }

    private SharedKeys? keys;

    /// <summary>The site keys Music Player and Media Center share (one key typed once works in both).</summary>
    private SharedKeys MakeSharedKeys() => new(new SharedKeys.Field[]
    {
        new("tmdb", () => Settings.TmdbKey, v => Settings.TmdbKey = v),
        new("omdb", () => Settings.OmdbKey, v => Settings.OmdbKey = v),
        new("fanart", () => Settings.FanartKey, v => Settings.FanartKey = v),
        new("tvdb", () => Settings.TvdbKey, v => Settings.TvdbKey = v),
        new("tvdb_pin", () => Settings.TvdbPin, v => Settings.TvdbPin = v),
        new("discogs", () => Settings.DiscogsToken, v => Settings.DiscogsToken = v),
        new("theaudiodb", () => Settings.AudioDbKey, v => Settings.AudioDbKey = v, "123"),
        new("opensubtitles_key", () => Settings.OpenSubtitlesKey, v => Settings.OpenSubtitlesKey = v),
        new("opensubtitles_user", () => Settings.OpenSubtitlesUser, v => Settings.OpenSubtitlesUser = v),
        new("opensubtitles_password", () => Settings.OpenSubtitlesPassword, v => Settings.OpenSubtitlesPassword = v),
    });

    public void Save()
    {
        string text;
        lock (sync) text = JsonSerializer.Serialize(new Store { Items = items, Shows = shows, Artists = artists, ShowJoins = showJoins.Count > 0 ? showJoins : null }, Json);
        WriteAtomic(LibraryPath, text);
        ScheduleInfoFiles();
    }

    // ---- the hidden information file next to each video (see InfoFiles): written a few seconds after a change, in the
    //      background, only for the videos whose information changed
    private readonly Dictionary<string, int> infoWritten = new(StringComparer.Ordinal);
    private System.Threading.Timer? infoTimer;
    private int infoRunning;

    private void ScheduleInfoFiles()
    {
        if (!Settings.InfoFiles) return;
        infoTimer ??= new System.Threading.Timer(_ => WriteInfoFiles(), null, Timeout.Infinite, Timeout.Infinite);
        infoTimer.Change(4000, Timeout.Infinite);
    }

    private void WriteInfoFiles()
    {
        if (Interlocked.Exchange(ref infoRunning, 1) == 1) { ScheduleInfoFiles(); return; }
        try
        {
            List<VideoItem> all;
            lock (sync) all = items.ToList();
            foreach (VideoItem item in all)
            {
                if (item.Missing || item.Parts.Count == 0 || item.Parts[0].Source == SourceKind.Drive) continue;
                string text;
                try { lock (sync) text = InfoFiles.Text(item); }
                catch { continue; }   // changing right now: next time
                int hash = text.GetHashCode();
                if (infoWritten.TryGetValue(item.Id, out int done) && done == hash) continue;
                if (InfoFiles.Write(item, text)) infoWritten[item.Id] = hash;
                else infoWritten[item.Id] = hash;   // can't be written there (read-only): don't try on every save
            }
        }
        finally
        {
            Interlocked.Exchange(ref infoRunning, 0);
        }
    }

    private static void WriteAtomic(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, true);
        }
        catch
        {
            // no permission to write: ignore
        }
    }

    internal void Post(Action action)
    {
        if (context != null) context.Post(_ => action(), null);
        else action();
    }

    internal void RaiseChanged() => Post(() => Changed?.Invoke());
    internal void RaiseProgress(string text) => Post(() => Progress?.Invoke(text));

    public VideoShow? ShowOf(VideoItem item)
    {
        if (item.Show == null) return null;
        lock (sync) return shows.TryGetValue(item.Show, out VideoShow? s) ? s : null;
    }

    internal VideoShow GetOrAddShow(string name)
    {
        lock (sync)
        {
            if (!shows.TryGetValue(name, out VideoShow? s))
            {
                s = new VideoShow { Name = name };
                shows[name] = s;
            }
            return s;
        }
    }

    public VideoArtist? ArtistInfo(string name)
    {
        lock (sync) return artists.TryGetValue(name, out VideoArtist? a) ? a : null;
    }

    internal VideoArtist GetOrAddArtist(string name)
    {
        lock (sync)
        {
            if (!artists.TryGetValue(name, out VideoArtist? a))
            {
                a = new VideoArtist { Name = name };
                artists[name] = a;
            }
            return a;
        }
    }

    // ================================================================ sets (videos joined into one entry)

    /// <summary>Joins two videos into one entry; if either is already in a set, the other joins that set (two sets become one).</summary>
    public string Join(VideoItem a, VideoItem b)
    {
        string name = a.SetName ?? b.SetName ?? SetNameFor(a);
        lock (sync)
        {
            foreach (VideoItem i in items.Where(i => i == a || i == b
                || (a.SetName != null && i.SetName == a.SetName) || (b.SetName != null && i.SetName == b.SetName)))
                i.SetName = name;
        }
        Save();
        RaiseChanged();
        return name;
    }

    private static string SetNameFor(VideoItem item)
    {
        string title = item.IsMusic && !string.IsNullOrWhiteSpace(item.Artist) ? item.Artist + " – " + item.Title : item.Title;
        string withoutPart = NameParser.PartRx.Replace(title, "").Trim(' ', '-', '–');
        return withoutPart.Length > 0 ? withoutPart : title;
    }

    public List<VideoItem> SetMembers(string name)
    {
        lock (sync) return items.Where(i => string.Equals(i.SetName, name, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Takes a video out of its set (a set of one is no set: the last one goes back on its own too).</summary>
    public void LeaveSet(VideoItem item)
    {
        string? name = item.SetName;
        item.SetName = null;
        if (name != null)
        {
            List<VideoItem> left = SetMembers(name);
            if (left.Count == 1) left[0].SetName = null;
        }
        Save();
        RaiseChanged();
    }

    public void RenameSet(string name, string newName)
    {
        foreach (VideoItem i in SetMembers(name)) i.SetName = newName;
        Save();
        RaiseChanged();
    }

    public void BreakSet(string name)
    {
        foreach (VideoItem i in SetMembers(name)) i.SetName = null;
        Save();
        RaiseChanged();
    }

    /// <param name="forGood">true: it stays out after a rescan too (its paths are remembered).</param>
    public void Remove(VideoItem item, bool forGood = false)
    {
        lock (sync)
        {
            items.Remove(item);
            if (forGood)
                foreach (VideoPart p in item.Parts)
                    if (!Settings.Hidden.Contains(p.Path, StringComparer.OrdinalIgnoreCase)) Settings.Hidden.Add(p.Path);
        }
        Save();
        RaiseChanged();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        public int Aborted;
        public IntPtr Mappings;
        public string? Title;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOp op);

    /// <summary>A file to the Recycle Bin (no questions asked).</summary>
    private static bool Recycle(string path)
    {
        ShFileOp op = new() { Func = 3, From = path + "\0\0", Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 };
        return SHFileOperation(ref op) == 0 && op.Aborted == 0;
    }

    /// <summary>Deletes a video's files (to the Recycle Bin) and takes it out of the library. How many files went.</summary>
    public int DeleteFiles(VideoItem item)
    {
        int gone = 0;
        foreach (VideoPart p in item.Parts)
        {
            try
            {
                if (!File.Exists(p.Path)) continue;
                if (Recycle(p.Path)) gone++;
            }
            catch
            {
                // (in use, or no permission: it stays)
            }
        }
        Remove(item);
        return gone;
    }

    // ================================================================ folders

    /// <summary>The kinds a folder can be in this app.</summary>
    public FolderKind[] FolderKinds => Mode == LibraryMode.Music
        ? new[] { FolderKind.MusicVideos, FolderKind.Live, FolderKind.MusicDvd }
        : new[] { FolderKind.Movies, FolderKind.Shows, FolderKind.Anime, FolderKind.Auto };

    public void AddFolder(string folder, FolderKind kind)
    {
        folder = folder.TrimEnd('\\', '/');
        if (folder.Length == 2 && folder[1] == ':') folder += "\\";
        VideoFolder? known = Settings.Folders.FirstOrDefault(f => f.Path.Equals(folder, StringComparison.OrdinalIgnoreCase));
        if (known != null) known.Kind = kind;
        else Settings.Folders.Add(new VideoFolder { Path = folder, Kind = kind });
        SaveSettings();
    }

    public FolderKind KindOfFolder(string root) =>
        Settings.Folders.FirstOrDefault(f => f.Path.Equals(root, StringComparison.OrdinalIgnoreCase))?.Kind ?? FolderKind.Auto;

    /// <summary>Changes what a folder holds; the next scan reads its videos again with the new kind.</summary>
    public void SetFolderKind(string folder, FolderKind kind)
    {
        VideoFolder? f = Settings.Folders.FirstOrDefault(x => x.Path.Equals(folder, StringComparison.OrdinalIgnoreCase));
        if (f == null || f.Kind == kind) return;
        f.Kind = kind;
        SaveSettings();
    }

    /// <summary>Changes the category of one video (null = the folder's).</summary>
    public void SetItemKind(VideoItem item, VideoKind? kind)
    {
        item.UserKind = kind;
        item.Scraped = false;   // different sites for a different kind
        Save();
        RaiseChanged();
    }

    public void SetSongs(VideoItem item, IEnumerable<SongLink> songs)
    {
        item.Songs = songs.GroupBy(s => s.Url, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        Save();
        RaiseChanged();
    }

    /// <summary>Videos linked to a song of the music library (by its file).</summary>
    public List<VideoItem> VideosForSong(string url)
    {
        lock (sync) return items.Where(i => i.Songs.Any(s => s.Url.Equals(url, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>
    /// Replaces several library folders (on one drive) with one folder that holds them all, keeping the library as it is:
    /// every video keeps its category, information, pictures, watched marks and favorites (the files don't move, so they
    /// are the same entries). The library is backed up first; then the new folder is scanned, which also finds videos in it
    /// that none of the old folders had. Returns the backup's folder.
    /// </summary>
    public string MergeFolders(IReadOnlyList<string> oldFolders, string newRoot)
    {
        string backup = Backup("before-joining-folders");
        newRoot = newRoot.TrimEnd('\\', '/');
        if (newRoot.Length == 2 && newRoot[1] == ':') newRoot += "\\";
        HashSet<string> merged = new(oldFolders, StringComparer.OrdinalIgnoreCase);

        // the new folder's kind: the one most of the old folders had (each video keeps its own category anyway)
        FolderKind kind = Settings.Folders.Where(f => merged.Contains(f.Path)).GroupBy(f => f.Kind).OrderByDescending(g => g.Count()).Select(g => g.Key)
            .DefaultIfEmpty(FolderKinds[0]).First();
        lock (sync)
        {
            foreach (VideoItem item in items.Where(i => merged.Contains(i.Root)))
            {
                item.UserKind ??= item.EffectiveKind;   // its category stays, whatever the new folder's kind
                item.Root = newRoot;
            }
        }
        Settings.Folders.RemoveAll(f => merged.Contains(f.Path));
        if (!Settings.Folders.Any(f => f.Path.Equals(newRoot, StringComparison.OrdinalIgnoreCase)))
            Settings.Folders.Add(new VideoFolder { Path = newRoot, Kind = kind });
        SaveSettings();
        Save();
        RaiseChanged();
        return backup;
    }

    /// <summary>
    /// A video's parts become separate videos: its folder is remembered (its "Part 1 / Disc 2" files are never joined
    /// again) and the library is scanned again. Each part keeps the video's category; the information is looked up again.
    /// </summary>
    public async Task SeparatePartsAsync(VideoItem item)
    {
        foreach (string dir in item.Parts.Select(p => Path.GetDirectoryName(p.Path.TrimEnd('\\')) ?? "").Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!Settings.NoJoinFolders.Contains(dir, StringComparer.OrdinalIgnoreCase)) Settings.NoJoinFolders.Add(dir);
        // the disc folders of a set ("Movie\Disc 1", "Movie\Disc 2") group by the movie's folder
        if (item.Parts.All(p => p.IsDisc) && item.Folder.Length > 0 && !Settings.NoJoinFolders.Contains(item.Folder, StringComparer.OrdinalIgnoreCase))
            Settings.NoJoinFolders.Add(item.Folder.TrimEnd('\\'));
        SaveSettings();
        await ScanAsync();
    }

    /// <summary>Forgets what was downloaded or written about a video: back to what its file name says.</summary>
    public void ForgetInformation(VideoItem item, bool keepEdits)
    {
        string? path = item.Parts.FirstOrDefault()?.Path;
        if (path == null) return;
        VideoItem fresh = FromPath(path);
        item.Plot = null;
        item.Tagline = null;
        item.Rating = null;
        item.RatingSource = null;
        item.Genres = new List<string>();
        item.Director = null;
        item.RuntimeMin = null;
        item.TmdbId = null;
        item.ImdbId = null;
        item.TvmazeId = null;
        item.AnilistId = null;
        item.MalId = null;
        item.Cast = new List<string>();
        item.OriginalTitle = null;
        item.MetaSource = null;
        item.Collection = null;
        if (!item.PosterIsFrame) item.Poster = null;
        item.Fanart = null;
        if (!keepEdits)
        {
            if (item.IsMusic)
            {
                string? dir = Path.GetDirectoryName(path.TrimEnd('\\'));
                string name = item.Parts[0].IsDisc ? Path.GetFileName(path.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(path);
                var music = NameParser.ParseMusic(name, dir != null ? Path.GetFileName(dir) : null, false, dir != null ? Path.GetFileName(Path.GetDirectoryName(dir) ?? "") : null);
                item.Artist = music.Artist;
                item.Title = music.Title;
                item.Year = music.Year;
            }
            else
            {
                item.Title = fresh.Title;
                item.Year = fresh.Year;
            }
            item.Locked = false;
        }
        item.Scraped = false;
        item.FrameTried = false;
        Save();
        RaiseChanged();
    }

    /// <summary>
    /// Why a file is (or isn't) in the library: inside which library folder, skipped and why, joined into another video,
    /// in which category. In plain English; the caller translates the known answers.
    /// </summary>
    public (string Key, string Detail) Explain(string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        VideoItem? inLibrary = Items.FirstOrDefault(i => i.Parts.Any(p => p.Path.Equals(file, StringComparison.OrdinalIgnoreCase)));
        if (inLibrary != null)
        {
            int part = inLibrary.Parts.FindIndex(p => p.Path.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (inLibrary.Parts.Count > 1) return ("part", $"{part + 1}|{inLibrary.Parts.Count}|{inLibrary.DisplayTitle}");
            return ("found", $"{inLibrary.DisplayTitle}|{inLibrary.EffectiveKind}|{inLibrary.Artist}");
        }
        VideoFolder? folder = Settings.Folders.Where(f => file.StartsWith(f.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Path.Length).FirstOrDefault();
        if (folder == null) return ("outside", "");
        if (!VideoExtensions.Contains(ext) && !ImageExtensions.Contains(ext)) return ("extension", ext);
        try
        {
            FileAttributes a = File.GetAttributes(file);
            if ((a & FileAttributes.Hidden) != 0) return ("hidden", "");
        }
        catch (Exception ex) { return ("unreadable", ex.Message); }
        if (Path.GetFileName(file).Contains("sample", StringComparison.OrdinalIgnoreCase) && SafeLength(file) < 300L * 1024 * 1024) return ("sample", "");
        // a folder on the way the scan doesn't open
        string? dir = Path.GetDirectoryName(file);
        while (dir != null && dir.Length > folder.Path.TrimEnd('\\').Length)
        {
            string name = Path.GetFileName(dir);
            if (SkipFolders.Any(s => s.Equals(name, StringComparison.OrdinalIgnoreCase)) || name.Equals("sample", StringComparison.OrdinalIgnoreCase) || name.Equals("samples", StringComparison.OrdinalIgnoreCase))
                return ("skipfolder", name);
            try
            {
                if ((new DirectoryInfo(dir).Attributes & FileAttributes.Hidden) != 0) return ("hiddenfolder", name);
            }
            catch { /* unreadable */ }
            dir = Path.GetDirectoryName(dir);
        }
        if (Settings.SkipScanKinds.Count > 0) return ("maybeskipped", string.Join(", ", Settings.SkipScanKinds));
        return ("notyet", folder.Label);
    }

    public void RemoveFolder(string folder)
    {
        Settings.Folders.RemoveAll(f => f.Path.Equals(folder, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        lock (sync) items.RemoveAll(i => i.Root.Equals(folder, StringComparison.OrdinalIgnoreCase));
        Save();
        RaiseChanged();
    }

    // ================================================================ scanning

    private sealed record Candidate(string Path, SourceKind Source, string Name, string GroupDir, string? Parent, string? GrandParent, bool Extra, bool ParentIsRoot = false);

    /// <summary>Looks through every folder (in the background), keeps what was known about entries that are still there, then downloads missing information.</summary>
    public async Task ScanAsync(bool scrape = true, CancellationToken cancel = default)
    {
        if (Interlocked.Increment(ref scanning) > 1)
        {
            Interlocked.Decrement(ref scanning);
            return;
        }
        try
        {
            List<string> folders = Settings.Folders.Select(f => f.Path).ToList();
            HashSet<string> noJoin = new(Settings.NoJoinFolders, StringComparer.OrdinalIgnoreCase);
            HashSet<string> hiddenPaths = new(Settings.Hidden, StringComparer.OrdinalIgnoreCase);   // hidden by hand
            HashSet<string> skipScan = new(Settings.SkipScanKinds, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, FolderKind> kinds = Settings.Folders.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Kind, StringComparer.OrdinalIgnoreCase);
            List<(string Root, List<Candidate> Found, bool Reachable)> results = await Task.Run(() =>
            {
                List<(string, List<Candidate>, bool)> all = new();
                foreach (string root in folders)
                {
                    cancel.ThrowIfCancellationRequested();
                    RaiseProgress("Scanning " + root);
                    List<Candidate> found = new();
                    bool ok = Directory.Exists(root);
                    if (ok) Walk(root, 0, found, extra: false, cancel, hiddenPaths);
                    all.Add((root, found, ok));
                }
                return all;
            }, cancel);

            lock (sync)
            {
                Dictionary<string, VideoItem> old = items.GroupBy(i => i.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                List<VideoItem> next = new();
                HashSet<string> reachable = new(results.Where(r => r.Reachable).Select(r => r.Root), StringComparer.OrdinalIgnoreCase);

                foreach ((string root, List<Candidate> found, _) in results)
                    foreach (VideoItem fresh in Group(root, found, kinds.GetValueOrDefault(root), Mode, noJoin))
                    {
                        // categories left out of the scan (Video settings → Categories): not in the library. Their hidden
                        // information files keep what was known, so turning the category on again brings it all back.
                        VideoKind seen = old.TryGetValue(fresh.Id, out VideoItem? was) ? was.EffectiveKind : fresh.Kind;
                        if (skipScan.Contains(seen.ToString()))
                        {
                            old.Remove(fresh.Id);
                            continue;
                        }
                        if (old.TryGetValue(fresh.Id, out VideoItem? known))
                        {
                            known.Parts = fresh.Parts;   // CD3 may have shown up
                            known.Folder = fresh.Folder;
                            known.Root = root;
                            known.Missing = false;
                            // the folder's kind changed: read the name again (not when the category is fixed: chosen by hand,
                            // or kept when folders were joined into one or the files were organized)
                            bool kindChanged = known.UserKind == null && known.Kind != fresh.Kind;
                            if (kindChanged && !known.Locked) known.Scraped = false;
                            // an artist read from a category folder ("Live Performances") by an older version: the right one
                            if (!known.Locked && NameParser.IsCategoryFolder(known.Artist) && !NameParser.IsCategoryFolder(fresh.Artist)) known.Artist = fresh.Artist;
                            if (!known.Locked && !known.Scraped && known.UserKind == null)
                            {
                                known.Artist = fresh.Artist;
                                known.Kind = fresh.Kind;
                                known.Title = fresh.Title;
                                known.Year = fresh.Year;
                                known.Show = fresh.Show;
                                known.Season = fresh.Season;
                                known.Episode = fresh.Episode;
                                known.EpisodeTitle ??= fresh.EpisodeTitle;
                            }
                            next.Add(known);
                            old.Remove(fresh.Id);
                        }
                        else
                        {
                            // new to the library: its hidden information file (moved, renamed, or a library started again)
                            if (Settings.InfoFiles) InfoFiles.TryRead(fresh);
                            next.Add(fresh);
                        }
                    }

                // keep what could not be checked: discs in drives, folders that are offline (a network share, an unplugged drive)
                foreach (VideoItem left in old.Values)
                {
                    bool drive = left.Parts.Any(p => p.Source == SourceKind.Drive);
                    bool rootStillListed = folders.Any(f => f.Equals(left.Root, StringComparison.OrdinalIgnoreCase));
                    if (drive || (rootStillListed && !reachable.Contains(left.Root)))
                    {
                        if (!drive) left.Missing = true;
                        next.Add(left);
                    }
                }
                items = next.GroupBy(i => i.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();   // folders inside other folders: once
                ApplyShowJoins();
                AssignExtras();
            }

            RefreshDrivesCore();
            Save();
            RaiseChanged();
            Post(() => ScanFinished?.Invoke());
            if (scrape && Settings.AutoScrape) await Metadata.ScrapeMissingAsync(cancel);
            await KeepPicturesAsync();
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
        catch (Exception ex)
        {
            RaiseProgress("Scan failed: " + ex.Message);
        }
        finally
        {
            Interlocked.Decrement(ref scanning);
            RaiseProgress("");
        }
    }

    /// <param name="hidden">The files hidden from the library by hand: left out of every scan.</param>
    private static void Walk(string dir, int depth, List<Candidate> found, bool extra, CancellationToken cancel, IReadOnlyCollection<string>? hidden = null)
    {
        if (depth > 14) return;
        cancel.ThrowIfCancellationRequested();
        string name = Path.GetFileName(dir.TrimEnd('\\', '/'));
        if (name.Length == 0) name = dir;
        DirectoryInfo? parentInfo = Directory.GetParent(dir.TrimEnd('\\', '/'));
        string? parent = parentInfo?.Name;

        // A DVD or Blu-ray folder is one thing to play (its VIDEO_TS / BDMV insides are not looked at). Anything else in the
        // same folder (other videos, disc images, more discs in subfolders) is still found: a DVD folder that also holds
        // .mkv / .mp4 / .iso files gives one entry for the DVD and one for each of them.
        SourceKind? disc = DiscFolderKind(dir);
        bool looseDisc = false;
        if (disc != null)
        {
            string label = name;
            string groupDir = parentInfo?.FullName ?? dir;
            if (NameParser.PartRx.IsMatch(" " + name) && NameParser.WithoutPart(name, out _).Trim().Length == 0 && parent != null)
                label = parent + " " + name;   // "Movie\Disc 1": named after the movie
            else
                groupDir = dir;
            found.Add(new Candidate(dir, disc.Value, label, groupDir, parent, parentInfo?.Parent?.Name, extra));
            // the DVD's own files lying loose in this folder (VIDEO_TS.IFO, VTS_01_1.VOB...) are part of it
            looseDisc = disc == SourceKind.DvdFolder && !Directory.Exists(Path.Combine(dir, "VIDEO_TS"));
        }

        // only hidden files and folders are left out. Folders with the System or Read-only mark are read: Windows sets those on
        // folders whose icon or picture was customized (desktop.ini), which is common for artist and album folders.
        EnumerationOptions options = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden, RecurseSubdirectories = false };
        try
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*", options))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                bool image = ImageExtensions.Contains(ext);
                if (!image && !VideoExtensions.Contains(ext)) continue;
                string fileName = Path.GetFileName(file);
                // hidden from the library by hand: left out of every scan
                if (hidden != null && hidden.Contains(file)) continue;
                if (fileName.Contains("sample", StringComparison.OrdinalIgnoreCase) && SafeLength(file) < 300L * 1024 * 1024) continue;
                if (ext == ".vob" && fileName.StartsWith("VTS_", StringComparison.OrdinalIgnoreCase)) continue;
                if (looseDisc && ext is ".vob" or ".ifo" or ".bup") continue;   // the DVD's own files
                if (disc != null && ext is ".vob" && fileName.StartsWith("VIDEO_TS", StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(new Candidate(file, image ? SourceKind.Iso : SourceKind.File, Path.GetFileNameWithoutExtension(file), dir, name, parent, extra, depth == 0));
            }
            foreach (string sub in Directory.EnumerateDirectories(dir, "*", options))
            {
                string subName = Path.GetFileName(sub);
                if (SkipFolders.Any(s => s.Equals(subName, StringComparison.OrdinalIgnoreCase))) continue;
                if (subName.Equals("sample", StringComparison.OrdinalIgnoreCase) || subName.Equals("samples", StringComparison.OrdinalIgnoreCase)) continue;
                bool isExtra = extra || ExtrasFolders.Any(s => s.Equals(subName, StringComparison.OrdinalIgnoreCase));
                Walk(sub, depth + 1, found, isExtra, cancel, hidden);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    private static long SafeLength(string file)
    {
        try { return new FileInfo(file).Length; }
        catch { return 0; }
    }

    /// <summary>DVD folder (VIDEO_TS), Blu-ray folder (BDMV), or neither.</summary>
    public static SourceKind? DiscFolderKind(string dir)
    {
        try
        {
            if (File.Exists(Path.Combine(dir, "VIDEO_TS", "VIDEO_TS.IFO")) || File.Exists(Path.Combine(dir, "VIDEO_TS.IFO"))) return SourceKind.DvdFolder;
            // a copied DVD without VIDEO_TS.IFO (only the VTS_xx files), in VIDEO_TS or loose in the folder
            foreach (string where in new[] { Path.Combine(dir, "VIDEO_TS"), dir })
                if (Directory.Exists(where) && Directory.EnumerateFiles(where, "VTS_*_0.IFO").Any()) return SourceKind.DvdFolder;
            if (File.Exists(Path.Combine(dir, "BDMV", "index.bdmv")) || File.Exists(Path.Combine(dir, "BDMV", "INDEX.BDM"))) return SourceKind.BluRayFolder;
        }
        catch
        {
            // unreadable
        }
        return null;
    }

    /// <summary>Puts CD1/CD2 (and Disc 1/Disc 2 folders) of the same movie together and makes the entries.</summary>
    private static IEnumerable<VideoItem> Group(string root, List<Candidate> found, FolderKind folderKind, LibraryMode mode, HashSet<string> noJoin)
    {
        var groups = found.GroupBy(c =>
        {
            string key = NameParser.WithoutPart(c.Name, out string? part);
            // "Part 1 / Disc 2" files become one video, unless the folder's parts were separated by hand
            bool join = part != null && !noJoin.Contains(c.GroupDir.TrimEnd('\\'));
            return !join ? "\u0001" + c.Path.ToLowerInvariant() : c.GroupDir.ToLowerInvariant() + "|" + key;
        });

        foreach (var g in groups)
        {
            List<Candidate> list = g.OrderBy(c => PartOrder(c.Name)).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Candidate first = list[0];
            FolderKind fk = folderKind == FolderKind.Auto && mode == LibraryMode.Music ? FolderKind.MusicVideos : folderKind;
            string parseName = first.Name;
            if (first.Source != SourceKind.File && (first.Name.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase) || first.Name.Length == 0))
                parseName = first.Parent ?? first.Name;

            NameParser.Parsed parsed = fk == FolderKind.Anime
                ? NameParser.ParseAnime(parseName, first.Parent, first.GrandParent)
                : NameParser.Parse(parseName, first.Parent, first.GrandParent);
            if (fk == FolderKind.Shows && parsed.Season == null)
            {
                // a TV folder: "Show - 05" counts as an episode too
                NameParser.Parsed anime = NameParser.ParseAnime(parseName, first.Parent, first.GrandParent);
                if (anime.Season != null) parsed = anime;
            }

            VideoKind kind = fk switch
            {
                FolderKind.Movies => VideoKind.Movie,
                FolderKind.Shows => parsed.Season != null ? VideoKind.Episode : VideoKind.Movie,
                FolderKind.Anime => VideoKind.Anime,
                FolderKind.MusicVideos => VideoKind.MusicVideo,
                FolderKind.Live => VideoKind.Live,
                FolderKind.MusicDvd => VideoKind.MusicDvd,
                _ => parsed.Season != null ? VideoKind.Episode : VideoKind.Movie,
            };
            if (first.Extra && mode == LibraryMode.Movies) kind = VideoKind.Other;
            if (kind == VideoKind.Movie && fk == FolderKind.Movies) parsed = parsed with { Show = null, Season = null, Episode = null };

            string? artist = null;
            if (kind is VideoKind.MusicVideo or VideoKind.Live or VideoKind.MusicDvd)
            {
                var music = NameParser.ParseMusic(parseName, first.Parent, first.ParentIsRoot, first.GrandParent);
                artist = music.Artist;
                parsed = new NameParser.Parsed(music.Title, music.Year, null, null, null, null);
                if (kind == VideoKind.MusicVideo && music.Live && fk != FolderKind.MusicVideos) kind = VideoKind.Live;
            }

            VideoItem item = new()
            {
                Id = MakeId(first.Path),
                Artist = artist,
                Kind = kind,
                Title = parsed.Season != null ? parsed.Show ?? parsed.Title : parsed.Title,
                Year = parsed.Year,
                Show = parsed.Show,
                Season = parsed.Season,
                Episode = parsed.Episode,
                EpisodeTitle = parsed.EpisodeTitle,
                Folder = first.Source == SourceKind.File || first.Source == SourceKind.Iso ? Path.GetDirectoryName(first.Path) ?? "" : first.GroupDir,
                Root = root,
                Added = SafeDate(first.Path),
            };
            if (first.Extra && first.Parent != null) item.Title = parsed.Title;
            if (item.Kind == VideoKind.Anime && parsed.Season == null) { item.Show = null; item.Episode = null; }   // an anime movie

            for (int i = 0; i < list.Count; i++)
            {
                Candidate c = list[i];
                NameParser.WithoutPart(c.Name, out string? part);
                string label = list.Count == 1 ? KindLabel(c.Source)
                    : c.Source == SourceKind.File ? "Part " + (part ?? (i + 1).ToString())
                    : "Disc " + (part ?? (i + 1).ToString());
                item.Parts.Add(new VideoPart { Path = c.Path, Source = c.Source, Label = label });
            }
            yield return item;
        }
    }

    private static int PartOrder(string name)
    {
        NameParser.WithoutPart(name, out string? part);
        if (part == null) return 0;
        if (int.TryParse(part, out int n)) return n;
        return part[0] - 'A' + 1;
    }

    public static string KindLabel(SourceKind source) => source switch
    {
        SourceKind.DvdFolder => "DVD",
        SourceKind.BluRayFolder => "Blu-ray",
        SourceKind.Iso => "Disc image",
        SourceKind.Drive => "Disc",
        _ => "File",
    };

    private static DateTime SafeDate(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTime(path) : Directory.GetLastWriteTime(path); }
        catch { return DateTime.Now; }
    }

    public static string MakeId(string path)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(path.Trim().TrimEnd('\\', '/').ToLowerInvariant()));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    // ================================================================ disc drives

    /// <summary>Looks at the DVD / Blu-ray drives: a disc that was put in shows up (and is remembered by its label).</summary>
    public void RefreshDrives()
    {
        if (RefreshDrivesCore())
        {
            Save();
            RaiseChanged();
        }
    }

    private bool RefreshDrivesCore()
    {
        if (!Settings.ScanDrives) return false;
        bool changed = false;
        List<(string Root, string Label, SourceKind Kind)> present = new();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.CDRom || !drive.IsReady) continue;
                    string root = drive.RootDirectory.FullName;
                    SourceKind kind = DiscFolderKind(root) == SourceKind.BluRayFolder ? SourceKind.BluRayFolder : SourceKind.DvdFolder;
                    bool video = DiscFolderKind(root) != null
                        || Directory.EnumerateFiles(root, "*", new EnumerationOptions { IgnoreInaccessible = true })
                            .Any(f => VideoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
                    if (!video) continue;
                    present.Add((root, drive.VolumeLabel, kind));
                }
                catch
                {
                    // drive not ready
                }
            }
        }
        catch
        {
            return false;
        }

        lock (sync)
        {
            List<VideoItem> drives = items.Where(i => i.Parts.Any(p => p.Source == SourceKind.Drive)).ToList();
            foreach (VideoItem d in drives)
            {
                bool now = present.Any(p => p.Label.Equals(d.VolumeLabel ?? "", StringComparison.OrdinalIgnoreCase));
                if (d.Missing == now)
                {
                    d.Missing = !now;
                    changed = true;
                }
            }
            foreach ((string root, string label, SourceKind kind) in present)
            {
                VideoItem? known = drives.FirstOrDefault(d => (d.VolumeLabel ?? "").Equals(label, StringComparison.OrdinalIgnoreCase));
                if (known != null)
                {
                    known.Parts[0].Path = root;   // same disc, maybe another drive letter
                    continue;
                }
                string title = label.Length > 0 ? NameParser.FromVolumeLabel(label) : "Disc in " + root.TrimEnd('\\');
                NameParser.Parsed parsed = NameParser.Parse(title);
                items.Add(new VideoItem
                {
                    Id = "disc-" + MakeId(label.Length > 0 ? label : root),
                    Kind = Mode == LibraryMode.Music ? VideoKind.MusicDvd : VideoKind.Disc,
                    Title = parsed.Title,
                    Year = parsed.Year,
                    VolumeLabel = label,
                    Folder = root,
                    Root = root,
                    Parts = { new VideoPart { Path = root, Source = SourceKind.Drive, Label = kind == SourceKind.BluRayFolder ? "Blu-ray" : "DVD" } },
                });
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>A file or folder chosen by hand (not in the library): an entry to play it.</summary>
    public static VideoItem FromPath(string path)
    {
        // VIDEO_TS.IFO, VTS_01_0.IFO or a .VOB of a DVD folder: play the whole DVD (with its titles and menus)
        string ext0 = Path.GetExtension(path).ToLowerInvariant();
        if (ext0 is ".ifo" or ".vob" or ".bup" && Path.GetDirectoryName(path) is string dvdDir && DiscFolderKind(dvdDir) == SourceKind.DvdFolder)
        {
            string folder = Path.GetFileName(dvdDir).Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase) ? Directory.GetParent(dvdDir)?.FullName ?? dvdDir : dvdDir;
            path = folder;
        }
        SourceKind source = Directory.Exists(path)
            ? DiscFolderKind(path) ?? SourceKind.DvdFolder
            : ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) ? SourceKind.Iso : SourceKind.File;
        string name = Directory.Exists(path) ? Path.GetFileName(path.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(path);
        if (name.Length == 0) name = path;
        NameParser.Parsed p = NameParser.Parse(name, Path.GetFileName(Path.GetDirectoryName(path) ?? ""));
        return new VideoItem
        {
            Id = MakeId(path),
            Kind = p.Season != null ? VideoKind.Episode : VideoKind.Movie,
            Title = p.Season != null ? p.Show ?? p.Title : p.Title,
            Year = p.Year,
            Show = p.Show,
            Season = p.Season,
            Episode = p.Episode,
            Folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? "",
            Parts = { new VideoPart { Path = path, Source = source, Label = KindLabel(source) } },
        };
    }

    /// <summary>Finds the library entry for a path (to keep where it stopped), or null.</summary>
    public VideoItem? Find(string id)
    {
        lock (sync) return items.FirstOrDefault(i => i.Id == id);
    }

    // ================================================================ playback state

    public void SetResume(VideoItem item, int part, int title, long ms, long lengthMs)
    {
        bool nearEnd = lengthMs > 0 && ms > lengthMs - Math.Max(60_000, lengthMs / 20) && part >= item.Parts.Count - 1;
        if (nearEnd)
        {
            MarkWatched(item, true, save: false);
        }
        else
        {
            item.ResumeMs = ms < 20_000 ? 0 : ms;
            item.ResumePart = part;
            item.ResumeTitle = title;
        }
        item.LastPlayed = DateTime.Now;
        Save();
        RaiseChanged();
    }

    public void MarkWatched(VideoItem item, bool watched, bool save = true)
    {
        item.Watched = watched;
        if (watched)
        {
            item.PlayCount++;
            item.ResumeMs = 0;
            item.ResumePart = 0;
            item.ResumeTitle = -1;
        }
        if (!save) return;
        Save();
        RaiseChanged();
    }

    public void SetTags(VideoItem item, IEnumerable<string> tags)
    {
        item.Tags = tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Save();
        RaiseChanged();
    }

    public List<string> AllTags()
    {
        lock (sync) return items.SelectMany(i => i.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public List<string> AllCollections()
    {
        lock (sync) return items.Where(i => !string.IsNullOrWhiteSpace(i.Collection)).Select(i => i.Collection!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).ToList();
    }
}
