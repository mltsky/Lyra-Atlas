namespace HtpcVideo;

/// <summary>Where one video goes when the files are organized.</summary>
/// UnitDir: a whole folder that moves as one (a DVD folder, or a release's own folder with all its videos): Target is then the
/// folder it becomes. Otherwise the video's files move into Target.
public sealed record OrganizeMove(VideoItem Item, string Target, string Relative, string? UnitDir = null);

/// <summary>What organizing did. Backup: the folder with the library as it was and the list of moves (to undo them).</summary>
public sealed record OrganizeResult(int Moved, int Skipped, List<string> Problems, string Backup);

/// <summary>One file or folder moved: where it was, where it went.</summary>
public sealed record OrganizeStep(string From, string To);

/// <summary>
/// "Organize the files": moves each video (its file or files, its subtitles, .nfo and pictures named after it, its hidden
/// information file; a DVD or Blu-ray folder as a whole) into folders made from its information, by default
/// category\artist\release ("Music videos\宇多田ヒカル (Utada Hikaru)\First Love"). The library follows the files at once
/// (nothing has to be found again), and the folder it left is removed when nothing is left in it.
/// </summary>
public static class Organizer
{
    public const string DefaultPattern = "{category}/{artist}/{release}";

    /// <summary>
    /// The folder a video goes into, under <paramref name="baseRoot"/> (null: the video's own library folder).
    /// The pattern's words: {category} {artist} {release} {title} {year} {show} {season}. An empty part (no artist) is left out.
    /// </summary>
    public static OrganizeMove Plan(VideoItem item, string? baseRoot, string pattern, Func<VideoItem, string> category, Func<string, string?> romanize)
    {
        string artist = "";
        if (!string.IsNullOrWhiteSpace(item.Artist))
        {
            string? roman = romanize(item.Artist!);
            artist = roman != null && !roman.Equals(item.Artist, StringComparison.OrdinalIgnoreCase) ? $"{item.Artist} ({roman})" : item.Artist!;
        }
        string title = item.IsSeries && item.Show != null ? item.Show : item.Title;
        string release = item.SetName ?? (item.Year != null && !item.IsSeries ? $"{title} ({item.Year})" : title);
        string season = item.IsSeries && item.Season is int s && s > 0 ? $"Season {s:00}" : "";

        // TV shows and anime series: Show\Season NN, whatever the pattern says about "release"
        string usePattern = item.IsSeries ? "{category}/{show}/{season}" : pattern;
        Dictionary<string, string> words = new(StringComparer.OrdinalIgnoreCase)
        {
            ["category"] = category(item),
            ["artist"] = artist,
            ["release"] = release,
            ["title"] = title,
            ["year"] = item.Year?.ToString() ?? "",
            ["show"] = item.Show ?? "",
            ["season"] = season,
        };
        List<string> parts = new();
        foreach (string piece in usePattern.Split('/', '\\'))
        {
            string text = piece;
            foreach ((string k, string v) in words) text = text.Replace("{" + k + "}", v, StringComparison.OrdinalIgnoreCase);
            text = Clean(text);
            if (text.Length > 0) parts.Add(text);
        }
        if (parts.Count == 0) parts.Add(Clean(release).Length > 0 ? Clean(release) : "Video");
        string relative = Path.Combine(parts.ToArray());
        string root = baseRoot ?? (item.Root.Length > 0 ? item.Root : Path.GetDirectoryName(item.Parts[0].Path) ?? "");
        return new OrganizeMove(item, Path.Combine(root, relative), relative);
    }

