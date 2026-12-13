namespace HtpcPlayer.Core;

/// <summary>
/// The quick search's matching: what's typed, with its filters — \c classical, \a artists, \t tracks, \r releases,
/// \w works, \f franchises (more than one can be given: "\c \w bach") — over every song of the library.
/// </summary>
public static class QuickSearch
{
    public enum Kind { Artist, Release, Track, Work, Franchise, Lyrics }

    public sealed record Result(Kind Kind, string Title, string Detail, List<LibTrack> Tracks);

    public sealed record Query(string Text, bool Classical, HashSet<Kind> Kinds)
    {
        /// <summary>\l: the songs whose lyrics have the words (the engine searches them).</summary>
        public bool Lyrics => Kinds.Contains(Kind.Lyrics);
    }

    public static readonly (string Code, Kind? Kind)[] Codes =
    {
        ("\\c", null), ("\\a", Kind.Artist), ("\\t", Kind.Track), ("\\r", Kind.Release), ("\\w", Kind.Work), ("\\f", Kind.Franchise), ("\\l", Kind.Lyrics),
    };

    public static Query Parse(string typed)
    {
        bool classical = false;
        HashSet<Kind> kinds = new();
        List<string> words = new();
        foreach (string part in typed.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string p = part.ToLowerInvariant();
            if (p == "\\c") { classical = true; continue; }
            (string Code, Kind? Kind) code = Codes.FirstOrDefault(c => c.Code == p);
            if (code.Code != null && code.Kind is Kind k) { kinds.Add(k); continue; }
            words.Add(part);
        }
        return new Query(string.Join(' ', words), classical, kinds);
    }

    /// <summary>The results, best first, grouped by kind (artists, releases, works, franchises, tracks), up to max of each.</summary>
    public static List<Result> Find(IEnumerable<LibTrack> all, Query q, int max = 6)
    {
        string needle = SearchText.Normalize(q.Text);
        if (needle.Length == 0) return new();
        string[] words = needle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string? text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string n = SearchText.Normalize(text);
            return words.All(w => n.Contains(w, StringComparison.Ordinal));
        }
        int Score(string text)
        {
            string n = SearchText.Normalize(text);
            return n == needle ? 0 : n.StartsWith(needle, StringComparison.Ordinal) ? 1 : 2;
        }
        bool Wants(Kind k) => q.Kinds.Count == 0 || q.Kinds.Contains(k);

        List<LibTrack> songs = all.Where(t => !q.Classical || t.Category == "classical").ToList();
        List<Result> results = new();

        if (Wants(Kind.Artist))
            results.AddRange(songs
                .SelectMany(t => new[] { t.AlbumArtist, t.Artist, t.Composer }.Where(Has).Distinct().Select(name => (name, t)))
                .GroupBy(x => x.name.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => Score(g.Key)).ThenByDescending(g => g.Count())
                .Take(max)
                .Select(g => new Result(Kind.Artist, g.Key, $"{g.Count()}", g.Select(x => x.t).Distinct().ToList())));

        if (Wants(Kind.Release))
            results.AddRange(songs
                .Where(t => t.Album.Length > 0 && (Has(t.Album) || Has(t.Album + " " + t.AlbumArtist)))
                .GroupBy(t => (t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist) + "\u0001" + t.Album, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => Score(g.First().Album))
                .Take(max)
                .Select(g =>
                {
                    LibTrack first = g.First();
                    string artist = first.AlbumArtist.Length > 0 ? first.AlbumArtist : first.Artist;
                    return new Result(Kind.Release, first.Album, artist + (first.Year.Length >= 4 ? " · " + first.Year[..4] : ""),
                        g.OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ToList());
                }));

        if (Wants(Kind.Work))
            results.AddRange(songs
                .Where(t => t.Work.Length > 0 && (Has(t.Work) || Has(t.Work + " " + t.Composer)))
                .GroupBy(t => t.Composer + "\u0001" + t.Work + "\u0001" + t.Album, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => Score(g.First().Work))
                .Take(max)
                .Select(g => new Result(Kind.Work, g.First().Work, string.Join(" · ", new[] { g.First().Composer, g.First().Conductor, g.First().Orchestra }.Where(s => s.Length > 0)),
                    // (a work in parts — acts whose numbers start again — in the album's order)
                    g.OrderBy(t => t.Section.Length > 0 ? 0 : t.Movement).ThenBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ToList())));

        if (Wants(Kind.Franchise))
            results.AddRange(songs
                .Where(t => t.Franchise.Length > 0 && Has(t.Franchise))
                .GroupBy(t => t.Franchise.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => Score(g.Key))
                .Take(max)
                .Select(g => new Result(Kind.Franchise, g.Key, $"{g.Select(t => t.Album).Distinct().Count()}",
                    g.OrderBy(t => t.Year).ThenBy(t => t.Album).ThenBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ToList())));

        if (Wants(Kind.Track))
            results.AddRange(songs
                .Where(t => Has(t.Title) || Has(t.Title + " " + t.Artist))
                .OrderBy(t => Score(t.Title)).ThenByDescending(t => t.Rating)
                .Take(q.Kinds.Count == 1 ? max * 3 : max)
                .Select(t => new Result(Kind.Track, t.DisplayTitle, t.Artist + (t.Album.Length > 0 ? " · " + t.Album : ""), new List<LibTrack> { t })));

        return results;
    }
}
