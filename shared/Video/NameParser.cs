using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HtpcVideo;

/// <summary>Turns file, folder and disc names into a clean title, year, season and episode.</summary>
public static class NameParser
{
    public sealed record Parsed(string Title, int? Year, string? Show, int? Season, int? Episode, string? EpisodeTitle);

    private static readonly Regex YearRx = new(@"[\(\[\s\.]((?:19|20)\d{2})(?:[\)\]\s\.]|$)", RegexOptions.Compiled);
    private static readonly Regex EpisodeRx = new(@"(?i)(?:^|[\s\._\-\[])s(\d{1,2})[\s\._\-]*e(\d{1,3})(?:[\s\._\-]*e\d{1,3})*", RegexOptions.Compiled);
    private static readonly Regex EpisodeXRx = new(@"(?i)(?:^|[\s\._\-\[])(\d{1,2})x(\d{2,3})(?:[\s\._\-\]]|$)", RegexOptions.Compiled);
    private static readonly Regex SeasonFolderRx = new(@"(?i)^(?:season|series|temporada|staffel|saison)[\s\._\-]*(\d{1,2})$|^s(\d{1,2})$", RegexOptions.Compiled);

    /// <summary>"Movie CD1", "Movie - Part 2", "Movie Disc 1": the part marker and its number.</summary>
    public static readonly Regex PartRx = new(@"(?i)(?:^|[\s\._\-\(\[]+)(?:cd|dvd|disc|disk|part|pt|parte|disco)[\s\._\-]*([0-9]{1,2}|[a-d])[\)\]]?(?=[\s\._\-\)\]]|$)", RegexOptions.Compiled);

    private static readonly string[] Junk =
    {
        "2160p", "1080p", "1080i", "720p", "576p", "480p", "4k", "uhd", "hdr", "hdr10", "dv", "dolby vision", "bluray", "blu-ray", "bdrip", "brrip", "bdremux", "remux",
        "dvdrip", "dvd5", "dvd9", "dvdr", "dvdscr", "hdtv", "webrip", "web-dl", "webdl", "web", "hdrip", "x264", "x265", "h264", "h.264", "h265", "h.265", "hevc", "avc",
        "xvid", "divx", "aac", "ac3", "dts", "dts-hd", "truehd", "atmos", "ddp5", "dd5", "5.1", "7.1", "10bit", "proper", "repack", "extended", "unrated", "uncut",
        "directors cut", "director's cut", "remastered", "imax", "limited", "internal", "multi", "dual", "dubbed", "subbed", "ntsc", "pal", "complete",
    };

    public static Parsed Parse(string name, string? parentFolder = null, string? grandParent = null)
    {
        string text = Clean(name);

        // ---- TV episode
        Match ep = EpisodeRx.Match(" " + text);
        Match epx = ep.Success ? ep : EpisodeXRx.Match(" " + text);
        if (epx.Success)
        {
            int season = int.Parse(epx.Groups[1].Value, CultureInfo.InvariantCulture);
            int episode = int.Parse(epx.Groups[2].Value, CultureInfo.InvariantCulture);
            string before = (" " + text)[..epx.Index].Trim(' ', '-', '.', '_');
            string after = (" " + text)[(epx.Index + epx.Length)..];
            string? epTitle = CutJunk(after).Trim(' ', '-', '.', '_');
            if (epTitle.Length == 0) epTitle = null;

            string show = CutJunk(before).Trim(' ', '-');
            if (show.Length == 0)
            {
                // "Show/Season 1/S01E02.mkv" or "Show/S01E02.mkv"
                string? folder = parentFolder;
                if (folder != null && SeasonFolderRx.IsMatch(folder.Trim())) folder = grandParent;
                show = folder != null ? CutJunk(Clean(folder)).Trim() : "Unknown show";
            }
            (string showTitle, int? showYear) = SplitYear(show);
            return new Parsed(showTitle, showYear, showTitle, season, episode, epTitle);
        }

        // ---- 第3話 / 第3集 / 3화 (Japanese, Chinese, Korean episode numbers)
        Match cjk = CjkEpisodeRx.Match(text);
        if (cjk.Success)
        {
            int number = int.Parse(cjk.Groups["n"].Value, CultureInfo.InvariantCulture);
            string before = text[..cjk.Index];
            int season = SeasonIn(before, out string withoutSeason) ?? 1;
            string show = CutJunk(withoutSeason).Trim(' ', '-', '.', '_');
            if (show.Length == 0) show = FolderShow(parentFolder, grandParent);
            return new Parsed(Pretty(show), null, Pretty(show), season, number, null);
        }

        // ---- movie
        text = PartRx.Replace(text, " ");
        (string title, int? year) = SplitYear(text);
        title = CutJunk(title).Trim(' ', '-', '.', '_');
        if (title.Length == 0) title = Clean(name);
        return new Parsed(Pretty(title), year, null, null, null, null);
    }