    /// <summary>
    /// The default layout, done the way a person would: category\artist\release.
    /// - The artist folder keeps the name the artist already has in the folders ("パフューム (Perfume)"); otherwise the
    ///   artist, with its romanization in brackets when it has one.
    /// - A release that already has its own folder (a DVD folder, or a folder with that concert's videos) keeps that folder
    ///   and its name, and moves as a whole: its videos stay together.
    /// - A loose music video goes straight into the artist's folder (no folder per video); a loose concert or DVD file gets
    ///   a folder named after it.
    /// </summary>
    /// <param name="planned">The ids of every video being organized: a folder moves as a whole only when all its videos are.</param>
    public static OrganizeMove PlanSmart(VideoItem item, string? baseRoot, Func<VideoItem, string> category, Func<string, string?> romanize,
        IReadOnlySet<string> planned, IReadOnlyList<VideoItem> library)
    {
        if (item.IsSeries || !item.IsMusic) return Plan(item, baseRoot, DefaultPattern, category, romanize);
        string root = baseRoot ?? (item.Root.Length > 0 ? item.Root : Path.GetDirectoryName(item.Parts[0].Path) ?? "");
        string artist = ArtistFolder(item, romanize);
        string cat = Clean(category(item));

        // the release's own folder: the disc folder, or the folder the file is in when that folder is the release's
        string? unit = null;
        if (item.Parts.All(p => p.Source is SourceKind.DvdFolder or SourceKind.BluRayFolder)) unit = item.Folder.TrimEnd('\\');
        else
        {
            string? dir = Path.GetDirectoryName(item.Parts[0].Path);
            if (dir != null && IsReleaseFolder(dir, item, artist, cat))
            {
                // only when every video in that folder (and under it) is being organized: otherwise the others would be dragged along
                bool allIn = library.Where(v => v.Parts.Any(p => Inside(p.Path, dir))).All(v => planned.Contains(v.Id));
                if (allIn) unit = dir;
            }
        }
        string release;
        if (unit != null)
        {
            string name = Path.GetFileName(unit);
            release = NameParser.IsCategoryFolder(name) || name.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase) ? ReleaseName(item) : name;
        }
        else release = item.EffectiveKind == VideoKind.MusicVideo ? "" : ReleaseName(item);

