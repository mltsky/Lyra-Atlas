using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// Albums taken out of the library, three ways — every one of them undoable:
//   move    the files go to the "removed" folder (outside the library), and can be moved back;
//   delete  the files go to a hidden ".lyra-removed" folder beside the library's (same drive: instant), and to the
//           Recycle Bin after 7 days (or when emptied by hand) — until then, back in one step;
//   hide    the files stay where they are, and the library leaves them out (the scan too).
public sealed partial class LocalBridge
{
    private const string HoldName = ".lyra-removed";
    private static readonly TimeSpan HoldFor = TimeSpan.FromDays(7);

    private sealed class Removal
    {
        public string Id { get; set; } = "";
        public DateTime When { get; set; }
        public string How { get; set; } = "";            // move | delete | hide
        public string Title { get; set; } = "";
        public int Songs { get; set; }
        public List<string[]> Moves { get; set; } = new();   // [from, to] (move and delete)
        public List<string> Paths { get; set; } = new();     // the songs (hide: the ones left out)
        public List<string> Holds { get; set; } = new();     // delete: the folders to empty into the Recycle Bin
    }

    private List<Removal>? removals;
    private HashSet<string>? hiddenPaths;
    private DateTime removalsPurgedAt = DateTime.MinValue;

    private static string RemovalsFile => Path.Combine(MusicStore.Dir, "removed.json");

    private List<Removal> Removals()
    {
        if (removals != null) return removals;
        try { removals = File.Exists(RemovalsFile) ? JsonSerializer.Deserialize<List<Removal>>(File.ReadAllText(RemovalsFile)) ?? new() : new(); }
        catch (Exception ex)
        {
            CrashLog.Mark("removidos: " + ex.Message);
            removals = new();
        }
        return removals;
    }

    private void SaveRemovals()
    {
        hiddenPaths = null;
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(RemovalsFile, JsonSerializer.Serialize(Removals(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { CrashLog.Mark("removidos (salvar): " + ex.Message); }
    }

    /// <summary>The songs hidden from the library (the scan doesn't bring them back).</summary>
    private HashSet<string> HiddenPaths() =>
        hiddenPaths ??= new HashSet<string>(Removals().Where(r => r.How == "hide").SelectMany(r => r.Paths), StringComparer.OrdinalIgnoreCase);

    /// <summary>A path the scan skips: hidden, or in a removed albums' holding folder.</summary>
    private bool SkippedByRemoval(string path) =>
        path.Contains(Path.DirectorySeparatorChar + HoldName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || HiddenPaths().Contains(path);

    private bool RunRemove(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "remove_albums":
                {
                    List<string> urls = Strings(m, "urls").ToList();
                    if (urls.Count == 0) { ok = false; error = "missing_urls"; return true; }
                    ok = StartRemove(urls, m.Str("how") ?? "hide", m.Str("title") ?? "", ref error);
                    return true;
                }
            case "remove_undo":
                ok = StartUndoRemove(m.Str("id") ?? Removals().LastOrDefault()?.Id ?? "", ref error);
                return true;
            case "removed_list":
                EmitRemovals();
                return true;
            case "removed_empty":
                PurgeRemovals(all: true);
                EmitRemovals();
                return true;
        }
        return false;
    }

    private void EmitRemovals() => Emit(new Dictionary<string, object?>
    {
        ["type"] = "removed_list",
        ["items"] = Removals().OrderByDescending(r => r.When).Select(r => new Dictionary<string, object?>
        {
            ["id"] = r.Id, ["how"] = r.How, ["title"] = r.Title, ["songs"] = r.Songs,
            ["when"] = r.When.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            ["days_left"] = r.How == "delete" ? Math.Max(0, (int)Math.Ceiling((r.When + HoldFor - DateTime.UtcNow).TotalDays)) : -1,
        }).ToList(),
    });

    /// <summary>Where moved-out albums go: the setting, else a "Removed from library" folder beside the first music folder.</summary>
    private string RemovedFolder()
    {
        if (!string.IsNullOrWhiteSpace(config.RemovedFolder)) return config.RemovedFolder;
        string first = config.MusicFolders.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f)) ?? AppConfig.DataDir;
        string parent = Path.GetDirectoryName(first.TrimEnd('\\', '/')) ?? first;
        return Path.Combine(parent, "Removed from library");
    }

    /// <summary>The library folder a file is in (its holding folder goes there: the same drive, so moving is instant).</summary>
    private string HoldRoot(string file)
    {
        string? root = config.MusicFolders.Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.TrimEnd('\\', '/'))
            .Where(f => file.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Length).FirstOrDefault();
        return root ?? Path.GetDirectoryName(Path.GetDirectoryName(file) ?? file) ?? Path.GetPathRoot(file) ?? file;
    }