    private static readonly Regex CjkEpisodeRx = new(@"(?:第\s*(?<n>\d{1,4})\s*[話话集回]|(?<n>\d{1,4})\s*(?:화|회|話|话|集))", RegexOptions.Compiled);
    private static readonly Regex CjkSeasonRx = new(@"(?i)(?:第\s*(\d{1,2})\s*(?:季|期|シーズン|部)|シーズン\s*(\d{1,2})|시즌\s*(\d{1,2})|(?:season|series)\s*(\d{1,2})|\bs(\d{1,2})\b|(\d{1,2})(?:st|nd|rd|th)\s+season)", RegexOptions.Compiled);
    private static readonly Regex AnimeEpisodeRx = new(@"(?i)(?:\s-\s*|\s(?:ep|episode|e|#)\.?\s*|\s)(?<n>\d{1,4})(?:v\d)?(?:\s*(?:end|final))?(?=\s*(?:[\(\[\-]|$))", RegexOptions.Compiled);
    private static readonly Regex MusicTagRx = new(@"(?i)[\(\[](?:[^\)\]]*(?:official|video|audio|lyric|lyrics|visualizer|mv|m/v|4k|hd|hq|1080p|720p|remaster(?:ed)?|clip|vevo)[^\)\]]*)[\)\]]", RegexOptions.Compiled);
    private static readonly Regex LiveRx = new(@"(?i)\b(?:live|ao vivo|en vivo|unplugged|concert|show|tour|ライブ|演唱会|콘서트)\b", RegexOptions.Compiled);

    /// <summary>A season number in a piece of name ("第2期", "Season 2", "S2", "2nd Season", "시즌 2"), and the text without it.</summary>
    private static int? SeasonIn(string text, out string rest)
    {
        Match m = CjkSeasonRx.Match(text);
        if (!m.Success)
        {
            rest = text;
            return null;
        }
        rest = (text[..m.Index] + " " + text[(m.Index + m.Length)..]).Trim();
        for (int g = 1; g < m.Groups.Count; g++)
            if (m.Groups[g].Success && int.TryParse(m.Groups[g].Value, out int n)) return n;
        return null;
    }

    private static string FolderShow(string? parentFolder, string? grandParent)
    {
        string? folder = parentFolder;
        if (folder != null && (SeasonFolderRx.IsMatch(folder.Trim()) || CjkSeasonRx.IsMatch(folder.Trim()) && folder.Trim().Length <= 12)) folder = grandParent;
        return folder != null ? CutJunk(Clean(folder)).Trim() : "Unknown";
    }

