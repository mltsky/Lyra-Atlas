using System.Text.Json.Serialization;

namespace HtpcVideo;

/// <summary>What a library entry is.</summary>
public enum VideoKind { Movie, Episode, Disc, Other, Anime, MusicVideo, Live, MusicDvd }

/// <summary>Which app the library belongs to: Music Player (music: DVDs, music videos, live shows) or Media Center.</summary>
public enum LibraryMode { Music, Movies }

/// <summary>What a folder holds (chosen when it is added; changes how names are read and where information comes from).</summary>
public enum FolderKind { Auto, Movies, Shows, Anime, MusicDvd, MusicVideos, Live }

/// <summary>A folder of the library and what it holds.</summary>
public sealed class VideoFolder
{
    public string Path { get; set; } = "";
    public FolderKind Kind { get; set; }
    public string? Name { get; set; }   // a name of your own for the folder (shown in the folder lists; the folder isn't renamed)

    [System.Text.Json.Serialization.JsonIgnore] public string Label => string.IsNullOrWhiteSpace(Name) ? Path : Name!;
}

/// <summary>A song of the music library linked to a video (a music video, a live performance, a DVD).</summary>
public sealed class SongLink
{
    public string Url { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";

    [JsonIgnore] public string Label => string.IsNullOrWhiteSpace(Artist) ? Title : Artist + " – " + Title;
}

/// <summary>How a part is played: a normal file, a DVD/Blu-ray folder, a disc image or a disc in a drive.</summary>
public enum SourceKind { File, DvdFolder, BluRayFolder, Iso, Drive }

/// <summary>One playable piece of an entry (CD1 / CD2, Disc 1 / Disc 2, or the only file).</summary>
public sealed class VideoPart
{
    public string Path { get; set; } = "";
    public SourceKind Source { get; set; }
    public string Label { get; set; } = "";

    public bool Exists()
    {
        try { return IsDisc ? Directory.Exists(Path) || File.Exists(Path) : File.Exists(Path); }
        catch { return false; }
    }

    [JsonIgnore] public bool IsDisc => Source is SourceKind.DvdFolder or SourceKind.BluRayFolder or SourceKind.Iso or SourceKind.Drive;
}

/// <summary>A movie, an episode, a disc (with one or more parts) or any other video.</summary>
public sealed class VideoItem
{
    public string Id { get; set; } = "";
    public VideoKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string? OriginalTitle { get; set; }   // the title in its own language/script (映画, 드라마...)
    public string? Artist { get; set; }          // music videos, live shows, music DVDs
    public VideoKind? UserKind { get; set; }      // category chosen by hand for this video (wins over the folder's)
    public List<SongLink> Songs { get; set; } = new();
    public string? SetName { get; set; }         // videos joined into one entry (a "set"): inside it you pick which one to play
    public int? Year { get; set; }
    public string? Show { get; set; }
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public string? EpisodeTitle { get; set; }
    public List<VideoPart> Parts { get; set; } = new();
    public string Folder { get; set; } = "";
    public string Root { get; set; } = "";
    public DateTime Added { get; set; } = DateTime.Now;

    // ---- information from the internet / .nfo files
    public string? Plot { get; set; }
    public string? Tagline { get; set; }
    public double? Rating { get; set; }
    public string? RatingSource { get; set; }
    public List<string> Genres { get; set; } = new();
    public string? Director { get; set; }
    public List<string> Cast { get; set; } = new();
    public int? RuntimeMin { get; set; }
    public string? Collection { get; set; }
    public string? Poster { get; set; }      // local file
    public string? Fanart { get; set; }      // local file
    public string? TmdbId { get; set; }
    public string? ImdbId { get; set; }
    public string? TvmazeId { get; set; }
    public string? AnilistId { get; set; }
    public string? MalId { get; set; }
    public string? MetaSource { get; set; }  // which site(s) the information came from
    public bool Scraped { get; set; }        // tried already (found or not)
    public bool Locked { get; set; }         // the user fixed the match by hand: a rescan does not overwrite it

    // ---- user's own organization
    public List<string> Tags { get; set; } = new();

    // ---- playback state
    public long ResumeMs { get; set; }
    public int ResumePart { get; set; }
    public int ResumeTitle { get; set; } = -1;   // DVD/Blu-ray title being watched
    public bool Watched { get; set; }
    public bool Favorite { get; set; }
    public bool PosterIsFrame { get; set; }   // the cover is a frame of the video (made automatically): a real cover replaces it
    public bool FrameTried { get; set; }
    public int? CollectionOrder { get; set; }   // its place in its collection, chosen by hand (null: by year)
    public int? SetOrder { get; set; }          // its place in its set, chosen by hand (null: by year and title)
    public Dictionary<string, string>? ChapterNames { get; set; }   // chapters renamed by hand ("part:title:chapter" → name), only in the library, never in the file
    public string? ShowJoinedFrom { get; set; } // its show was joined into another by hand: the show it had before (to separate them again)
    public string? Extra { get; set; }          // a show's extra, not an episode: ova | special | op | ed | pv | extra (see VideoLibrary.AssignExtras)
    public int PlayCount { get; set; }
    public DateTime? LastPlayed { get; set; }

