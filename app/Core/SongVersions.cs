using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>
/// The songs that are versions of one another: a remix, an instrumental, a live take, a cover. The tags say it
/// ("version of" + "version kind"); where they are empty the title is read ("Song (Remix)", "Song - Live", "Song (Instrumental)").
/// What a tag says always wins over the guess.
/// </summary>
public static class SongVersions
{
    private static readonly Regex Bracketed = new(@"\s*[\(\[]([^)\]]*?\b(remix|mix|instrumental|live|cover)\b[^)\]]*)[\)\]]\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Dashed = new(@"\s+[-–]\s+([^-–]*?\b(remix|mix|instrumental|live|cover)\b.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The kind (remix, instrumental, live, cover) and the title without its suffix; kind "" when the title says nothing.</summary>
    public static (string Kind, string Base) Guess(string title)
    {
        foreach (Regex r in new[] { Bracketed, Dashed })
        {
            Match m = r.Match(title);
            if (!m.Success) continue;
            string word = m.Groups[2].Value.ToLowerInvariant();
            return (word == "mix" ? "remix" : word, title[..m.Index].TrimEnd());
        }
        return ("", title);
    }

    /// <summary>What kind of version this song is: the tag, else the title's guess ("" = an original).</summary>
    public static string KindOf(LibTrack t) => t.VersionKind.Length > 0 ? t.VersionKind : Guess(t.Title).Kind;

    /// <summary>The title of the song it is a version of: the tag, else the title without its suffix.</summary>
    public static string BaseOf(LibTrack t) => t.VersionOf.Length > 0 ? t.VersionOf : Guess(t.Title).Base;

    private static string Key(string s) => SearchText.Normalize(s).Replace(" ", "");

    /// <summary>The other versions of a song in the library: same original title, and the same artist unless a tag links them.</summary>
    public static List<LibTrack> Others(LibTrack song, IEnumerable<LibTrack> all)
    {
        string key = Key(BaseOf(song));
        if (key.Length == 0) return new();
        string artist = Key(song.Artist);
        List<LibTrack> found = new();
        foreach (LibTrack c in all)
        {
            if (ReferenceEquals(c, song) || c.Url == song.Url) continue;
            if (Key(BaseOf(c)) != key) continue;
            bool tagged = c.VersionOf.Length > 0 || song.VersionOf.Length > 0;
            // two copies of the same song in one album's bundle (its Deluxe and its Standard...) are not versions of each other
            // by themselves; a link made by hand (the tag) is kept
            if (!tagged && Key(c.Album) == Key(song.Album) && Key(c.AlbumArtist.Length > 0 ? c.AlbumArtist : c.Artist) == Key(song.AlbumArtist.Length > 0 ? song.AlbumArtist : song.Artist)) continue;
            if (tagged || Key(c.Artist) == artist) found.Add(c);
        }
        return found;
    }

    // the library's songs grouped by their original title (rebuilt when the list changes): a row asks "has it other versions?"
    // without going through the whole library
    private static object? indexOf;
    private static int indexCount = -1;
    private static Dictionary<string, List<LibTrack>> index = new();

    /// <summary>The song has other versions in the library (cheap enough to ask for every row on the screen).</summary>
    public static bool HasOthers(LibTrack song, IReadOnlyList<LibTrack> all)
    {
        if (!ReferenceEquals(indexOf, all) || indexCount != all.Count)
        {
            Dictionary<string, List<LibTrack>> built = new();
            foreach (LibTrack t in all)
            {
                string k = Key(BaseOf(t));
                if (k.Length == 0) continue;
                if (!built.TryGetValue(k, out List<LibTrack>? list)) built[k] = list = new();
                list.Add(t);
            }
            index = built;
            indexOf = all;
            indexCount = all.Count;
        }
        string key = Key(BaseOf(song));
        return key.Length > 0 && index.TryGetValue(key, out List<LibTrack>? group) && group.Count > 1 && Others(song, group).Count > 0;
    }

    /// <summary>The song the others are versions of (no kind of its own): it needs no chip.</summary>
    public static bool IsOriginal(LibTrack t) => KindOf(t).Length == 0;

    /// <summary>"Remix" / "Instrumental" / "Live" / "Cover" in the app's language (the original: "").</summary>
    public static string KindLabel(LibTrack t, Func<string, string> text)
    {
        string kind = KindOf(t);
        if (kind.Length == 0) return text("version.kind_original");   // the one the others are versions of
        return kind is "remix" or "instrumental" or "live" or "cover" ? text("version.kind_" + kind) : EditionTags.Title(kind);
    }
}