    /// <summary>
    /// Anime file names: "[SubsPlease] Sousou no Frieren - 05 (1080p) [ABCD].mkv", "Show S2 - 05", "Show 2nd Season - 05v2",
    /// "Show 第05話", "Show EP05". The episode number is usually counted from the first episode of the season.
    /// Files with no number are anime movies.
    /// </summary>
    public static Parsed ParseAnime(string name, string? parentFolder = null, string? grandParent = null)
    {
        Parsed tv = Parse(name, parentFolder, grandParent);
        if (tv.Season != null) return tv;   // S01E05 or 第5話 already understood

        string text = Clean(name);
        text = Regex.Replace(text, @"\([^\)]*\)", m => YearRx.IsMatch(" " + m.Value + " ") ? m.Value : " ");   // (1080p) (BD) (x265)
        text = Regex.Replace(text, @"\s{2,}", " ").Trim();
        MatchCollection eps = AnimeEpisodeRx.Matches(" " + text);
        Match? ep = eps.Count > 0 ? eps[^1] : null;   // the last number: "Mob Psycho 100 - 05" is episode 5
        if (ep != null)
        {
            int number = int.Parse(ep.Groups["n"].Value, CultureInfo.InvariantCulture);
            string before = (" " + text)[..ep.Index].Trim(' ', '-', '_');
            bool looksLikeYear = number is >= 1900 and <= 2100 && before.Length > 0 && !(" " + text)[ep.Index..].TrimStart().StartsWith("-");
            if (!looksLikeYear)
            {
                int season = SeasonIn(before, out string withoutSeason) ?? 1;
                string show = CutJunk(withoutSeason).Trim(' ', '-', '_');
                if (show.Length == 0) show = FolderShow(parentFolder, grandParent);
                return new Parsed(Pretty(show), null, Pretty(show), season, number, null);
            }
        }
        return Parse(name, parentFolder, grandParent);   // an anime movie
    }

