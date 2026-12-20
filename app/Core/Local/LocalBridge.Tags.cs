using System.Globalization;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// Favorites, ratings, the tag editor (with backups and undo) and new covers. Writing files runs in the background; the
// library is updated on the engine's thread when each file is done.
public sealed partial class LocalBridge
{
    private const int MaxBackups = 50;

    private sealed class TagJob
    {
        public string Id = "";
        public string Kind = "";                         // set_tags | set_cover | undo
        public List<(string Url, Dictionary<string, string> Changes, byte[]? Cover)> Items = new();
        public bool WithBackup;
        public volatile bool Cancelled;
        public Action? Then;                             // on the engine's thread, after job_done (the tag tools chain their steps with it)
    }

    private TagJob? tagJob;
    private readonly Dictionary<string, (Dictionary<string, string> Changes, byte[]? Cover, int Tries)> pendingWrites = new(StringComparer.OrdinalIgnoreCase);
    private bool pendingBusy;
    private readonly LocalCoverSearch coverSearch = new();

    private static string BackupDir => Path.Combine(MusicStore.Dir, "backups");

    private bool RunTags(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "set_favorite":
            case "set_ban":
                {
                    string[] urls = Strings(m, "urls");
                    if (urls.Length == 0) { ok = false; error = "missing_urls"; return true; }
                    bool value = m.Bool("value");
                    foreach (string url in urls)
                    {
                        if (Info(url) is not StoredTrack t) continue;
                        if (cmd == "set_favorite") { t.Love = value; if (value) t.Ban = false; }
                        else { t.Ban = value; if (value) t.Love = false; }
                    }
                    store.MarkDirty();
                    QuickEditDone(cmd == "set_favorite" ? "favorite" : "ban", value, urls);
                    return true;
                }
            case "set_rating":
                {
                    string[] urls = Strings(m, "urls");
                    string value = m.Str("value") ?? "";
                    double stars = 0;
                    if (value.Length > 0 && (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out stars) || stars < 0 || stars > 5))
                    {
                        ok = false;
                        error = "invalid_rating";
                        return true;
                    }
                    foreach (string url in urls)
                        if (Info(url) is StoredTrack t) t.Rating = stars;
                    store.MarkDirty();
                    QuickEditDone("rating", value == "0" ? "" : value, urls);
                    return true;
                }
            case "get_tags":
                {
                    string? url = m.Str("url");
                    if (url == null || Info(url) is not StoredTrack t) { ok = false; error = "missing_url"; return true; }
                    Dictionary<string, string> tags = TagIO.ReadForEditor(t);
                    string ext = Path.GetExtension(t.Path).TrimStart('.').ToUpperInvariant();
                    Dictionary<string, object?> props = new()
                    {
                        ["kind"] = t.Codec,
                        ["format"] = ext + (t.Bitrate > 0 ? $" {t.Bitrate} kbps" : ""),
                        ["size"] = t.Size.ToString(CultureInfo.InvariantCulture),
                        ["channels"] = t.Channels > 0 ? t.Channels.ToString(CultureInfo.InvariantCulture) : "",
                        ["sample_rate"] = t.SampleRate > 0 ? $"{t.SampleRate:N0} Hz" : "",
                        ["bitrate"] = t.Bitrate > 0 ? $"{t.Bitrate} kbps" : "",
                        ["duration"] = t.Length,
                        ["play_count"] = t.PlayCount.ToString(CultureInfo.InvariantCulture),
                        ["skip_count"] = t.SkipCount.ToString(CultureInfo.InvariantCulture),
                        ["last_played"] = FormatDate(t.LastPlayed),
                        ["date_added"] = FormatDate(t.Added),
                        ["date_modified"] = t.Modified > 0 ? FormatDate(new DateTime(t.Modified, DateTimeKind.Utc)) : "",
                    };
                    Emit(new Dictionary<string, object?>
                    {
                        ["type"] = "tags",
                        ["url"] = url,
                        ["tags"] = tags,
                        ["properties"] = props,
                        ["unmapped_fields"] = Array.Empty<string>(),
                        ["custom_slots"] = Array.Empty<object>(),
                    });
                    return true;
                }
            case "set_tags":
                {
                    string[] urls = Strings(m, "urls");
                    JsonElement? raw = m.Obj("tags");
                    if (urls.Length == 0 || raw is not JsonElement tagsObj) { ok = false; error = "missing_urls_or_tags"; return true; }
                    Dictionary<string, string> changes = new();
                    foreach (JsonProperty p in tagsObj.EnumerateObject())
                    {
                        if (!TagIO.IsEditable(p.Name)) { ok = false; error = "unknown_field:" + p.Name; return true; }
                        changes[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ValueKind == JsonValueKind.Null ? "" : p.Value.ToString();
                    }
                    if (changes.Count == 0) { ok = false; error = "missing_urls_or_tags"; return true; }
                    TagJob job = NewJob("set_tags", true);
                    foreach (string url in urls) job.Items.Add((url, changes, null));
                    // what is being written, and to how many folders (two albums edited together: two)
                    string[] where = urls.Select(u => Path.GetFileName(Path.GetDirectoryName(u) ?? "") ?? "")
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    CrashLog.Mark($"tags: writing {string.Join(", ", changes.Keys)} to {urls.Length} songs in "
                        + $"{where.Length} folders: {string.Join(" | ", where.Take(6))}");
                    job.Then = () => AfterEditTools(urls.ToList());
                    ok = StartJob(job, ref error);
                    return true;
                }
            case "set_tags_each":
                {
                    // each song its own changes, in one job (writing the works read from the titles)
                    TagJob job = NewJob("set_tags", true);
                    List<string> urls = new();
                    foreach (JsonElement item in m.Arr("items"))
                    {
                        string url = item.Str("url") ?? "";
                        if (url.Length == 0 || item.Obj("tags") is not JsonElement tagsObj) continue;
                        Dictionary<string, string> changes = new();
                        foreach (JsonProperty p in tagsObj.EnumerateObject())
                            if (TagIO.IsEditable(p.Name)) changes[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString();
                        if (changes.Count == 0) continue;
                        job.Items.Add((url, changes, null));
                        urls.Add(url);
                    }
                    if (urls.Count == 0) { ok = false; error = "missing_urls_or_tags"; return true; }
                    job.Then = () => AfterEditTools(urls);
                    ok = StartJob(job, ref error);
                    return true;
                }
            case "set_cover":
                {
                    string[] urls = Strings(m, "urls");
                    string b64 = m.Str("data") ?? "";
                    if (urls.Length == 0 || b64.Length == 0) { ok = false; error = "missing_urls_or_data"; return true; }
                    byte[] data;
                    try
                    {
                        int comma = b64.IndexOf(',');
                        if (b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma >= 0) b64 = b64[(comma + 1)..];
                        data = Convert.FromBase64String(b64);
                        if (data.Length == 0 || data.Length > 20 * 1024 * 1024 || CoverFinder.Measure(data) == null) throw new InvalidDataException();
                    }
                    catch
                    {
                        ok = false;
                        error = "invalid_image";
                        return true;
                    }
                    discArtSource.Clear();   // (the disc's artwork may sit in another song now)
                    TagJob job = NewJob("set_cover", true);
                    foreach (string url in urls) job.Items.Add((url, new Dictionary<string, string>(), data));
                    ok = StartJob(job, ref error);
                    return true;
                }
            // the album's artwork taken away: out of the songs (kept in the undo backup) and the folder's cover pictures
            // to the Recycle Bin
            case "remove_cover":
                {
                    string[] urls = Strings(m, "urls");
                    if (urls.Length == 0) { ok = false; error = "missing_urls"; return true; }
                    foreach (string folderPicture in urls.SelectMany(CoverFinder.FolderPictures).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
                    {
                        try { Recycle(folderPicture); }
                        catch { /* in use */ }
                    }
                    foreach (string url in urls) CoverFinder.MarkNoCover(url);
                    discArtSource.Clear();
                    TagJob job = NewJob("set_cover", true);
                    foreach (string url in urls) job.Items.Add((url, new Dictionary<string, string>(), Array.Empty<byte>()));
                    ok = StartJob(job, ref error);
                    return true;
                }
            // the album's artwork saved as a picture file (the editor asks where it goes)
            case "save_cover":
                {
                    string url = m.Str("url") ?? "";
                    string to = m.Str("to") ?? "";
                    if (url.Length == 0 || to.Length == 0) { ok = false; error = "missing_urls"; return true; }
                    byte[]? data = null;
                    try { data = TagIO.ReadPicture(url); }
                    catch { /* no picture in the file: the folder's own below */ }
                    if (data == null || data.Length == 0)
                        foreach (string picture in CoverFinder.FolderPictures(url))
                        {
                            try
                            {
                                if (File.Exists(picture)) { data = File.ReadAllBytes(picture); break; }
                            }
                            catch { /* in use */ }
                        }
                    if (data == null || data.Length == 0) { ok = false; error = "no_cover"; return true; }
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.WriteAllBytes(to, data);
                    }
                    catch (Exception e) { ok = false; error = e.Message; return true; }
                    Emit(new Dictionary<string, object?> { ["type"] = "cover_saved", ["path"] = to });
                    return true;
                }
            case "list_backups":
                Emit(new Dictionary<string, object?> { ["type"] = "backups", ["backups"] = ListBackups() });
                return true;
            case "undo_tags":
                {
                    string id = m.Str("backup_id") ?? "";
                    if (id.Length == 0 || id.Length > 40 || id.Any(c => !char.IsAsciiDigit(c) && c != '-')) { ok = false; error = "invalid_backup_id"; return true; }
                    if (UndoJob(id, "undo") is not TagJob job) { ok = false; error = "backup_not_found"; return true; }
                    ok = StartJob(job, ref error);
                    if (ok) RememberUndo(id, job.Id);
                    return true;
                }
            // Ctrl+Z / Ctrl+Alt+Z: the last tag change undone, the last undo done again
            case "undo_last":
                {
                    TagHistory h = LoadHistory();
                    string? id = ListBackups().Select(b => b["id"] as string ?? "")
                        .FirstOrDefault(b => b.Length > 0 && !h.Undone.Contains(b) && !h.Redo.Any(r => r.Backup == b) && KindOf(b) != "undo");
                    if (id == null || UndoJob(id, "undo") is not TagJob job) { ok = false; error = "nothing_to_undo"; return true; }
                    ok = StartJob(job, ref error);
                    if (ok) RememberUndo(id, job.Id);
                    return true;
                }
            case "redo_last":
                {
                    TagHistory h = LoadHistory();
                    if (h.Redo.Count == 0) { ok = false; error = "nothing_to_redo"; return true; }
                    TagHistory.Step step = h.Redo[^1];
                    if (UndoJob(step.Backup, "redo") is not TagJob job) { ok = false; error = "nothing_to_redo"; return true; }
                    ok = StartJob(job, ref error);
                    if (ok)
                    {
                        h.Redo.RemoveAt(h.Redo.Count - 1);
                        h.Undone.Add(step.Backup);   // (the redo's own backup stands for that change now)
                        SaveHistory(h);
                    }
                    return true;
                }
            case "cancel_job":
                if (tagJob != null) tagJob.Cancelled = true;
                return true;

            // ---- covers from the internet
            case "search_covers":
                {
                    string artist = (m.Str("artist") ?? "").Trim();
                    string album = (m.Str("album") ?? "").Trim();
                    if (artist.Length == 0 && album.Length == 0) { ok = false; error = "missing_query"; return true; }
                    // the cover the song has now, to compare with what is found
                    if (m.Str("url") is string current && CoverPreview(current) is Dictionary<string, object?> preview)
                    {
                        preview["type"] = "cover_current";
                        Emit(preview);
                    }
                    coverSearch.Start(artist, album, Strings(m, "sources"), Emit);
                    return true;
                }
            case "apply_cover":
                {
                    string[] urls = Strings(m, "urls");
                    string? id = m.Str("candidate_id");
                    if (urls.Length == 0) { ok = false; error = "missing_urls"; return true; }
                    if (tagJob != null) { ok = false; error = "busy"; return true; }
                    if (id == null || !coverSearch.Has(id)) { ok = false; error = "unknown_candidate"; return true; }
                    _ = Task.Run(async () =>
                    {
                        byte[]? data = await coverSearch.DownloadAsync(id, Emit).ConfigureAwait(false);
                        if (data == null) return;
                        Post(() =>
                        {
                            TagJob job = NewJob("set_cover", true);
                            foreach (string url in urls) job.Items.Add((url, new Dictionary<string, string>(), data));
                            string? startError = null;
                            if (!StartJob(job, ref startError))
                                Emit(new Dictionary<string, object?> { ["type"] = "cover_apply_failed", ["candidate_id"] = id, ["error"] = startError });
                        });
                    });
                    return true;
                }
        }
        return false;
    }

