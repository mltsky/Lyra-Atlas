namespace HtpcPlayer.Core.Local;

// The library's three categories: modern (everything by default), classical and soundtracks. A song's category is its
// CATEGORY tag when it has one, else the category of the music folder (or new-music folder) it is in. Each category has
// its own organized root folder, naming pattern, new music folder and (classical) unwanted-tags list.
public sealed partial class LocalBridge
{
    public static readonly string[] CategoryIds = { "modern", "classical", "soundtracks" };

    /// <summary>"Classical", "soundtrack", "OST" → the category's id; anything else → null.</summary>
    public static string? NormalizeCategory(string? text)
    {
        string t = (text ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "modern" or "moderna" or "moderno" or "pop" => "modern",
            "classical" or "classic" or "clássica" or "clasica" or "clásica" or "classica" => "classical",
            "soundtracks" or "soundtrack" or "ost" or "trilhas sonoras" or "trilha sonora" or "bandas sonoras" or "banda sonora" or "game" or "games" => "soundtracks",
            _ => null,
        };
    }

    private static bool IsUnder(string path, string folder)
    {
        string f = folder.TrimEnd('\\', '/');
        return f.Length > 0 && path.Length > f.Length && path.StartsWith(f, StringComparison.OrdinalIgnoreCase) && (path[f.Length] == '\\' || path[f.Length] == '/');
    }

    /// <summary>The category of a place: the deepest music folder or new-music folder with a category holding it.</summary>
    private string CategoryOfPath(string path)
    {
        string best = "", category = "modern";
        foreach ((string folder, string cat) in (config.FolderCategories ?? new()).Concat(config.CategoryInbox?.Select(kv => new KeyValuePair<string, string>(kv.Value, kv.Key)) ?? Enumerable.Empty<KeyValuePair<string, string>>()))
        {
            if (string.IsNullOrWhiteSpace(folder) || NormalizeCategory(cat) is not string c) continue;
            if (IsUnder(path, folder) && folder.Length > best.Length) { best = folder; category = c; }
        }
        // the organized root folders count too, the deepest place deciding ("modern" is never a root's say)
        foreach ((string cat, string root) in config.CategoryRoots ?? new())
            if (!string.IsNullOrWhiteSpace(root) && IsUnder(path, root) && root.Length > best.Length && NormalizeCategory(cat) is string c and not "modern") { best = root; category = c; }
        return category;
    }

    /// <summary>
    /// A song's category: its CATEGORY tag, else its folder's, else (when those settings are on) what it looks like: a
    /// soundtrack (release type, genre, album name or soundtrack tags), or classical music (genre or a work).
    /// </summary>
    private string CategoryOf(StoredTrack t) => CategoryFrom(t.Path, t.Tag);

