using System.IO;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// Moving music back where it was. Every run that moved songs into place (by hand, from the review, or as new music
// arrived) is written down: when, and each song's old and new path. "Move back" puts the songs of the last runs (or all
// of them, newest first) where they were, with their pictures, and the library, playlists and queue follow.
// Copies are not written down (their originals never moved).
public sealed partial class LocalBridge
{
    private sealed class MoveRun
    {
        public DateTime When { get; set; }
        public List<string[]> Moves { get; set; } = new();   // [from, to]
    }

    private static string MoveHistoryFile => Path.Combine(MusicStore.Dir, "moves-history.json");
    private const int MoveRunsKept = 50;

    private static List<MoveRun> LoadMoveRuns()
    {
        try
        {
            if (File.Exists(MoveHistoryFile))
                return JsonSerializer.Deserialize<List<MoveRun>>(File.ReadAllText(MoveHistoryFile)) ?? new();
        }
        catch (Exception ex)
        {
            CrashLog.Mark("mover de volta (ler o histórico): " + ex.Message);
        }
        return new();
    }

    private static void SaveMoveRuns(List<MoveRun> runs)
    {
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(MoveHistoryFile, JsonSerializer.Serialize(runs.TakeLast(MoveRunsKept).ToList()));
        }
        catch (Exception ex)
        {
            CrashLog.Mark("mover de volta (salvar o histórico): " + ex.Message);
        }
    }

    /// <summary>A run that moved songs (not copies), written down so it can be undone.</summary>
    private static void RememberMoves(List<(string From, string To)> moved)
    {
        List<string[]> real = moved.Where(m => !string.Equals(m.From, m.To, StringComparison.OrdinalIgnoreCase)).Select(m => new[] { m.From, m.To }).ToList();
        if (real.Count == 0) return;
        List<MoveRun> runs = LoadMoveRuns();
        runs.Add(new MoveRun { When = DateTime.Now, Moves = real });
        SaveMoveRuns(runs);
    }

    /// <summary>The runs that can be undone, newest first: when, how many songs, and a folder they came from.</summary>
    private void EmitMoveHistory()
    {
        List<MoveRun> runs = LoadMoveRuns();
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "moves_history",
            ["runs"] = runs.Select((r, i) => (r, i)).Reverse().Select(x => new Dictionary<string, object?>
            {
                ["index"] = x.i,
                ["when"] = x.r.When.ToString("yyyy-MM-dd HH:mm"),
                ["count"] = x.r.Moves.Count,
                ["from"] = x.r.Moves.Select(m => Path.GetDirectoryName(m[0]) ?? "").FirstOrDefault() ?? "",
            }).ToList(),
        });
    }

    /// <summary>
    /// The songs of the runs from <paramref name="fromIndex"/> to the newest moved back, newest first (so a song moved
    /// twice ends where it first was). A song already gone from its new place, or whose old place is taken, stays.
    /// </summary>
    private bool StartMoveBack(int fromIndex, ref string? error)
    {
        if (FilesBusy) { error = "busy"; return false; }
        List<MoveRun> runs = LoadMoveRuns();
        if (runs.Count == 0 || fromIndex >= runs.Count) { error = "nothing_to_do"; return false; }
        fromIndex = Math.Max(0, fromIndex);
        List<MoveRun> undo = runs.Skip(fromIndex).Reverse().ToList();
        // newest first, each run's songs last-moved first: [where it was, where it is]
        List<(string OldPlace, string Now)> plan = undo.SelectMany(r => r.Moves.AsEnumerable().Reverse()).Select(m => (m[0], m[1])).ToList();
        RunMoveBack(plan, () =>
        {
            // the runs undone leave the history (the songs that stayed can't be moved back twice)
            List<MoveRun> left = LoadMoveRuns();
            if (fromIndex < left.Count) left.RemoveRange(fromIndex, left.Count - fromIndex);
            SaveMoveRuns(left);
        });
        return true;
    }

    /// <summary>
    /// Songs moved back to where a library backup had them (moves made before the history was kept): each song of the
    /// library now is found in the backup by its tags and length (album artist, album, disc, track, title), and goes
    /// back to the path it had there, if that place is free.
    /// </summary>
    private bool StartMoveBackFromBackup(string zipPath, ref string? error)
    {
        if (FilesBusy) { error = "busy"; return false; }
        if (!File.Exists(zipPath)) { error = "nothing_to_do"; return false; }
        MusicStore.Snapshot? old;
        try
        {
            using System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
            System.IO.Compression.ZipArchiveEntry? entry = zip.GetEntry("library/tracks.json");
            if (entry == null) { error = "nothing_to_do"; return false; }
            using Stream stream = entry.Open();
            old = MusicStore.ReadSnapshot(stream);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("mover de volta (backup " + zipPath + "): " + ex.Message);
            error = ex.Message;
            return false;
        }
        if (old == null || old.Tracks.Count == 0) { error = "nothing_to_do"; return false; }
        static string Key(StoredTrack t) => string.Join("|",
            (t.Tag("album_artist").Length > 0 ? t.Tag("album_artist") : t.Tag("artist")).Trim().ToLowerInvariant(),
            t.Tag("album").Trim().ToLowerInvariant(), t.Tag("disc_no").Trim(), t.Tag("track_no").Trim(),
            t.Tag("title").Trim().ToLowerInvariant(), (t.DurationMs / 1000).ToString());
        // (only names that were unique in the backup: two songs with the same key can't be told apart)
        Dictionary<string, string> oldPlace = old.Tracks.GroupBy(Key).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Path);
        List<(string OldPlace, string Now)> plan = new();
        foreach (StoredTrack t in store.Tracks)
            if (oldPlace.TryGetValue(Key(t), out string? was) && !string.Equals(was, t.Path, StringComparison.OrdinalIgnoreCase))
                plan.Add((was, t.Path));
        if (plan.Count == 0) { error = "nothing_to_do"; return false; }
        CrashLog.Mark($"mover de volta: {plan.Count} músicas pelo backup {Path.GetFileName(zipPath)}");
        RunMoveBack(plan, null);
        return true;
    }

    /// <summary>Each song moved from where it is to its old place (when the old place is free and it isn't playing);
    /// their pictures follow and emptied folders go; the library follows the files.</summary>
    private void RunMoveBack(List<(string OldPlace, string Now)> plan, Action? after)
    {
        List<string> stops = config.MusicFolders.Concat(CategoryIds.Select(RootFor)).Concat(InboxFolders().Select(i => i.Folder))
                                                .Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        string? playing = nowUrl;
        filesBusy = true;
        int total = plan.Count;
        Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "organize_back", ["total"] = total });
        _ = Task.Run(() =>
        {
            List<(string From, string To)> moved = new();
            List<Dictionary<string, object?>> failures = new();
            int skipped = 0, done = 0;
            Dictionary<string, string> folders = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string oldPlace, string now) in plan)
            {
                done++;
                try
                {
                    if (string.Equals(now, playing, StringComparison.OrdinalIgnoreCase)) { skipped++; continue; }   // (playing: not moved)
                    if (!File.Exists(now)) { skipped++; continue; }
                    if (File.Exists(oldPlace)) { skipped++; continue; }
                    if (Path.GetDirectoryName(oldPlace) is string dir) Directory.CreateDirectory(dir);
                    File.Move(now, oldPlace);
                    moved.Add((now, oldPlace));
                    if (Path.GetDirectoryName(now) is string newDir && Path.GetDirectoryName(oldPlace) is string oldDir) folders.TryAdd(newDir, oldDir);
                }
                catch (Exception ex)
                {
                    failures.Add(new() { ["url"] = now, ["error"] = ex.Message });
                    CrashLog.Mark("mover de volta (" + now + "): " + ex.Message);
                }
                if (done % 10 == 0) Emit(new Dictionary<string, object?> { ["type"] = "files_progress", ["kind"] = "organize_back", ["done"] = done, ["total"] = total });
            }
            // their pictures go back with them, and the folders left empty go
            foreach ((string newDir, string oldDir) in folders.OrderByDescending(f => f.Key.Length))
                TagTools.CarryPicturesAndClean(newDir, oldDir, copy: false, deleteEmpty: true, stops);
            Post(() =>
            {
                ApplyMoves(moved);
                after?.Invoke();
                filesBusy = false;
                store.Save();
                lastSave = DateTime.UtcNow;
                if (moved.Count > 0) EmitEvent("library_changed");
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "files_done", ["kind"] = "organize_back", ["ok_count"] = moved.Count, ["failed_count"] = failures.Count,
                    ["skipped"] = skipped, ["failures"] = failures.Take(20).ToList(),
                });
                EmitMoveHistory();
            });
        });
    }
}