    public string? VolumeLabel { get; set; }             // discs in a drive: the disc's label (to know it next time)
    [JsonIgnore] public bool Missing { get; set; }       // a disc that is not in the drive now, or a folder that cannot be reached

    /// <summary>The category in use: the one chosen by hand, otherwise the one from the folder and the file name.</summary>
    [JsonIgnore] public VideoKind EffectiveKind => UserKind ?? Kind;

    [JsonIgnore] public bool IsSeries => EffectiveKind is VideoKind.Episode or VideoKind.Anime && Show != null && Episode != null;

    [JsonIgnore] public bool IsMusic => EffectiveKind is VideoKind.MusicVideo or VideoKind.Live or VideoKind.MusicDvd;

    [JsonIgnore]
    public string DisplayTitle => IsSeries
        ? $"{Show}  " + (Season != null && Season > 0 ? $"S{Season:00}E{Episode:00}" : $"#{Episode}") + (string.IsNullOrWhiteSpace(EpisodeTitle) ? "" : "  " + EpisodeTitle)
        : IsMusic && !string.IsNullOrWhiteSpace(Artist) ? $"{Artist} – {Title}"
        : Year != null ? $"{Title} ({Year})" : Title;

    /// <summary>The title as the settings ask: translated (default) or in its own language.</summary>
    public string TitleFor(bool original) => original && !string.IsNullOrWhiteSpace(OriginalTitle) ? OriginalTitle! : Title;

    /// <summary>
    /// The title as the settings ask: translated, original, or both (like the romanized names of the music player):
    /// "original_translated" gives 千と千尋の神隠し (Spirited Away), "translated_original" Spirited Away (千と千尋の神隠し).
    /// </summary>
    public string TitleFor(string mode) => VideoSettings.Combine(Title, OriginalTitle, mode);

    [JsonIgnore] public bool HasDisc => Parts.Any(p => p.IsDisc);
    [JsonIgnore] public bool InProgress => ResumeMs > 30_000 && !Watched;
}

/// <summary>A TV show (shared information for its episodes).</summary>
public sealed class VideoShow
{
    public string Name { get; set; } = "";
    public string? DisplayName { get; set; }      // the name the sites use (the folder name may be romanized or short)
    public string? OriginalName { get; set; }
    public string? AnilistId { get; set; }
    public string? MalId { get; set; }
    public bool Anime { get; set; }
    public int? Year { get; set; }
    public string? Plot { get; set; }
    public string? Poster { get; set; }
    public string? Fanart { get; set; }
    public double? Rating { get; set; }
    public List<string> Genres { get; set; } = new();
    public string? TmdbId { get; set; }
    public string? TvmazeId { get; set; }
    public string? ImdbId { get; set; }
    public bool Scraped { get; set; }
    public bool Locked { get; set; }
    public bool NamesByHand { get; set; }                         // the names were edited: a download does not change them
    public Dictionary<int, string> SeasonPosters { get; set; } = new();   // a season's own cover (chosen by hand or downloaded)
    public Dictionary<int, string> SeasonNames { get; set; } = new();     // a season's own name ("Part 2", "Final Season"...)
}

/// <summary>An artist of the music videos, live performances and DVDs (Music Player): photo and backdrop from TheAudioDB.</summary>
public sealed class VideoArtist
{
    public string Name { get; set; } = "";
    public string? Thumb { get; set; }
    public string? Fanart { get; set; }
    public string? Genre { get; set; }
    public string? Bio { get; set; }
    public bool Scraped { get; set; }
}

/// <summary>A search result offered when the user fixes a wrong match.</summary>
public sealed record MatchCandidate(string Source, string Id, string Title, int? Year, string? Overview, string? PosterUrl, bool Tv, string? OriginalTitle = null)
{
    public string Label => (Year != null ? $"{Title} ({Year})" : Title)
        + (!string.IsNullOrWhiteSpace(OriginalTitle) && OriginalTitle != Title ? "  " + OriginalTitle : "")
        + "  ·  " + Source;
}

/// <summary>Settings of the video part. Saved next to the library, so the player and the movie app share them.</summary>
public sealed class VideoSettings
{
    public List<VideoFolder> Folders { get; set; } = new();