    /// <summary>"Artist\Album\file" — the last two folders kept, so a removed album keeps its shape where it goes.</summary>
    private static string Tail(string file)
    {
        string? album = Path.GetDirectoryName(file);
        string? artist = album != null ? Path.GetDirectoryName(album) : null;
        string a = album != null ? Path.GetFileName(album) : "";
        string b = artist != null ? Path.GetFileName(artist) : "";
        return Path.Combine(b, a, Path.GetFileName(file));
    }

    private bool StartRemove(List<string> urls, string how, string title, ref string? error)
    {
        if (how is not ("move" or "delete" or "hide")) { error = "bad_how"; return false; }
        if (FilesBusy) { error = "busy"; return false; }
        List<string> songs = urls.Where(u => store.Contains(u)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (songs.Count == 0) { error = "nothing"; return false; }
        if (songs.Contains(nowUrl ?? "", StringComparer.OrdinalIgnoreCase) && how != "hide") Stop();   // (its file is about to go)
        Removal r = new() { Id = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"), When = DateTime.UtcNow, How = how, Title = title, Songs = songs.Count, Paths = songs };
        CrashLog.Mark($"removendo da biblioteca ({how}): {title} · {songs.Count} música(s)");
        if (how == "hide")
        {
            FinishRemove(r, songs, new List<Dictionary<string, object?>>());
            return true;
        }
        if (how == "delete")
        {
            // deleted: the album's own folder (or, when others share it, the songs' own files) straight to the Recycle Bin, where
            // Windows restores it to the same place
            filesBusy = true;
            Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "remove", ["total"] = songs.Count, ["how"] = how });
            _ = Task.Run(() =>
            {
                List<string> deleted = new();
                List<Dictionary<string, object?>> problems = new();
                HashSet<string> chosen = new(songs, StringComparer.OrdinalIgnoreCase);
                HashSet<string> roots = new(config.MusicFolders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.TrimEnd('\\', '/')), StringComparer.OrdinalIgnoreCase);
                foreach (IGrouping<string, string> group in songs.GroupBy(s => Path.GetDirectoryName(s) ?? "", StringComparer.OrdinalIgnoreCase))
                {
                    string dir = group.Key;
                    try
                    {
                        bool whole = dir.Length > 0 && Directory.Exists(dir) && !roots.Contains(dir.TrimEnd('\\', '/'))
                            && !Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(f => TagIO.IsAudio(f) && !chosen.Contains(f));
                        if (whole)
                        {
                            if (!Recycle(dir)) throw new IOException(dir);
                            deleted.AddRange(group);
                        }
                        else
                            foreach (string file in group)
                            {
                                if (File.Exists(file) && !Recycle(file)) { problems.Add(new() { ["url"] = file, ["error"] = "recycle" }); continue; }
                                deleted.Add(file);
                            }
                    }
                    catch (Exception ex)
                    {
                        foreach (string file in group.Except(deleted)) problems.Add(new() { ["url"] = file, ["error"] = ex.Message });
                        CrashLog.Mark("remover (lixeira " + dir + "): " + ex.Message);
                    }
                    Emit(new Dictionary<string, object?> { ["type"] = "files_progress", ["kind"] = "remove", ["done"] = deleted.Count, ["total"] = songs.Count, ["file"] = Path.GetFileName(dir) });
                }
                Post(() =>
                {
                    filesBusy = false;
                    FinishRemove(r, deleted, problems);
                });
            });
            return true;
        }
        filesBusy = true;
        Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "remove", ["total"] = songs.Count, ["how"] = how });
        string movedRoot = how == "move" ? RemovedFolder() : "";
        Dictionary<string, string> holdOf = songs.ToDictionary(s => s, s => how == "delete" ? Path.Combine(HoldRoot(s), HoldName, r.Id) : movedRoot, StringComparer.OrdinalIgnoreCase);
        _ = Task.Run(() =>
        {
            List<string> gone = new();
            List<Dictionary<string, object?>> failures = new();
            HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < songs.Count; i++)
            {
                string from = songs[i];
                try
                {
                    string to = TagTools.MoveFile(from, Path.Combine(holdOf[from], Tail(from)), copy: false);
                    r.Moves.Add(new[] { from, to });
                    gone.Add(from);
                    if (Path.GetDirectoryName(from) is string dir) folders.Add(dir);
                }
                catch (Exception ex)
                {
                    failures.Add(new() { ["url"] = from, ["error"] = ex.Message });
                    CrashLog.Mark("remover (" + from + "): " + ex.Message);
                }
                Emit(new Dictionary<string, object?> { ["type"] = "files_progress", ["kind"] = "remove", ["done"] = i + 1, ["total"] = songs.Count, ["file"] = Path.GetFileName(from) });
            }
            // a folder left without songs: what's left in it (covers, booklets, cue sheets…) goes with them, and the folder goes
            foreach (string dir in folders)
            {
                try
                {
                    if (!Directory.Exists(dir) || Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(f => TagIO.IsAudio(f))) continue;
                    string root = holdOf[songs.First(s => string.Equals(Path.GetDirectoryName(s), dir, StringComparison.OrdinalIgnoreCase))];
                    foreach (string rest in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
                    {
                        string inside = Path.GetRelativePath(dir, rest);
                        string to = TagTools.MoveFile(rest, Path.Combine(root, Path.GetDirectoryName(Tail(Path.Combine(dir, "x")))!, inside), copy: false);
                        r.Moves.Add(new[] { rest, to });
                    }
                    Directory.Delete(dir, recursive: true);
                    string? parent = Path.GetDirectoryName(dir);
                    if (parent != null && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
                }
                catch (Exception ex) { CrashLog.Mark("remover (pasta " + dir + "): " + ex.Message); }
            }
            // deleted: straight to the Recycle Bin (the holding folder, with what was in it; Windows restores it from there)
            if (how == "delete")
                foreach (string hold in holdOf.Values.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (Directory.Exists(hold) && !Recycle(hold)) CrashLog.Mark("remover: a lixeira não aceitou " + hold);
                        string? top = Path.GetDirectoryName(hold);
                        if (top != null && Directory.Exists(top) && !Directory.EnumerateFileSystemEntries(top).Any()) Directory.Delete(top);
                    }
                    catch (Exception ex) { CrashLog.Mark("remover (lixeira): " + ex.Message); }
                }
            Post(() =>
            {
                filesBusy = false;
                FinishRemove(r, gone, failures);
            });
        });
        return true;
    }

    private void FinishRemove(Removal r, List<string> gone, List<Dictionary<string, object?>> failures)
    {
        if (r.How == "hide") r.Paths = gone;
        else r.Paths = gone;
        r.Songs = gone.Count;
        if (gone.Count > 0)
        {
            if (r.How != "delete") Removals().Add(r);   // (a deleted album is in the Recycle Bin: nothing here to undo)
            SaveRemovals();
            store.RemoveMany(gone);
            store.Save();
            lastSave = DateTime.UtcNow;
            pages = null;
            EmitEvent("library_changed");
        }
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "files_done", ["kind"] = "remove", ["how"] = r.How, ["ok_count"] = gone.Count, ["failed_count"] = failures.Count,
            ["failures"] = failures.Take(20).ToList(), ["undo"] = gone.Count > 0 && r.How != "delete" ? r.Id : null, ["title"] = r.Title,
        });
    }

    private bool StartUndoRemove(string id, ref string? error)
    {
        Removal? r = Removals().FirstOrDefault(x => x.Id == id);
        if (r == null) { error = "not_found"; return false; }
        if (FilesBusy) { error = "busy"; return false; }
        CrashLog.Mark($"desfazendo a remoção ({r.How}): {r.Title}");
        if (r.How == "hide")
        {
            Removals().Remove(r);
            SaveRemovals();
            Restore(r, r.Paths.Where(File.Exists).ToList(), new());
            return true;
        }
        filesBusy = true;
        Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "remove_undo", ["total"] = r.Moves.Count });
        _ = Task.Run(() =>
        {
            List<string> back = new();
            List<Dictionary<string, object?>> failures = new();
            for (int i = r.Moves.Count - 1; i >= 0; i--)
            {
                string from = r.Moves[i][0], to = r.Moves[i][1];
                try
                {
                    if (!File.Exists(to)) throw new FileNotFoundException(Path.GetFileName(to));
                    string at = TagTools.MoveFile(to, from, copy: false);
                    if (TagIO.IsAudio(at)) back.Add(at);
                }
                catch (Exception ex) { failures.Add(new() { ["url"] = from, ["error"] = ex.Message }); }
            }
            // the emptied holding folders go (their hidden parent too, once empty)
            foreach (string hold in r.Holds)
                try
                {
                    if (Directory.Exists(hold) && !Directory.EnumerateFiles(hold, "*", SearchOption.AllDirectories).Any()) Directory.Delete(hold, true);
                    string? top = Path.GetDirectoryName(hold);
                    if (top != null && Directory.Exists(top) && !Directory.EnumerateFileSystemEntries(top).Any()) Directory.Delete(top);
                }
                catch { /* left */ }
            List<StoredTrack> read = back.Select(p => TagIO.Read(p)).ToList();
            Post(() =>
            {
                filesBusy = false;
                Removals().Remove(r);
                SaveRemovals();
                Restore(r, read.Select(t => t.Path).ToList(), failures, read);
            });
        });
        return true;
    }

    /// <summary>On the engine's thread: the songs back in the library (read again from their files).</summary>
    private void Restore(Removal r, List<string> paths, List<Dictionary<string, object?>> failures, List<StoredTrack>? read = null)
    {
        read ??= paths.Select(p => TagIO.Read(p)).ToList();
        foreach (StoredTrack t in read)
            if (!store.Contains(t.Path)) store.Add(t);
        store.Save();
        lastSave = DateTime.UtcNow;
        pages = null;
        EmitEvent("library_changed");
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "files_done", ["kind"] = "remove_undo", ["ok_count"] = read.Count, ["failed_count"] = failures.Count,
            ["failures"] = failures.Take(20).ToList(), ["title"] = r.Title,
        });
    }

    /// <summary>Deleted albums held for 7 days go to the Recycle Bin (every hour; or all of them, when emptied by hand).</summary>
    private void PurgeRemovals(bool all = false)
    {
        if (!all && DateTime.UtcNow - removalsPurgedAt < TimeSpan.FromHours(1)) return;
        removalsPurgedAt = DateTime.UtcNow;
        List<Removal> due = Removals().Where(r => r.How == "delete" && (all || DateTime.UtcNow - r.When > HoldFor)).ToList();
        if (due.Count == 0) return;
        foreach (Removal r in due)
        {
            foreach (string hold in r.Holds)
                try
                {
                    if (Directory.Exists(hold)) Recycle(hold);
                    string? top = Path.GetDirectoryName(hold);
                    if (top != null && Directory.Exists(top) && !Directory.EnumerateFileSystemEntries(top).Any()) Directory.Delete(top);
                }
                catch (Exception ex) { CrashLog.Mark("removidos (lixeira): " + ex.Message); }
            Removals().Remove(r);
            CrashLog.Mark("removidos: para a Lixeira: " + r.Title);
        }
        SaveRemovals();
    }
}
