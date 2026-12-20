using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HtpcPlayer.Core.Local;

/// <summary>One song of the player's own library: its tags (as read from the file, or imported from MusicBee) and what the
/// library keeps about it (rating, love, play count...).</summary>
public sealed class StoredTrack
{
    public string Path { get; set; } = "";

    /// <summary>title, artist, album, album_artist, year, genre, track_no, track_count, disc_no, disc_count, composer, conductor,
    /// grouping, publisher, mood, bpm, comment, disc_name, release_type, media_type, label (see <see cref="TagIO.TagKeys"/>).</summary>
    public Dictionary<string, string> Tags { get; set; } = new();

    public double Rating { get; set; }          // 0 to 5 (half stars allowed)
    public bool Love { get; set; }
    public bool Ban { get; set; }
    public int PlayCount { get; set; }
    public int SkipCount { get; set; }
    public DateTime? LastPlayed { get; set; }
    public DateTime Added { get; set; }

    // From the file
    public long DurationMs { get; set; }
    public int Bitrate { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public string Codec { get; set; } = "";
    public long Size { get; set; }
    public long Modified { get; set; }          // the file's last write time (UTC ticks): a change means "read the tags again"

    /// <summary>The values MusicBee had at the last sync. A field MusicBee changed since then is brought in again;
    /// one changed only here is kept.</summary>
    public Dictionary<string, string>? MusicBee { get; set; }
    /// <summary>What each other player said at the last import (itunes, mediamonkey, clementine, strawberry, kodi): only what changed there since comes in again.</summary>
    public Dictionary<string, Dictionary<string, string>>? Imported { get; set; }

    public string Tag(string key) => Tags.TryGetValue(key, out string? v) ? v : "";

    public void SetTag(string key, string? value)
    {
        string text = (value ?? "").Trim();
        if (text.Length == 0) Tags.Remove(key);
        else Tags[key] = text;
    }

    public string RatingText => Rating <= 0 ? "" : Rating.ToString("0.#", CultureInfo.InvariantCulture);

    public string LoveText => Love ? "L" : Ban ? "B" : "";

    public static string FormatLength(long ms)
    {
        if (ms <= 0) return "";
        TimeSpan t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    public string Length => FormatLength(DurationMs);

    /// <summary>The track as the plugin sends it (the same fields, so the screens read both the same way).</summary>
    /// <summary>The library's category of a song (modern, classical, soundtracks): set by the engine (its folders and the CATEGORY tag).</summary>
    public static Func<StoredTrack, string>? CategoryOf { get; set; }

    public Dictionary<string, object?> ToMessage(bool withLength = false)
    {
        Dictionary<string, object?> t = new()
        {
            ["url"] = Path,
            ["title"] = Tag("title"),
            ["artist"] = Tag("artist"),
            ["album"] = Tag("album"),
            ["album_artist"] = Tag("album_artist"),
            ["year"] = Tag("year"),
            ["genre"] = Tag("genre"),
            ["track_no"] = Tag("track_no"),
            ["disc_no"] = DiscText(),
            ["rating"] = RatingText,
            ["favorite"] = Love,
            ["banned"] = Ban,
        };
        foreach (string extra in new[] { "disc_name", "release_type", "media_type", "composer", "conductor", "work", "section", "movement_name", "movement", "franchise", "st_type", "st_title", "score_kind", "release_version", "version_of", "version_kind",
                                         "opus", "work_key", "composed", "orchestra", "soloists", "choir" })
        {
            string v = Tag(extra);
            if (v.Length > 0) t[extra] = v;
        }
        if (CategoryOf?.Invoke(this) is string category && category != "modern") t["category"] = category;
        if (withLength) t["length"] = Length;
        // (the file's quality, for the album panel's format badge)
        // the custom tags read from the files (MOOD, LANGUAGE…): the library can list and sort by them too
        foreach ((string key, string value) in Tags)
            if (key.StartsWith("x_", StringComparison.Ordinal) && value.Length > 0) t[key] = value;
        if (Bitrate > 0) t["bitrate"] = Bitrate.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (SampleRate > 0) t["sample_rate"] = SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return t;
    }

    private string DiscText()
    {
        string disc = Tag("disc_no");
        string count = Tag("disc_count");
        return disc.Length > 0 && count.Length > 0 && !disc.Contains('/') ? disc + "/" + count : disc;
    }

    /// <summary>Title shown when the file has none.</summary>
    public string DisplayTitle => Tag("title") is { Length: > 0 } t ? t : System.IO.Path.GetFileNameWithoutExtension(Path);
}

public sealed class StoredPlaylist
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Files { get; set; } = new();
    public string? MusicBeeName { get; set; }   // came from MusicBee (synced by this name)
    public string? MusicBeeSig { get; set; }    // MusicBee's list at the last sync (a change there replaces this one)
    public string? ImportedFrom { get; set; }   // came from another player (itunes, mediamonkey, clementine, strawberry, kodi, playlists)
    public string? ImportedName { get; set; }   // its name there
    public string? ImportedSig { get; set; }    // its list at the last import

    public string Url => "playlist:" + Id;
}

/// <summary>
/// The player's own music library: every song with its tags and statistics, and the playlists. Saved as JSON in
/// %AppData%\HtpcPlayer\library. Only the engine's worker thread touches it.
/// </summary>
public sealed class MusicStore
{
    public sealed class Snapshot
    {
        public int Version { get; set; } = 1;
        public List<StoredTrack> Tracks { get; set; } = new();
        public List<StoredPlaylist> Playlists { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>A library file read from elsewhere (a backup's tracks.json).</summary>
    public static Snapshot? ReadSnapshot(Stream stream) => JsonSerializer.Deserialize<Snapshot>(stream, Options);

    private readonly List<StoredTrack> tracks = new();
    private readonly Dictionary<string, StoredTrack> byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<StoredPlaylist> playlists = new();

    public static string Dir => Path.Combine(AppConfig.DataDir, "library");
    private static string FilePath => Path.Combine(Dir, "tracks.json");

    public IReadOnlyList<StoredTrack> Tracks => tracks;
    public List<StoredPlaylist> Playlists => playlists;
    public int Count => tracks.Count;

    /// <summary>Changed since the last save.</summary>
    public bool Dirty { get; private set; }

    /// <summary>Bumped on every change to the list of songs (the paging of get_tracks keeps its own copy).</summary>
    public int Generation { get; private set; }

    public void MarkDirty() => Dirty = true;

    public StoredTrack? Get(string? path) => path != null && byPath.TryGetValue(path, out StoredTrack? t) ? t : null;

    public bool Contains(string path) => byPath.ContainsKey(path);

    public void Add(StoredTrack track)
    {
        if (byPath.TryGetValue(track.Path, out StoredTrack? old))
        {
            int i = tracks.IndexOf(old);
            if (i >= 0) tracks[i] = track;
        }
        else
        {
            tracks.Add(track);
        }
        byPath[track.Path] = track;
        Dirty = true;
        Generation++;
    }

    public void Remove(string path)
    {
        if (!byPath.Remove(path, out StoredTrack? old)) return;
        tracks.Remove(old);
        Dirty = true;
        Generation++;
    }

    /// <summary>Removes many songs at once (one pass over the list).</summary>
    public int RemoveMany(IEnumerable<string> paths)
    {
        HashSet<string> gone = new(StringComparer.OrdinalIgnoreCase);
        foreach (string p in paths)
            if (byPath.Remove(p)) gone.Add(p);
        if (gone.Count == 0) return 0;
        tracks.RemoveAll(t => gone.Contains(t.Path));
        Dirty = true;
        Generation++;
        return gone.Count;
    }

    /// <summary>A song's file moved: the library keeps it (statistics and all) under its new path, and the playlists follow it.</summary>
    public bool Move(string from, string to)
    {
        if (!byPath.Remove(from, out StoredTrack? t)) return false;
        if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && byPath.Remove(to, out StoredTrack? other)) tracks.Remove(other);
        t.Path = to;
        byPath[to] = t;
        foreach (StoredPlaylist p in playlists)
            for (int i = 0; i < p.Files.Count; i++)
                if (string.Equals(p.Files[i], from, StringComparison.OrdinalIgnoreCase)) p.Files[i] = to;
        Dirty = true;
        Generation++;
        return true;
    }

    public StoredPlaylist? Playlist(string? url)
    {
        if (url == null) return null;
        string id = url.StartsWith("playlist:", StringComparison.Ordinal) ? url[9..] : url;
        return playlists.FirstOrDefault(p => p.Id == id);
    }

    public void Load()
    {
        tracks.Clear();
        byPath.Clear();
        playlists.Clear();
        foreach (string path in new[] { FilePath, FilePath + ".bak" })
        {
            try
            {
                if (!File.Exists(path)) continue;
                using FileStream stream = File.OpenRead(path);
                Snapshot? snap = JsonSerializer.Deserialize<Snapshot>(stream, Options);
                if (snap == null) continue;
                foreach (StoredTrack t in snap.Tracks)
                {
                    if (string.IsNullOrEmpty(t.Path) || byPath.ContainsKey(t.Path)) continue;
                    t.Tags ??= new();
                    tracks.Add(t);
                    byPath[t.Path] = t;
                }
                playlists.AddRange(snap.Playlists.Where(p => !string.IsNullOrEmpty(p.Id)));
                CrashLog.Mark($"biblioteca própria: {tracks.Count} músicas, {playlists.Count} playlists ({Path.GetFileName(path)})");
                break;
            }
            catch (Exception ex)
            {
                CrashLog.Write("biblioteca própria (abrir " + Path.GetFileName(path) + ")", ex);
                tracks.Clear();
                byPath.Clear();
                playlists.Clear();
            }
        }
        Dirty = false;
        Generation++;
    }

    /// <summary>Writes the library (a new file, then swapped in, keeping the previous one as .bak).</summary>
    public void Save()
    {
        if (!Dirty) return;
        try
        {
            Directory.CreateDirectory(Dir);
            string temp = FilePath + ".tmp";
            using (FileStream stream = File.Create(temp))
                JsonSerializer.Serialize(stream, new Snapshot { Tracks = tracks, Playlists = playlists }, Options);
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, FilePath + ".bak", true);
            else File.Move(temp, FilePath);
            Dirty = false;
        }
        catch (Exception ex)
        {
            CrashLog.Write("biblioteca própria (salvar)", ex);
        }
    }
}