        List<string> parts = new() { cat };
        if (artist.Length > 0) parts.Add(artist);
        if (Clean(release).Length > 0) parts.Add(Clean(release));
        string relative = Path.Combine(parts.Where(p => p.Length > 0).ToArray());
        return new OrganizeMove(item, Path.Combine(root, relative), relative, unit);
    }

    private static string ReleaseName(VideoItem item) => item.SetName ?? (item.Year != null && !(item.Title ?? "").Contains(item.Year.Value.ToString()) ? $"{item.Title} ({item.Year})" : item.Title ?? "Video");

    /// <summary>The artist's folder name: the one already used in the video's path, or artist (romanization).</summary>
    private static string ArtistFolder(VideoItem item, Func<string, string?> romanize)
    {
        if (string.IsNullOrWhiteSpace(item.Artist)) return "";
        string a = item.Artist!.Trim();
        // a folder on the way that is this artist ("パフューム (Perfume)" for パフューム, "Perfume" too)
        string? dir = Path.GetDirectoryName(item.Parts[0].Path);
        while (dir != null && Path.GetFileName(dir).Length > 0)
        {
            string name = Path.GetFileName(dir);
            if (name.Equals(a, StringComparison.OrdinalIgnoreCase) || name.StartsWith(a + " (", StringComparison.OrdinalIgnoreCase) || name.StartsWith(a + "（", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("(" + a + ")", StringComparison.OrdinalIgnoreCase))
                return Clean(name);
            dir = Path.GetDirectoryName(dir);
        }
        if (a.Contains('(') || a.Contains('（')) return Clean(a);
        string? roman = romanize(a);
        return Clean(roman != null && !roman.Equals(a, StringComparison.OrdinalIgnoreCase) ? $"{a} ({roman})" : a);
    }

    /// <summary>A folder that is one release's own (not the artist's, a category's, or the library's root).</summary>
    private static bool IsReleaseFolder(string dir, VideoItem item, string artistFolder, string category)
    {
        string name = Path.GetFileName(dir.TrimEnd('\\'));
        if (name.Length == 0 || Same(dir, item.Root)) return false;
        if (NameParser.IsCategoryFolder(name) || name.Equals(category, StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals(artistFolder, StringComparison.OrdinalIgnoreCase)) return false;
        if (item.Artist != null && (name.Equals(item.Artist, StringComparison.OrdinalIgnoreCase) || name.StartsWith(item.Artist + " (", StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }

    /// <summary>A name Windows accepts as a folder name.</summary>
    public static string Clean(string name)
    {
        char[] bad = Path.GetInvalidFileNameChars();
        string s = new(name.Select(c => bad.Contains(c) ? (c == ':' ? '-' : '_') : c).ToArray());
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim().TrimEnd('.', ' ');
        return s.Length > 120 ? s[..120].TrimEnd('.', ' ') : s;
    }

    /// <summary>Moves the files and tells the library where they are now (ids follow the new paths).</summary>
    /// <param name="keepAlbumFolders">Videos in a folder with music in it (an album's own videos) stay where they are.</param>
    public static async Task<OrganizeResult> RunAsync(VideoLibrary lib, List<OrganizeMove> moves, Action<string> progress, CancellationToken cancel = default, bool keepAlbumFolders = true)
    {
        int moved = 0, skipped = 0, done = 0;
        if (keepAlbumFolders)
        {
            int before = moves.Count;
            moves = moves.Where(m => !InAlbumFolder(m)).ToList();
            skipped += before - moves.Count;
        }
        List<string> problems = new();
        // first: the library as it is (with where every video is now), and as it goes, every move, so it can be undone
        string backup = lib.Backup("before-organize");
        List<OrganizeStep> steps = new();
        // whole folders first (DVD folders, release folders with their videos): each one once
        foreach (var unit in moves.Where(m => m.UnitDir != null).GroupBy(m => m.UnitDir!, StringComparer.OrdinalIgnoreCase))
        {
            cancel.ThrowIfCancellationRequested();
            OrganizeMove first = unit.First();
            done += unit.Count();
            progress($"{done}/{moves.Count}: {first.Item.DisplayTitle}");
            try
            {
                bool ok = await Task.Run(() => MoveUnit(lib, unit.Key, first.Target, steps), cancel);
                if (ok) moved += unit.Count();
                else skipped += unit.Count();
            }
            catch (Exception ex)
            {
                skipped += unit.Count();
                problems.Add(first.Item.DisplayTitle + ": " + ex.Message);
            }
        }
        foreach (OrganizeMove move in moves.Where(m => m.UnitDir == null))
        {
            cancel.ThrowIfCancellationRequested();
            progress($"{++done}/{moves.Count}: {move.Item.DisplayTitle}");
            try
            {
                bool ok = await Task.Run(() => MoveOne(lib, move, steps), cancel);
                if (ok) moved++;
                else skipped++;
            }
            catch (Exception ex)
            {
                skipped++;
                problems.Add(move.Item.DisplayTitle + ": " + ex.Message);
            }
        }
        try
        {
            File.WriteAllText(Path.Combine(backup, MovesFile), System.Text.Json.JsonSerializer.Serialize(steps, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* the library backup is still there */ }
        lib.Save();
        lib.RaiseChanged();
        return new OrganizeResult(moved, skipped, problems, backup);
    }

    // the music files that make a folder an album's (its videos then belong to it)
    private static readonly HashSet<string> MusicExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wma", ".wav", ".aif", ".aiff", ".ape", ".wv", ".mpc", ".dsf", ".dff", ".alac",
    };

    /// <summary>A video in an album's folder (a folder with music files in it): organizing leaves it there.</summary>
    public static bool InAlbumFolder(OrganizeMove move)
    {
        try
        {
            string? dir = move.UnitDir ?? (move.Item.Parts.Count > 0 ? Path.GetDirectoryName(move.Item.Parts[0].Path) : null);
            if (dir == null || !Directory.Exists(dir)) return false;
            return Directory.EnumerateFiles(dir).Any(f => MusicExtensions.Contains(Path.GetExtension(f)));
        }
        catch
        {
            return false;
        }
    }

    public const string MovesFile = "moves.json";

    /// <summary>A backup made before organizing: it can move the files back.</summary>
    public static bool CanUndo(string backup) => File.Exists(Path.Combine(backup, MovesFile));

    /// <summary>
    /// Moves the files back where they were before that "Organize the files" (newest first), then puts the library back as
    /// it was then. Returns how many could be moved back.
    /// </summary>
    public static async Task<(int Back, int Failed)> UndoAsync(VideoLibrary lib, string backup)
    {
        if (!CanUndo(backup)) return (0, 0);   // (already undone, or the backup has no moves)
        List<OrganizeStep> steps = System.Text.Json.JsonSerializer.Deserialize<List<OrganizeStep>>(File.ReadAllText(Path.Combine(backup, MovesFile))) ?? new();
        int back = 0, failed = 0;
        await Task.Run(() =>
        {
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                OrganizeStep step = steps[i];
                try
                {
                    if (Directory.Exists(step.To) && !Directory.Exists(step.From))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(step.From)!);
                        MoveDirectory(step.To, step.From, null);
                        back++;
                    }
                    else if (File.Exists(step.To) && !File.Exists(step.From))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(step.From)!);
                        MoveFile(step.To, step.From, null);
                        back++;
                    }
                    else failed++;
                    RemoveIfEmpty(lib, Path.GetDirectoryName(step.To));
                }
                catch
                {
                    failed++;
                }
            }
        });
        lib.Restore(backup);
        File.Move(Path.Combine(backup, MovesFile), Path.Combine(backup, MovesFile + ".undone"), true);
        return (back, failed);
    }

    private static bool MoveOne(VideoLibrary lib, OrganizeMove move, List<OrganizeStep> steps)
    {
        VideoItem item = move.Item;
        if (item.Parts.Count == 0 || item.Parts.Any(p => p.Source == SourceKind.Drive)) return false;
        string target = move.Target;
        // the category is fixed by hand before moving: the new folder may be one of another kind
        item.UserKind ??= item.EffectiveKind;
        string? info = InfoFiles.PathFor(item);

        if (item.Parts.All(p => p.Source is SourceKind.DvdFolder or SourceKind.BluRayFolder))
        {
            // a DVD / Blu-ray: the whole folder (with the disc folders inside, for a set of discs) becomes the target folder
            string from = item.Folder.TrimEnd('\\');
            if (Same(from, target)) return false;
            if (Directory.Exists(target)) target = Free(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            MoveDirectory(from, target, steps);
            foreach (VideoPart p in item.Parts) p.Path = Rebase(p.Path, from, target);
            item.Folder = target;
            RemoveIfEmpty(lib, Path.GetDirectoryName(from));
        }
        else
        {
            // files: each part, with what's named after it (subtitles, .nfo, pictures, its hidden information file)
            string? fromDir = Path.GetDirectoryName(item.Parts[0].Path);
            if (fromDir == null || Same(fromDir, target)) return false;
            Directory.CreateDirectory(target);
            bool onlyVideoThere = OnlyThis(fromDir, item);
            foreach (VideoPart part in item.Parts)
            {
                string dir = Path.GetDirectoryName(part.Path)!;
                string stem = Path.GetFileNameWithoutExtension(part.Path);
                foreach (string file in Directory.EnumerateFiles(dir).ToList())
                {
                    string name = Path.GetFileName(file);
                    bool mine = file.Equals(part.Path, StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith(stem + "-", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("." + stem + ".", StringComparison.OrdinalIgnoreCase);
                    if (!mine) continue;
                    MoveFile(file, Path.Combine(target, name), steps);
                }
                part.Path = Path.Combine(target, Path.GetFileName(part.Path));
            }
            // the folder was this video's own: its folder pictures (poster.jpg, fanart.jpg...) and subtitle folder come too
            if (onlyVideoThere)
            {
                foreach (string file in Directory.EnumerateFiles(fromDir).ToList())
                    if (VideoLibrary.ImageExtensionsForArt.Contains(Path.GetExtension(file).ToLowerInvariant()) || Path.GetExtension(file).Equals(".nfo", StringComparison.OrdinalIgnoreCase))
                        MoveFile(file, Path.Combine(target, Path.GetFileName(file)), steps);
                foreach (string sub in new[] { "Subs", "Subtitles" })
                    if (Directory.Exists(Path.Combine(fromDir, sub)) && !Directory.Exists(Path.Combine(target, sub)))
                        MoveDirectory(Path.Combine(fromDir, sub), Path.Combine(target, sub), steps);
            }
            item.Folder = target;
            RemoveIfEmpty(lib, fromDir);
        }

        VideoEngine.Mark($"organizar: {move.Item.DisplayTitle} → {target}");
        // the library follows: the id is made from the first part's path (as a scan would make it)
        string oldId = item.Id;
        if (!oldId.StartsWith("disc-", StringComparison.Ordinal)) item.Id = VideoLibrary.MakeId(item.Parts[0].Path);
        item.Root = lib.Settings.Folders.Select(f => f.Path).FirstOrDefault(r => Inside(target, r)) ?? item.Root;
        if (info != null && File.Exists(info)) { /* moved with the files above (files), or with the folder (discs) */ }
        return true;
    }

    /// <summary>
    /// A whole folder moves to its new place (into an existing folder of the same name: merged, nothing doubled); every
    /// video in it follows.
    /// </summary>
    private static bool MoveUnit(VideoLibrary lib, string from, string target, List<OrganizeStep> steps)
    {
        from = from.TrimEnd('\\');
        if (Same(from, target) || !Directory.Exists(from)) return false;
        if (Inside(target, from)) return false;   // into itself
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (Directory.Exists(target)) MergeDirectory(from, target, steps);
        else MoveDirectory(from, target, steps);
        VideoEngine.Mark($"organizar: {from} → {target}");

        foreach (VideoItem item in lib.Items.Where(i => i.Parts.Any(p => Inside(p.Path, from) || Same(p.Path, from))))
        {
            item.UserKind ??= item.EffectiveKind;
            foreach (VideoPart p in item.Parts) p.Path = Rebase(p.Path, from, target);
            item.Folder = Rebase(item.Folder, from, target);
            if (!item.Id.StartsWith("disc-", StringComparison.Ordinal)) item.Id = VideoLibrary.MakeId(item.Parts[0].Path);
            item.Root = lib.Settings.Folders.Select(f => f.Path).FirstOrDefault(r => Inside(target, r)) ?? item.Root;
        }
        RemoveIfEmpty(lib, Path.GetDirectoryName(from));
        return true;
    }

    /// <summary>Moves a folder's contents into a folder that already exists (names already there get " (2)").</summary>
    private static void MergeDirectory(string from, string to, List<OrganizeStep> steps)
    {
        foreach (string file in Directory.EnumerateFiles(from).ToList()) MoveFile(file, Path.Combine(to, Path.GetFileName(file)), steps);
        foreach (string dir in Directory.EnumerateDirectories(from).ToList())
        {
            string dest = Path.Combine(to, Path.GetFileName(dir));
            if (Directory.Exists(dest)) MergeDirectory(dir, dest, steps);
            else MoveDirectory(dir, dest, steps);
        }
        try { if (!Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from); }
        catch { /* in use */ }
    }

    private static bool OnlyThis(string dir, VideoItem item)
    {
        try
        {
            return Directory.EnumerateFiles(dir)
                .Where(f => VideoLibrary.VideoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) || VideoLibrary.ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .All(f => item.Parts.Any(p => p.Path.Equals(f, StringComparison.OrdinalIgnoreCase)))
                && !Directory.EnumerateDirectories(dir).Any(d => !new[] { "subs", "subtitles", ".actors", "extrafanart" }.Contains(Path.GetFileName(d).ToLowerInvariant()));
        }
        catch { return false; }
    }

    private static void MoveFile(string from, string to, List<OrganizeStep>? steps)
    {
        if (File.Exists(to)) to = Free(to);
        FileAttributes attributes = File.GetAttributes(from);
        File.Move(from, to);
        File.SetAttributes(to, attributes);
        steps?.Add(new OrganizeStep(from, to));
    }

    /// <summary>Moves a folder, also to another drive (copy, then delete).</summary>
    private static void MoveDirectory(string from, string to, List<OrganizeStep>? steps)
    {
        if (string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase)) Directory.Move(from, to);
        else
        {
            CopyDirectory(from, to);
            Directory.Delete(from, recursive: true);
        }
        steps?.Add(new OrganizeStep(from, to));
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string dir in Directory.EnumerateDirectories(from)) CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private static void RemoveIfEmpty(VideoLibrary lib, string? dir)
    {
        try
        {
            // the folder (and its now-empty parents, up to two) are removed; a folder with anything in it stays, and so do
            // the library's own folders and drives
            for (int i = 0; i < 3 && dir != null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any(); i++)
            {
                if (Path.GetPathRoot(dir)?.TrimEnd('\\') == dir.TrimEnd('\\') || lib.Settings.Folders.Any(f => Same(f.Path, dir))) return;
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch { /* in use */ }
    }

    private static string Free(string path)
    {
        string dir = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        if (Directory.Exists(path)) { name = Path.GetFileName(path); ext = ""; }
        for (int n = 2; ; n++)
        {
            string candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    private static string Rebase(string path, string from, string to) =>
        path.StartsWith(from, StringComparison.OrdinalIgnoreCase) ? to + path[from.Length..] : path;

    private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static bool Inside(string path, string root)
    {
        string p = path.TrimEnd('\\') + "\\", r = root.TrimEnd('\\') + "\\";
        return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }
}
