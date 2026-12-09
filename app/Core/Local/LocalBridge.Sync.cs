using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// The MusicBee import: the first time it brings everything in; later (on startup, or when asked) only what changed in
// MusicBee since the last time, so what was changed here is kept.
public sealed partial class LocalBridge
{
    private CancellationTokenSource? syncCancel;
    private bool syncing;

    private bool RunSync(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "sync_musicbee":
                StartSync(m.Str("method") ?? "export", silent: false, scanAfter: false);
                return true;
            case "import_player":
                StartImport(m.Str("player") ?? "", m.Str("path") ?? "");
                return true;
            case "cancel_sync":
                syncCancel?.Cancel();
                return true;
            case "library_backup":
                _ = BackupAndTell(m.Str("reason") is { Length: > 0 } reason ? reason : "manual");
                return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- library backups

    /// <summary>The library saved first (so the backup has the latest plays), then the zip made away from the engine's thread.</summary>
    private async Task<BackupInfo> BackupNowAsync(string reason)
    {
        int songs = await Ask(() =>
        {
            store.Save();
            lastSave = DateTime.UtcNow;
            SaveSession();
            return store.Count;
        }).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            BackupInfo made = LibraryBackup.Create(config, reason, songs, EngineVersion, config.BackupPictures);
            LibraryBackup.Prune(config);
            return made;
        }).ConfigureAwait(false);
    }

    private async Task BackupAndTell(string reason)
    {
        Dictionary<string, object?> done = new() { ["type"] = "backup_done", ["reason"] = reason };
        try
        {
            BackupInfo made = await BackupNowAsync(reason).ConfigureAwait(false);
            done["ok"] = true;
            done["path"] = made.Path;
            done["size"] = made.Size;
            done["songs"] = made.Songs;
        }
        catch (Exception ex)
        {
            CrashLog.Write("backup", ex);
            done["ok"] = false;
            done["error"] = ex.Message;
        }
        Emit(done);
    }

    /// <summary>Another player's library (PlayerImport): its ratings, counts, dates and playlists, by file.</summary>
    private void StartImport(string player, string path)
    {
        if (syncing) { Notice("local.sync_busy"); return; }
        if (Array.IndexOf(PlayerImport.Players, player) < 0) return;
        if (path.Length == 0)
            path = player switch
            {
                "jellyfin" => config.JellyfinUrl ?? "",
                "plex" => config.PlexUrl ?? "",
                _ => PlayerImport.DefaultPath(player) ?? "",
            };
        if (path.Length == 0)
        {
            Emit(new Dictionary<string, object?> { ["type"] = "sync_done", ["ok"] = false, ["error"] = "import_missing", ["player"] = player, ["silent"] = false });
            return;
        }
        syncing = true;
        syncCancel = new CancellationTokenSource();
        CancellationToken token = syncCancel.Token;
        Notice("local.import_started");
        _ = Task.Run(() => SyncWork(player, silent: false, scanAfter: false, token,
            () => PlayerImport.ReadAsync(player, path, config, token)));
    }

    private void StartSync(string method, bool silent, bool scanAfter)
    {
        if (syncing)
        {
            if (!silent) Notice("local.sync_busy");
            return;
        }
        syncing = true;
        syncCancel = new CancellationTokenSource();
        CancellationToken token = syncCancel.Token;
        if (!silent) Notice(method == "launch" ? "local.sync_started_launch" : "local.sync_started");
        _ = Task.Run(() => SyncWork(method, silent, scanAfter, token));
    }

    /// <summary>
    /// Brings in what was gathered: MusicBee's library (gather null), or another player's (source = that player: only the
    /// songs whose files are here, and only the ratings, counts, dates and playlists).
    /// </summary>
    private async Task SyncWork(string method, bool silent, bool scanAfter, CancellationToken token, Func<Task<ImportData>>? gather = null)
    {
        string from = gather == null ? "musicbee" : method;
        int added = 0, updated = 0, lists = 0;
        string? failure = null;
        string source = "";
        // before another library's numbers come in: a backup, to go back if they were not wanted
        if (!silent && config.BackupBeforeImport)
        {
            try { await BackupNowAsync("before-import").ConfigureAwait(false); }
            catch (Exception ex) { CrashLog.Write("backup antes de importar", ex); }
        }
        try
        {
            DateTime lastProgress = DateTime.UtcNow;
            ImportData data = gather != null ? await gather().ConfigureAwait(false) : await MusicBeeSync.GatherAsync(config, method, (done, total) =>
            {
                if (silent || DateTime.UtcNow - lastProgress < TimeSpan.FromSeconds(6)) return;
                lastProgress = DateTime.UtcNow;
                Notice("local.sync_progress", done, total);
            }, token).ConfigureAwait(false);
            source = data.Source;

            HashSet<string> known = await Ask(() => new HashSet<string>(store.Tracks.Select(t => t.Path), StringComparer.OrdinalIgnoreCase)).ConfigureAwait(false);
            // another player's songs whose paths are not here (a server's, another computer's): found by artist, title and album
            Dictionary<string, string> byTags = from == "musicbee" ? new() : await Ask(() => TagIndex()).ConfigureAwait(false);
            List<(ImportedTrack Imported, StoredTrack? Fresh)> batch = new();
            foreach (ImportedTrack imported in data.Tracks)
            {
                token.ThrowIfCancellationRequested();
                // a song new to this library: its file is read here (length, quality, and the tags MusicBee did not send)
                StoredTrack? fresh = null;
                if (!known.Contains(imported.Path) && from != "musicbee" && !File.Exists(imported.Path))
                {
                    if (MatchByTags(byTags, imported) is not string here) continue;   // not on this computer
                    ImportedTrack moved = new() { Path = here };
                    foreach ((string k, string v) in imported.Values) moved.Values[k] = v;
                    batch.Add((moved, null));
                    continue;
                }
                if (!known.Contains(imported.Path))
                {
                    fresh = File.Exists(imported.Path) ? TagIO.Read(imported.Path) : new StoredTrack { Path = imported.Path, Added = DateTime.UtcNow };
                }
                batch.Add((imported, fresh));
                if (batch.Count >= 300)
                {
                    List<(ImportedTrack, StoredTrack?)> part = batch.ToList();
                    batch.Clear();
                    (int a, int u) = await Ask(() => MergeImport(part, from)).ConfigureAwait(false);
                    added += a;
                    updated += u;
                }
            }
            if (batch.Count > 0)
            {
                (int a, int u) = await Ask(() => MergeImport(batch, from)).ConfigureAwait(false);
                added += a;
                updated += u;
            }
            if (from != "musicbee" || config.MusicBeeImportPlaylists) lists = await Ask(() => MergePlaylists(data.Playlists, from)).ConfigureAwait(false);
        }
        catch (MusicBeeSyncException ex)
        {
            failure = ex.Key;
        }
        catch (OperationCanceledException)
        {
            failure = "cancelled";
        }
        catch (Exception ex)
        {
            CrashLog.Write("importar do MusicBee", ex);
            failure = "error";
        }

        int fa = added, fu = updated, fl = lists;
        string? ff = failure;
        string fs = source;
        Post(() =>
        {
            syncing = false;
            CrashLog.Mark($"importar do MusicBee: +{fa}, ~{fu}, {fl} playlists" + (ff != null ? " (" + ff + ")" : ""));
            if (fa + fu + fl > 0)
            {
                store.Save();
                lastSave = DateTime.UtcNow;
                pages = null;
                EmitEvent("library_changed");
                if (fl > 0) EmitEvent("playlists_changed");
            }
            Emit(new Dictionary<string, object?>
            {
                ["type"] = "sync_done",
                ["ok"] = ff == null,
                ["error"] = ff,
                ["added"] = fa,
                ["updated"] = fu,
                ["playlists"] = fl,
                ["source"] = fs,
                ["silent"] = silent,
                ["total"] = store.Count,
                ["player"] = from,
            });
            if (scanAfter) StartScan(false);
        });
    }

    private static string TagKey(string artist, string title, string album) =>
        string.Join("\n", new[] { artist, title, album }.Select(x => new string((x ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray())));

    /// <summary>The library's songs by artist + title + album, and by artist + title (the first found), for MatchByTags.</summary>
    private Dictionary<string, string> TagIndex()
    {
        Dictionary<string, string> index = new();
        foreach (StoredTrack t in store.Tracks)
        {
            string artist = t.Tag("artist"), title = t.Tag("title");
            if (title.Length == 0) continue;
            index.TryAdd(TagKey(artist, title, t.Tag("album")), t.Path);
            index.TryAdd(TagKey(artist, title, ""), t.Path);
            if (t.Tag("album_artist") is { Length: > 0 } albumArtist) index.TryAdd(TagKey(albumArtist, title, t.Tag("album")), t.Path);
        }
        return index;
    }

    private static string? MatchByTags(Dictionary<string, string> index, ImportedTrack imported)
    {
        string artist = imported.Values.GetValueOrDefault("_artist", ""), title = imported.Values.GetValueOrDefault("_title", "");
        if (title.Length == 0) return null;
        return index.GetValueOrDefault(TagKey(artist, title, imported.Values.GetValueOrDefault("_album", "")))
            ?? index.GetValueOrDefault(TagKey(artist, title, ""));
    }

    /// <summary>On the engine's thread: songs new to the library come in; for the others, what MusicBee changed since the last sync.</summary>
    private (int Added, int Updated) MergeImport(List<(ImportedTrack Imported, StoredTrack? Fresh)> batch, string from = "musicbee")
    {
        int added = 0, updated = 0;
        foreach ((ImportedTrack imported, StoredTrack? fresh) in batch)
        {
            StoredTrack? track = store.Get(imported.Path);
            bool isNew = track == null;
            track ??= fresh ?? new StoredTrack { Path = imported.Path, Added = DateTime.UtcNow };
            Dictionary<string, string>? before = from == "musicbee" ? track.MusicBee : track.Imported?.GetValueOrDefault(from);
            bool first = isNew || before == null;
            bool changed = ApplyMusicBee(track, imported.Values, before, first);
            if (from == "musicbee") track.MusicBee = new Dictionary<string, string>(imported.Values);
            else (track.Imported ??= new())[from] = new Dictionary<string, string>(imported.Values);
            if (isNew)
            {
                store.Add(track);
                added++;
            }
            else
            {
                store.MarkDirty();
                if (changed) updated++;
            }
        }
        if (added > 0) pages = null;
        return (added, updated);
    }

    private static bool ApplyMusicBee(StoredTrack t, Dictionary<string, string> values, Dictionary<string, string>? before, bool first)
    {
        bool changed = false;
        foreach ((string key, string raw) in values)
        {
            string value = raw ?? "";
            string? old = before != null && before.TryGetValue(key, out string? o) ? o : null;
            if (!first && old == value) continue;   // MusicBee did not change it since the last sync: what is here stays

            switch (key)
            {
                case "rating":
                    {
                        double stars = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) ? Math.Clamp(s, 0, 5) : 0;
                        if (first && stars <= 0) break;   // no rating in MusicBee: one read from the file stays
                        if (Math.Abs(t.Rating - stars) > 0.01) { t.Rating = stars; changed = true; }
                        break;
                    }
                case "love":
                    {
                        bool love = value.StartsWith("L", StringComparison.OrdinalIgnoreCase);
                        bool ban = value.StartsWith("B", StringComparison.OrdinalIgnoreCase);
                        if (t.Love != love || t.Ban != ban) { t.Love = love; t.Ban = ban; changed = true; }
                        break;
                    }
                case "play_count":
                case "skip_count":
                    {
                        int n = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : 0;
                        int current = key == "play_count" ? t.PlayCount : t.SkipCount;
                        int result;
                        if (first || old == null) result = Math.Max(current, n);
                        else
                        {
                            int was = int.TryParse(old, NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ? y : 0;
                            result = current + Math.Max(0, n - was);   // plays in MusicBee since the last sync are added to the ones here
                        }
                        if (result != current)
                        {
                            if (key == "play_count") t.PlayCount = result; else t.SkipCount = result;
                            changed = true;
                        }
                        break;
                    }
                case "last_played":
                    if (TryDate(value, out DateTime played) && (t.LastPlayed == null || played > t.LastPlayed))
                    {
                        t.LastPlayed = played;
                        changed = true;
                    }
                    break;
                case "date_added":
                    if (first && TryDate(value, out DateTime addedOn)) { t.Added = addedOn; changed = true; }
                    break;
                default:
                    if (Array.IndexOf(TagIO.TagKeys, key) < 0) break;
                    if (t.Tag(key) != value.Trim())
                    {
                        t.SetTag(key, value);
                        changed = true;
                    }
                    break;
            }
        }
        return changed;
    }

    private static bool TryDate(string text, out DateTime value) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out value);

    /// <summary>MusicBee's playlists: new ones are added; one that changed in MusicBee since the last sync is replaced.</summary>
    private int MergePlaylists(List<ImportedPlaylist> lists, string from = "musicbee")
    {
        int count = 0;
        bool musicBee = from == "musicbee";
        foreach (ImportedPlaylist p in lists)
        {
            string sig = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", p.Files))));
            StoredPlaylist? existing = store.Playlists.FirstOrDefault(x => musicBee
                ? string.Equals(x.MusicBeeName, p.Name, StringComparison.OrdinalIgnoreCase)
                : x.ImportedFrom == from && string.Equals(x.ImportedName, p.Name, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                StoredPlaylist list = new() { Id = Guid.NewGuid().ToString("N"), Name = p.Name, Files = p.Files.ToList() };
                if (musicBee) { list.MusicBeeName = p.Name; list.MusicBeeSig = sig; }
                else { list.ImportedFrom = from; list.ImportedName = p.Name; list.ImportedSig = sig; }
                store.Playlists.Add(list);
                count++;
            }
            else if ((musicBee ? existing.MusicBeeSig : existing.ImportedSig) != sig)
            {
                existing.Files = p.Files.ToList();
                if (musicBee) existing.MusicBeeSig = sig; else existing.ImportedSig = sig;
                count++;
            }
        }
        if (count > 0) store.MarkDirty();
        return count;
    }
}
