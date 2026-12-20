using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>
/// Carrega a biblioteca inteira do MusicBee (em páginas de 500 faixas) e a agrupa em artistas, álbuns e faixas.
/// Fica em memória enquanto o app roda; "library_changed" invalida e a próxima abertura recarrega.
/// </summary>
public sealed partial class LibraryService
{
    // the app's own library sends big pages (in the same process); MusicBee's plugin up to 1000
    private int PageSize => client?.IsLocal == true ? 5000 : 1000;
    private long lastLoadNotice;

    private readonly List<LibTrack> tracks = new();
    private readonly Dictionary<string, LibTrack> byUrl = new(StringComparer.OrdinalIgnoreCase);
    private List<AlbumInfo> albums = new();
    private List<ArtistEntry> artists = new();
    private List<LibTrack> tracksSorted = new();
    private BridgeClient? client;
    private int total;

    public IReadOnlyList<LibTrack> Tracks => tracksSorted;

    // ---- categories: the library shows one at a time (modern, classical, soundtracks)
    private string category = "modern";     // shown
    private string wanted = "modern";       // asked for (shown once it has songs)
    private List<string> present = new() { "modern" };

    /// <summary>The category shown: its artists (composers, franchises), albums (works) and songs.</summary>
    public string Category => category;

    /// <summary>The categories that have songs (modern always), in order.</summary>
    public IReadOnlyList<string> Categories => present;

    /// <summary>
    /// What else tells two albums apart (the same title and album artist): none | media (the medium they came from: CD,
    /// vinyl, digital...) | release (and their release type: album, EP, compilation) | edition (and their year:
    /// reissues, remasters) | folder (the folder they're in; "CD1", "Disc 2" folders count as their album's).
    /// </summary>
    public string AlbumSplit { get; private set; } = "media";

    public void SetAlbumSplit(string value)
    {
        value = value is "none" or "media" or "release" or "edition" or "folder" ? value : "media";
        if (value == AlbumSplit) return;
        AlbumSplit = value;
        if (tracks.Count == 0) return;
        Build();
        Changed?.Invoke();
    }

    // ---- bundles: the versions of one album (a Japanese release, a deluxe one, a vinyl rip, a FLAC copy) listed once, the
    //      versions chosen by buttons in the open album (each reason can be switched on or off)
    private bool bundleVersion, bundleMedia, bundleFormat;

    public void SetBundles(bool version, bool media, bool format)
    {
        if (version == bundleVersion && media == bundleMedia && format == bundleFormat) return;
        bundleVersion = version;
        bundleMedia = media;
        bundleFormat = format;
        if (tracks.Count == 0) return;
        Build();
        Changed?.Invoke();
    }

    private bool BundlesOn => bundleVersion || bundleMedia || bundleFormat;

    private static string FormatOf(LibTrack t) => Path.GetExtension(t.Url).TrimStart('.').ToUpperInvariant();

    /// <summary>What makes a song's version: the tag, the medium and the format, as far as each is switched on.</summary>
    private string BundleKey(LibTrack t) =>
        (bundleVersion ? t.ReleaseVersion.Trim() : "") + "\u0003" + (bundleMedia ? t.MediaType.Trim() : "") + "\u0003" + (bundleFormat ? FormatOf(t) : "");

    private bool editionOnly;

    /// <summary>The version buttons say only the edition ("Deluxe"), not its medium or format too ("Deluxe · Digital").</summary>
    public void SetEditionOnly(bool on)
    {
        if (on == editionOnly) return;
        editionOnly = on;
        if (tracks.Count == 0) return;
        Build();
        Changed?.Invoke();
    }

    /// <summary>The words on a version's button. With "edition only", a bundle that differs by edition says just the edition
    /// ("Deluxe", and "Standard" for the plain one); a bundle that differs only by medium or format says that.</summary>
    private string BundleLabel(string key, bool differByEdition)
    {
        string[] parts = key.Split('\u0003');
        if (editionOnly && bundleVersion && differByEdition && parts.Length > 0) return parts[0];
        return string.Join(" · ", parts.Where(x => x.Length > 0));
    }

    /// <summary>What a song says about which of the same-named albums it belongs to (with the setting above).</summary>
    private string SplitKey(LibTrack t) => AlbumSplit switch
    {
        "none" => "",
        "release" => t.MediaType + "\u0003" + t.ReleaseType,
        "edition" => t.MediaType + "\u0003" + t.ReleaseType + "\u0003" + (t.Year.Length >= 4 ? t.Year[..4] : t.Year),
        "folder" => AlbumFolderOf(t.Url),
        _ => t.MediaType,
    };