    /// <summary>A DVD or Blu-ray opens its own menu (off: its film starts straight away).</summary>
    public bool DvdMenu { get; set; } = true;

    /// <summary>Videos hidden from the library by hand (their file paths): a rescan leaves them out.</summary>
    public List<string> Hidden { get; set; } = new();
    public string AudioDbKey { get; set; } = "123";            // TheAudioDB (music videos): "123" is the free public key
    public bool UseAniList { get; set; } = true;
    public bool OriginalTitles { get; set; }                   // (old setting: kept to read older files; TitleMode replaces it)
    public string TitleMode { get; set; } = "";                // translated | original | original_translated | translated_original

    /// <summary>How titles show: translated, in their own language (日本語, 한국어, 中文...), or both.</summary>
    [JsonIgnore]
    public string Titles
    {
        get => TitleMode is "translated" or "original" or "original_translated" or "translated_original" ? TitleMode : OriginalTitles ? "original" : "translated";
        set { TitleMode = value; OriginalTitles = value == "original"; }
    }

    public static readonly string[] TitleModes = { "translated", "original", "original_translated", "translated_original" };

    /// <summary>A translated name and its original as a title mode asks (the original alone is used only when it differs).</summary>
    public static string Combine(string translated, string? original, string mode)
    {
        string? o = string.IsNullOrWhiteSpace(original) || string.Equals(original.Trim(), translated.Trim(), StringComparison.OrdinalIgnoreCase) ? null : original.Trim();
        if (o == null) return translated;
        return mode switch
        {
            "original" => o,
            "original_translated" => $"{o} ({translated})",
            "translated_original" => $"{translated} ({o})",
            _ => translated,
        };
    }

    /// <summary>
    /// A title in two parts, for a big title with a smaller second name: the name the mode puts first, and the other one
    /// when the mode shows both (null when there is only one, or both are the same).
    /// </summary>
    public static (string Main, string? Second) TitleParts(string translated, string? original, string mode)
    {
        string? o = string.IsNullOrWhiteSpace(original) || string.Equals(original.Trim(), translated.Trim(), StringComparison.OrdinalIgnoreCase) ? null : original.Trim();
        if (o == null) return (translated, null);
        return mode switch
        {
            "original" => (o, null),
            "original_translated" => (o, translated),
            "translated_original" => (translated, o),
            _ => (translated, null),
        };
    }

    // Media Center: library tabs and home screen buttons turned off ("favorites", "anime", ...)
    public List<string> HiddenTabs { get; set; } = new();
    public string TmdbKey { get; set; } = "";
    public string OmdbKey { get; set; } = "";
    public string FanartKey { get; set; } = "";
    public bool BackgroundPlay { get; set; } = true;
    public bool BackgroundPlayMovies { get; set; }               // Media Center: Back keeps the video playing (the mini mode can show it)

    /// <summary>Back keeps the video playing, in this app (Music Player: on by default; Media Center: off).</summary>
    public bool KeepPlaying(LibraryMode mode) => mode == LibraryMode.Music ? BackgroundPlay : BackgroundPlayMovies;
    public void SetKeepPlaying(LibraryMode mode, bool on) { if (mode == LibraryMode.Music) BackgroundPlay = on; else BackgroundPlayMovies = on; }
    public bool MiniVideo { get; set; } = true;                  // in the background: a small floating picture (off: sound only)
    // Picture sources, per kind of video: their order (first = asked first, and its picture is taken when downloading
    // information) and the ones turned off ("dvd:itunes").
    public Dictionary<string, List<string>> SourceOrder { get; set; } = new();
    public List<string> SourcesOff { get; set; } = new();

    public static readonly Dictionary<string, string[]> DefaultSources = new()
    {
        ["music"] = new[] { "caa", "discogs", "fanart", "audiodb", "deezer", "itunes", "tmdb", "wikipedia" },
        ["dvd"] = new[] { "discogs", "caa", "tmdb", "fanart", "audiodb", "itunes", "deezer", "tvdb", "imdb", "wikipedia" },
        ["movies"] = new[] { "tmdb", "fanart", "tvdb", "imdb", "itunes", "wikipedia" },
    };

    /// <summary>The sources of a kind, in the user's order (sources added in a new version come at the end).</summary>
    public List<string> Sources(string category)
    {
        string[] all = DefaultSources.TryGetValue(category, out string[]? d) ? d : DefaultSources["movies"];
        List<string> order = SourceOrder.TryGetValue(category, out List<string>? saved) ? saved.Where(all.Contains).Distinct().ToList() : new();
        order.AddRange(all.Where(id => !order.Contains(id)));
        return order;
    }

    public bool SourceOn(string category, string id) => !SourcesOff.Contains(category + ":" + id);

