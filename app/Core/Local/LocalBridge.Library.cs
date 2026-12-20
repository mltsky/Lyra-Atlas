using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// The library: pages of songs for the screens, covers, lyrics, playlists, and the scan of the music folders.
public sealed partial class LocalBridge
{
    private List<StoredTrack>? pages;          // the list being sent in pages (kept as it was when the first page was asked)
    private readonly SemaphoreSlim coverGate = new(3, 3);
    private CancellationTokenSource scanCancel = new();
    private bool scanning;
    private bool rescanAfter;

    private static readonly string[] SyncedSidecars = { ".lrc", ".elrc", ".srt", ".vtt" };
    private static readonly string[] PlainSidecars = { ".txt" };

    private bool RunLibrary(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "get_tracks":
                {
                    int offset = Math.Max(0, (int)m.Num("offset"));
                    int limit = Math.Clamp((int)m.Num("limit", 300), 1, 5000);
                    if (m.Bool("refresh") || pages == null || offset == 0) pages = store.Tracks.ToList();
                    Emit(new Dictionary<string, object?>
                    {
                        ["type"] = "tracks",
                        ["offset"] = offset,
                        ["total"] = pages.Count,
                        ["tracks"] = pages.Skip(offset).Take(limit).Select(t => t.ToMessage(withLength: true)).ToList(),
                    });
                    return true;
                }
            case "get_tracks_info":
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "tracks_info",
                    ["tracks"] = Strings(m, "urls").Select(u => Info(u)?.ToMessage() ?? new() { ["url"] = u }).ToList(),
                });
                return true;
            case "get_track_lengths":
                {
                    Dictionary<string, string> lengths = new();
                    foreach (string url in Strings(m, "urls").Take(500))
                    {
                        StoredTrack? t = Info(url);
                        if (t != null && t.DurationMs <= 0 && File.Exists(url))
                        {
                            TagIO.Refresh(t);
                            store.MarkDirty();
                        }
                        lengths[url] = t?.Length ?? "";
                    }
                    Emit(new Dictionary<string, object?> { ["type"] = "track_lengths", ["lengths"] = lengths });
                    return true;
                }
            case "get_cover":
                {
                    string? url = m.Str("url");
                    if (url == null) { ok = false; error = "missing_url"; return true; }
                    int size = Math.Clamp((int)m.Num("size", 300), 32, 1200);
                    _ = SendCoverAsync(url, size);
                    return true;
                }
            case "get_artist_picture":
                {
                    string artist = m.Str("artist") ?? "";
                    List<string> folders = store.Tracks
                        .Where(t => string.Equals(t.Tag("album_artist"), artist, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(t.Tag("artist"), artist, StringComparison.OrdinalIgnoreCase))
                        .Select(t => Path.GetDirectoryName(t.Path) ?? "")
                        .Where(d => d.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Take(30)
                        .ToList();
                    _ = Task.Run(() =>
                    {
                        List<string> found = ArtistPictures(folders);
                        Emit(new Dictionary<string, object?> { ["type"] = "artist_picture", ["artist"] = artist, ["paths"] = found });
                    });
                    return true;
                }
            case "get_lyrics":
                {
                    string? url = m.Str("url");
                    if (string.IsNullOrEmpty(url)) url = nowUrl;
                    if (string.IsNullOrEmpty(url)) { ok = false; error = "no_track"; return true; }
                    string target = url;
                    _ = Task.Run(() => Emit(BuildLyrics(target)));
                    return true;
                }

            // ---- playlists: made, filled, renamed and deleted from the app
            case "playlist_create":
                {
                    string name = (m.Str("name") ?? "").Trim();
                    if (name.Length == 0) { ok = false; error = "missing_name"; return true; }
                    StoredPlaylist list = new() { Id = Guid.NewGuid().ToString("N")[..12], Name = name, Files = Strings(m, "urls").ToList() };
                    store.Playlists.Add(list);
                    PlaylistsChanged(list.Url);
                    return true;
                }
            case "playlist_add":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    if (list == null) { ok = false; error = "no_such_playlist"; return true; }
                    list.Files.AddRange(Strings(m, "urls"));
                    PlaylistsChanged(list.Url);
                    return true;
                }
            case "playlist_remove":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    if (list == null) { ok = false; error = "no_such_playlist"; return true; }
                    foreach (int index in m.Arr("indices").Select(e => e.TryGetInt32(out int v) ? v : -1).Where(v => v >= 0 && v < list.Files.Count).OrderByDescending(v => v).Distinct())
                        list.Files.RemoveAt(index);
                    PlaylistsChanged(list.Url);
                    return true;
                }
            case "playlist_move":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    int from = (int)m.Num("from", -1), to = (int)m.Num("to", -1);
                    if (list == null || from < 0 || from >= list.Files.Count || to < 0 || to >= list.Files.Count) { ok = false; error = "no_such_playlist"; return true; }
                    string file = list.Files[from];
                    list.Files.RemoveAt(from);
                    list.Files.Insert(to, file);
                    PlaylistsChanged(list.Url);
                    return true;
                }
            case "playlist_rename":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    string name = (m.Str("name") ?? "").Trim();
                    if (list == null || name.Length == 0) { ok = false; error = "no_such_playlist"; return true; }
                    list.Name = name;
                    PlaylistsChanged(list.Url);
                    return true;
                }
            case "playlist_delete":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    if (list == null) { ok = false; error = "no_such_playlist"; return true; }
                    store.Playlists.Remove(list);
                    PlaylistsChanged(null);
                    return true;
                }

            // ---- playlists
            case "get_playlists":
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "playlists",
                    ["playlists"] = store.Playlists
                        .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(p => new Dictionary<string, object?> { ["url"] = p.Url, ["name"] = p.Name })
                        .ToList(),
                });
                return true;
            case "get_playlist_tracks":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    if (list == null) { ok = false; error = "no_such_playlist"; return true; }
                    int offset = Math.Max(0, (int)m.Num("offset"));
                    int limit = Math.Clamp((int)m.Num("limit", 500), 1, 5000);
                    Emit(new Dictionary<string, object?>
                    {
                        ["type"] = "playlist_tracks",
                        ["url"] = m.Str("url"),
                        ["offset"] = offset,
                        ["total"] = list.Files.Count,
                        ["tracks"] = list.Files.Skip(offset).Take(limit)
                            .Select(f => Info(f)?.ToMessage(withLength: true) ?? new() { ["url"] = f, ["title"] = Path.GetFileNameWithoutExtension(f) })
                            .ToList(),
                    });
                    return true;
                }
            case "play_playlist":
                {
                    StoredPlaylist? list = store.Playlist(m.Str("url"));
                    if (list == null || list.Files.Count == 0) { ok = false; error = "no_such_playlist"; return true; }
                    ReplaceQueue(list.Files, 0);
                    return true;
                }

            // ---- the standalone library itself
            case "convert_audio":
                StartConvert(m);
                return true;
            case "scan_library":
                StartScan(true);
                return true;
            case "library_info":
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "library_info",
                    ["tracks"] = store.Count,
                    ["playlists"] = store.Playlists.Count,
                    ["scanning"] = scanning,
                    ["syncing"] = syncing,
                });
                return true;
        }
        return false;
    }

    /// <summary>Songs whose cover can't be read (a format Windows has no decoder for): not read again this session — they
    /// were read and failed every time their album showed.</summary>
    private readonly HashSet<string> coverFailed = new(StringComparer.OrdinalIgnoreCase);

    // (disc → the song carrying its artwork, "" = none: asked once)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> discArtSource = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The artwork of the disc a song belongs to, when the song has none itself (the disc's artwork was put in only
    /// some of its songs): the same disc of the same album in the same folder.</summary>
    private byte[]? DiscArtOf(string path)
    {
        try
        {
            StoredTrack? song = store.Get(path);
            if (song == null) return null;
            string folder = Path.GetDirectoryName(path) ?? "";
            string album = song.Tag("album");
            if (album.Length == 0) return null;
            string disc = song.Tag("disc_no");
            string key = folder + "\u0001" + album + "\u0001" + disc;
            string source = discArtSource.GetOrAdd(key, _ =>
            {
                IEnumerable<StoredTrack> mates = store.Tracks
                    .Where(t => string.Equals(Path.GetDirectoryName(t.Path), folder, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(t.Tag("album"), album, StringComparison.OrdinalIgnoreCase) && t.Tag("disc_no") == disc)
                    .OrderBy(t => int.TryParse(t.Tag("track_no").Split('/')[0], out int n) ? n : 999).ThenBy(t => t.Path);
                foreach (StoredTrack t in mates)
                    if (TagIO.ReadPicture(t.Path) != null) return t.Path;
                return "";
            });
            return source.Length > 0 && !string.Equals(source, path, StringComparison.OrdinalIgnoreCase) ? TagIO.ReadPicture(source) : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task SendCoverAsync(string url, int size)
    {
        bool failedBefore;
        lock (coverFailed) failedBefore = coverFailed.Contains(url);
        string? data = null;
        if (failedBefore)
        {
            Emit(new Dictionary<string, object?> { ["type"] = "cover", ["url"] = url, ["size"] = size, ["data"] = null });
            return;
        }
        await coverGate.WaitAsync().ConfigureAwait(false);
        try
        {
            byte[]? bytes = await Task.Run(() => CoverFinder.Find(url)).ConfigureAwait(false);
            if (bytes != null) data = Convert.ToBase64String(CoverFinder.ResizeToJpeg(bytes, size));
        }
        catch (Exception ex)
        {
            lock (coverFailed) coverFailed.Add(url);
            CrashLog.Mark("capa (" + url + "): " + ex.Message);
        }
        finally
        {
            coverGate.Release();
        }
        Emit(new Dictionary<string, object?> { ["type"] = "cover", ["url"] = url, ["size"] = size, ["data"] = data });
    }

    /// <summary>Pictures named "artist" in the albums' folders and in the folder above them (Artist\Album\song.mp3).</summary>
    private static List<string> ArtistPictures(List<string> folders)
    {
        List<string> found = new();
        HashSet<string> looked = new(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in folders)
        {
            foreach (string? dir in new[] { folder, Path.GetDirectoryName(folder) })
            {
                if (string.IsNullOrEmpty(dir) || !looked.Add(dir)) continue;
                try
                {
                    foreach (string ext in new[] { ".jpg", ".jpeg", ".png", ".webp" })
                    {
                        string path = Path.Combine(dir, "artist" + ext);
                        if (File.Exists(path) && !found.Contains(path, StringComparer.OrdinalIgnoreCase)) found.Add(path);
                    }
                }
                catch { /* unreadable folder */ }
            }
            if (found.Count >= 5) break;
        }
        return found;
    }

    // ================================================================ lyrics

    /// <summary>Every lyric found for the song (the app picks the best: timed ones first), as the plugin sends them.</summary>
    private static Dictionary<string, object?> BuildLyrics(string url)
    {
        List<Dictionary<string, object?>> candidates = new();
        List<Dictionary<string, object?>> sources = new();
        HashSet<string> seen = new();

        void Add(string source, string? text)
        {
            sources.Add(new() { ["source"] = source, ["chars"] = text?.Length ?? 0 });
            if (string.IsNullOrWhiteSpace(text)) return;
            if (text.Length > 500000) text = text[..500000];
            if (!seen.Add(text.Trim())) return;
            candidates.Add(new() { ["source"] = source, ["text"] = text });
        }

        Add("library_synced", TagIO.ReadSyncedLyrics(url));
        foreach (string ext in SyncedSidecars) Add("file" + ext, ReadSidecar(url, ext));
        Add("tag", TagIO.ReadLyricsTag(url));
        foreach (string ext in PlainSidecars) Add("file" + ext, ReadSidecar(url, ext));

        return new()
        {
            ["type"] = "lyrics",
            ["url"] = url,
            ["candidates"] = candidates,
            ["sources"] = sources,
        };
    }

    private static string? ReadSidecar(string audioPath, string extension)
    {
        try
        {
            string path = Path.ChangeExtension(audioPath, extension);
            if (!File.Exists(path)) path = audioPath + extension;
            if (!File.Exists(path)) return null;
            byte[] b = File.ReadAllBytes(path);
            if (b.Length == 0 || b.Length > 2 * 1024 * 1024) return null;
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch { return Encoding.Latin1.GetString(b); }
        }
        catch
        {
            return null;
        }
    }

    // ================================================================ scanning the folders

    /// <summary>
    /// Looks for new, changed and removed songs: the library's files (MusicBee's among them) and everything in the music
    /// folders. Tags are read in the background; the results join the library on the engine's thread, in batches.
    /// </summary>
    private void StartScan(bool announce)
    {
        if (scanning)
        {
            rescanAfter = true;
            return;
        }
        scanning = true;
        List<(string Path, long Size, long Modified)> known = store.Tracks.Select(t => (t.Path, t.Size, t.Modified)).ToList();
        List<string> folders = config.MusicFolders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        CancellationToken token = scanCancel.Token;
        if (announce && folders.Count > 0) Notice("local.scan_started");
        HashSet<string> hiddenNow = new(HiddenPaths(), StringComparer.OrdinalIgnoreCase);
        _ = Task.Run(() => ScanWork(known, folders, announce, token, hiddenNow));
    }

    private async Task ScanWork(List<(string Path, long Size, long Modified)> known, List<string> folders, bool announce, CancellationToken token, HashSet<string> hiddenNow)
    {
        int added = 0, updated = 0, removed = 0;
        List<StoredTrack> fresh = new();
        List<StoredTrack> changed = new();
        List<string> gone = new();
        HashSet<string> seen = new(known.Select(k => k.Path), StringComparer.OrdinalIgnoreCase);
        seen.UnionWith(hiddenNow);   // (albums hidden from the library stay out)
        DateTime lastAnnounce = DateTime.UtcNow;
        DateTime lastShown = DateTime.UtcNow;

        async Task Flush(bool force)
        {
            if (!force && fresh.Count + changed.Count + gone.Count < 40) return;   // (small batches: new albums show soon)
            List<StoredTrack> f = fresh.ToList(), c = changed.ToList();
            List<string> g = gone.ToList();
            fresh.Clear(); changed.Clear(); gone.Clear();
            (int a, int u, int r) = await Ask(() => MergeScan(f, c, g)).ConfigureAwait(false);
            added += a; updated += u; removed += r;
            // the new songs show while the scan goes on (the open library reloads), at most every 8 seconds
            if (a + r > 0 && DateTime.UtcNow - lastShown > TimeSpan.FromSeconds(8))
            {
                lastShown = DateTime.UtcNow;
                Post(() => { pages = null; EmitEvent("library_changed"); });
            }
            if (announce && DateTime.UtcNow - lastAnnounce > TimeSpan.FromSeconds(20) && added > 0)
            {
                lastAnnounce = DateTime.UtcNow;
                Notice("local.scan_progress", added);
            }
        }

        try
        {
            // 1) the songs already in the library
            foreach ((string path, long size, long modified) in known)
            {
                if (token.IsCancellationRequested) return;
                try
                {
                    FileInfo info = new(path);
                    if (!info.Exists)
                    {
                        // only when the drive is there (a USB drive that is not plugged in does not empty the library)
                        string? root = Path.GetPathRoot(path);
                        string? dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(root) && Directory.Exists(root) && (dir == null || !IsUnderMissingShare(dir))) gone.Add(path);
                    }
                    else if (info.Length != size || info.LastWriteTimeUtc.Ticks != modified)
                    {
                        changed.Add(TagIO.Read(path));
                    }
                }
                catch { /* unreadable: left as it is */ }
                await Flush(false).ConfigureAwait(false);
            }

            // 2) new files in the music folders
            EnumerationOptions options = new()
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System,
                ReturnSpecialDirectories = false,
            };
            foreach (string folder in folders)
            {
                if (token.IsCancellationRequested) return;
                if (!Directory.Exists(folder)) continue;
                IEnumerable<FileInfo> files;
                try { files = new DirectoryInfo(folder).EnumerateFiles("*", options); }
                catch { continue; }
                foreach (FileInfo file in files)
                {
                    if (token.IsCancellationRequested) return;
                    if (!TagIO.IsAudio(file.Name) || file.Name.StartsWith("._", StringComparison.Ordinal)) continue;
                    if (file.FullName.Contains(Path.DirectorySeparatorChar + HoldName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;   // (removed albums, held)
                    if (!seen.Add(file.FullName)) continue;
                    fresh.Add(TagIO.Read(file.FullName));
                    await Flush(false).ConfigureAwait(false);
                }
            }
            await Flush(true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLog.Write("biblioteca própria (procurar músicas)", ex);
        }
        finally
        {
            int a = added, u = updated, r = removed;
            Post(() =>
            {
                scanning = false;
                CrashLog.Mark($"biblioteca própria: busca terminada (+{a}, ~{u}, -{r})");
                if (a + u + r > 0)
                {
                    store.Save();
                    lastSave = DateTime.UtcNow;
                    pages = null;
                    EmitEvent("library_changed");
                }
                if (announce || a + r > 0) Notice("local.scan_done", a, u, r, store.Count);
                if (rescanAfter)
                {
                    rescanAfter = false;
                    StartScan(false);
                }
            });
        }
    }

    private static bool IsUnderMissingShare(string dir)
    {
        // \\server\share\... : the share itself must answer, or the whole share counts as offline
        if (!dir.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        string[] parts = dir.TrimStart('\\').Split('\\');
        if (parts.Length < 2) return true;
        try { return !Directory.Exists(@"\\" + parts[0] + "\\" + parts[1]); }
        catch { return true; }
    }

    /// <summary>On the engine's thread: new songs in, changed ones read again (keeping the library's own values), removed ones out.</summary>
    private (int Added, int Updated, int Removed) MergeScan(List<StoredTrack> fresh, List<StoredTrack> changed, List<string> gone)
    {
        int added = 0, updated = 0, removed = 0;
        foreach (StoredTrack t in fresh)
        {
            if (store.Contains(t.Path)) continue;   // the MusicBee import got there first
            store.Add(t);
            added++;
        }
        foreach (StoredTrack t in changed)
        {
            StoredTrack? old = store.Get(t.Path);
            if (old == null) continue;
            old.Tags = t.Tags;
            old.DurationMs = t.DurationMs;
            old.Bitrate = t.Bitrate;
            old.SampleRate = t.SampleRate;
            old.Channels = t.Channels;
            old.Codec = t.Codec;
            old.Size = t.Size;
            old.Modified = t.Modified;
            CoverFinder.Forget(t.Path);
            store.MarkDirty();
            updated++;
        }
        removed = store.RemoveMany(gone.Where(path => !string.Equals(path, nowUrl, StringComparison.OrdinalIgnoreCase)));
        if (added + removed > 0) pages = null;
        return (added, updated, removed);
    }

    /// <summary>What runs when the engine starts: the MusicBee sync (when chosen), then the folder scan.</summary>
    private void StartupWork()
    {
        SetupInbox();
        bool sync = config.MusicBeeImported && config.MusicBeeSyncOnStart;
        if (sync) StartSync(config.MusicBeeSyncMethod == "launch" ? "launch" : "export", silent: true, scanAfter: config.ScanOnStart);
        else if (config.ScanOnStart) StartScan(store.Count == 0);
    }

    private static string FormatDate(DateTime? d) =>
        d is DateTime value && value > DateTime.MinValue ? value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : "";

    /// <summary>A playlist changed: saved, and the app told (its list of playlists, and the one changed).</summary>
    private void PlaylistsChanged(string? url)
    {
        store.MarkDirty();
        store.Save();
        Emit(new Dictionary<string, object?> { ["type"] = "playlist_changed", ["url"] = url });
    }
}