    /// <summary>A song's category from its place and its tags: its CATEGORY tag, else its folder's category, else (in a
    /// "modern" folder) a guess from its tags when the automatic soundtracks / classical options are on.</summary>
    private string CategoryFrom(string path, Func<string, string> tag)
    {
        if (NormalizeCategory(tag("category")) is string tagged) return tagged;
        string byPlace = CategoryOfPath(path);
        if (byPlace != "modern") return byPlace;
        if (config.AutoSoundtracks && SoundtrackInfoLookup.LooksLikeSoundtrack(tag("release_type"), tag("genre"), tag("album"),
                tag("st_title").Length + tag("st_type").Length + tag("franchise").Length > 0))
            return "soundtracks";
        if (config.AutoClassical && (tag("work").Length > 0 || System.Text.RegularExpressions.Regex.IsMatch(tag("genre"), @"\bclassical\b|\bbaroque\b|\bopera\b|clássica|clásica", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            return "classical";
        return "modern";
    }

    /// <summary>Where organized music of a category goes: its chosen root, else its first music folder (modern: the usual root).</summary>
    private string RootFor(string category)
    {
        if (category == "modern") return OrganizeRoot();
        if (config.CategoryRoots != null && config.CategoryRoots.TryGetValue(category, out string? root) && !string.IsNullOrWhiteSpace(root)) return root.Trim();
        // its first music folder; songs found by themselves (no folder of their own) go under the usual root
        return (config.FolderCategories ?? new()).Where(kv => NormalizeCategory(kv.Value) == category && Directory.Exists(kv.Key)).Select(kv => kv.Key).FirstOrDefault() ?? OrganizeRoot();
    }

    /// <summary>The default naming patterns of the categories.</summary>
    public static string DefaultPattern(string category) => category switch
    {
        "classical" => @"$if2(%composer%,%albumartist%)\[%work%\]%album%\$num(%track%,1). %title%",
        // the kind (Games, Movies, TV Shows, Anime) › the game, film or show (else the franchise, else the artist) › the album
        "soundtracks" => @"$if2(%soundtrackkind%,Other)\$if2(%soundtracktitle%,$if2(%franchise%,%albumartist%))\%album%\$num(%track%,2). %title%",
        _ => TagTools.Patterns[0],
    };

    private string PatternFor(string category)
    {
        if (category == "modern") return string.IsNullOrWhiteSpace(config.OrganizePattern) ? TagTools.Patterns[0] : config.OrganizePattern.Trim();
        if (config.CategoryPatterns != null && config.CategoryPatterns.TryGetValue(category, out string? p) && !string.IsNullOrWhiteSpace(p)) return p.Trim();
        return DefaultPattern(category);
    }

    /// <summary>The unwanted fields for a category: classical has its own list (by default the modern one without the fields it uses).</summary>
    private List<string> UnwantedFor(string category)
    {
        if (category != "classical") return UnwantedFields();
        IEnumerable<string> list = config.UnwantedTagsClassical
                                   ?? UnwantedFields().Where(f => !TagTools.ClassicalKeep.Contains(f, StringComparer.OrdinalIgnoreCase));
        return list.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim().ToUpperInvariant()).Distinct().ToList();
    }

    /// <summary>Every new-music folder with its category (modern's is the usual one).</summary>
    private List<(string Folder, string Category)> InboxFolders()
    {
        List<(string, string)> list = new();
        if (!string.IsNullOrWhiteSpace(config.InboxFolder)) list.Add((config.InboxFolder.Trim(), "modern"));
        foreach ((string cat, string folder) in config.CategoryInbox ?? new())
            if (!string.IsNullOrWhiteSpace(folder) && NormalizeCategory(cat) is string c && c != "modern") list.Add((folder.Trim(), c));
        return list.Where(x => Directory.Exists(x.Item1)).Distinct().ToList();
    }

    // ================================================================ composers' years (for the classical library)

    private Dictionary<string, string>? composerYears;   // name → "born|died" (0 = not known)
    private readonly Queue<string> composerAsk = new();
    private bool composerAsking;

    private static string ComposersFile => Path.Combine(MusicStore.Dir, "composers.json");

    private Dictionary<string, string> ComposerYears()
    {
        if (composerYears != null) return composerYears;
        composerYears = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(ComposersFile) && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ComposersFile)) is { } saved)
                foreach ((string k, string v) in saved) composerYears[k] = v;
        }
        catch { /* start over */ }
        return composerYears;
    }

    private void EmitComposerYears(IEnumerable<string> names)
    {
        List<Dictionary<string, object?>> items = new();
        foreach (string name in names)
        {
            if (!ComposerYears().TryGetValue(name, out string? v)) continue;
            string[] p = v.Split('|');
            items.Add(new() { ["name"] = name, ["born"] = p.Length > 0 && int.TryParse(p[0], out int b) ? b : 0, ["died"] = p.Length > 1 && int.TryParse(p[1], out int d) ? d : 0 });
        }
        if (items.Count > 0) Emit(new Dictionary<string, object?> { ["type"] = "composer_info", ["items"] = items });
    }

    /// <summary>Known years go back at once; the others are looked up on MusicBrainz, one a second, and sent as they come.</summary>
    private void AskComposers(IEnumerable<string> names)
    {
        List<string> list = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        EmitComposerYears(list);
        foreach (string name in list.Where(n => !ComposerYears().ContainsKey(n) && !composerAsk.Contains(n))) composerAsk.Enqueue(name);
        AskNextComposer();
    }

    private void AskNextComposer()
    {
        if (composerAsking || composerAsk.Count == 0) return;
        composerAsking = true;
        string name = composerAsk.Dequeue();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            (int Born, int Died)? years = null;
            try { years = await MusicBrainzLookup.LifeSpan(name, token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("compositor (" + name + "): " + ex.Message); }
            catch (OperationCanceledException) { return; }
            Post(() =>
            {
                composerAsking = false;
                if (years is { } y)
                {
                    ComposerYears()[name] = y.Born + "|" + y.Died;
                    try
                    {
                        Directory.CreateDirectory(MusicStore.Dir);
                        File.WriteAllText(ComposersFile, System.Text.Json.JsonSerializer.Serialize(ComposerYears()));
                    }
                    catch { /* ignore */ }
                    EmitComposerYears(new[] { name });
                }
                AskNextComposer();
            });
        });
    }

    // ================================================================ works' details (for the classical library)

    private Dictionary<string, WorkInfoLookup.WorkInfo>? workInfo;   // "composer\u0001work" → what was found
    private readonly Queue<(string Composer, string Work)> workAsk = new();
    private bool workAsking;

    private static string WorksFile => Path.Combine(MusicStore.Dir, "works.json");
    private static string WorkKey(string composer, string work) => composer.Trim().ToLowerInvariant() + "\u0001" + work.Trim().ToLowerInvariant();

    private Dictionary<string, WorkInfoLookup.WorkInfo> WorkInfos()
    {
        if (workInfo != null) return workInfo;
        workInfo = new(StringComparer.Ordinal);
        try
        {
            if (File.Exists(WorksFile) && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, WorkInfoLookup.WorkInfo>>(File.ReadAllText(WorksFile)) is { } saved)
                foreach ((string k, WorkInfoLookup.WorkInfo v) in saved) workInfo[k] = v;
        }
        catch { /* start over */ }
        return workInfo;
    }

    private void SaveWorkInfos()
    {
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(WorksFile, System.Text.Json.JsonSerializer.Serialize(WorkInfos()));
        }
        catch { /* ignore */ }
    }

    private void EmitWorkInfo(IEnumerable<(string Composer, string Work)> works)
    {
        List<Dictionary<string, object?>> items = new();
        foreach ((string composer, string work) in works)
        {
            if (!WorkInfos().TryGetValue(WorkKey(composer, work), out WorkInfoLookup.WorkInfo? w)) continue;
            items.Add(new()
            {
                ["composer"] = composer, ["work"] = work, ["composed"] = w.Composed, ["catalog"] = w.Catalog, ["key"] = w.Key,
                ["description"] = w.Description, ["source"] = w.Source, ["premiere"] = w.Premiere,
            });
        }
        if (items.Count > 0) Emit(new Dictionary<string, object?> { ["type"] = "work_info", ["items"] = items });
    }

    /// <summary>Known works go back at once; the others are looked up (MusicBrainz, Wikidata, Wikipedia), one after another.</summary>
    private void AskWorks(System.Text.Json.JsonElement m)
    {
        List<(string, string)> list = m.Arr("works").Select(w => (w.Str("composer") ?? "", w.Str("work") ?? ""))
            .Where(w => w.Item2.Length > 0).Distinct().ToList();
        EmitWorkInfo(list);
        if (!config.WorkInfo) return;
        foreach ((string composer, string work) in list)
            if (!WorkInfos().ContainsKey(WorkKey(composer, work)) && !workAsk.Contains((composer, work))) workAsk.Enqueue((composer, work));
        AskNextWork();
    }

    /// <summary>The user's own details for a work (from the work's options): kept, and never looked up again.</summary>
    private void SetWork(System.Text.Json.JsonElement m)
    {
        string composer = m.Str("composer") ?? "", work = m.Str("work") ?? "";
        if (work.Length == 0) return;
        WorkInfos().TryGetValue(WorkKey(composer, work), out WorkInfoLookup.WorkInfo? old);
        WorkInfoLookup.WorkInfo now = new(m.Str("composed") ?? old?.Composed ?? "", m.Str("catalog") ?? old?.Catalog ?? "", m.Str("key") ?? old?.Key ?? "",
            m.Str("description") ?? old?.Description ?? "", old?.Source ?? "", old?.Premiere ?? "");
        WorkInfos()[WorkKey(composer, work)] = now;
        SaveWorkInfos();
        EmitWorkInfo(new[] { (composer, work) });
    }

    /// <summary>A composer's years set by hand (from the composer's options).</summary>
    private void SetComposer(System.Text.Json.JsonElement m)
    {
        string name = m.Str("name") ?? "";
        if (name.Length == 0) return;
        ComposerYears()[name] = (int)m.Num("born") + "|" + (int)m.Num("died");
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(ComposersFile, System.Text.Json.JsonSerializer.Serialize(ComposerYears()));
        }
        catch { /* ignore */ }
        EmitComposerYears(new[] { name });
    }

    private void AskNextWork()
    {
        if (workAsking || workAsk.Count == 0) return;
        workAsking = true;
        (string composer, string work) = workAsk.Dequeue();
        CancellationToken token = mbCancel.Token;
        string language = config.Language is { Length: > 0 } l && l != "auto" ? l : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        _ = Task.Run(async () =>
        {
            WorkInfoLookup.WorkInfo? found = null;
            try { found = await WorkInfoLookup.Find(composer, work, language, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { Post(() => workAsking = false); return; }
            catch (Exception ex) { CrashLog.Mark("obra (" + work + "): " + ex.Message); }
            Post(() =>
            {
                workAsking = false;
                if (found != null)
                {
                    WorkInfos()[WorkKey(composer, work)] = found;
                    SaveWorkInfos();
                    EmitWorkInfo(new[] { (composer, work) });
                }
                AskNextWork();
            });
        });
    }

    // ================================================================ soundtracks: what each one is for, and its franchise

    private Dictionary<string, SoundtrackInfoLookup.TitleInfo>? soundtrackInfo;   // album (lowercase) → what was found ("" kind: nothing)
    private Dictionary<string, SoundtrackInfoLookup.FranchiseInfo>? franchiseInfo;
    private readonly Queue<(string Album, string Query, string Hint)> soundtrackAsk = new();
    private readonly Queue<(string Name, string Art)> franchiseAsk = new();
    private bool soundtrackAsking;

    private static string SoundtracksFile => Path.Combine(MusicStore.Dir, "soundtracks.json");
    private static string FranchisesFile => Path.Combine(MusicStore.Dir, "franchises.json");
    public static string SoundtrackArtDir => Path.Combine(MusicStore.Dir, "soundtrack_art");

    private static Dictionary<string, T> LoadCache<T>(string file)
    {
        Dictionary<string, T> cache = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(file) && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, T>>(File.ReadAllText(file)) is { } saved)
                foreach ((string k, T v) in saved) cache[k] = v;
        }
        catch { /* start over */ }
        return cache;
    }

    private static void SaveCache<T>(string file, Dictionary<string, T> cache)
    {
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(cache));
        }
        catch { /* ignore */ }
    }

    private Dictionary<string, SoundtrackInfoLookup.TitleInfo> SoundtrackInfos() => soundtrackInfo ??= LoadCache<SoundtrackInfoLookup.TitleInfo>(SoundtracksFile);
    private Dictionary<string, SoundtrackInfoLookup.FranchiseInfo> FranchiseInfos() => franchiseInfo ??= LoadCache<SoundtrackInfoLookup.FranchiseInfo>(FranchisesFile);

    /// <summary>The Videos' settings (Media Center's keys: TMDB, TheTVDB, Fanart.tv, OMDb), read when a key isn't in these settings.</summary>
    private static HtpcVideo.VideoSettings? VideoSettingsNow()
    {
        try
        {
            string file = Path.Combine(AppConfig.DataDir, "Videos", "settings.json");
            if (File.Exists(file)) return System.Text.Json.JsonSerializer.Deserialize<HtpcVideo.VideoSettings>(File.ReadAllText(file), HtpcVideo.VideoLibrary.Json);
        }
        catch { /* none */ }
        return null;
    }

    /// <summary>The keys, choices and source order of the soundtrack lookups (also used by the app's picture gallery).</summary>
    public static SoundtrackInfoLookup.Options SoundtrackOptionsFor(AppConfig config)
    {
        HtpcVideo.VideoSettings? video = null;
        string Key(string? mine, Func<HtpcVideo.VideoSettings, string> theirs)
        {
            if (!string.IsNullOrWhiteSpace(mine)) return mine.Trim();
            video ??= VideoSettingsNow() ?? new HtpcVideo.VideoSettings();
            return (theirs(video) ?? "").Trim();
        }
        string T(string? v) => (v ?? "").Trim();
        return new SoundtrackInfoLookup.Options
        {
            IgdbId = T(config.IgdbClientId), IgdbSecret = T(config.IgdbClientSecret), SteamGridDb = T(config.SteamGridDbKey), Rawg = T(config.RawgKey),
            SsDevId = T(config.ScreenScraperDevId), SsDevPassword = T(config.ScreenScraperDevPassword), SsUser = T(config.ScreenScraperUser), SsPassword = T(config.ScreenScraperPassword),
            Tmdb = Key(config.TmdbKey, v => v.TmdbKey), Tvdb = Key(config.TvdbKey, v => v.TvdbKey), TvdbPin = Key(config.TvdbPin, v => v.TvdbPin),
            Fanart = Key(config.FanartKey, v => v.FanartKey), Omdb = Key(config.OmdbKey, v => v.OmdbKey),
            Covers = config.SoundtrackCovers, Descriptions = config.SoundtrackDescriptions,
            ArtDir = SoundtrackArtDir, DataDir = MusicStore.Dir,
            Order = SoundtrackInfoLookup.SourceGroups.ToDictionary(g => g, g => SoundtrackInfoLookup.Ordered(g, config.SoundtrackSourceOrder, config.SoundtrackSourcesOff)),
        };
    }

    private SoundtrackInfoLookup.Options SoundtrackOptions() => SoundtrackOptionsFor(config);

    /// <summary>Where the details are kept: the album's folder (soundtrack.json, by default), only the app, or the songs' tags.</summary>
    private bool InFolders => (config.SoundtrackStore ?? "folder") == "folder";

    private readonly Dictionary<string, string> albumFolders = new(StringComparer.OrdinalIgnoreCase);              // album → its folder
    private readonly Dictionary<string, HashSet<string>> franchiseAlbums = new(StringComparer.OrdinalIgnoreCase);   // franchise → its albums

    private void EmitSoundtrackInfo(IEnumerable<string> albums)
    {
        List<Dictionary<string, object?>> items = new();
        foreach (string album in albums.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!SoundtrackInfos().TryGetValue(album.Trim().ToLowerInvariant(), out SoundtrackInfoLookup.TitleInfo? t) || t.Kind.Length == 0 && t.Title.Length == 0) continue;
            items.Add(new()
            {
                ["album"] = album, ["title"] = t.Title, ["kind"] = t.Kind, ["year"] = t.Year, ["franchise"] = t.Franchise,
                ["description"] = t.Description, ["cover"] = File.Exists(t.Cover) ? t.Cover : "", ["source"] = t.Source, ["studio"] = t.Studio,
                ["background"] = File.Exists(t.Background) ? t.Background : "", ["edited"] = t.Edited, ["no_franchise"] = t.NoFranchise,
            });
        }
        if (items.Count > 0) Emit(new Dictionary<string, object?> { ["type"] = "soundtrack_info", ["items"] = items });
    }

    private void EmitFranchiseInfo(IEnumerable<string> names)
    {
        List<Dictionary<string, object?>> items = new();
        foreach (string name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!FranchiseInfos().TryGetValue(name.Trim(), out SoundtrackInfoLookup.FranchiseInfo? f)) continue;
            items.Add(new()
            {
                ["name"] = name, ["description"] = f.Description, ["year"] = f.Year, ["cover"] = File.Exists(f.Cover) ? f.Cover : "", ["source"] = f.Source,
                ["background"] = File.Exists(f.Background) ? f.Background : "",
            });
        }
        if (items.Count > 0) Emit(new Dictionary<string, object?> { ["type"] = "franchise_info", ["items"] = items });
    }

    /// <summary>Writes an album's soundtrack.json (with its franchise), when the details are kept in the folders.</summary>
    private readonly HashSet<string> keepStandalone = new(StringComparer.OrdinalIgnoreCase);   // looked up again: still not part of a franchise

    private void WriteAlbumFile(string album)
    {
        if (!InFolders || !albumFolders.TryGetValue(album, out string? folder)) return;
        if (!SoundtrackInfos().TryGetValue(album.ToLowerInvariant(), out SoundtrackInfoLookup.TitleInfo? t) || (t.Title.Length == 0 && t.Kind.Length == 0)) return;
        FranchiseInfos().TryGetValue(t.Franchise, out SoundtrackInfoLookup.FranchiseInfo? f);
        SoundtrackFile.Write(folder, album, t, f);
    }

    private void Remember(string album, string folder, string franchise)
    {
        if (album.Length == 0) return;
        if (folder.Length > 0) albumFolders[album] = folder;
        if (franchise.Length == 0) return;
        if (!franchiseAlbums.TryGetValue(franchise, out HashSet<string>? set)) franchiseAlbums[franchise] = set = new(StringComparer.OrdinalIgnoreCase);
        set.Add(album);
    }

    /// <summary>
    /// The library asks about its soundtrack albums. An album whose folder has a soundtrack.json is read from it; what was
    /// found before goes back at once; the others (when the lookup is on) are looked up one after another. "query" searches
    /// with other words; "force" looks up again.
    /// </summary>
    private void AskSoundtracks(System.Text.Json.JsonElement m)
    {
        List<string> albums = new();
        HashSet<string> franchises = new(m.Arr("franchises").Select(f => f.GetString() ?? "").Where(f => f.Length > 0), StringComparer.OrdinalIgnoreCase);
        bool changed = false;
        bool offline = m.Bool("offline");   // only what is kept (the folders' files, the cache): nothing looked up online
        foreach (System.Text.Json.JsonElement a in m.Arr("albums"))
        {
            string album = (a.Str("album") ?? "").Trim();
            if (album.Length == 0) continue;
            albums.Add(album);
            string key = album.ToLowerInvariant();
            string folder = a.Str("folder") ?? "";
            bool force = a.Bool("force");
            if (force)
            {
                // looked up again: "Not part of a franchise" stays
                if (SoundtrackInfos().TryGetValue(key, out var before) && before.NoFranchise) keepStandalone.Add(key);
                SoundtrackInfos().Remove(key);
            }

            // the folder's own file first (also another computer's, or one written by hand)
            if (!force && InFolders && SoundtrackFile.Read(folder) is { } fromFile)
            {
                SoundtrackInfos()[key] = fromFile.Title;
                if (fromFile.Franchise is { } fr && fr.Name.Length > 0)
                {
                    if (!FranchiseInfos().ContainsKey(fr.Name) || fr.Description.Length > 0 || fr.Cover.Length > 0) FranchiseInfos()[fr.Name] = fr;
                    franchises.Add(fr.Name);
                }
                Remember(album, folder, fromFile.Title.Franchise);
                changed = true;
                continue;
            }
            Remember(album, folder, SoundtrackInfos().TryGetValue(key, out var known) ? known.Franchise : "");
            if (known != null && known.Franchise.Length > 0) franchises.Add(known.Franchise);
            // found before, but its folder has no file yet: write it
            if (known != null && InFolders && folder.Length > 0 && !SoundtrackFile.Exists(folder)) WriteAlbumFile(album);
            if ((!config.SoundtrackLookup || offline) && !force) continue;
            if (known != null || soundtrackAsk.Any(q => q.Album.Equals(album, StringComparison.OrdinalIgnoreCase))) continue;
            string query = a.Str("query") is { Length: > 0 } own ? own : (a.Str("title") is { Length: > 0 } title ? title : SoundtrackInfoLookup.TitleFromAlbum(album));
            soundtrackAsk.Enqueue((album, query, SoundtrackInfoLookup.HintOf(a.Str("type") ?? "", a.Str("genre") ?? "", album)));
        }
        if (changed) SaveCache(SoundtracksFile, SoundtrackInfos());
        EmitSoundtrackInfo(albums);
        EmitFranchiseInfo(franchises);
        if (config.SoundtrackLookup && !offline)
            foreach (string f in franchises)
                if (!FranchiseInfos().ContainsKey(f) && !franchiseAsk.Any(q => q.Name.Equals(f, StringComparison.OrdinalIgnoreCase))) franchiseAsk.Enqueue((f, ""));
        AskNextSoundtrack();
    }

    /// <summary>A detail changed by hand (title, kind, year, studio, franchise, description): kept, and written to the folders.</summary>
    private void SetSoundtrack(System.Text.Json.JsonElement m)
    {
        string field = m.Str("field") ?? "", value = (m.Str("value") ?? "").Trim();
        List<string> albums = new();
        foreach (System.Text.Json.JsonElement a in m.Arr("albums"))
        {
            string album = (a.Str("album") ?? "").Trim();
            if (album.Length == 0) continue;
            albums.Add(album);
            string key = album.ToLowerInvariant();
            SoundtrackInfos().TryGetValue(key, out SoundtrackInfoLookup.TitleInfo? t);
            t ??= new SoundtrackInfoLookup.TitleInfo(SoundtrackInfoLookup.TitleFromAlbum(album), "", "", "", "", "", "", "");
            if (t.Title.Length == 0) t = t with { Title = SoundtrackInfoLookup.TitleFromAlbum(album) };
            t = field switch
            {
                "title" => t with { Title = value },
                "kind" => t with { Kind = value },
                "year" => t with { Year = value },
                "studio" => t with { Studio = value },
                "franchise" => t with { Franchise = value, NoFranchise = t.NoFranchise && value.Length == 0 },
                "description" => t with { Description = value },
                "no_franchise" => t with { NoFranchise = value.Length > 0, Franchise = value.Length > 0 ? "" : t.Franchise },
                _ => t,
            };
            SoundtrackInfos()[key] = t with { Edited = true };
            Remember(album, a.Str("folder") ?? "", t.Franchise);
            WriteAlbumFile(album);
        }
        SaveCache(SoundtracksFile, SoundtrackInfos());
        EmitSoundtrackInfo(albums);
        if (field == "franchise" && value.Length > 0 && config.SoundtrackLookup && !FranchiseInfos().ContainsKey(value)) { franchiseAsk.Enqueue((value, "")); AskNextSoundtrack(); }
        else if (field == "franchise") EmitFranchiseInfo(new[] { value });
    }

    /// <summary>
    /// Pictures… › a source: a title's cover and background downloaded again from the source chosen (IGDB, SteamGridDB, Steam,
    /// TMDB, AniList, TVmaze, Wikipedia), for all its albums; kept and written to their folders. "query" searches other words.
    /// </summary>
    private void SoundtrackArt(System.Text.Json.JsonElement m)
    {
        string source = m.Str("source") ?? "";
        List<string> albums = new();
        foreach (System.Text.Json.JsonElement a in m.Arr("albums"))
        {
            string album = (a.Str("album") ?? "").Trim();
            if (album.Length == 0) continue;
            albums.Add(album);
            Remember(album, a.Str("folder") ?? "", "");
        }
        if (albums.Count == 0) return;
        SoundtrackInfos().TryGetValue(albums[0].ToLowerInvariant(), out SoundtrackInfoLookup.TitleInfo? known);
        string title = m.Str("query") is { Length: > 0 } q ? q.Trim() : known is { Title.Length: > 0 } ? known.Title : SoundtrackInfoLookup.TitleFromAlbum(albums[0]);
        string kind = m.Str("kind") is { Length: > 0 } k ? k : known?.Kind ?? "";
        SoundtrackInfoLookup.Options options = SoundtrackOptions();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            (string Cover, string Background, string Problem) art = ("", "", "none");
            try { art = await SoundtrackInfoLookup.TitleArt(title, kind, source, options, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Mark("art (" + title + "): " + ex.Message); }
            Post(() =>
            {
                if (art.Problem.Length == 0)
                {
                    foreach (string album in albums)
                    {
                        string key = album.ToLowerInvariant();
                        SoundtrackInfos().TryGetValue(key, out SoundtrackInfoLookup.TitleInfo? t);
                        t ??= new SoundtrackInfoLookup.TitleInfo(title, kind, "", "", "", "", "", "");
                        if (t.Title.Length == 0) t = t with { Title = title, Kind = t.Kind.Length > 0 ? t.Kind : kind };
                        SoundtrackInfos()[key] = t with
                        {
                            Cover = art.Cover.Length > 0 ? art.Cover : t.Cover,
                            Background = art.Background.Length > 0 ? art.Background : t.Background,
                        };
                        WriteAlbumFile(album);
                    }
                    SaveCache(SoundtracksFile, SoundtrackInfos());
                    EmitSoundtrackInfo(albums);
                }
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "art_result", ["name"] = title, ["source"] = source, ["problem"] = art.Problem,
                    ["cover"] = art.Cover.Length > 0, ["background"] = art.Background.Length > 0,
                });
            });
        });
    }

    /// <summary>
    /// A picture chosen in the gallery (Pictures… › Choose a cover / a background): downloaded and kept as the cover or the
    /// background of these albums' title, or of a franchise; written to their folders.
    /// </summary>
    private void SetSoundtrackPicture(System.Text.Json.JsonElement m)
    {
        string url = m.Str("url") ?? "", part = m.Str("part") == "background" ? "background" : "cover", franchise = (m.Str("franchise") ?? "").Trim();
        string source = m.Str("source") ?? "";
        List<string> albums = new();
        foreach (System.Text.Json.JsonElement a in m.Arr("albums"))
        {
            string album = (a.Str("album") ?? "").Trim();
            if (album.Length == 0) continue;
            albums.Add(album);
            Remember(album, a.Str("folder") ?? "", franchise);
        }
        if (url.Length == 0 || (albums.Count == 0 && franchise.Length == 0)) return;
        SoundtrackInfoLookup.TitleInfo? known = albums.Count > 0 && SoundtrackInfos().TryGetValue(albums[0].ToLowerInvariant(), out var k) ? k : null;
        string title = franchise.Length > 0 ? franchise : known is { Title.Length: > 0 } ? known.Title : SoundtrackInfoLookup.TitleFromAlbum(albums[0]);
        string name = (franchise.Length > 0 ? "franchise-" : "title-") + (part == "background" ? "bg-" : "") + "chosen-" + title;
        SoundtrackInfoLookup.Options options = SoundtrackOptions();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            string file = "";
            try { file = await SoundtrackInfoLookup.SavePicked(url, name, options, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Mark("picture (" + title + "): " + ex.Message); }
            Post(() =>
            {
                if (file.Length > 0 && franchise.Length > 0)
                {
                    FranchiseInfos().TryGetValue(franchise, out SoundtrackInfoLookup.FranchiseInfo? f);
                    f ??= new SoundtrackInfoLookup.FranchiseInfo(franchise, "", "", "", "");
                    FranchiseInfos()[franchise] = part == "background" ? f with { Background = file } : f with { Cover = file };
                    SaveCache(FranchisesFile, FranchiseInfos());
                    if (franchiseAlbums.TryGetValue(franchise, out HashSet<string>? its)) foreach (string album in its) WriteAlbumFile(album);
                    EmitFranchiseInfo(new[] { franchise });
                }
                else if (file.Length > 0)
                {
                    foreach (string album in albums)
                    {
                        string key = album.ToLowerInvariant();
                        SoundtrackInfos().TryGetValue(key, out SoundtrackInfoLookup.TitleInfo? t);
                        t ??= new SoundtrackInfoLookup.TitleInfo(title, "", "", "", "", "", "", "");
                        if (t.Title.Length == 0) t = t with { Title = title };
                        SoundtrackInfos()[key] = part == "background" ? t with { Background = file } : t with { Cover = file };
                        WriteAlbumFile(album);
                    }
                    SaveCache(SoundtracksFile, SoundtrackInfos());
                    EmitSoundtrackInfo(albums);
                }
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "art_result", ["name"] = title, ["source"] = source, ["problem"] = file.Length > 0 ? "" : "failed",
                    ["cover"] = part == "cover" && file.Length > 0, ["background"] = part == "background" && file.Length > 0, ["chosen"] = true,
                });
            });
        });
    }

    private bool launchBoxUpdating;

    /// <summary>Downloads the LaunchBox Games Database (asked in the settings), telling how far it got.</summary>
    private void UpdateLaunchBox()
    {
        if (launchBoxUpdating) return;
        launchBoxUpdating = true;
        _ = Task.Run(async () =>
        {
            int games = 0;
            string error = "";
            try
            {
                games = await LaunchBoxDb.UpdateAsync(MusicStore.Dir,
                    mb => Post(() => Emit(new Dictionary<string, object?> { ["type"] = "launchbox_progress", ["mb"] = mb })), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { error = ex.Message; CrashLog.Mark("launchbox: " + ex.Message); }
            Post(() =>
            {
                launchBoxUpdating = false;
                Emit(new Dictionary<string, object?> { ["type"] = "launchbox_done", ["games"] = games, ["error"] = error });
            });
        });
    }

    /// <summary>Pictures… on a franchise: its picture and background again, from IGDB, TMDB's collections or Wikipedia.</summary>
    private void FranchiseArt(System.Text.Json.JsonElement m)
    {
        string name = (m.Str("name") ?? "").Trim(), source = m.Str("source") ?? "";
        if (name.Length == 0) return;
        string query = m.Str("query") is { Length: > 0 } q ? q.Trim() : name;
        foreach (System.Text.Json.JsonElement a in m.Arr("albums")) Remember((a.Str("album") ?? "").Trim(), a.Str("folder") ?? "", name);
        SoundtrackInfoLookup.Options options = SoundtrackOptions();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            (string Cover, string Background, string Problem) art = ("", "", "none");
            try { art = await SoundtrackInfoLookup.FranchiseArt(query, source, options, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Mark("art (" + name + "): " + ex.Message); }
            Post(() =>
            {
                if (art.Problem.Length == 0)
                {
                    FranchiseInfos().TryGetValue(name, out SoundtrackInfoLookup.FranchiseInfo? f);
                    f ??= new SoundtrackInfoLookup.FranchiseInfo(name, "", "", "", "");
                    FranchiseInfos()[name] = f with
                    {
                        Cover = art.Cover.Length > 0 ? art.Cover : f.Cover,
                        Background = art.Background.Length > 0 ? art.Background : f.Background,
                    };
                    SaveCache(FranchisesFile, FranchiseInfos());
                    if (franchiseAlbums.TryGetValue(name, out HashSet<string>? its)) foreach (string album in its) WriteAlbumFile(album);
                    EmitFranchiseInfo(new[] { name });
                }
                Emit(new Dictionary<string, object?>
                {
                    ["type"] = "art_result", ["name"] = name, ["source"] = source, ["problem"] = art.Problem,
                    ["cover"] = art.Cover.Length > 0, ["background"] = art.Background.Length > 0,
                });
            });
        });
    }

    private void AskNextSoundtrack()
    {
        if (soundtrackAsking || (soundtrackAsk.Count == 0 && franchiseAsk.Count == 0)) return;
        soundtrackAsking = true;
        SoundtrackInfoLookup.Options options = SoundtrackOptions();
        CancellationToken token = mbCancel.Token;
        if (soundtrackAsk.Count > 0)
        {
            (string album, string query, string hint) = soundtrackAsk.Dequeue();
            _ = Task.Run(async () =>
            {
                SoundtrackInfoLookup.TitleInfo? found = null;
                try { found = await SoundtrackInfoLookup.Find(query, hint, options, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { Post(() => soundtrackAsking = false); return; }
                catch (Exception ex) { CrashLog.Mark("trilha (" + album + "): " + ex.Message); }
                Post(() =>
                {
                    soundtrackAsking = false;
                    // nothing found is kept too (not asked again; "Search again…" asks)
                    if (found != null && keepStandalone.Remove(album.ToLowerInvariant())) found = found with { NoFranchise = true, Franchise = "", FranchiseArt = "" };
                    SoundtrackInfos()[album.ToLowerInvariant()] = found ?? new SoundtrackInfoLookup.TitleInfo("", "", "", "", "", "", "", "");
                    SaveCache(SoundtracksFile, SoundtrackInfos());
                    if (found is { Franchise.Length: > 0 }) Remember(album, "", found.Franchise);
                    WriteAlbumFile(album);
                    EmitSoundtrackInfo(new[] { album });
                    if (found is { Franchise.Length: > 0 } && !FranchiseInfos().ContainsKey(found.Franchise) && !franchiseAsk.Any(q => q.Name.Equals(found.Franchise, StringComparison.OrdinalIgnoreCase)))
                        franchiseAsk.Enqueue((found.Franchise, found.FranchiseArt));
                    AskNextSoundtrack();
                });
            });
            return;
        }
        (string name, string art) = franchiseAsk.Dequeue();
        _ = Task.Run(async () =>
        {
            SoundtrackInfoLookup.FranchiseInfo? info = null;
            try { info = await SoundtrackInfoLookup.Franchise(name, options, token, art).ConfigureAwait(false); }
            catch (OperationCanceledException) { Post(() => soundtrackAsking = false); return; }
            catch (Exception ex) { CrashLog.Mark("franquia (" + name + "): " + ex.Message); }
            Post(() =>
            {
                soundtrackAsking = false;
                if (info != null)
                {
                    FranchiseInfos()[name] = info;
                    SaveCache(FranchisesFile, FranchiseInfos());
                    // its albums' files get the franchise too
                    if (franchiseAlbums.TryGetValue(name, out HashSet<string>? its)) foreach (string album in its) WriteAlbumFile(album);
                    EmitFranchiseInfo(new[] { name });
                }
                AskNextSoundtrack();
            });
        });
    }
}
