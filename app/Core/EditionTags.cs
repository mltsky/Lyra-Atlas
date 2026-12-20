using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>Small text helpers for what the library shows: a tag's first letter capitalized, the edition named in an album's
/// title (a "(Deluxe Edition)" taken out into the Edition tag), the remix named in a song's title.</summary>
public static class EditionTags
{
    /// <summary>"remix" → "Remix" (only the first letter; the rest is left as it is).</summary>
    public static string Cap(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];
    }

    /// <summary>"deluxe edition" → "Deluxe Edition" (each word's first letter; the rest is left as it is).</summary>
    public static string Title(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        System.Text.StringBuilder sb = new(text.Length);
        bool start = true;
        foreach (char c in text)
        {
            sb.Append(start ? char.ToUpper(c, System.Globalization.CultureInfo.CurrentCulture) : c);
            start = c is ' ' or '-' or '(' or '/' or '\u00B7';
        }
        return sb.ToString();
    }

    private const string Words = @"deluxe|expanded|special|collector'?s?|anniversary|remaster(?:ed)?|japan(?:ese)?|limited|standard|bonus|edition|version|reissue|super|platinum|tour";

    private static readonly Regex AlbumTail = new(
        @"(?:\s*[\(\[]\s*(?<e>[^()\[\]]*\b(?:" + Words + @")\b[^()\[\]]*?)\s*[\)\]]|\s+[-–—:]\s+(?<e>[^()\[\]]*\b(?:" + Words + @")\b[^()\[\]]*?))\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // what a song's title can carry after its name: (Remix), (Live), (A Cappella), (Eng. ver.), - Live Session, - 2011 Remaster...
    private const string SongWords = @"remix|re-?mix|live|session|instrumental|acoustic|cover|a\s*capp?ella|demo|remaster(?:ed)?|ver\.?|version|edit|mix|mono|stereo|unplugged|reprise|karaoke|radio|extended|rework|bootleg|mashup";

    private static readonly Regex SongTail = new(
        @"\s*[\(\[]\s*(?<v>[^()\[\]]*\b(?<k>" + SongWords + @")(?![\p{L}\p{N}])[^()\[\]]*?)\s*[\)\]]\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // (a dash tail: only with one of those words in it, so "Song - Part 2" stays as it is)
    private static readonly Regex SongDash = new(
        @"\s+[-–—]\s+(?<v>[^()\[\]]*\b(?<k>" + SongWords + @")(?![\p{L}\p{N}])[^()\[\]]*?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The version type a note names (Remix, Live, Instrumental, Acoustic, Cover, A Cappella...); "" for the notes that are not a
    /// kind of their own (a remaster, a "ver.").</summary>
    private static string KindOfNote(string word) => Regex.IsMatch(word, @"^a\s*capp?ella$", RegexOptions.IgnoreCase) ? "a cappella" : Regex.Replace(word.ToLowerInvariant(), @"\s+", " ") switch
    {
        "remix" or "re-mix" or "rework" or "bootleg" or "mashup" => "remix",
        "live" or "session" or "unplugged" => "live",
        "instrumental" or "karaoke" => "instrumental",
        "acoustic" => "acoustic",
        "cover" => "cover",
        _ => "",
    };

    /// <summary>A title without the note after it ("Song (A Cappella)" → "Song", note "A Cappella", kind "a cappella"); the title as it is
    /// when it has none.</summary>
    public static string SplitSong(string title, out string note, out string kind)
    {
        note = kind = "";
        Match song = SongTail.Match(title);
        if (!song.Success || song.Index == 0) song = SongDash.Match(title);
        if (!song.Success || song.Index == 0) return title;
        note = Title(song.Groups["v"].Value.Trim());
        kind = KindOfNote(song.Groups["k"].Value);
        return title[..song.Index].TrimEnd();
    }

    /// <summary>Takes the edition out of the album's title and, when the tag is empty, puts it in the Edition tag. A "standard" edition
    /// is dropped without a tag. The song's "(Remix)" / "(Live)" goes to the Version type the same way.</summary>
    public static void Apply(LibTrack t)
    {
        Match album = AlbumTail.Match(t.Album);
        if (album.Success && album.Index > 0)
        {
            string edition = Regex.Replace(album.Groups["e"].Value.Trim(), @"\s+(edition|version)$", "", RegexOptions.IgnoreCase).Trim();
            t.Album = t.Album[..album.Index].TrimEnd();
            bool standard = Regex.IsMatch(edition, @"^(standard|normal|regular)?$", RegexOptions.IgnoreCase);
            if (!standard && t.ReleaseVersion.Length == 0) t.ReleaseVersion = Title(edition);
        }
        string baseTitle = SplitSong(t.Title, out string note, out string kind);
        if (note.Length > 0)
        {
            t.TitleNote = note;
            t.Title = baseTitle;
            if (t.VersionKind.Length == 0 && kind.Length > 0) t.VersionKind = kind;
        }
    }
}