    private static readonly System.Text.RegularExpressions.Regex DiscFolder = new(@"^(cd|disc|disk|disco|side|lado)[\s._-]*\d+$|^\d+$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The album's folder: the song's, or the one above it for a disc's folder (CD1, Disc 2...).</summary>
    private static string AlbumFolderOf(string url)
    {
        string dir = Path.GetDirectoryName(url) ?? "";
        string name = Path.GetFileName(dir);
        return DiscFolder.IsMatch(name.Trim()) ? Path.GetDirectoryName(dir) ?? dir : dir;
    }

    /// <summary>Shows another category (the lists are rebuilt for it).</summary>
    public void SetCategory(string value)
    {
        wanted = value is "classical" or "soundtracks" ? value : "modern";
        if (wanted == category) return;
        Build();
        Changed?.Invoke();
    }

    // ---- what a tab lists: the main grouping, or the second one (classical performers and albums; soundtrack composers),
    //      or soundtrack albums of one medium (games, movies, shows)
    private List<ArtistEntry> secondArtists = new();
    private List<AlbumInfo> secondAlbums = new();
    private string artistSource = "main", albumSource = "main";

    /// <summary>Chooses what GetArtists and GetAlbums list: main | second, and main | second | games | movies | shows.</summary>
    public void UseSources(string artists, string albums)
    {
        artistSource = artists;
        albumSource = albums;
    }

    private IReadOnlyList<ArtistEntry> ArtistPool => artistSource switch
    {
        "second" => secondArtists,
        "genre" => GenreChildren(null),
        _ => artists,
    };

    // ---- the Genres tab (modern): every genre an entry, its albums those of it and of its sub-genres; the tree is the
    // same as the desktop's left panel (guessed from the names, or set by hand: Settings › Genres)

    /// <summary>The parents chosen by hand (the config's), set by the screen before the tab is shown.</summary>
    public IReadOnlyDictionary<string, string> ChosenGenreParents { get; set; } = new Dictionary<string, string>();

    /// <summary>A song tagged with a sub-genre also counts under its parent genre (Genre manager › Hierarchy).</summary>
    public bool GenreRollUp { get; set; } = true;

    private Dictionary<string, ArtistEntry>? genreEntries;
    private Dictionary<string, string> genreParents = new(StringComparer.OrdinalIgnoreCase);
    private string genreSig = "";

    private void BuildGenres()
    {
        string sig = albums.Count + "|" + tracks.Count + "|" + (GenreRollUp ? "r" : "-")
            + "|" + string.Join(";", ChosenGenreParents.Select(kv => kv.Key + ">" + kv.Value));
        if (genreEntries != null && sig == genreSig) return;
        genreSig = sig;
        List<(AlbumInfo Album, List<string> Genres)> each = albums
            .Select(a => (a, a.Tracks.SelectMany(t => GenreTree.All(t.Genre)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())).ToList();
        HashSet<string> names = new(each.SelectMany(x => x.Genres), StringComparer.OrdinalIgnoreCase);
        genreParents = GenreTree.Parents(names, ChosenGenreParents);
        foreach (string chosenParent in genreParents.Values.Where(v => v.Length > 0)) names.Add(chosenParent);
        genreEntries = new(StringComparer.OrdinalIgnoreCase);
        foreach (string g in names)
        {
            // with the rule off, a genre holds only the songs tagged with it, not those of the genres under it
            HashSet<string> under = GenreRollUp
                ? GenreTree.WithDescendants(g, genreParents)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase) { g };
            ArtistEntry e = new() { Name = g, Kind = "genre" };
            foreach ((AlbumInfo a, List<string> gs) in each)
                if (gs.Any(under.Contains)) e.Albums.Add(a);
            if (e.Albums.Count == 0) continue;
            e.TrackCount = e.Albums.Sum(a => a.Tracks.Count);
            genreEntries[g] = e;
        }
    }

    /// <summary>The genres under one (null: the top level), with albums.</summary>
    public IReadOnlyList<ArtistEntry> GenreChildren(string? parent)
    {
        BuildGenres();
        return genreEntries!.Values.Where(e =>
        {
            string p = genreParents.GetValueOrDefault(e.Name, "");
            return parent == null ? p.Length == 0 || !genreEntries.ContainsKey(p) : string.Equals(p, parent, StringComparison.OrdinalIgnoreCase);
        }).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A genre has sub-genres (with albums) under it.</summary>
    public bool HasSubgenres(string genre) => GenreChildren(genre).Count > 0;

    private IReadOnlyList<AlbumInfo> AlbumPool => albumSource switch
    {
        "second" => secondAlbums,
        "games" or "movies" or "shows" => albums.Where(a => a.Group == albumSource).ToList(),
        _ => albums,
    };

    /// <summary>Composers' years (from MusicBrainz, through the engine): name → (born, died); 0 = not known.</summary>
    private readonly Dictionary<string, (int Born, int Died)> composerYears = new(StringComparer.OrdinalIgnoreCase);

    public void SetComposerYears(IEnumerable<(string Name, int Born, int Died)> years)
    {
        // (the engine answers again each time Classical opens: the same years were a second refresh of everything, a second later)
        bool changed = false;
        foreach ((string name, int born, int died) in years)
        {
            if (composerYears.TryGetValue(name, out (int Born, int Died) had) && had == (born, died)) continue;
            composerYears[name] = (born, died);
            changed = true;
        }
        if (changed && category == "classical") { Build(); Changed?.Invoke(); }
    }

    // ---- soundtracks: what each album is for, and the franchises (found online by the engine)
    private readonly Dictionary<string, SoundtrackTitle> soundtrackTitles = new(StringComparer.OrdinalIgnoreCase);   // album → what it is for
    private readonly Dictionary<string, FranchiseDetails> franchises = new(StringComparer.OrdinalIgnoreCase);

    public void SetSoundtrackTitles(IEnumerable<(string Album, SoundtrackTitle Info)> items)
    {
        bool changed = false;
        foreach ((string album, SoundtrackTitle info) in items)
        {
            string key = album.Trim();
            if (soundtrackTitles.TryGetValue(key, out SoundtrackTitle? had) && had == info) continue;
            soundtrackTitles[key] = info;
            changed = true;
        }
        if (!changed) return;   // (the same answers, again: nothing to redraw)
        foreach (LibTrack t in tracks) if (t.Category == "soundtracks") FillSoundtrack(t);   // every soundtrack, whatever category is shown
        sortCache.Clear();
        if (category == "soundtracks") Build();
        Changed?.Invoke();
    }

    public void SetFranchises(IEnumerable<FranchiseDetails> items)
    {
        bool changed = false;
        foreach (FranchiseDetails f in items)
        {
            string key = f.Name.Trim();
            if (franchises.TryGetValue(key, out FranchiseDetails? had) && had == f) continue;
            franchises[key] = f;
            changed = true;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>
    /// A detail changed by hand (st_title, st_type, franchise, st_year, st_studio, st_about) for these albums: kept here at once
    /// as changed by hand, so rebuilding the lists before the engine answers doesn't put the old one back.
    /// </summary>
    public void EditSoundtrackTitles(IEnumerable<string> albums, string field, string value)
    {
        foreach (string name in albums.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            SoundtrackTitle info = soundtrackTitles.GetValueOrDefault(name) ?? new SoundtrackTitle("", "", "", "", "", "", "", "");
            info = field switch
            {
                "st_title" => info with { Title = value },
                "st_type" => info with { Kind = value },
                "franchise" => info with { Franchise = value, NoFranchise = info.NoFranchise && value.Length == 0 },
                "no_franchise" => info with { NoFranchise = value.Length > 0, Franchise = value.Length > 0 ? "" : info.Franchise },
                "st_year" => info with { Year = value },
                "st_studio" => info with { Studio = value },
                "st_about" => info with { Description = value },
                _ => info,
            };
            soundtrackTitles[name] = info with { Edited = true };
        }
    }

    public bool HasSoundtrackTitle(string album) => soundtrackTitles.ContainsKey(album.Trim());

    // ---- the search keyboard's autofill: the library's names (artists, albums, songs, composers), in every category
    private List<(string Name, string Key)>? suggestNames;
    private int suggestFor = -1;

    /// <summary>Names that start like what is typed (first), or that have its words with the last one started.</summary>
    public IReadOnlyList<string> SuggestNames(string text, int max = 7)
    {
        string[] tokens = SearchText.Tokens(text);
        if (tokens.Length == 0 || !Loaded) return Array.Empty<string>();
        if (suggestNames == null || suggestFor != tracks.Count)
        {
            suggestFor = tracks.Count;
            suggestNames = tracks.SelectMany(t => new[] { t.Artist, t.AlbumArtist, t.Album, t.DisplayTitle, t.Composer })
                .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(n => (n, SearchText.Normalize(n))).ToList();
        }
        string whole = string.Join(' ', tokens), last = tokens[^1];
        string[] others = tokens[..^1];
        List<(string Name, int Rank)> found = new();
        foreach ((string name, string key) in suggestNames)
        {
            if (key == whole) continue;
            if (key.StartsWith(whole, StringComparison.Ordinal)) found.Add((name, 0));
            else if (SearchText.Matches(key, others) && key.Split(' ').Any(w => w.StartsWith(last, StringComparison.Ordinal))) found.Add((name, 1));
            if (found.Count > 400) break;
        }
        return found.OrderBy(f => f.Rank).ThenBy(f => f.Name.Length).Take(max).Select(f => f.Name).ToList();
    }

    /// <summary>What a title (a game, movie or show) is, found online: by the albums it has.</summary>
    public SoundtrackTitle? TitleInfoOf(IEnumerable<AlbumInfo> albums) =>
        albums.Select(a => soundtrackTitles.GetValueOrDefault(a.Title.Trim())).FirstOrDefault(x => x != null);

    public SoundtrackTitle? TitleInfoOf(string album) => soundtrackTitles.GetValueOrDefault(album.Trim());

    public FranchiseDetails? FranchiseOf(string name) => franchises.GetValueOrDefault(name.Trim());

    /// <summary>
    /// The phone remote's songs: soundtracks with what was found online (franchise, what they are for), classical songs with their
    /// work (read from the title when untagged), as the library shows them, whatever category the PC shows now.
    /// </summary>
    public void FillForPhone()
    {
        foreach (LibTrack t in tracks)
            if (t.Category == "soundtracks") FillSoundtrack(t);
        GuessWorks(tracks);
        InferFranchises(tracks.Where(t => t.Category == "soundtracks").ToList());
    }

    /// <summary>
    /// Soundtracks with no franchise get one when the library already knows it: another album for the same game, show or film
    /// has one ("Halo 3" → Halo), or the title starts with a franchise's name ("Halo 3: ODST" → Halo). Shown only; not written.
    /// An album marked "Not a franchise" stays on its own.
    /// </summary>
    private void InferFranchises(List<LibTrack> pool)
    {
        Dictionary<string, string> byTitle = new(StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack t in pool)
            if (t.Franchise.Length > 0 && t.SoundtrackFor.Length > 0) byTitle.TryAdd(t.SoundtrackFor.Trim(), t.Franchise);
        List<string> names = pool.Select(t => t.Franchise).Concat(franchises.Keys)
            .Where(n => n.Trim().Length >= 3).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length).ToList();
        static bool StartsWithWord(string text, string start) =>
            text.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (text.Length == start.Length || !char.IsLetterOrDigit(text[start.Length]));
        foreach (LibTrack t in pool)
        {
            if (t.Franchise.Length > 0) continue;
            if (soundtrackTitles.TryGetValue(t.Album.Trim(), out SoundtrackTitle? info) && info.NoFranchise) continue;
            string title = t.SoundtrackFor.Trim();
            string? found = title.Length > 0 && byTitle.TryGetValue(title, out string? f) ? f : null;
            if (found == null)
            {
                string text = title.Length > 0 ? title : t.Album.Trim();
                found = names.FirstOrDefault(n => StartsWithWord(text, n));
            }
            if (found == null) continue;
            t.Franchise = found;
            t.StGuessed = true;
        }
    }

    /// <summary>A soundtrack without its own tags takes what was found online (shown only; written when chosen).</summary>
    private void FillSoundtrack(LibTrack t)
    {
        if (!soundtrackTitles.TryGetValue(t.Album.Trim(), out SoundtrackTitle? info)) return;
        bool any = false;
        // what was changed by hand wins over the tags; what was found only fills what the tags lack
        bool Takes(string have, string value) => value.Length > 0 && (have.Length == 0 || info.Edited && !have.Equals(value, StringComparison.Ordinal));
        if (Takes(t.SoundtrackFor, info.Title)) { t.SoundtrackFor = info.Title; any = true; }
        if (Takes(t.SoundtrackType, info.Kind)) { t.SoundtrackType = info.Kind; any = true; }
        if (info.NoFranchise) { if (t.Franchise.Length > 0) { t.Franchise = ""; any = true; } }   // on its own, whatever the tags say
        else if (Takes(t.Franchise, info.Franchise)) { t.Franchise = info.Franchise; any = true; }
        if (any) t.StGuessed = true;
    }

    /// <summary>
    /// The folder an album's songs are in (the one above when they are in disc folders: CD1, Disc 2), where its soundtrack.json
    /// goes; "" when the songs are not files on this computer.
    /// </summary>
    public static string FolderOf(IEnumerable<LibTrack> songs)
    {
        List<string> dirs = songs.Select(t => t.Url).Where(u => u.Length > 2 && !u.Contains("://") && Path.IsPathRooted(u))
            .Select(u => Path.GetDirectoryName(u) ?? "").Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (dirs.Count == 0) return "";
        static bool Inside(string dir, string root) =>
            dir.Equals(root, StringComparison.OrdinalIgnoreCase) || dir.StartsWith(root.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase)
            || dir.StartsWith(root.TrimEnd('\\', '/') + "/", StringComparison.OrdinalIgnoreCase);
        string common = dirs[0];
        foreach (string d in dirs.Skip(1))
            while (common.Length > 0 && !Inside(d, common)) common = Path.GetDirectoryName(common) ?? "";
        if (common.Length == 0) return "";
        if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(common), @"^(cd|dis[ck])\s*\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            common = Path.GetDirectoryName(common) ?? common;
        return Path.GetDirectoryName(common) == null ? "" : common;   // never a drive's root
    }

    /// <summary>The soundtrack details found online for these songs, to write them into their tags.</summary>
    public static Dictionary<string, Dictionary<string, string>> GuessedSoundtrackTags(IEnumerable<LibTrack> songs)
    {
        Dictionary<string, Dictionary<string, string>> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack t in songs.Where(t => t.StGuessed))
            result[t.Url] = new Dictionary<string, string> { ["st_title"] = t.SoundtrackFor, ["st_type"] = t.SoundtrackType, ["franchise"] = t.Franchise, ["score_kind"] = t.ScoreKind }
                .Where(kv => kv.Value.Length > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        return result;
    }

    // ---- works' details (composed, catalogue, key, description), from the engine
    private readonly Dictionary<string, WorkDetails> workDetails = new(StringComparer.OrdinalIgnoreCase);

    private static string WorkKey(string composer, string work) => composer.Trim() + "\u0001" + work.Trim();

    public void SetWorkDetails(IEnumerable<(string Composer, string Work, WorkDetails Details)> items)
    {
        foreach ((string composer, string work, WorkDetails details) in items) workDetails[WorkKey(composer, work)] = details;
        sortCache.Clear();
        Changed?.Invoke();
    }

    /// <summary>A work's details (null: not known yet, or not a work).</summary>
    public WorkDetails? DetailsOf(AlbumInfo album)
    {
        if (!album.IsWork) return null;
        workDetails.TryGetValue(WorkKey(album.Artist, album.Title), out WorkDetails? found);
        // the work's own tags (COMPOSED, OPUS, KEY) win over what was looked up
        string Tag(Func<LibTrack, string> get) => album.Tracks.Select(get).FirstOrDefault(v => v.Length > 0) ?? "";
        string composed = Tag(t => t.Composed), opus = Tag(t => t.Opus), key = Tag(t => t.WorkKey);
        if (found == null && composed.Length == 0 && opus.Length == 0 && key.Length == 0) return null;
        found ??= new WorkDetails("", "", "", "", "", "");
        return found with
        {
            Composed = composed.Length > 0 ? composed : found.Composed,
            Catalog = opus.Length > 0 ? opus : found.Catalog,
            Key = key.Length > 0 ? key : found.Key,
        };
    }

    public bool HasDetails(AlbumInfo album) => workDetails.ContainsKey(WorkKey(album.Artist, album.Title));

    /// <summary>The composers whose years are not known yet (to ask for).</summary>
    public IEnumerable<string> ComposersWithoutYears => category == "classical" ? artists.Select(a => a.Name).Where(n => !composerYears.ContainsKey(n)) : Enumerable.Empty<string>();

    /// <summary>A composer's period from their years: renaissance, baroque, classical, romantic, modern20, contemporary.</summary>
    /// <summary>A composer's period key (renaissance, baroque...), from the years known; "" if not known.</summary>
    public string PeriodOfComposer(string name) =>
        composerYears.TryGetValue(name.Trim(), out var y) && (y.Born > 0 || y.Died > 0) ? PeriodOf(y.Born, y.Died) : "";

    public static string PeriodOf(int born, int died)
    {
        int active = born > 0 ? born + 35 : died > 0 ? died - 15 : 0;
        return active switch
        {
            0 => "",
            < 1600 => "renaissance",
            < 1750 => "baroque",
            < 1820 => "classical",
            < 1910 => "romantic",
            < 1975 => "modern20",
            _ => "contemporary",
        };
    }

    /// <summary>A work's form from its title (for grouping a composer's works): Core/WorkStructure.</summary>
    public static string FormOf(string title) => WorkStructure.FormOf(title);

    private static readonly string[] FormOrder = WorkStructure.FormOrder;

    /// <summary>A soundtrack's medium from its "soundtrack type" field: games, movies, shows ("" = not known).</summary>
    public static string MediumOf(IEnumerable<LibTrack> tracks)
    {
        string type = tracks.Select(t => t.SoundtrackType).FirstOrDefault(x => x.Length > 0)?.ToLowerInvariant() ?? "";
        if (type.Length == 0)
        {
            // no Soundtrack type tag: the genre or the album's name often says it ("Video Game Music", "Original Game Soundtrack", "Anime")
            string text = string.Join(" ", tracks.Take(4).Select(t => t.Genre + " " + t.Album)).ToLowerInvariant();
            if (Regex.IsMatch(text, @"\bgames?\b|\bvgm\b|video ?game|ゲーム")) return "games";
            if (Regex.IsMatch(text, @"anime|アニメ|\btv\b|series|drama")) return "shows";
            if (Regex.IsMatch(text, @"\bfilm\b|movie|motion picture|cinema|映画")) return "movies";
            return "";
        }
        if (type.Contains("game") || type.Contains("jogo") || type.Contains("juego")) return "games";
        if (type.Contains("movie") || type.Contains("film") || type.Contains("pel")) return "movies";
        return "shows";
    }

    /// <summary>All songs, whatever the category (the lists only have the one shown).</summary>
    public IEnumerable<LibTrack> AllTracks => tracks;

    /// <summary>A song by its file (any category).</summary>
    public LibTrack? Find(string url) => byUrl.TryGetValue(url, out LibTrack? t) ? t : null;

    /// <summary>A classical song's place in its work, for Now Playing: "St Matthew Passion, BWV 244  ·  Part One" ("" when
    /// it isn't classical or has no work).</summary>
    public string WorkLineOf(string url)
    {
        if (Find(url) is not LibTrack t || t.Category != "classical") return "";
        if (t.Work.Length == 0 || t.WorkGuessed) GuessWork(t);
        if (t.Work.Length == 0 || (t.WorkLoose && !WorkStructure.AlbumIsOneWork(t.Album))) return "";
        return t.Section.Length > 0 ? t.Work + "  ·  " + t.Section : t.Work;
    }
    public IReadOnlyList<AlbumInfo> Albums => albums;
    public IReadOnlyList<ArtistEntry> Artists => artists;

    /// <summary>O álbum que contém a faixa (null se a biblioteca ainda não carregou ou a faixa não está nela).</summary>
    public AlbumInfo? AlbumOf(string url)
    {
        foreach (AlbumInfo album in albums)
            foreach (AlbumInfo version in album.Versions ?? new List<AlbumInfo> { album })
                foreach (LibTrack track in version.Tracks)
                    if (string.Equals(track.Url, url, StringComparison.OrdinalIgnoreCase)) return version;
        return null;
    }

    /// <summary>The songs' urls plus every song of the albums (and bundled versions) they are in: a cover picked from
    /// another version of a bundle is shown too, so all of them are forgotten when one changes.</summary>
    public List<string> WithBundleMates(IEnumerable<string> urls)
    {
        HashSet<string> all = new(urls, StringComparer.OrdinalIgnoreCase);
        foreach (string url in all.ToList())
        {
            foreach (AlbumInfo album in albums)
            {
                List<AlbumInfo> versions = album.Versions ?? new List<AlbumInfo> { album };
                if (!versions.Any(v => v.Tracks.Any(t => string.Equals(t.Url, url, StringComparison.OrdinalIgnoreCase)))) continue;
                foreach (AlbumInfo v in versions) foreach (LibTrack t in v.Tracks) all.Add(t.Url);
                break;
            }
        }
        return all.ToList();
    }

    public bool Loading { get; private set; }
    public bool Loaded { get; private set; }
    public int LoadedCount => tracks.Count;
    public int TotalCount => total;

    /// <summary>Disparado no andamento do carregamento e quando termina (na thread de UI).</summary>
    public event Action? Changed;

    /// <summary>Avisa as telas para redesenhar (a capa de um álbum mudou, por exemplo).</summary>
    public void NotifyChanged() => Changed?.Invoke();

    private bool requested;          // o pedido da primeira página FOI mesmo enviado (havia conexão)
    private long lastProgress;
    private System.Windows.Threading.DispatcherTimer? watchdog;

    public void EnsureLoaded(BridgeClient bridge)
    {
        if (Loaded || Loading) return;
        client = bridge;
        Loading = true;
        RestartLoad();
        Changed?.Invoke();
    }

    /// <summary>
    /// Pede a primeira página. Se ainda não há conexão com o MusicBee (o aplicativo acabou de abrir e o menu já quer a biblioteca
    /// para o fundo), o pedido NÃO é enviado: fica esperando e é refeito assim que conectar. (Antes ele se perdia e a biblioteca
    /// ficava em "carregando 0/0" para sempre.)
    /// </summary>
    private void RestartLoad()
    {
        tracks.Clear();
        total = 0;
        lastProgress = Environment.TickCount64;
        requested = client is { IsConnected: true };
        if (requested) client!.Send(new { cmd = "get_tracks", offset = 0, limit = PageSize, refresh = true });
        StartWatchdog();
    }

    /// <summary>Conectou ao MusicBee: se a biblioteca estava esperando por isso, pede agora.</summary>
    public void ConnectionEstablished()
    {
        if (!Loading || requested) return;
        RestartLoad();
        Changed?.Invoke();
    }

    /// <summary>A conexão caiu: se estava carregando, recomeça do zero quando voltar (as páginas pendentes se perderam).</summary>
    public void ConnectionLost()
    {
        requested = false;
        if (!Loading) return;
        tracks.Clear();
        total = 0;
        Changed?.Invoke();
    }

    /// <summary>Rede de segurança: carregamento esperando conexão, ou parado sem receber páginas, é refeito sozinho.</summary>
    private void StartWatchdog()
    {
        if (watchdog == null)
        {
            watchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            watchdog.Tick += (_, _) =>
            {
                if (!Loading) { watchdog.Stop(); return; }
                bool online = client is { IsConnected: true };
                bool stalled = requested && Environment.TickCount64 - lastProgress > 15000;
                if ((!requested && online) || stalled)
                {
                    RestartLoad();
                    Changed?.Invoke();
                }
            };
        }
        if (!watchdog.IsEnabled) watchdog.Start();
    }

    /// <summary>A biblioteca mudou no MusicBee: a próxima abertura da tela recarrega.</summary>
    public void Invalidate()
    {
        // while it is loading, what changed would be lost (a folder's category, a CATEGORY tag): it loads again once done
        if (Loading) { reloadWhenLoaded = true; return; }
        Loaded = false;
    }

    private bool reloadWhenLoaded;

    public void OnTracks(JsonElement message)
    {
        if (!Loading) return;

        // O plugin devolve o "offset" da página: páginas repetidas ou atrasadas (de um pedido refeito) são ignoradas
        int offset = (int)message.Num("offset", tracks.Count);
        if (offset != tracks.Count) return;
        lastProgress = Environment.TickCount64;

        total = (int)message.Num("total");
        int received = 0;
        foreach (JsonElement t in message.Arr("tracks"))
        {
            tracks.Add(ParseTrack(t));
            received++;
        }

        if (received > 0 && tracks.Count < total)
        {
            client?.Send(new { cmd = "get_tracks", offset = tracks.Count, limit = PageSize });
            // (how far it is, at most 4 times a second: every screen listening redraws its "loading")
            if (Environment.TickCount64 - lastLoadNotice > 250)
            {
                lastLoadNotice = Environment.TickCount64;
                Changed?.Invoke();
            }
            return;
        }

        if (reloadWhenLoaded)
        {
            reloadWhenLoaded = false;
            RestartLoad();   // something changed while these pages came: all of it again, as it is now
            Changed?.Invoke();
            return;
        }
        Build();
        Loading = false;
        Loaded = true;
        Changed?.Invoke();
    }

    /// <summary>
    /// Depois de salvar tags no MusicBee: atualiza as faixas daqui (sem recarregar a biblioteca inteira) e refaz álbuns e artistas,
    /// já que mudar o álbum, o artista ou o ano muda como as faixas se agrupam.
    /// </summary>
    public void ApplyTagChanges(IEnumerable<string> urls, IReadOnlyDictionary<string, string> changes)
    {
        if (!Loaded) return;
        HashSet<string> wanted = new(urls, StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack track in tracks)
        {
            if (!wanted.Contains(track.Url)) continue;
            foreach (KeyValuePair<string, string> change in changes) ApplyField(track, change.Key, change.Value);
            track.ResetSearchKey();
        }
        Build();
        Changed?.Invoke();
    }

    private static void ApplyField(LibTrack track, string field, string value)
    {
        string text = value.Trim();
        switch (field)
        {
            case "title": track.Title = text; break;
            case "artist": track.Artist = text; break;
            case "album": track.Album = text; break;
            case "album_artist": track.AlbumArtist = text; break;
            case "genre": track.Genre = text; break;
            case "year": track.Year = ExtractYear(text); break;
            case "track_no": track.TrackNo = LeadingNumber(text); break;
            case "disc_no": track.DiscNo = LeadingNumber(text); break;
            case "disc_count": track.DiscTotal = LeadingNumber(text); break;
            case "release_type": track.ReleaseType = NormalizeType(text); break;
            case "media_type": track.MediaType = NormalizeType(text); break;
            case "disc_name": track.DiscName = text; break;
            case "composer": track.Composer = text; break;
            case "conductor": track.Conductor = text; break;
            case "work": track.Work = text; track.WorkGuessed = false; break;
            case "movement_name": track.MovementName = text; break;
            case "section": track.Section = text; track.SectionGuessed = false; break;
            case "movement": track.Movement = LeadingNumber(text); break;
            case "franchise": track.Franchise = text; break;
            case "st_type": track.SoundtrackType = text; break;
            case "score_kind": track.ScoreKind = text; break;
            case "category":
                // the song moves to that category now (the lists are rebuilt right after); an empty value leaves it where it is
                if (HtpcPlayer.Core.Local.LocalBridge.NormalizeCategory(text) is string moved) track.Category = moved;
                break;
            case "release_version": track.ReleaseVersion = text; break;
            case "version_of": track.VersionOf = text; break;
            case "version_kind": track.VersionKind = text; break;
            case "st_title": track.SoundtrackFor = text; break;
            case "opus": track.Opus = text; break;
            case "work_key": track.WorkKey = text; break;
            case "composed": track.Composed = text; break;
            case "orchestra": track.Orchestra = text; break;
            case "soloists": track.Soloists = text; break;
            case "choir": track.Choir = text; break;
            default:
                // a custom tag (x_language, x_mood...): kept with the song, so a change shows without a restart
                if (field.StartsWith("x_", StringComparison.Ordinal))
                {
                    track.Custom ??= new Dictionary<string, string>();
                    if (text.Length == 0) track.Custom.Remove(field); else track.Custom[field] = text;
                }
                break;
        }
    }

    private static int LeadingNumber(string text)
    {
        int end = 0;
        while (end < text.Length && text[end] is >= '0' and <= '9') end++;
        return end > 0 && int.TryParse(text.AsSpan(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    /// <summary>Resposta do plugin com as durações pedidas ({url: "3:45"}). Devolve quantas faixas foram atualizadas.</summary>
    public int ApplyLengths(JsonElement lengths)
    {
        if (lengths.ValueKind != JsonValueKind.Object) return 0;

        int updated = 0;
        foreach (JsonProperty property in lengths.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            if (!byUrl.TryGetValue(property.Name, out LibTrack? track)) continue;
            track.Length = property.Value.GetString() ?? "";
            updated++;
        }
        return updated;
    }

    // ================================================================ leitura

    private static readonly Regex YearPattern = new(@"(?<!\d)(\d{4})(?!\d)", RegexOptions.Compiled);

    /// <summary>"2019-03-22", "22/03/2019" ou "2019" → "2019". Sem um número de 4 dígitos plausível, vazio.</summary>
    public static string ExtractYear(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        foreach (Match m in YearPattern.Matches(raw))
        {
            int year = int.Parse(m.Value, CultureInfo.InvariantCulture);
            if (year is >= 1000 and <= 2999) return m.Value;
        }
        return "";
    }

    /// <summary>Auto edition detection (Settings › Library): an edition named in the album title becomes the Edition tag.</summary>
    public static bool AutoEditions { get; set; }

    public static LibTrack ParseTrack(JsonElement t)
    {
        LibTrack made = ParseRaw(t);
        if (AutoEditions) EditionTags.Apply(made);
        return made;
    }

    private static LibTrack ParseRaw(JsonElement t)
    {
        (int disc, int discTotal) = ParseDisc(t.Str("disc_no"));
        return new LibTrack
        {
            Url = t.Str("url") ?? "",
            Title = t.Str("title") ?? "",
            Artist = t.Str("artist") ?? "",
            Album = t.Str("album") ?? "",
            AlbumArtist = t.Str("album_artist") ?? "",
            Year = ExtractYear(t.Str("year")),
            Genre = t.Str("genre") ?? "",
            TrackNo = ParseNumber(t.Str("track_no")),
            DiscNo = disc,
            DiscTotal = discTotal,
            ReleaseType = NormalizeType(t.Str("release_type")),   // aparece na info do álbum
            MediaType = NormalizeType(t.Str("media_type")),       // só separa álbuns de mesmo nome e artista
            DiscName = (t.Str("disc_name") ?? "").Trim(),
            Rating = double.TryParse(t.Str("rating"), NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : 0,
            Favorite = t.Bool("favorite"),
            Banned = t.Bool("banned"),
            Length = t.Str("length") ?? "",
            Category = t.Str("category") is { Length: > 0 } category ? category : "modern",
            Composer = (t.Str("composer") ?? "").Trim(),
            Conductor = (t.Str("conductor") ?? "").Trim(),
            Work = (t.Str("work") ?? "").Trim(),
            MovementName = (t.Str("movement_name") ?? "").Trim(),
            Section = (t.Str("section") ?? "").Trim(),
            Bitrate = ParseNumber(t.Str("bitrate")),
            SampleRate = ParseNumber(t.Str("sample_rate")),
            Movement = ParseNumber(t.Str("movement")),
            Franchise = (t.Str("franchise") ?? "").Trim(),
            SoundtrackType = (t.Str("st_type") ?? "").Trim(),
            ScoreKind = (t.Str("score_kind") ?? "").Trim(),
            ReleaseVersion = (t.Str("release_version") ?? "").Trim(),
            VersionOf = (t.Str("version_of") ?? "").Trim(),
            VersionKind = (t.Str("version_kind") ?? "").Trim().ToLowerInvariant(),
            SoundtrackFor = (t.Str("st_title") ?? "").Trim(),
            Opus = (t.Str("opus") ?? "").Trim(),
            WorkKey = (t.Str("work_key") ?? "").Trim(),
            Composed = (t.Str("composed") ?? "").Trim(),
            Orchestra = (t.Str("orchestra") ?? "").Trim(),
            Soloists = (t.Str("soloists") ?? "").Trim(),
            Choir = (t.Str("choir") ?? "").Trim(),
            Custom = CustomOf(t),
        };
    }

    /// <summary>The song's custom tags (the keys that start with x_), or null when it has none.</summary>
    private static Dictionary<string, string>? CustomOf(JsonElement t)
    {
        if (t.ValueKind != JsonValueKind.Object) return null;
        Dictionary<string, string>? found = null;
        foreach (JsonProperty p in t.EnumerateObject())
        {
            if (!p.Name.StartsWith("x_", StringComparison.Ordinal) || p.Value.ValueKind != JsonValueKind.String) continue;
            string value = (p.Value.GetString() ?? "").Trim();
            if (value.Length == 0) continue;
            (found ??= new(StringComparer.OrdinalIgnoreCase))[p.Name] = value;
        }
        return found;
    }

    /// <summary>"3", "3/12" ou vazio.</summary>
    private static int ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        int slash = text.IndexOf('/');
        string head = slash >= 0 ? text[..slash] : text;
        return int.TryParse(head.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    /// <summary>"1/2" → (1, 2).</summary>
    private static (int Disc, int Total) ParseDisc(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (0, 0);
        int slash = text.IndexOf('/');
        if (slash < 0) return (ParseNumber(text), 0);
        return (ParseNumber(text[..slash]), ParseNumber(text[(slash + 1)..]));
    }

    /// <summary>"album;compilation" → "album / compilation" (e várias separações iguais viram uma).</summary>
    private static string NormalizeType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        IEnumerable<string> parts = raw.Split(new[] { ';', ',', '/', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Local.TagTools.NiceReleaseType).Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join(" / ", parts);
    }

    // ================================================================ agrupamento

    private void Build()
    {
        sortCache.Clear();
        genreEntries = null;
        byUrl.Clear();
        foreach (LibTrack t in tracks) byUrl[t.Url] = t;
        StringComparer comparer = StringComparer.CurrentCultureIgnoreCase;

        // the category shown (a category with no songs left falls back to modern)
        string[] order = { "modern", "classical", "soundtracks" };
        HashSet<string> has = tracks.Select(t => t.Category).ToHashSet();
        present = order.Where(c => c == "modern" || has.Contains(c)).ToList();
        category = present.Contains(wanted) ? wanted : "modern";
        string cat = category;
        List<LibTrack> pool = tracks.Where(t => t.Category == cat).ToList();
        if (cat == "classical") GuessWorks(pool);
        if (cat == "soundtracks")
        {
            foreach (LibTrack t in pool) FillSoundtrack(t);
            InferFranchises(pool);
        }

        // who an album belongs to, and what it is: composers and works for classical, franchises for soundtracks
        string GroupArtist(LibTrack t) => cat switch
        {
            "classical" => t.Composer.Length > 0 ? t.Composer : t.ArtistKey,
            // a franchise, else what it is for, else the album itself: never the album's artist under Franchises
            "soundtracks" => t.Franchise.Length > 0 ? t.Franchise : t.SoundtrackFor.Length > 0 ? t.SoundtrackFor : t.Album.Trim().Length > 0 ? t.Album.Trim() : t.ArtistKey,
            _ => t.ArtistKey,
        };
        bool IsWork(LibTrack t) => cat == "classical" && t.Work.Length > 0;   // every classical song has one (its tag, or read from its title)

        // 1) Álbuns: (artista do álbum, título). Se o MESMO título/artista aparece com tipos de lançamento diferentes
        //    (ex.: o "Album" e a "Compilation" com o mesmo nome), cada tipo vira um álbum separado.
        Dictionary<string, List<LibTrack>> byAlbum = new(StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack t in pool)
        {
            string key = GroupArtist(t) + "\u0001" + (IsWork(t) ? "\u0002" + t.Work : t.Album);
            if (!byAlbum.TryGetValue(key, out List<LibTrack>? list))
            {
                list = new List<LibTrack>();
                byAlbum[key] = list;
            }
            list.Add(t);
        }

        List<AlbumInfo> built = new();
        foreach ((string key, List<LibTrack> list) in byAlbum)
        {
            // the same title and artist from different media (a CD and a vinyl rip...), releases, editions or folders,
            // as the setting says: each one an album of its own
            int distinctTypes = list.Select(SplitKey).Where(x => x.Trim('\u0003').Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            string artistName = GroupArtist(list[0]);
            if (IsWork(list[0]))
            {
                built.Add(MakeWork(key, list, comparer, artistName));
            }
            else if (BundlesOn && list.Select(BundleKey).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2)
            {
                // the versions of one album: one entry in the lists, the others behind its version buttons
                List<AlbumInfo> versions = new();
                bool differByEdition = list.Select(t => t.ReleaseVersion.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2;
                foreach (IGrouping<string, LibTrack> group in list.GroupBy(BundleKey, StringComparer.OrdinalIgnoreCase)
                             .OrderBy(g => g.Key.Trim('\u0003').Length == 0 ? 0 : 1).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                {
                    AlbumInfo version = MakeAlbum(key + "\u0001v" + group.Key, group.ToList(), comparer, artistName);
                    version.VersionLabel = BundleLabel(group.Key, differByEdition);
                    string[] levels = group.Key.Split('\u0003');
                    version.VersionEdition = levels.Length > 0 ? levels[0] : "";
                    version.VersionMedia = levels.Length > 1 ? levels[1] : "";
                    version.VersionFormat = levels.Length > 2 ? levels[2] : "";
                    versions.Add(version);
                }
                foreach (AlbumInfo version in versions) version.Versions = versions;
                built.Add(versions[0]);
            }
            else if (distinctTypes >= 2)
            {
                foreach (IGrouping<string, LibTrack> group in list.GroupBy(SplitKey, StringComparer.OrdinalIgnoreCase))
                    built.Add(MakeAlbum(key + "\u0001" + group.Key, group.ToList(), comparer, artistName));
            }
            else
            {
                built.Add(MakeAlbum(key, list, comparer, artistName));
            }
        }

        // 2) Artistas: agrupam os álbuns
        Dictionary<string, ArtistEntry> byArtist = new(StringComparer.OrdinalIgnoreCase);
        foreach (AlbumInfo album in built)
        {
            if (!byArtist.TryGetValue(album.Artist, out ArtistEntry? artist))
            {
                artist = new ArtistEntry { Name = album.Artist };
                byArtist[album.Artist] = artist;
            }
            artist.Albums.Add(album);
            artist.TrackCount += album.Tracks.Count;
        }

        foreach (ArtistEntry artist in byArtist.Values)
        {
            artist.Albums.Sort((a, b) =>
            {
                int c = string.Compare(BlankLast(a.Year), BlankLast(b.Year), StringComparison.Ordinal);
                if (c != 0) return c;
                c = comparer.Compare(a.Title, b.Title);
                return c != 0 ? c : comparer.Compare(a.ReleaseType, b.ReleaseType);
            });
        }

        // classical: composers' years and periods, their works by form; soundtracks: each album's medium, a franchise's by medium
        foreach (AlbumInfo album in built)
        {
            // (the genre says the kind first: Opera, Symphony, Passion…; else the work's title)
            if (cat == "classical") album.Group = album.IsWork ? WorkStructure.FormOf(album.Tracks.Select(t => t.Genre).FirstOrDefault(g => g.Length > 0) ?? "", album.Title) : "";
            else if (cat == "soundtracks") album.Group = MediumOf(album.Tracks);
        }
        foreach (ArtistEntry artist in byArtist.Values)
        {
            artist.Kind = cat switch { "classical" => "composer", "soundtracks" => "franchise", _ => "artist" };
            if (cat == "classical" && composerYears.TryGetValue(artist.Name, out var years) && (years.Born > 0 || years.Died > 0))
            {
                artist.Born = years.Born;
                artist.Period = PeriodOf(years.Born, years.Died);
                artist.Info = (years.Born > 0 ? years.Born.ToString(CultureInfo.InvariantCulture) : "?") + "–" + (years.Died > 0 ? years.Died.ToString(CultureInfo.InvariantCulture) : "");
            }
            if (cat == "classical")
                artist.Albums.Sort((a, b) =>
                {
                    int c = Array.IndexOf(FormOrder, a.IsWork ? a.Group : "other").CompareTo(Array.IndexOf(FormOrder, b.IsWork ? b.Group : "other"));
                    return c != 0 ? c : comparer.Compare(a.Title, b.Title);
                });
            else if (cat == "soundtracks")
                artist.Albums.Sort((a, b) =>
                {
                    int c = MediumRank(a.Group).CompareTo(MediumRank(b.Group));
                    if (c != 0) return c;
                    c = string.Compare(BlankLast(a.Year), BlankLast(b.Year), StringComparison.Ordinal);
                    return c != 0 ? c : comparer.Compare(a.Title, b.Title);
                });
        }
        BuildSecond(cat, pool, comparer);

        artists = byArtist.Values.OrderBy(a => a.Name, comparer).ToList();
        albums = built
            .OrderBy(a => a.Artist, comparer)
            .ThenBy(a => BlankLast(a.Year), StringComparer.Ordinal)
            .ThenBy(a => a.Title, comparer)
            .ThenBy(a => a.ReleaseType, comparer)
            .ToList();
        tracksSorted = pool.OrderBy(t => t.DisplayTitle, comparer).ToList();
    }

    /// <summary>
    /// A classical song without a WORK tag gets its work, part and movement (number) from its title
    /// (Core/WorkStructure): "Symphony No. 5 in C minor, Op. 67: I. Allegro con brio" → the work, movement I "Allegro con
    /// brio"; "St Matthew Passion, BWV 244: Part One: No. 1 Chorus…" → the work, "Part One", number 1. A title that starts at
    /// a part or a number belongs to its album's work; a title with nothing in it is a work of its own, unless its album is
    /// one work (GuessWorks). A WORK tag that ends with a part ("…: Erster Teil") gives the part. Only shown: the tags are
    /// written when you choose to (the work's options).
    /// </summary>
    private static void GuessWork(LibTrack t)
    {
        if (t.Work.Length > 0 && !t.WorkGuessed)
        {
            if (t.Section.Length == 0 || t.SectionGuessed)
            {
                if (WorkStructure.SplitTrailingSection(t.Work) is { } inWork)
                {
                    t.Work = inWork.Work;
                    t.Section = inWork.Section;
                    t.SectionGuessed = true;
                }
                else if (t.Section.Length == 0 && WorkStructure.Parse(t.DisplayTitle, t.Composer, t.Artist, t.AlbumArtist).Section is { Length: > 0 } fromTitle)
                {
                    t.Section = fromTitle;
                    t.SectionGuessed = true;
                }
            }
            return;
        }
        string last = t.Composer.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        WorkStructure.Parsed p = WorkStructure.Parse(t.DisplayTitle, t.Composer, t.Artist, t.AlbumArtist, last);
        string work = p.Work ?? WorkStructure.AlbumWork(t.Album);
        if (work.Length == 0) work = t.DisplayTitle.Trim();
        t.Work = work;
        t.WorkGuessed = true;
        t.WorkLoose = p.Loose;
        if (p.Section.Length > 0 && (t.Section.Length == 0 || t.SectionGuessed))
        {
            t.Section = p.Section;
            t.SectionGuessed = true;
        }
        if (p.Name.Length > 0 && (t.MovementName.Length == 0 || t.MovementName == t.DisplayTitle)) t.MovementName = p.Name;
        if (t.Movement == 0) t.Movement = p.Number;
    }

    /// <summary>
    /// Every classical song's work (GuessWork), then by album: an album that is one work (a Passion, an opera, "Symphony
    /// No. 9, Op. 125") holds the songs whose titles had nothing but a name — they're its numbers, in the album's order;
    /// and a disc named as a part ("Part One", "Act II") gives its songs that part.
    /// </summary>
    private static void GuessWorks(IEnumerable<LibTrack> songs)
    {
        List<LibTrack> list = songs.Where(t => t.Category == "classical").ToList();
        foreach (LibTrack t in list) GuessWork(t);
        foreach (IGrouping<string, LibTrack> album in list.GroupBy(t => t.Album + "\u0001" + t.AlbumArtist, StringComparer.OrdinalIgnoreCase))
        {
            List<LibTrack> tracks = album.ToList();
            List<LibTrack> loose = tracks.Where(t => t.WorkGuessed && t.WorkLoose).ToList();
            if (loose.Count >= 2 && loose.Count * 2 >= tracks.Count && WorkStructure.AlbumIsOneWork(tracks[0].Album))
            {
                string work = WorkStructure.AlbumWork(tracks[0].Album);
                foreach (LibTrack t in loose)
                {
                    t.Work = work;
                    if (t.MovementName.Length == 0) t.MovementName = t.DisplayTitle.Trim();
                }
            }
            foreach (LibTrack t in tracks)
                if ((t.Section.Length == 0 || t.SectionGuessed) && t.DiscName.Length > 0 && WorkStructure.SectionOfDiscName(t.DiscName) is { } part)
                {
                    t.Section = part;
                    t.SectionGuessed = true;
                }
        }
    }

    /// <summary>The works and movements read from the titles of these songs, to write them into the tags (WORK, MOVEMENTNAME, MOVEMENT).</summary>
    public static Dictionary<string, Dictionary<string, string>> GuessedWorkTags(IEnumerable<LibTrack> songs)
    {
        Dictionary<string, Dictionary<string, string>> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack t in songs.Where(t => t.WorkGuessed || t.SectionGuessed))
        {
            Dictionary<string, string> tags = new() { ["work"] = t.Work };
            if (t.Section.Length > 0) tags["section"] = t.Section;
            if (t.MovementName.Length > 0) tags["movement_name"] = t.MovementName;
            if (t.Movement > 0) tags["movement"] = t.Movement.ToString(CultureInfo.InvariantCulture);
            result[t.Url] = tags;
        }
        return result;
    }

    private static int MediumRank(string medium) => medium switch { "games" => 0, "movies" => 1, "shows" => 2, _ => 3 };

    /// <summary>
    /// The second grouping of a category: classical performers (conductor, else the album artist) with their albums, and
    /// the albums themselves (not works); soundtrack composers with their albums.
    /// </summary>
    private void BuildSecond(string cat, List<LibTrack> pool, StringComparer comparer)
    {
        secondArtists = new();
        secondAlbums = new();
        if (cat == "modern") return;
        Dictionary<string, List<LibTrack>> byAlbum = new(StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack t in pool)
        {
            string key = t.ArtistKey + "\u0001" + t.Album;
            if (!byAlbum.TryGetValue(key, out List<LibTrack>? list)) byAlbum[key] = list = new();
            list.Add(t);
        }
        List<AlbumInfo> realAlbums = byAlbum.Select(kv => MakeAlbum("2\u0001" + kv.Key, kv.Value, comparer)).ToList();
        foreach (AlbumInfo album in realAlbums) if (cat == "soundtracks") album.Group = MediumOf(album.Tracks);
        string Who(LibTrack t) => cat == "classical"
            ? (t.Conductor.Length > 0 ? t.Conductor : t.ArtistKey)
            : (t.Composer.Length > 0 ? t.Composer : t.ArtistKey);
        Dictionary<string, ArtistEntry> people = new(StringComparer.OrdinalIgnoreCase);
        foreach (AlbumInfo album in realAlbums)
        {
            foreach (string name in album.Tracks.Select(Who).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!people.TryGetValue(name, out ArtistEntry? person)) people[name] = person = new ArtistEntry { Name = name, Kind = cat == "classical" ? "performer" : "st_composer" };
                person.Albums.Add(album);
                person.TrackCount += album.Tracks.Count(t => string.Equals(Who(t), name, StringComparison.OrdinalIgnoreCase));
            }
        }
        foreach (ArtistEntry person in people.Values)
            person.Albums.Sort((a, b) =>
            {
                int c = string.Compare(BlankLast(a.Year), BlankLast(b.Year), StringComparison.Ordinal);
                return c != 0 ? c : comparer.Compare(a.Title, b.Title);
            });
        secondArtists = people.Values.OrderBy(p => p.Name, comparer).ToList();
        secondAlbums = realAlbums.OrderBy(a => a.Artist, comparer).ThenBy(a => BlankLast(a.Year), StringComparer.Ordinal).ThenBy(a => a.Title, comparer).ToList();
    }

    private static AlbumInfo MakeAlbum(string key, List<LibTrack> list, StringComparer comparer, string? artistName = null)
    {
        LibTrack first = list[0];
        AlbumInfo album = new() { Key = key, Title = first.Album, Artist = artistName ?? first.ArtistKey };

        album.Tracks.AddRange(list);
        album.Tracks.Sort((a, b) =>
        {
            int c = a.DiscNo.CompareTo(b.DiscNo);
            if (c != 0) return c;
            c = a.TrackNo.CompareTo(b.TrackNo);
            return c != 0 ? c : comparer.Compare(a.DisplayTitle, b.DisplayTitle);
        });

        // O ano mais antigo dentre as faixas; o tipo de lançamento mais comum
        album.Year = list.Select(t => t.Year).Where(y => y.Length > 0).OrderBy(y => y, StringComparer.Ordinal).FirstOrDefault() ?? "";
        album.ReleaseType = list.Select(t => t.ReleaseType).Where(x => x.Length > 0)
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";

        // Discos: quantos existem e como se chamam
        // (only the discs that are here: a "disc 1 of 2" with disc 2 missing is one disc, shown without a "Disc 1" heading)
        int present = list.Select(t => Math.Max(1, t.DiscNo)).Distinct().Count();
        album.DiscCount = present > 1 ? Math.Max(present, list.Max(t => t.DiscNo)) : 1;
        foreach (LibTrack t in list)
        {
            if (t.DiscName.Length > 0 && !album.DiscNames.ContainsKey(t.DiscNo)) album.DiscNames[t.DiscNo] = t.DiscName;
        }

        // Capa: a 1ª faixa do álbum. Em álbuns de vários discos cada disco usa a capa da SUA primeira faixa
        // (discos podem ter imagens diferentes; se forem iguais, a imagem só se repete).
        string cover = album.CoverUrl;
        Dictionary<int, string> discCover = new();
        foreach (LibTrack t in album.Tracks)
        {
            if (!discCover.ContainsKey(t.DiscNo)) discCover[t.DiscNo] = t.Url;
            t.CoverUrl = album.DiscCount > 1 ? discCover[t.DiscNo] : cover;
        }
        return album;
    }

    /// <summary>
    /// A classical work: every recording of it in the library, each recording a section (in place of a disc) named by
    /// who plays it (conductor or performers · album · year), the movements in order inside it.
    /// </summary>
    private static AlbumInfo MakeWork(string key, List<LibTrack> list, StringComparer comparer, string composer)
    {
        LibTrack first = list[0];
        AlbumInfo work = new() { Key = key, Title = first.Work, Artist = composer, IsWork = true, Sections = new(StringComparer.OrdinalIgnoreCase) };
        var recordings = list.GroupBy(t => (t.Album + "\u0001" + t.AlbumArtist + "\u0001" + t.Conductor).ToLowerInvariant())
            .Select(g => g.ToList())
            .OrderBy(g => BlankLast(g.Select(t => t.Year).Where(y => y.Length > 0).DefaultIfEmpty("").Min() ?? ""), StringComparer.Ordinal)
            .ThenBy(g => g[0].Album, comparer)
            .ToList();
        int section = 0;
        foreach (List<LibTrack> recording in recordings)
        {
            section++;
            LibTrack r = recording[0];
            string who = r.Conductor.Length > 0 ? r.Conductor + (r.AlbumArtist.Length > 0 && r.AlbumArtist != r.Conductor ? " · " + r.AlbumArtist : "")
                       : r.AlbumArtist.Length > 0 ? r.AlbumArtist : r.Artist;
            string year = recording.Select(t => t.Year).Where(y => y.Length > 0).DefaultIfEmpty("").Min() ?? "";
            work.DiscNames[section] = string.Join(" · ", new[] { who, r.Album, year }.Where(x => x.Length > 0));
            foreach (LibTrack t in recording) work.Sections[t.Url] = section;
        }
        work.Tracks.AddRange(list);
        work.Tracks.Sort((a, b) =>
        {
            int c = work.SectionOf(a).CompareTo(work.SectionOf(b));
            if (c != 0) return c;
            // a work in parts (acts whose numbers may start again): the album's order
            if (a.Section.Length > 0 || b.Section.Length > 0)
            {
                c = a.DiscNo.CompareTo(b.DiscNo);
                if (c != 0) return c;
                c = a.TrackNo.CompareTo(b.TrackNo);
                if (c != 0) return c;
            }
            c = (a.Movement > 0 && b.Movement > 0 ? a.Movement.CompareTo(b.Movement) : 0);
            if (c != 0) return c;
            c = a.DiscNo.CompareTo(b.DiscNo);
            if (c != 0) return c;
            c = a.TrackNo.CompareTo(b.TrackNo);
            return c != 0 ? c : comparer.Compare(a.DisplayTitle, b.DisplayTitle);
        });
        work.Year = list.Select(t => t.Year).Where(y => y.Length > 0).OrderBy(y => y, StringComparer.Ordinal).FirstOrDefault() ?? "";
        work.DiscCount = Math.Max(1, section);
        // each recording shows its own album's cover
        Dictionary<int, string> sectionCover = new();
        foreach (LibTrack t in work.Tracks)
        {
            int s = work.SectionOf(t);
            if (!sectionCover.ContainsKey(s)) sectionCover[s] = t.Url;
            t.CoverUrl = sectionCover[s];
        }
        return work;
    }
}
