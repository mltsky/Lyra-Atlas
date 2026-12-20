using System.Globalization;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// The tag tools: cleaning tags (unwanted fields and tidy-ups), renaming and moving files into place, MusicBrainz lookups
// (with or without a look first) and the new-music folder that does all of it by itself. File work runs in the background;
// the library follows on the engine's thread.
public sealed partial class LocalBridge
{
    private int previewLimit = 30;   // (how many moves the organize preview lists)

    private bool filesBusy;

    private bool FilesBusy => tagJob != null || filesBusy;

    private bool RunFiles(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "clean_tags":
                {
                    List<string> urls = Strings(m, "urls").ToList();
                    bool tidy = !m.TryGetProperty("tidy", out _) || m.Bool("tidy");
                    bool remove = !m.TryGetProperty("remove", out _) || m.Bool("remove");
                    ok = StartClean(urls, tidy, remove, names: tidy, quiet: false, then: null, ref error);
                    return true;
                }
            case "organize":
            case "organize_preview":
                {
                    List<string> urls = m.Bool("all") ? store.Tracks.Select(t => t.Path).ToList() : Strings(m, "urls").ToList();
                    if (urls.Count == 0) { ok = false; error = "missing_urls"; return true; }
                    previewLimit = Math.Clamp((int)m.Num("limit"), 30, 5000);   // (the desktop asks for every move, to pick some)
                    ok = StartOrganize(urls, dryRun: cmd == "organize_preview", quiet: false, forceMove: false, then: null, ref error);
                    return true;
                }

            case "auto_playlists_now": autoPlaylistsSig = ""; AutoPlaylistsTick(now: true); return true;
            case "moves_history": EmitMoveHistory(); return true;
            case "organize_back_backup":
                ok = StartMoveBackFromBackup(m.Str("path") ?? "", ref error);
                return true;
            case "organize_back":
                // the last run (index: the newest), or from a given run to the newest ("all": every run, back to the start)
                ok = StartMoveBack(m.Bool("all") ? 0 : m.TryGetProperty("index", out JsonElement ix) && ix.ValueKind == JsonValueKind.Number ? ix.GetInt32() : LoadMoveRuns().Count - 1, ref error);
                return true;
            case "work_info": AskWorks(m); return true;
            case "soundtrack_info": AskSoundtracks(m); return true;
            case "soundtrack_set": SetSoundtrack(m); return true;
            case "soundtrack_candidates": SoundtrackCandidates(m); return true;
            case "soundtrack_choose": ChooseSoundtrack(m); return true;
            case "soundtrack_art": SoundtrackArt(m); return true;
            case "franchise_art": FranchiseArt(m); return true;
            case "soundtrack_picture": SetSoundtrackPicture(m); return true;
            case "launchbox_update": UpdateLaunchBox(); return true;
            case "work_set": SetWork(m); return true;
            case "composer_set": SetComposer(m); return true;
            case "composer_info":
                AskComposers(Strings(m, "names"));
                return true;
            case "set_category":
                {
                    // the CATEGORY tag ("" = by folder again), then the library comes again with the songs where they belong
                    string value = NormalizeCategory(m.Str("category")) ?? "";
                    List<string> urls = Strings(m, "urls").ToList();
                    if (urls.Count == 0) { ok = false; error = "missing_urls"; return true; }
                    TagJob job = NewJob("category", true);
                    foreach (string url in urls) job.Items.Add((url, new Dictionary<string, string> { ["category"] = value }, null));
                    job.Then = () =>
                    {
                        pages = null;
                        EmitEvent("library_changed");
                        Notice("local.category_set", urls.Count);
                    };
                    ok = StartJob(job, ref error);
                    return true;
                }

            // ---- the song named by its sound (fpcalc + AcoustID)
            case "fingerprint":
                Fingerprint(Strings(m, "urls").ToArray());
                return true;
            // ---- MusicBrainz
            case "mb_lookup":
                {
                    List<string> urls = Strings(m, "urls").ToList();
                    string source = m.Str("source") ?? "musicbrainz";
                    // the other sources (VGMdb, Discogs) always ask: they have no sureness to go by
                    mbMethodNext = m.Str("method") == "fingerprint" ? "fingerprint" : "tags";
                    bool auto = source == "musicbrainz" && mbMethodNext == "tags" && (m.TryGetProperty("auto", out _) ? m.Bool("auto") : !config.MbConfirm);
                    ok = StartMusicBrainz(urls, auto, askWhenUnsure: true, quiet: false, then: null, ref error, source, m.Str("artist"), m.Str("album"));
                    return true;
                }
            case "mb_choose":
                {
                    MbGroup? g = mbCurrent;
                    string releaseId = m.Str("release_id") ?? "";
                    if (g == null || g.Id != m.Str("group_id")) { ok = false; error = "unknown_group"; return true; }
                    MbChoose(g, releaseId);
                    return true;
                }
            case "mb_apply":
                {
                    MbGroup? g = mbCurrent;
                    if (g == null || g.Id != m.Str("group_id") || g.Release == null) { ok = false; error = "unknown_group"; return true; }
                    MbApply(g);
                    return true;
                }
            case "mb_search":
                {
                    MbGroup? g = mbCurrent;
                    if (g == null || g.Id != m.Str("group_id")) { ok = false; error = "unknown_group"; return true; }
                    g.Artist = (m.Str("artist") ?? g.Artist).Trim();
                    g.Album = (m.Str("album") ?? g.Album).Trim();
                    g.Source = m.Str("source") ?? g.Source;
                    g.Method = m.Str("method") == "fingerprint" ? "fingerprint" : "tags";
                    MbSearch(g, auto: false);
                    return true;
                }
            case "mb_peek":
                MbPeek(m.Str("release_id") ?? "");
                return true;
            case "mb_skip":
                {
                    MbGroup? g = mbCurrent;
                    if (g == null || g.Id != m.Str("group_id")) { ok = false; error = "unknown_group"; return true; }
                    mbSkipped++;
                    MbNext();
                    return true;
                }
            case "mb_cancel":
                mbQueue.Clear();
                mbCancel.Cancel();
                mbCancel = new CancellationTokenSource();
                if (mbCurrent != null) mbSkipped++;
                MbFinish();
                return true;

            // ---- the new-music folder
            case "inbox_review_next":
                // the next new music found (dropped on the window now) waits in the review
                inboxReviewUntil = DateTime.UtcNow.AddMinutes(3);
                return true;
            case "inbox_check":
                if (!Directory.Exists(config.InboxFolder)) { ok = false; error = "no_inbox"; return true; }
                if (inboxRunning) { ok = false; error = "busy"; return true; }
                InboxRun(announce: true);
                return true;
            case "inbox_config":
                SetupInbox();
                return true;
        }
        return false;
    }

    // ================================================================ cleaning

    private List<string> UnwantedFields() => (config.UnwantedTags ?? TagTools.DefaultUnwanted.ToList())
        .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim().ToUpperInvariant()).Distinct().ToList();

    private TagTools.TidyOptions TidyOptions() => new(config.TidyYear, config.TidySpaces, config.TidyCaseWords, config.TidyPublisherToLabel,
                                                      config.TidyTrimSpaces, config.TidyTrackNumbers, config.TidyReleaseType);

    private TagTools.NameOptions NameOptionsNow() => new(config.NamesArtist ?? "keep", config.NamesTitle ?? "keep", config.NamesAlbum ?? "keep",
                                                          config.NamesAlbumArtistOriginal, config.NamesSort, config.NamesKeepInTags, config.TranslateLatin);

    /// <summary>
    /// Tidy-ups and names in other forms (written as tag changes, with a backup to undo them) and the unwanted fields
    /// removed. The names are worked out in the background (they may need online lookups) from the file's own tags.
    /// </summary>
    private bool StartClean(List<string> urls, bool tidy, bool remove, bool names, bool quiet, Action? then, ref string? error)
    {
        if (FilesBusy) { error = "busy"; return false; }
        Dictionary<string, List<string>> fieldsBy = CategoryIds.ToDictionary(c => c, c => remove ? UnwantedFor(c) : new List<string>());
        List<string> fields = fieldsBy["modern"];
        bool id3v1 = remove && config.CleanId3v1;
        TagTools.TidyOptions options = TidyOptions();
        TagTools.NameOptions nameOptions = NameOptionsNow();
        bool doNames = names && nameOptions.Active;
        if (!tidy && fieldsBy.Values.All(f => f.Count == 0) && !id3v1 && !doNames) { error = "nothing_to_do"; return false; }
        List<(string Url, Dictionary<string, string> Changes, Dictionary<string, string> Old)> items = new();
        Dictionary<string, List<string>> fieldsOf = new(StringComparer.OrdinalIgnoreCase);   // each song's list (by its category)
        foreach (string url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (store.Get(url) is not StoredTrack t) continue;
            Dictionary<string, string> changes = tidy ? TagTools.Tidy(t, options) : new();
            items.Add((t.Path, changes, changes.Keys.ToDictionary(k => k, k => t.Tag(k))));
            fieldsOf[t.Path] = fieldsBy[CategoryOf(t)];
        }
        if (items.Count == 0) { error = "nothing_to_do"; return false; }

        filesBusy = true;
        string id = NewJob("clean", true).Id;
        string? playing = nowUrl;
        if (!quiet) Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "clean", ["total"] = items.Count });
        _ = Task.Run(async () =>
        {
            int done = 0, removed = 0, tidied = 0;
            List<Dictionary<string, object?>> failures = new();
            List<Dictionary<string, object?>> backup = new();
            NameForms forms = new(nameOptions.TranslateLatin);
            for (int i = 0; i < items.Count; i++)
            {
                (string url, Dictionary<string, string> tidyChanges, Dictionary<string, string> tidyOld) = items[i];
                Dictionary<string, string> changes = new(tidyChanges);
                Dictionary<string, string> old = new(tidyOld);
                bool busyFile = string.Equals(url, playing, StringComparison.OrdinalIgnoreCase);
                try
                {
                    if (doNames)
                    {
                        // from the file itself (the library does not keep every field), with the tidy-ups on top
                        StoredTrack fresh = TagIO.Read(url);
                        Dictionary<string, string> current = new(fresh.Tags);
                        foreach ((string k, string v) in changes) current[k] = v;
                        foreach ((string k, string v) in await TagTools.NameChanges(current, nameOptions, forms, CancellationToken.None).ConfigureAwait(false))
                        {
                            if (!old.ContainsKey(k)) old[k] = fresh.Tag(k);
                            changes[k] = v;
                        }
                    }
                    if (changes.Count > 0)
                    {
                        backup.Add(new() { ["url"] = url, ["tags"] = old });
                        if (!busyFile) TagIO.Write(url, changes, null);
                        tidied++;
                    }
                    if (!busyFile) removed += TagTools.RemoveFields(url, fieldsOf.GetValueOrDefault(url) ?? fields, id3v1);
                    if (changes.Count > 0 || !busyFile) Post(() => AfterWrite(url, changes, null, busyFile));
                    done++;
                }
                catch (Exception ex)
                {
                    failures.Add(new() { ["url"] = url, ["error"] = ex.Message });
                    CrashLog.Mark("limpar tags (" + url + "): " + ex.Message);
                }
                if (!quiet && (i % 10 == 9 || i == items.Count - 1))
                    Emit(new Dictionary<string, object?> { ["type"] = "files_progress", ["kind"] = "clean", ["done"] = i + 1, ["total"] = items.Count });
            }
            if (doNames) TagTools.FormsDone?.Invoke();
            if (backup.Count > 0) SaveBackup(new TagJob { Id = id, Kind = "clean" }, backup);
            Post(() =>
            {
                filesBusy = false;
                store.Save();
                lastSave = DateTime.UtcNow;
                pages = null;
                if (done > 0) EmitEvent("library_changed");
                if (!quiet)
                    Emit(new Dictionary<string, object?>
                    {
                        ["type"] = "files_done", ["kind"] = "clean", ["ok_count"] = done, ["failed_count"] = failures.Count, ["removed"] = removed,
                        ["tidied"] = tidied, ["failures"] = failures.Take(20).ToList(), ["backup_id"] = backup.Count > 0 ? id : null,
                    });
                then?.Invoke();
            });
        });
        return true;
    }

    /// <summary>After a song is saved in the tag editor: cleaned and put in its place, when those options are on.</summary>
    private void AfterEditTools(List<string> urls)
    {
        string? ignored = null;
        void Organize()
        {
            if (config.OrganizeAfterEdit) StartOrganize(urls, dryRun: false, quiet: true, forceMove: false, then: null, ref ignored);
        }
        if (config.CleanAuto == "edited")
        {
            if (!StartClean(urls, tidy: true, remove: true, names: true, quiet: true, then: Organize, ref ignored)) Organize();
        }
        else Organize();
    }

    // ================================================================ renaming and moving

    /// <summary>Where organized music goes: the chosen folder, else the first music folder.</summary>
    private string OrganizeRoot()
    {
        string root = (config.OrganizeRoot ?? "").Trim();
        if (root.Length == 0) root = config.MusicFolders.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f)) ?? "";
        return root;
    }

    private TagTools.PatternContext PatternContextNow(string category = "modern") =>
        new(new NameForms(config.TranslateLatin), RulesFor(category).Where(r => !string.IsNullOrWhiteSpace(r.Field)).ToList());

    /// <summary>A category's own field rules (modern: the usual ones; the others: theirs, or their starting ones).</summary>
    private List<FieldRule> RulesFor(string category) =>
        category == "modern" ? config.OrganizeRules ?? new()
        : config.CategoryRules != null && config.CategoryRules.TryGetValue(category, out List<FieldRule>? own) ? own : FieldRule.DefaultsFor(category);

    /// <summary>
    /// Each song renamed and moved (or copied) to where the pattern puts it, under the root folder. The playing song is left
    /// for later. The names' other forms the pattern asks for are looked up first. <paramref name="then"/> gets the moves
    /// (old path → new path).
    /// </summary>
    private bool StartOrganize(List<string> urls, bool dryRun, bool quiet, bool forceMove, Action<List<(string From, string To)>>? then, ref string? error)
    {
        if (!dryRun && FilesBusy)
        {
            // (busy with other files: these are put in place once that's done, rather than never)
            OrganizeLater(urls, forceMove, counted: false);
            error = "busy";
            return false;
        }
        List<StoredTrack> songs = Snapshot(urls.Distinct(StringComparer.OrdinalIgnoreCase));
        if (songs.Count == 0) { error = "nothing_to_do"; return false; }
        // each song goes to its category's root, named by its category's pattern
        Dictionary<string, string> categoryOf = songs.ToDictionary(t => t.Path, t => CategoryOf(t), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, (string Root, string Pattern)> places = categoryOf.Values.Distinct().ToDictionary(c => c, c => (RootFor(c), PatternFor(c)));
        string root = places.Values.Select(p => p.Root).FirstOrDefault(r => r.Length > 0) ?? "";
        if (root.Length == 0) { error = "no_root"; return false; }
        string pattern = places.Values.First().Pattern;
        Dictionary<string, TagTools.PatternContext> contexts = places.Keys.ToDictionary(c => c, c => PatternContextNow(c));   // each category its own rules
        string? playing = nowUrl;
        bool copy = !forceMove && !config.OrganizeMove;
        bool cleanFolders = config.OrganizeCleanFolders;
        List<string> stops = config.MusicFolders.Concat(places.Values.Select(p => p.Root)).Concat(InboxFolders().Select(i => i.Folder))
                                                .Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        if (!dryRun) filesBusy = true;

        _ = Task.Run(async () =>
        {
            List<(string From, string To)> plan = new();
            // a song whose category comes from its folder, going where another category is: it keeps its own in the
            // CATEGORY tag (else a soundtrack put under the usual root would become modern)
            Dictionary<string, string> keepCategory = new(StringComparer.OrdinalIgnoreCase);
            int skipped = 0;
            List<string> later = new();   // the playing song, and files someone still holds: tried again in a while
            try
            {
                foreach (var (category, place) in places)
                    await TagTools.Prepare(place.Pattern, songs.Where(s => categoryOf[s.Path] == category), contexts[category], CancellationToken.None).ConfigureAwait(false);
                HashSet<string> targets = new(StringComparer.OrdinalIgnoreCase);
                foreach (StoredTrack t in songs)
                {
                    if (string.Equals(t.Path, playing, StringComparison.OrdinalIgnoreCase)) { skipped++; later.Add(t.Path); continue; }
                    string to;
                    (string songRoot, string songPattern) = places[categoryOf[t.Path]];
                    if (songRoot.Length == 0) { skipped++; continue; }   // a category with nowhere to go yet
                    try { to = TagTools.TargetPath(songRoot, songPattern, t, contexts[categoryOf[t.Path]]); }
                    catch { skipped++; continue; }
                    if (string.Equals(to, t.Path, StringComparison.Ordinal)) continue;   // already in its place
                    if (!targets.Add(to))
                    {
                        // two songs with the same name (a missing track number...): the second gets "(2)"
                        string dir = Path.GetDirectoryName(to) ?? "", name = Path.GetFileNameWithoutExtension(to), ext = Path.GetExtension(to);
                        for (int n = 2; !targets.Add(to); n++) to = Path.Combine(dir, $"{name} ({n}){ext}");
                    }
                    plan.Add((t.Path, to));
                    string own = categoryOf[t.Path];
                    if (own != "modern" && NormalizeCategory(t.Tag("category")) == null && CategoryOfPath(t.Path) == own && CategoryOfPath(to) != own)
                        keepCategory[t.Path] = own;
                }
            }
            catch (Exception ex)
            {
                CrashLog.Mark("organizar (plano): " + ex.Message);
            }

            if (dryRun)
            {
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "organize_preview", ["root"] = root, ["pattern"] = pattern, ["total"] = songs.Count, ["moving"] = plan.Count, ["skipped"] = skipped,
                    ["copy"] = copy,
                    ["items"] = plan.Take(previewLimit).Select(p => new Dictionary<string, object?> { ["from"] = p.From, ["to"] = p.To }).ToList(),
                });
                return;
            }
            if (plan.Count == 0)
            {
                CrashLog.Mark("organizar: nada a mover (" + songs.Count + " música(s), " + skipped + " pulada(s), " + later.Count + " para depois)");
                Post(() =>
                {
                    filesBusy = false;
                    OrganizeLater(later, forceMove, counted: true);
                    if (!quiet)
                        Emit(new Dictionary<string, object?> { ["type"] = "files_done", ["kind"] = "organize", ["ok_count"] = 0, ["failed_count"] = 0, ["moved"] = 0, ["skipped"] = skipped, ["copy"] = copy });
                    then?.Invoke(new());
                });
                return;
            }

            // (told even when quiet — moving new music on import —: the activity card shows what's moving, and when it's done)
            Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "organize", ["total"] = plan.Count, ["copy"] = copy, ["quiet"] = quiet });
            List<(string From, string To)> moved = new();
            List<Dictionary<string, object?>> failures = new();
            Dictionary<string, string> folders = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plan.Count; i++)
            {
                (string from, string to) = plan[i];
                try
                {
                    if (!File.Exists(from)) throw new FileNotFoundException(Path.GetFileName(from));
                    if (keepCategory.TryGetValue(from, out string? keep))
                    {
                        try { TagIO.Write(from, new Dictionary<string, string> { ["category"] = keep }, null); }
                        catch (Exception ex) { CrashLog.Mark("organizar (categoria de " + from + "): " + ex.Message); keepCategory.Remove(from); }
                    }
                    string end = TagTools.MoveFile(from, to, copy);
                    moved.Add((from, end));
                    if (Path.GetDirectoryName(from) is string oldDir && Path.GetDirectoryName(end) is string newDir) folders.TryAdd(oldDir, newDir);
                }
                catch (Exception ex)
                {
                    CrashLog.Mark("organizar (" + from + "): " + ex.Message);
                    if (InUse(ex) && File.Exists(from)) later.Add(from);   // (still held by the download app, a scanner…: again later)
                    else failures.Add(new() { ["url"] = from, ["error"] = ex.Message });
                }
                // (each file: which one is moving, and where — the activity card shows it)
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "files_progress", ["kind"] = "organize", ["done"] = i + 1, ["total"] = plan.Count, ["quiet"] = quiet,
                    ["file"] = Path.GetFileName(from), ["to"] = Path.GetDirectoryName(to) ?? "",
                });
            }
            // the pictures follow, and folders left with nothing worth keeping go (deepest first)
            foreach ((string oldDir, string newDir) in folders.OrderByDescending(f => f.Key.Length))
                TagTools.CarryPicturesAndClean(oldDir, newDir, copy, cleanFolders, stops);

            if (!copy) RememberMoves(moved);   // (so they can be moved back)
            Post(() =>
            {
                ApplyMoves(moved);
                foreach ((string from, string to) in moved)
                    if (keepCategory.TryGetValue(from, out string? keep) && store.Get(to) is StoredTrack kept) kept.SetTag("category", keep);
                filesBusy = false;
                foreach ((string from, _) in moved) organizeTries.Remove(from);
                OrganizeLater(later, forceMove, counted: true);
                store.Save();
                lastSave = DateTime.UtcNow;
                if (moved.Count > 0) EmitEvent("library_changed");
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "files_done", ["kind"] = "organize", ["ok_count"] = moved.Count, ["failed_count"] = failures.Count, ["moved"] = moved.Count,
                    ["skipped"] = skipped, ["copy"] = copy, ["failures"] = failures.Take(20).ToList(), ["quiet"] = quiet, ["later"] = later.Count,
                });
                then?.Invoke(moved);
            });
        });
        return true;
    }

    // ---- files that couldn't be put in place yet (playing, held by another program, or the engine busy with other files)

    private readonly Dictionary<string, bool> organizeLater = new(StringComparer.OrdinalIgnoreCase);   // path → move even in copy mode
    private readonly Dictionary<string, int> organizeTries = new(StringComparer.OrdinalIgnoreCase);
    private DateTime organizeLaterAt = DateTime.MaxValue;

    /// <summary>A file held open by someone else (a sharing or lock violation), as opposed to one that's gone or not allowed.</summary>
    private static bool InUse(Exception ex) =>
        ex is IOException and not FileNotFoundException and not DirectoryNotFoundException && (ex.HResult & 0xFFFF) is 32 or 33;

    private void OrganizeLater(IEnumerable<string> urls, bool forceMove, bool counted)
    {
        foreach (string url in urls)
        {
            int tries = organizeTries.GetValueOrDefault(url) + (counted ? 1 : 0);
            if (tries > 40) { organizeTries.Remove(url); CrashLog.Mark("organizar: desistindo de " + url); continue; }   // (~15 minutes)
            organizeTries[url] = tries;
            organizeLater[url] = organizeLater.GetValueOrDefault(url) || forceMove;
        }
        if (organizeLater.Count > 0 && organizeLaterAt == DateTime.MaxValue) organizeLaterAt = DateTime.UtcNow.AddSeconds(20);
    }

    /// <summary>Every second: the files left for later are tried again once the engine is free and 20 seconds have passed.</summary>
    private void OrganizeLaterTick()
    {
        if (organizeLater.Count == 0 || DateTime.UtcNow < organizeLaterAt || FilesBusy || inboxRunning || scanning) return;
        organizeLaterAt = DateTime.MaxValue;
        List<string> due = organizeLater.Keys.Where(u => File.Exists(u) && store.Contains(u)).ToList();
        foreach (string gone in organizeLater.Keys.Except(due, StringComparer.OrdinalIgnoreCase).ToList()) organizeTries.Remove(gone);
        bool force = due.Any(u => organizeLater[u]);
        organizeLater.Clear();
        if (due.Count == 0) return;
        CrashLog.Mark("organizar: tentando de novo " + due.Count + " arquivo(s)");
        string? ignored = null;
        StartOrganize(due, dryRun: false, quiet: true, forceMove: force, then: null, ref ignored);
    }

    /// <summary>On the engine's thread: the library, the playlists, the queue and the history follow the files.</summary>
    private void ApplyMoves(List<(string From, string To)> moves)
    {
        if (moves.Count == 0) return;
        foreach ((string from, string to) in moves)
        {
            store.Move(from, to);
            foreach (QEntry q in queue) if (string.Equals(q.Url, from, StringComparison.OrdinalIgnoreCase)) q.Url = to;
            foreach (QEntry q in history) if (string.Equals(q.Url, from, StringComparison.OrdinalIgnoreCase)) q.Url = to;
            if (shufflePlayed.Remove(from)) shufflePlayed.Add(to);
            if (pendingWrites.Remove(from, out var pending)) pendingWrites[to] = pending;
            outside.Remove(from);
            CoverFinder.Forget(from);
        }
        pages = null;
        sessionDirty = true;
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "files_moved",
            ["moves"] = moves.Select(mv => new Dictionary<string, object?> { ["from"] = mv.From, ["to"] = mv.To }).ToList(),
        });
    }

    // ================================================================ MusicBrainz

    private sealed class MbGroup
    {
        public string Id = "";
        public List<string> Urls = new();
        public string Artist = "";
        public string Album = "";
        public List<MusicBrainzLookup.Candidate> Candidates = new();
        public MusicBrainzLookup.Release? Release;
        public Dictionary<string, Dictionary<string, string>> Changes = new(StringComparer.OrdinalIgnoreCase);
        public bool WantsCover;
        public string Source = "musicbrainz";   // musicbrainz | vgmdb | discogs
        public string Method = "tags";           // how the search is made: tags (artist and album) | fingerprint (what the first song sounds like)
    }

    private string mbMethodNext = "tags";

    private readonly List<MbGroup> mbQueue = new();
    private MbGroup? mbCurrent;
    private CancellationTokenSource mbCancel = new();
    private bool mbAuto, mbAsk, mbQuiet;
    private int mbApplied, mbSkipped, mbUnsure, mbCounter;
    private readonly List<string> mbUnsureNames = new();
    private Action? mbThen;

    private bool MbRunning => mbCurrent != null || mbQueue.Count > 0;

    /// <summary>
    /// Looks up the songs' albums one after another. <paramref name="auto"/>: the best release is applied by itself when the
    /// songs fit it well; otherwise (or when not sure and <paramref name="askWhenUnsure"/>) the choices are sent to the app.
    /// </summary>
    private bool StartMusicBrainz(List<string> urls, bool auto, bool askWhenUnsure, bool quiet, Action? then, ref string? error, string source = "musicbrainz", string? artistAsked = null, string? albumAsked = null)
    {
        if (MbRunning) { error = "busy"; return false; }
        List<StoredTrack> songs = urls.Distinct(StringComparer.OrdinalIgnoreCase).Select(u => store.Get(u)).OfType<StoredTrack>().ToList();
        if (songs.Count == 0) { error = "nothing_to_do"; return false; }

        // one lookup per album (the same album artist and album; a song without an album goes with its folder)
        foreach (var group in songs.GroupBy(t =>
                 {
                     string album = t.Tag("album");
                     string artist = t.Tag("album_artist").Length > 0 ? t.Tag("album_artist") : t.Tag("artist");
                     return album.Length > 0 ? (artist + "\u0001" + album).ToLowerInvariant() : "\u0002" + (Path.GetDirectoryName(t.Path) ?? "").ToLowerInvariant();
                 }))
        {
            StoredTrack first = group.First();
            string album = first.Tag("album");
            if (album.Length == 0) album = Path.GetFileName(Path.GetDirectoryName(first.Path) ?? "") ?? "";
            string artist = first.Tag("album_artist").Length > 0 ? first.Tag("album_artist") : MusicBrainzLookup.MainArtist(first.Tag("artist"));
            // (asked for by name — what the sound lookup found: the lookup searches that instead of what the tags say)
            if (!string.IsNullOrWhiteSpace(artistAsked)) artist = artistAsked.Trim();
            if (!string.IsNullOrWhiteSpace(albumAsked)) album = albumAsked.Trim();
            mbQueue.Add(new MbGroup
            {
                Id = "mb" + Interlocked.Increment(ref mbCounter),
                Urls = group.OrderBy(t => t.Tag("disc_no")).ThenBy(t => int.TryParse(t.Tag("track_no"), out int n) ? n : 999).Select(t => t.Path).ToList(),
                Artist = artist,
                Album = album,
                Source = SourceOn(source),
                Method = mbMethodNext,
            });
        }
        mbAuto = auto;
        mbAsk = askWhenUnsure;
        mbQuiet = quiet;
        mbThen = then;
        mbApplied = mbSkipped = mbUnsure = 0;
        mbUnsureNames.Clear();
        if (!quiet) Emit(new Dictionary<string, object?> { ["type"] = "mb_started", ["albums"] = mbQueue.Count, ["auto"] = auto });
        MbNext();
        return true;
    }

    private void MbNext()
    {
        if (mbQueue.Count == 0)
        {
            MbFinish();
            return;
        }
        MbGroup g = mbQueue[0];
        mbQueue.RemoveAt(0);
        mbCurrent = g;
        MbSearch(g, mbAuto);
    }

    private void MbFinish()
    {
        bool wasRunning = mbCurrent != null || mbThen != null || mbApplied + mbSkipped + mbUnsure > 0;
        mbCurrent = null;
        if (!mbQuiet && wasRunning)
            Emit(new Dictionary<string, object?>
            {
                ["type"] = "mb_done", ["applied"] = mbApplied, ["skipped"] = mbSkipped, ["unsure"] = mbUnsure, ["unsure_names"] = mbUnsureNames.Take(10).ToList(),
            });
        Action? then = mbThen;
        mbThen = null;
        then?.Invoke();
    }

    /// <summary>Copies of the songs, for work off the engine's thread.</summary>
    private List<StoredTrack> Snapshot(IEnumerable<string> urls) => urls.Select(u => store.Get(u)).OfType<StoredTrack>()
        .Select(t => new StoredTrack { Path = t.Path, Tags = new Dictionary<string, string>(t.Tags), DurationMs = t.DurationMs }).ToList();

    /// <summary>
    /// The site the tags come from, honouring the ones switched off (Settings › Tags › Where tags come from): the one asked
    /// for, or the first that is still on. All of them off: MusicBrainz, so the lookup still has somewhere to go.
    /// </summary>
    private string SourceOn(string source)
    {
        bool On(string id) => !config.TagSourcesOff.Contains(id, StringComparer.OrdinalIgnoreCase);
        if (On(source)) return source;
        foreach (string id in new[] { "musicbrainz", "vgmdb", "discogs" })
            if (On(id)) return id;
        return "musicbrainz";
    }

    /// <summary>
    /// The songs named by their sound (AcoustID): the first one is fingerprinted with fpcalc, and what comes back
    /// becomes the artist and album the usual tag lookup searches for.
    /// </summary>
    private void Fingerprint(string[] urls)
    {
        if (urls.Length == 0) return;
        string path = Snapshot(new[] { urls[0] }).FirstOrDefault()?.Path ?? "";
        string key = (config.AcoustIdKey ?? "").Trim();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            List<AcoustIdLookup.Match> found = await AcoustIdLookup.IdentifyAsync(path, key, token).ConfigureAwait(false);
            Post(() => Emit(new Dictionary<string, object?>
            {
                ["type"] = "fingerprint_result",
                ["ready"] = AcoustIdLookup.Available && key.Length > 0,
                ["has_key"] = key.Length > 0,
                ["urls"] = urls,
                ["matches"] = found.Select(m => new Dictionary<string, object?>
                {
                    ["title"] = m.Title, ["artist"] = m.Artist, ["album"] = m.Album,
                    ["recording_id"] = m.RecordingId, ["release_group_id"] = m.ReleaseGroupId, ["score"] = Math.Round(m.Score, 3),
                }).ToList(),
            }));
        }, token);
    }

    /// <summary>
    /// The releases the first song is on, found by its sound: fpcalc's fingerprint to AcoustID, then the releases of the
    /// recordings it names on MusicBrainz. The second is why: "acoustid_key" (no key typed), "fpcalc" (the tool is missing),
    /// "acoustid_none" (it knows nothing of the sound); null when there is a list.
    /// </summary>
    private async Task<(List<MusicBrainzLookup.Candidate> List, string? Why)> FingerprintCandidates(List<StoredTrack> songs, CancellationToken token)
    {
        string key = (config.AcoustIdKey ?? "").Trim();
        if (key.Length == 0) return (new(), "acoustid_key");
        if (!AcoustIdLookup.Available) return (new(), "fpcalc");
        AcoustIdLookup.ResetError();
        foreach (StoredTrack song in songs.Take(3))   // (the first that has a sound AcoustID knows)
        {
            List<AcoustIdLookup.Match> matches = await AcoustIdLookup.IdentifyAsync(song.Path, key, token).ConfigureAwait(false);
            List<string> recordings = matches.Where(x => x.RecordingId.Length > 0).OrderByDescending(x => x.Score).Select(x => x.RecordingId).ToList();
            if (recordings.Count == 0) continue;
            List<MusicBrainzLookup.Candidate> list = await MusicBrainzLookup.SearchByRecordings(recordings, songs.Count, token).ConfigureAwait(false);
            if (list.Count > 0) return (list, null);
        }
        return (new(), AcoustIdLookup.LastError.Length > 0 ? "AcoustID: " + AcoustIdLookup.LastError : "acoustid_none");
    }

    /// <summary>A release's details for the picker's side (its songs, label, genres, cover): from the disk when it was seen before.</summary>
    private void MbPeek(string releaseId)
    {
        if (releaseId.Length == 0) return;
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                string? other = SoundtrackLookup.IdFromLink(releaseId);
                MusicBrainzLookup.Release? rel = other != null ? await SoundtrackLookup.Get(other, token).ConfigureAwait(false)
                                                              : await MusicBrainzLookup.Get(MbIdFrom(releaseId), token).ConfigureAwait(false);
                if (rel == null) { Post(() => Emit(new Dictionary<string, object?> { ["type"] = "mb_peek_result", ["release_id"] = releaseId, ["missing"] = true })); return; }
                byte[]? cover = null;
                if (other == null && rel.HasFront) cover = await MusicBrainzLookup.CoverPreview(rel.Id, token).ConfigureAwait(false);
                else if (rel.CoverUrl.Length > 0) cover = await SoundtrackLookup.Cover(rel.CoverUrl, token).ConfigureAwait(false);
                Post(() => Emit(new Dictionary<string, object?>
                {
                    ["type"] = "mb_peek_result", ["release_id"] = releaseId, ["title"] = rel.Title, ["artist"] = rel.Artist, ["date"] = rel.Date, ["original_date"] = rel.OriginalDate,
                    ["label"] = rel.Label, ["country"] = rel.Country, ["kind"] = rel.Type, ["discs"] = rel.DiscCount, ["genres"] = rel.Genres,
                    ["media"] = rel.Media.OrderBy(k => k.Key).Select(k => k.Value.Format + (k.Value.Title.Length > 0 ? " · " + k.Value.Title : "")).ToList(),
                    ["tracks"] = rel.Tracks.Select(t => new Dictionary<string, object?> { ["disc"] = t.Disc, ["number"] = t.Number, ["title"] = t.Title, ["artist"] = t.Artist, ["seconds"] = t.LengthMs / 1000 }).ToList(),
                    ["cover"] = cover != null ? Convert.ToBase64String(cover) : null,
                }));
            }
            catch (OperationCanceledException) { /* closing */ }
            catch (Exception ex)
            {
                CrashLog.Mark("musicbrainz (peek): " + ex.Message);
                Post(() => Emit(new Dictionary<string, object?> { ["type"] = "mb_peek_result", ["release_id"] = releaseId, ["missing"] = true }));
            }
        });
    }

    private void MbSearch(MbGroup g, bool auto)
    {
        List<StoredTrack> songs = Snapshot(g.Urls);
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                List<MusicBrainzLookup.Candidate> found;
                if (g.Method == "fingerprint")
                {
                    (found, string? why) = await FingerprintCandidates(songs, token).ConfigureAwait(false);
                    if (why != null)
                    {
                        Post(() =>
                        {
                            if (mbCurrent != g) return;
                            Emit(new Dictionary<string, object?> { ["type"] = "mb_error", ["group_id"] = g.Id, ["error"] = why });
                            mbSkipped++;
                            MbNext();
                        });
                        return;
                    }
                }
                else found = g.Source == "musicbrainz"
                    ? await MusicBrainzLookup.Search(g.Artist, g.Album, songs.Count, token).ConfigureAwait(false)
                    : await SoundtrackLookup.Search(g.Source, g.Artist, g.Album, config.DiscogsToken ?? "", token).ConfigureAwait(false);
                if (auto && g.Source == "musicbrainz")
                {
                    foreach (MusicBrainzLookup.Candidate c in found.Where(c => c.Score >= 75).Take(3))
                    {
                        MusicBrainzLookup.Release? rel = await MusicBrainzLookup.Get(c.Id, token).ConfigureAwait(false);
                        if (rel == null) continue;
                        (Dictionary<string, MusicBrainzLookup.MbTrack> matches, double sureness) = MusicBrainzLookup.MatchSongs(rel, songs);
                        if (matches.Count == songs.Count && sureness >= 0.8)
                        {
                            Post(() => { if (mbCurrent == g) MbPrepared(g, rel, matches, apply: true); });
                            return;
                        }
                    }
                }
                Post(() =>
                {
                    if (mbCurrent != g) return;
                    g.Candidates = found;
                    if (!auto || mbAsk) MbAskUser(g, unsure: auto);
                    else
                    {
                        mbUnsure++;
                        mbUnsureNames.Add(g.Artist + " – " + g.Album);
                        MbNext();
                    }
                });
            }
            catch (OperationCanceledException) { /* cancelled */ }
            catch (Exception ex)
            {
                CrashLog.Mark("musicbrainz: " + ex.Message);
                Post(() =>
                {
                    if (mbCurrent != g) return;
                    if (!mbQuiet) Emit(new Dictionary<string, object?> { ["type"] = "mb_error", ["group_id"] = g.Id, ["error"] = ex.Message });
                    mbSkipped++;
                    MbNext();
                });
            }
        });
    }

    private void MbAskUser(MbGroup g, bool unsure)
    {
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "mb_candidates", ["group_id"] = g.Id, ["artist"] = g.Artist, ["album"] = g.Album, ["count"] = g.Urls.Count, ["source"] = g.Source, ["method"] = g.Method,
            ["remaining"] = mbQueue.Count, ["unsure"] = unsure,
            ["candidates"] = g.Candidates.Take(12).Select(c => new Dictionary<string, object?>
            {
                ["id"] = c.Id, ["title"] = c.Title, ["artist"] = c.Artist, ["date"] = c.Date, ["country"] = c.Country, ["format"] = c.Format,
                ["tracks"] = c.Tracks, ["label"] = c.Label, ["type"] = c.Type, ["score"] = c.Score,
            }).ToList(),
        });
    }

    private void MbChoose(MbGroup g, string releaseId)
    {
        List<StoredTrack> songs = Snapshot(g.Urls);
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                // "vgmdb:123", "discogs:123" or a link to either come from the other sources
                MusicBrainzLookup.Release? rel = SoundtrackLookup.IdFromLink(releaseId) is string other
                    ? await SoundtrackLookup.Get(other, token).ConfigureAwait(false)
                    : await MusicBrainzLookup.Get(MbIdFrom(releaseId), token).ConfigureAwait(false);
                if (rel == null)
                {
                    Post(() => Emit(new Dictionary<string, object?> { ["type"] = "mb_error", ["group_id"] = g.Id, ["error"] = "release_not_found" }));
                    return;
                }
                (Dictionary<string, MusicBrainzLookup.MbTrack> matches, _) = MusicBrainzLookup.MatchSongs(rel, songs);
                Post(() => { if (mbCurrent == g) MbPrepared(g, rel, matches, apply: false); });
            }
            catch (OperationCanceledException) { /* cancelled */ }
            catch (Exception ex)
            {
                Post(() => Emit(new Dictionary<string, object?> { ["type"] = "mb_error", ["group_id"] = g.Id, ["error"] = ex.Message }));
            }
        });
    }

    /// <summary>The changes for each song of the album; applied now, or shown to the user first.</summary>
    private void MbPrepared(MbGroup g, MusicBrainzLookup.Release rel, Dictionary<string, MusicBrainzLookup.MbTrack> matches, bool apply)
    {
        g.Release = rel;
        g.Changes.Clear();
        MusicBrainzLookup.Options options = MusicBrainzLookup.OptionsFrom(config);
        List<Dictionary<string, object?>> items = new();
        List<string> unmatched = new();
        foreach (string url in g.Urls)
        {
            if (store.Get(url) is not StoredTrack t) continue;
            if (!matches.TryGetValue(url, out MusicBrainzLookup.MbTrack? track))
            {
                unmatched.Add(t.Tag("title").Length > 0 ? t.Tag("title") : Path.GetFileName(url));
                continue;
            }
            Dictionary<string, string> changes = MusicBrainzLookup.Changes(rel, track, t, options);
            g.Changes[url] = changes;
            items.Add(new()
            {
                ["url"] = url,
                ["name"] = t.Tag("title").Length > 0 ? t.Tag("title") : Path.GetFileNameWithoutExtension(url),
                ["number"] = track.Number,
                ["changes"] = changes.Where(kv => !kv.Key.StartsWith("mb_", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value),
                ["old"] = changes.Keys.Where(k => !k.StartsWith("mb_", StringComparison.Ordinal)).ToDictionary(k => k, k => t.Tag(k)),
            });
        }
        g.WantsCover = config.MbCover && (rel.HasFront || rel.CoverUrl.Length > 0);
        if (apply)
        {
            MbApply(g);
            return;
        }
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "mb_preview", ["group_id"] = g.Id, ["remaining"] = mbQueue.Count,
            ["release"] = new Dictionary<string, object?>
            {
                ["id"] = rel.Id, ["title"] = rel.Title, ["artist"] = rel.Artist, ["date"] = rel.OriginalDate.Length > 0 && config.MbOriginalYear ? rel.OriginalDate : rel.Date,
                ["type"] = rel.Type, ["label"] = rel.Label, ["tracks"] = rel.Tracks.Count, ["discs"] = rel.DiscCount, ["genres"] = rel.Genres,
            },
            ["total"] = g.Urls.Count, ["matched"] = items.Count, ["unmatched"] = unmatched, ["cover"] = g.WantsCover, ["items"] = items,
        });
    }

    /// <summary>Writes the album's changes (and its cover) as a tag job (with a backup, so it can be undone), then the next album.</summary>
    private void MbApply(MbGroup g)
    {
        if (g.Release is not MusicBrainzLookup.Release rel) { MbNext(); return; }
        if (FilesBusy)
        {
            // another job is writing: try again in a moment
            _ = Task.Delay(1000).ContinueWith(_ => Post(() => { if (mbCurrent == g) MbApply(g); }));
            return;
        }
        bool wantsCover = g.WantsCover;
        bool replace = config.MbCoverReplace;
        List<string> urls = g.Changes.Keys.ToList();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            byte[]? cover = null;
            HashSet<string> needCover = new(StringComparer.OrdinalIgnoreCase);
            if (wantsCover)
            {
                foreach (string url in urls)
                {
                    try { if (replace || TagIO.ReadPicture(url) == null) needCover.Add(url); }
                    catch { /* unreadable: no cover */ }
                }
                if (needCover.Count > 0)
                    cover = rel.CoverUrl.Length > 0 ? await SoundtrackLookup.Cover(rel.CoverUrl, token).ConfigureAwait(false)
                                                     : await MusicBrainzLookup.Cover(rel.Id, token).ConfigureAwait(false);
            }
            Post(() =>
            {
                if (mbCurrent != g) return;
                TagJob job = NewJob("musicbrainz", true);
                foreach (string url in urls)
                {
                    Dictionary<string, string> changes = g.Changes[url];
                    byte[]? own = cover != null && needCover.Contains(url) ? cover : null;
                    if (changes.Count > 0 || own != null) job.Items.Add((url, changes, own));
                }
                if (job.Items.Count == 0)
                {
                    mbApplied++;   // already right
                    MbNext();
                    return;
                }
                job.Then = () =>
                {
                    mbApplied++;
                    pages = null;
                    EmitEvent("library_changed");
                    // MusicBrainz writes names as credited (often in their own script): the chosen forms go back on
                    string? ignored = null;
                    if (!NameOptionsNow().Active || !StartClean(urls, tidy: false, remove: false, names: true, quiet: true, then: MbNext, ref ignored))
                        MbNext();
                };
                string? error = null;
                if (!StartJob(job, ref error))
                {
                    mbSkipped++;
                    MbNext();
                }
            });
        });
    }

    // ================================================================ the new-music folder

    private FileSystemWatcher? inboxWatcher;
    private DateTime inboxChanged = DateTime.MinValue;
    private bool inboxRunning;
    private HashSet<string>? inboxSeen;

    private static string InboxSeenFile => Path.Combine(MusicStore.Dir, "new-music-done.txt");

    /// <summary>Watches the new-music folder (when chosen) and looks at it once now.</summary>
    private readonly List<FileSystemWatcher> inboxWatchers = new();

    private void SetupInbox()
    {
        foreach (FileSystemWatcher old in inboxWatchers)
        {
            try { old.Dispose(); } catch { /* ignore */ }
        }
        inboxWatchers.Clear();
        try { inboxWatcher?.Dispose(); } catch { /* ignore */ }
        inboxWatcher = null;
        List<(string Folder, string Category)> folders = InboxFolders();
        if (folders.Count == 0) return;
        Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = Pending().Count });
        inboxChanged = DateTime.UtcNow;   // a look a few seconds after the app opens
        if (!config.InboxWatch) return;
        foreach ((string folder, _) in folders) WatchInbox(folder);
    }

    private void WatchInbox(string folder)
    {
        try
        {
            FileSystemWatcher w = new(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            void Touch(object? _, EventArgs __) => Post(() => inboxChanged = DateTime.UtcNow);
            w.Created += Touch;
            w.Changed += Touch;
            w.Renamed += Touch;
            w.Error += Touch;
            w.EnableRaisingEvents = true;
            inboxWatchers.Add(w);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("pasta de músicas novas: " + ex.Message);
        }
    }

    /// <summary>Every second: once the folder has been quiet for a while (downloads finished), its new songs are taken in.</summary>
    private void InboxTick()
    {
        if (inboxChanged == DateTime.MinValue || inboxRunning || scanning || FilesBusy || MbRunning) return;
        if (DateTime.UtcNow - inboxChanged < TimeSpan.FromSeconds(10)) return;
        inboxChanged = DateTime.MinValue;
        InboxRun(announce: false);
    }

    private static string SeenKey(FileInfo f) => f.FullName + "|" + f.Length.ToString(CultureInfo.InvariantCulture) + "|" + f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);

    private void InboxRun(bool announce)
    {
        List<(string Folder, string Category)> folders = InboxFolders();
        if (folders.Count == 0) return;
        inboxRunning = true;
        HashSet<string> seen = new(EnsureSeen(), StringComparer.OrdinalIgnoreCase);
        HashSet<string> known = new(store.Tracks.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
        known.UnionWith(PendingPaths());   // waiting in the review
        known.UnionWith(reviewInFlight);   // being added from the review
        _ = Task.Run(() =>
        {
            List<StoredTrack> fresh = new();
            bool waiting = false;
            try
            {
                EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
                foreach (FileInfo file in folders.SelectMany(f => new DirectoryInfo(f.Folder).EnumerateFiles("*", options)))
                {
                    if (!TagIO.IsAudio(file.Name) || file.Name.StartsWith("._", StringComparison.Ordinal)) continue;
                    if (file.FullName.Contains(Path.DirectorySeparatorChar + RefusedFolderName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    if (known.Contains(file.FullName) || seen.Contains(SeenKey(file))) continue;
                    if (DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromSeconds(15)) { waiting = true; continue; }
                    try
                    {
                        using (new FileStream(file.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                    }
                    catch (IOException)
                    {
                        waiting = true;   // still being written
                        continue;
                    }
                    try { fresh.Add(TagIO.Read(file.FullName)); }
                    catch (Exception ex) { CrashLog.Mark("pasta de músicas novas (" + file.FullName + "): " + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Mark("pasta de músicas novas: " + ex.Message);
            }
            Post(() => InboxGot(fresh, waiting, announce));
        });
    }

    /// <summary>The new songs join the library, then go through the chosen steps: cleaned, looked up, put in place.</summary>
    private DateTime inboxReviewUntil = DateTime.MinValue;

    private void InboxGot(List<StoredTrack> fresh, bool waiting, bool announce)
    {
        fresh = fresh.Where(t => !store.Contains(t.Path)).ToList();
        if (waiting) inboxChanged = DateTime.UtcNow;   // something is still downloading: another look later
        if (fresh.Count == 0)
        {
            inboxRunning = false;
            if (announce) Notice(waiting ? "local.inbox_waiting" : "local.inbox_empty");
            return;
        }
        // music dropped on the window with "review it first" goes to the review whatever the folder's setting
        bool reviewThis = config.InboxReview || DateTime.UtcNow < inboxReviewUntil;
        inboxReviewUntil = DateTime.MinValue;
        if (reviewThis)
        {
            // waits for the user in the review (Library › Review new music)
            ReviewAdd(fresh);
            inboxRunning = false;
            return;
        }
        foreach (StoredTrack t in fresh) store.Add(t);
        pages = null;
        Notice("local.inbox_found", fresh.Count);
        CrashLog.Mark($"pasta de músicas novas: {fresh.Count} músicas");
        NewMusicPipeline(fresh.Select(t => t.Path).ToList(), config.InboxMusicBrainz, () => inboxRunning = false);
    }

    private HashSet<string> EnsureSeen()
    {
        if (inboxSeen != null) return inboxSeen;
        inboxSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { if (File.Exists(InboxSeenFile)) inboxSeen.UnionWith(File.ReadAllLines(InboxSeenFile).Where(l => l.Length > 0)); }
        catch { /* start over */ }
        return inboxSeen;
    }

    /// <summary>New music already in the library goes through the chosen steps: cleaned, looked up, given lyrics, put in place.</summary>
    private void NewMusicPipeline(List<string> originals, bool lookUp, Action? done, bool? organizeAsked = null)
    {
        List<string> urls = originals.ToList();
        // (the review's own choice, when given: "move into place as they're added")
        bool organize = (organizeAsked ?? config.InboxOrganize) && CategoryIds.Any(c => RootFor(c).Length > 0);
        bool copyFirst = organize && !config.OrganizeMove;
        string? ignored = null;

        void Remap(List<(string From, string To)> moves)
        {
            Dictionary<string, string> map = moves.ToDictionary(mv => mv.From, mv => mv.To, StringComparer.OrdinalIgnoreCase);
            urls = urls.Select(u => map.TryGetValue(u, out string? to) ? to : u).ToList();
        }
        void Finish()
        {
            // what was taken in is not taken in again (the originals that stay, in copy mode, are remembered as they are now)
            foreach (string path in originals)
            {
                try
                {
                    FileInfo f = new(path);
                    if (f.Exists) EnsureSeen().Add(SeenKey(f));
                }
                catch { /* ignore */ }
            }
            try
            {
                Directory.CreateDirectory(MusicStore.Dir);
                File.WriteAllLines(InboxSeenFile, EnsureSeen().Where(k => k.Contains('|') && File.Exists(k[..k.IndexOf('|')])));
            }
            catch { /* ignore */ }
            done?.Invoke();
            store.Save();
            lastSave = DateTime.UtcNow;
            pages = null;
            EmitEvent("library_changed");
            Notice("local.inbox_done", urls.Count);
        }
        void Place()
        {
            CrashLog.Mark("músicas novas: " + urls.Count + " arquivo(s), pôr no lugar: " + (organize ? "sim" : "não") + (copyFirst ? " (cópia)" : ""));
            if (!organize) { Booklet(); return; }
            // in copy mode the copies are already in the library's folder: this only renames them if the lookup changed their tags
            if (!StartOrganize(urls, dryRun: false, quiet: true, forceMove: copyFirst, then: moves => { Remap(moves); Booklet(); }, ref ignored))
            {
                CrashLog.Mark("músicas novas: não postas no lugar agora (" + ignored + ")");
                Booklet();
            }
        }
        void Booklet()
        {
            // (in their final folder: the booklet goes beside the songs)
            if (!config.InboxBooklets) { Finish(); return; }
            FindBooklets(urls.ToList(), quiet: true, then: Finish);
        }
        void Lyrics()
        {
            if (!config.InboxLyrics) { Place(); return; }
            if (!StartLyrics(urls, SaveMode(null), replace: false, quiet: true, then: Place, ref ignored)) Place();
        }
        void LookUp()
        {
            if (!lookUp) { Lyrics(); return; }
            if (!StartMusicBrainz(urls, auto: true, askWhenUnsure: false, quiet: true, then: Lyrics, ref ignored)) Lyrics();
        }
        void Clean()
        {
            if (config.CleanAuto == "off") { LookUp(); return; }
            if (!StartClean(urls, tidy: true, remove: true, names: true, quiet: true, then: LookUp, ref ignored)) LookUp();
        }

        if (copyFirst)
        {
            // copy mode: the originals stay untouched (still shared by the download app); the copies are cleaned and looked up
            if (!StartOrganize(urls, dryRun: false, quiet: true, forceMove: false, then: moves => { Remap(moves); Clean(); }, ref ignored)) Clean();
        }
        else Clean();
    }
}