    /// <summary>Music videos and live shows: "Artist - Title (Official Video)", "Artist - Title (Live at Wembley 1986)".</summary>
    /// <summary>
    /// Folder names that say what's inside, not who: "Live Performances", "DVDs", "Music Videos"... A video in
    /// "Artist\Live Performances\x.mkv" belongs to "Artist", not to "Live Performances".
    /// </summary>
    private static readonly HashSet<string> CategoryFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "live", "lives", "live performances", "live performance", "performances", "concert", "concerts", "videos", "video",
        "music videos", "music video", "mv", "mvs", "pv", "pvs", "clips", "dvd", "dvds", "blu-ray", "blu-rays", "bluray", "bd", "bds",
        "tv", "tv performances", "tv appearances", "appearances", "bonus", "extras", "misc", "miscellaneous", "other", "others",
        "specials", "special", "documentaries", "documentary", "interviews", "singles", "albums", "making of", "festivals", "festival",
        "ライブ", "ライヴ", "コンサート", "映像", "라이브", "콘서트", "뮤직비디오",
    };

    public static bool IsCategoryFolder(string? name) => name != null && CategoryFolders.Contains(name.Trim());

    public static (string? Artist, string Title, int? Year, bool Live) ParseMusic(string name, string? parentFolder, bool parentIsRoot, string? grandParent = null)
    {
        // "Artist\Live Performances\x.mkv": the artist is the folder above the category folder
        if (IsCategoryFolder(parentFolder))
        {
            bool usable = !string.IsNullOrWhiteSpace(grandParent) && !IsCategoryFolder(grandParent) && !parentIsRoot;
            parentFolder = usable ? grandParent : null;
            if (!usable) parentIsRoot = true;
        }
        string t = name;
        string ext = Path.GetExtension(t);
        if (ext.Length is > 1 and <= 5 && !ext.Contains(' ')) t = t[..^ext.Length];
        t = t.Normalize(NormalizationForm.FormKC).Replace('_', ' ');
        bool live = LiveRx.IsMatch(t);
        t = MusicTagRx.Replace(t, " ");
        t = Regex.Replace(t, @"^\s*\d{1,3}\s*[\.\-]\s+", "");   // "03 - Artist - Title"
        t = Regex.Replace(t, @"\s{2,}", " ").Trim();

        int? year = null;
        Match y = YearRx.Match(" " + t + " ");
        if (y.Success) year = int.Parse(y.Groups[1].Value, CultureInfo.InvariantCulture);

        string? artist = null;
        string title = t;
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash < 0) dash = t.IndexOf(" – ", StringComparison.Ordinal);
        if (dash > 0)
        {
            artist = t[..dash].Trim();
            title = t[(dash + 3)..].Trim();
        }
        else if (!parentIsRoot && !string.IsNullOrWhiteSpace(parentFolder))
        {
            artist = parentFolder!.Trim();   // "Artist\Title.mp4"
        }
        title = title.Trim(' ', '-', '.');
        if (title.Length == 0) title = t;
        return (artist, title, year, live);
    }

    /// <summary>Which writing system a title is in: "ja" (kana), "ko" (hangul), "zh" (only Chinese characters), or null (Latin...).</summary>
    public static string? ScriptLanguage(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        bool han = false;
        foreach (char c in text)
        {
            if (c is >= '\u3040' and <= '\u30FF') return "ja";            // hiragana, katakana
            if (c is >= '\uAC00' and <= '\uD7AF' or >= '\u1100' and <= '\u11FF') return "ko";   // hangul
            if (c is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF') han = true;
            if (c is >= '\u0E00' and <= '\u0E7F') return "th";
        }
        return han ? "zh" : null;
    }

    /// <summary>Season number from a folder name ("Season 2", "S02"), or null.</summary>
    public static int? SeasonOfFolder(string folder)
    {
        Match m = SeasonFolderRx.Match(folder.Trim());
        if (!m.Success) return null;
        string v = m.Groups[1].Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : m.Groups[2].Value;
        return int.TryParse(v, out int n) ? n : null;
    }

    /// <summary>Name with the part marker taken out (to group CD1 / CD2 together).</summary>
    public static string WithoutPart(string name, out string? part)
    {
        Match m = PartRx.Match(name);
        if (!m.Success)
        {
            part = null;
            return name;
        }
        part = m.Groups[1].Value.ToUpperInvariant();
        return (name[..m.Index] + name[(m.Index + m.Length)..]).Trim(' ', '-', '.', '_').ToLowerInvariant();
    }

    /// <summary>A disc volume label ("THE_MATRIX_D1") as a title ("The Matrix").</summary>
    public static string FromVolumeLabel(string label)
    {
        string t = label.Replace('_', ' ').Trim();
        t = Regex.Replace(t, @"(?i)\s+(d|disc|disk)\s*\d$", "");
        t = Regex.Replace(t, @"(?i)\s+(ws|fs|ntsc|pal|r[1-6])$", "");
        return Pretty(t);
    }

    private static string Clean(string name)
    {
        string t = name;
        string ext = Path.GetExtension(t);
        if (ext.Length is > 1 and <= 5 && !ext.Contains(' ')) t = t[..^ext.Length];
        // Full-width letters and numbers (ＡＢＣ１２３) become normal ones; CJK title brackets go, tag brackets go with what is inside
        t = t.Normalize(NormalizationForm.FormKC);
        t = Regex.Replace(t, @"【[^】]*】", " ");
        t = Regex.Replace(t, "[「」『』《》〈〉]", " ");
        t = Regex.Replace(t, @"\[[^\]]*\]", m => YearRx.IsMatch(" " + m.Value + " ") ? m.Value : " ");   // [release group] (keeps [1999])
        t = t.Replace('.', ' ').Replace('_', ' ');
        t = Regex.Replace(t, @"\s{2,}", " ");
        return t.Trim();
    }

    private static (string Title, int? Year) SplitYear(string text)
    {
        MatchCollection all = YearRx.Matches(" " + text + " ");
        if (all.Count == 0) return (text.Trim(), null);
        // the last year in the name ("2001 A Space Odyssey 1968" -> 1968), unless it is the whole title
        Match last = all[^1];
        int index = Math.Max(0, last.Index - 1);
        string before = text[..Math.Min(index, text.Length)].Trim(' ', '(', '[', '-');
        if (before.Length == 0) return (text.Trim(), null);
        return (before, int.Parse(last.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    private static string CutJunk(string text)
    {
        string lower = " " + text.ToLowerInvariant() + " ";
        int cut = text.Length;
        foreach (string j in Junk)
        {
            int at = lower.IndexOf(" " + j + " ", StringComparison.Ordinal);
            if (at >= 0 && at < cut) cut = at;
        }
        return text[..Math.Min(cut, text.Length)];
    }

    /// <summary>ALL CAPS or all lower case names get Title Case; mixed case is kept.</summary>
    public static string Pretty(string title)
    {
        title = title.Trim();
        bool allUpper = title.Any(char.IsLetter) && !title.Any(char.IsLower);
        bool allLower = title.Any(char.IsLetter) && !title.Any(char.IsUpper);
        if (!allUpper && !allLower) return title;
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(title.ToLowerInvariant());
    }
}