    private void QuickEditDone(string kind, object value, string[] urls)
    {
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "quick_edit_done",
            ["kind"] = kind,
            ["value"] = value,
            ["urls"] = urls,
            ["failed"] = Array.Empty<string>(),
        });
        if (nowUrl != null && urls.Contains(nowUrl, StringComparer.OrdinalIgnoreCase)) EmitState();
    }

    // ================================================================ jobs

    private static TagJob NewJob(string kind, bool withBackup) => new()
    {
        Id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture),
        Kind = kind,
        WithBackup = withBackup,
    };

    private bool StartJob(TagJob job, ref string? error)
    {
        if (tagJob != null) { error = "busy"; return false; }
        if (job.Items.Count == 0) { error = "nothing_to_do"; return false; }
        tagJob = job;
        if (job.Kind is not "undo" and not "redo") ForgetRedo();

        // the old values, taken now (the library's, on this thread); lyrics and covers are read from the files in the background
        List<Dictionary<string, string>> before = job.Items.Select(item =>
        {
            Dictionary<string, string> old = new();
            if (!job.WithBackup) return old;
            StoredTrack? t = Info(item.Url);
            foreach (string key in item.Changes.Keys)
            {
                old[key] = key switch
                {
                    "rating" => t?.RatingText ?? "",
                    "love" => t?.LoveText ?? "",
                    "lyrics" => "",
                    _ => t?.Tag(key) ?? "",
                };
            }
            return old;
        }).ToList();

        Emit(new Dictionary<string, object?>
        {
            ["type"] = "job_started", ["job_id"] = job.Id, ["kind"] = job.Kind, ["total"] = job.Items.Count,
            ["backup_id"] = job.WithBackup ? job.Id : null,
        });
        string? playing = nowUrl;
        _ = Task.Run(() => RunJob(job, before, playing));
        return true;
    }

    private void RunJob(TagJob job, List<Dictionary<string, string>> before, string? playing)
    {
        List<Dictionary<string, object?>> failures = new();
        List<Dictionary<string, object?>> entries = new();
        int done = 0;

        for (int i = 0; i < job.Items.Count && !job.Cancelled; i++)
        {
            (string url, Dictionary<string, string> changes, byte[]? cover) = job.Items[i];
            try
            {
                if (job.WithBackup)
                {
                    Dictionary<string, string> old = before[i];
                    if (changes.ContainsKey("lyrics")) old["lyrics"] = TagIO.ReadLyricsTag(url) ?? "";
                    Dictionary<string, object?> entry = new() { ["url"] = url, ["tags"] = old };
                    if (cover != null && TagIO.ReadPicture(url) is byte[] oldCover)
                    {
                        Directory.CreateDirectory(BackupDir);
                        string name = job.Id + "_" + i + ".cover";
                        File.WriteAllBytes(Path.Combine(BackupDir, name), oldCover);
                        entry["cover_file"] = name;
                    }
                    entries.Add(entry);
                }

                Dictionary<string, string> fileChanges = changes.Where(kv => kv.Key is not ("rating" or "love"))
                                                                .ToDictionary(kv => kv.Key, kv => kv.Value);
                bool deferred = false;
                if (fileChanges.Count > 0 || cover != null)
                {
                    try
                    {
                        TagIO.Write(url, fileChanges, cover);
                    }
                    catch (IOException) when (string.Equals(url, playing, StringComparison.OrdinalIgnoreCase))
                    {
                        deferred = true;   // the song is playing and its file is busy: written when it stops
                    }
                }
                string u = url;
                bool d = deferred;
                Post(() => AfterWrite(u, changes, cover, d));
                done++;
            }
            catch (Exception ex)
            {
                failures.Add(new() { ["url"] = url, ["error"] = ex.Message });
                CrashLog.Mark("tags (" + url + "): " + ex.Message);
            }

            if (i % 5 == 4 || i == job.Items.Count - 1)
                Emit(new Dictionary<string, object?> { ["type"] = "job_progress", ["job_id"] = job.Id, ["done"] = i + 1, ["total"] = job.Items.Count });
        }

        if (job.WithBackup && entries.Count > 0) SaveBackup(job, entries);

        Post(() =>
        {
            tagJob = null;
            store.Save();
            lastSave = DateTime.UtcNow;
            Emit(new Dictionary<string, object?>
            {
                ["type"] = "job_done", ["job_id"] = job.Id, ["kind"] = job.Kind, ["ok_count"] = done, ["failed_count"] = failures.Count,
                ["failures"] = failures.Take(50).ToList(), ["cancelled"] = job.Cancelled, ["backup_id"] = job.WithBackup ? job.Id : null,
            });
            job.Then?.Invoke();
        });
    }

    /// <summary>On the engine's thread: the library takes the new values (also when the file waits to be written).</summary>
    private void AfterWrite(string url, Dictionary<string, string> changes, byte[]? cover, bool deferred)
    {
        StoredTrack? t = Info(url);
        if (t != null)
        {
            foreach ((string key, string value) in changes)
            {
                switch (key)
                {
                    case "rating":
                        t.Rating = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? Math.Clamp(r, 0, 5) : 0;
                        break;
                    case "love":
                        t.Love = value.StartsWith("L", StringComparison.OrdinalIgnoreCase);
                        t.Ban = value.StartsWith("B", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "lyrics":
                    case "synced_lyrics":
                        break;
                    default:
                        t.SetTag(key, value);
                        break;
                }
            }
            if (!deferred)
            {
                try
                {
                    FileInfo info = new(url);
                    t.Size = info.Length;
                    t.Modified = info.LastWriteTimeUtc.Ticks;   // already read: the next scan does not read it again
                }
                catch { /* ignore */ }
            }
            store.MarkDirty();
            pages = null;
        }
        if (cover is { Length: > 0 }) CoverFinder.ClearNoCover(url);   // (a cover given again after it was removed)
        if (cover != null) CoverFinder.Forget(url);
        if (deferred)
        {
            Dictionary<string, string> merged = pendingWrites.TryGetValue(url, out var p) ? new(p.Changes) : new();
            foreach ((string k, string v) in changes) if (k is not ("rating" or "love")) merged[k] = v;
            pendingWrites[url] = (merged, cover ?? (pendingWrites.TryGetValue(url, out var q) ? q.Cover : null), 0);
        }
        if (string.Equals(url, nowUrl, StringComparison.OrdinalIgnoreCase))
        {
            EmitState();
            if (cover != null) EmitArtwork();
        }
    }

    /// <summary>Every second: files that were busy (playing) are written once they are not.</summary>
    private void PollPendingWrites()
    {
        if (pendingBusy || pendingWrites.Count == 0) return;
        List<(string Url, Dictionary<string, string> Changes, byte[]? Cover, int Tries)> ready = pendingWrites
            .Where(kv => !string.Equals(kv.Key, nowUrl, StringComparison.OrdinalIgnoreCase) || playState == "stopped")
            .Select(kv => (kv.Key, kv.Value.Changes, kv.Value.Cover, kv.Value.Tries))
            .ToList();
        if (ready.Count == 0) return;
        pendingBusy = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(800).ConfigureAwait(false);   // VLC lets go of the file a moment after the next song starts
            List<string> written = new();
            List<string> failed = new();
            foreach (var item in ready)
            {
                try
                {
                    TagIO.Write(item.Url, item.Changes, item.Cover);
                    written.Add(item.Url);
                }
                catch (Exception ex)
                {
                    failed.Add(item.Url);
                    CrashLog.Mark("tags (depois): " + item.Url + ": " + ex.Message);
                }
            }
            Post(() =>
            {
                pendingBusy = false;
                foreach (string url in written)
                {
                    pendingWrites.Remove(url);
                    if (store.Get(url) is StoredTrack t)
                    {
                        try
                        {
                            FileInfo info = new(url);
                            t.Size = info.Length;
                            t.Modified = info.LastWriteTimeUtc.Ticks;
                            store.MarkDirty();
                        }
                        catch { /* ignore */ }
                    }
                }
                foreach (string url in failed)
                {
                    if (!pendingWrites.TryGetValue(url, out var p)) continue;
                    if (p.Tries >= 20) pendingWrites.Remove(url);
                    else pendingWrites[url] = (p.Changes, p.Cover, p.Tries + 1);
                }
            });
        });
    }

    // ================================================================ backups

    private static void SaveBackup(TagJob job, List<Dictionary<string, object?>> entries)
    {
        try
        {
            Directory.CreateDirectory(BackupDir);
            Dictionary<string, object?> root = new()
            {
                ["id"] = job.Id,
                ["kind"] = job.Kind,
                ["created"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
                ["entries"] = entries,
            };
            File.WriteAllText(Path.Combine(BackupDir, job.Id + ".json"), JsonSerializer.Serialize(root));

            string[] files = Directory.GetFiles(BackupDir, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            for (int i = 0; i < files.Length - MaxBackups; i++)
            {
                string id = Path.GetFileNameWithoutExtension(files[i]);
                File.Delete(files[i]);
                foreach (string cover in Directory.GetFiles(BackupDir, id + "_*.cover")) File.Delete(cover);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("tags (cópia de segurança)", ex);
        }
    }

    // ---------------------------------------------------------------- undo and redo

    /// <summary>Which backups were undone, and the undos that can be done again (each undo keeps a backup of what it
    /// changed: redoing restores that one).</summary>
    private sealed class TagHistory
    {
        public sealed class Step
        {
            public string Original { get; set; } = "";
            public string Backup { get; set; } = "";
        }
        public List<string> Undone { get; set; } = new();
        public List<Step> Redo { get; set; } = new();
    }

    private static string HistoryPath => Path.Combine(BackupDir, "history.state");

    private static TagHistory LoadHistory()
    {
        try { return File.Exists(HistoryPath) ? JsonSerializer.Deserialize<TagHistory>(File.ReadAllText(HistoryPath)) ?? new() : new(); }
        catch { return new(); }
    }

    private static void SaveHistory(TagHistory h)
    {
        try
        {
            Directory.CreateDirectory(BackupDir);
            if (h.Undone.Count > 200) h.Undone.RemoveRange(0, h.Undone.Count - 200);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(h));
        }
        catch { /* not kept */ }
    }

    private static void RememberUndo(string original, string undoBackup)
    {
        TagHistory h = LoadHistory();
        h.Undone.Add(original);
        h.Redo.Add(new TagHistory.Step { Original = original, Backup = undoBackup });
        SaveHistory(h);
    }

    /// <summary>A new change: what was undone can't be done again any more.</summary>
    private static void ForgetRedo()
    {
        TagHistory h = LoadHistory();
        if (h.Redo.Count == 0) return;
        foreach (TagHistory.Step step in h.Redo) h.Undone.Add(step.Backup);
        h.Redo.Clear();
        SaveHistory(h);
    }

    private static string KindOf(string backupId)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(BackupDir, backupId + ".json")));
            return doc.RootElement.Str("kind") ?? "";
        }
        catch { return ""; }
    }

    /// <summary>A job putting back what a backup kept (with a backup of its own: it can be undone or redone).</summary>
    private static TagJob? UndoJob(string id, string kind)
    {
        string path = Path.Combine(BackupDir, id + ".json");
        if (!File.Exists(path)) return null;
        TagJob job = NewJob(kind, true);
        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path)))
        {
            foreach (JsonElement entry in doc.RootElement.Arr("entries"))
            {
                string? url = entry.Str("url");
                if (url == null) continue;
                Dictionary<string, string> old = new();
                if (entry.Obj("tags") is JsonElement tags)
                    foreach (JsonProperty p in tags.EnumerateObject())
                        if (TagIO.IsEditable(p.Name)) old[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : "";
                byte[]? cover = null;
                if (entry.Str("cover_file") is string coverFile)
                {
                    string cf = Path.Combine(BackupDir, Path.GetFileName(coverFile));
                    if (File.Exists(cf)) cover = File.ReadAllBytes(cf);
                }
                job.Items.Add((url, old, cover));
            }
        }
        return job;
    }

    private static List<Dictionary<string, object?>> ListBackups()
    {
        List<Dictionary<string, object?>> list = new();
        if (!Directory.Exists(BackupDir)) return list;
        foreach (string f in Directory.GetFiles(BackupDir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(f));
                list.Add(new()
                {
                    ["id"] = Path.GetFileNameWithoutExtension(f),
                    ["created"] = doc.RootElement.Str("created"),
                    ["kind"] = doc.RootElement.Str("kind"),
                    ["files"] = doc.RootElement.Arr("entries").Count(),
                });
            }
            catch { /* a broken backup */ }
        }
        return list;
    }
}