    public string DiscogsToken { get; set; } = "";             // discogs.com → Settings → Developers → personal access token
    public string TvdbKey { get; set; } = "";                  // thetvdb.com → API key (v4)
    public string TvdbPin { get; set; } = "";                  // only for user-supported keys
    public string OpenSubtitlesKey { get; set; } = "";
    public string OpenSubtitlesUser { get; set; } = "";
    public string OpenSubtitlesPassword { get; set; } = "";
    public bool UseNfo { get; set; } = true;
    public bool UseWikipedia { get; set; } = true;
    public bool UseTvmaze { get; set; } = true;
    public bool UseImdb { get; set; } = true;                   // IMDb's search suggestions (no key): IMDb id, year, poster
    public bool SearchTranslated { get; set; }                  // look information up by the translated name (幻之光 (Maborosi) → "Maborosi")
    public string SeasonGroups { get; set; } = "several";       // opening a show: its seasons first when it has several | always | off (episodes)
    public bool SearchWithYear { get; set; } = true;            // the year after the title in the searches offered (information, covers)
    public string PosterSize { get; set; } = "medium";          // the library's covers: tiny | smaller | small | medium | large | larger | huge | giant
    public List<string> InfoHidden { get; set; } = new();       // what the information under a title leaves out (see InfoFields)

    /// <summary>What the information under a title can show (the library's details and Media Center' home screen).</summary>
    public static readonly string[] InfoFields = { "year", "kind", "episode", "runtime", "rating", "genres", "director", "file", "progress", "watched", "other_title", "plot" };

    public bool ShowsInfo(string field) => !InfoHidden.Contains(field);

    public static readonly string[] PosterSizes = { "tiny", "smaller", "small", "medium", "large", "larger", "huge", "giant" };

    /// <summary>A cover's width in the library for the size chosen.</summary>
    [JsonIgnore]
    public double PosterWidth => PosterSize switch
    {
        "tiny" => 110, "smaller" => 130, "small" => 155, "large" => 225, "larger" => 265, "huge" => 315, "giant" => 400, _ => 190,
    };
    public string EpisodeLabel { get; set; } = "sxe";           // sxe (1x01) | episode (Episode 1 - Title) | e (E01) | ep (EP1) | dot (1.)
    public string MetaLanguage { get; set; } = "en-US";        // TMDB language
    public string SubtitleLanguages { get; set; } = "en";       // "en,pt-BR": subtitle search order
    public string AudioLanguage { get; set; } = "";             // preferred audio track ("" = disc default)
    public string SubtitleLanguage { get; set; } = "";          // preferred subtitle track ("" = none)
    public string DiscStart { get; set; } = "menu";              // menu (the disc's own menu, like a DVD player) | ask (choose a part: Kodi's "simplified menu") | main (longest title)
    public int SettingsVersion { get; set; }                       // 2: discs start in their own menu
    public int MinTitleSeconds { get; set; } = 120;             // titles shorter than this are hidden from the part list
    public bool HardwareDecoding { get; set; } = true;
    public int SubtitleScale { get; set; } = 100;               // percent
    public string SubtitleLook { get; set; } = "outline";       // outline | box | yellow
    public bool ResumeAsk { get; set; } = true;
    public bool AutoScrape { get; set; } = true;
    public bool ScanDrives { get; set; } = true;
    public int Volume { get; set; } = 100;
    public string LibraryView { get; set; } = "posters";        // posters | list
    public string Sort { get; set; } = "title";                 // title | artist | year | added | rating | played
    public bool GroupByArtist { get; set; }                     // Music Player: one tile per artist in the music tabs
    public string NoCover { get; set; } = "frame";              // videos without a cover: frame (a picture from the video) | none
    public bool WatchedMarks { get; set; } = true;              // the ✓ on watched videos
    public string ArtistShape { get; set; } = "auto";
    public string VideoShape { get; set; } = "auto";            // the videos' pictures in the music tabs: the same choices           // artists' pictures on the Videos page: auto | square | wide (16:9) | dvd (DVD case)
    public List<string> NoJoinFolders { get; set; } = new();    // folders whose "Part 1 / Disc 2" files stay separate videos
    public List<string> SkipScanKinds { get; set; } = new();    // categories (VideoKind names) the scan leaves out
    public List<string> SkipInfoKinds { get; set; } = new();    // categories no information is looked up for
    public bool InfoFiles { get; set; } = true;                 // a hidden ".<video name>.htpc.json" next to each video with its information
    public string OrganizeRoot { get; set; } = "";              // where "Organize the files" moves them ("" = the folder's own root)
    public string OrganizePattern { get; set; } = "{category}/{artist}/{release}";
}
