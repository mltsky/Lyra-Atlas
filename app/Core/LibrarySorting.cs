namespace HtpcPlayer.Core;

// Ordenação em dois níveis: uma ordem principal e, opcionalmente, uma segunda para os empates ("ordenar por X, depois por Y").
public sealed partial class LibraryService
{
    // O primeiro campo é o padrão de cada aba. Na segunda ordenação, "none" desliga.
    public static readonly string[] ArtistSortFields = { "name", "albums", "tracks" };
    public static readonly string[] ComposerSortFields = { "name", "born", "albums", "tracks" };
    public static readonly string[] WorkSortFields = { "artist", "title", "composed", "form", "recordings" };
    public static readonly string[] AlbumSortFields = { "artist", "title", "year", "type", "tracks" };
    public static readonly string[] TrackSortFields = { "title", "artist", "album", "year", "rating", "genre" };

    private readonly Dictionary<string, object> sortCache = new();
    private static readonly StringComparer Cmp = StringComparer.CurrentCultureIgnoreCase;

    /// <summary>Texto vazio vai para o fim, para "sem ano" não encabeçar a lista.</summary>
    private static string BlankLast(string text) => text.Length == 0 ? "\uFFFF" : text;

    private static List<T> SortBy<T>(IEnumerable<T> source, Func<string, Comparison<T>> field,
        string first, bool firstDescending, string second, bool secondDescending, Comparison<T> tieBreak)
    {
        List<(Comparison<T> Compare, bool Descending)> parts = new() { (field(first), firstDescending) };
        if (!string.IsNullOrEmpty(second) && second != "none" && second != first) parts.Add((field(second), secondDescending));

        int Composite(T x, T y)
        {
            foreach ((Comparison<T> compare, bool descending) in parts)
            {
                int r = compare(x, y);
                if (r != 0) return descending ? -r : r;
            }
            return tieBreak(x, y);
        }

        return source.OrderBy(x => x, Comparer<T>.Create(Composite)).ToList();   // OrderBy é estável
    }

    private IReadOnlyList<T> Cached<T>(string key, Func<List<T>> make)
    {
        if (sortCache.TryGetValue(key, out object? hit)) return (List<T>)hit;
        List<T> list = make();
        sortCache[key] = list;
        return list;
    }

    // ---------------------------------------------------------------- artistas

    private Comparison<ArtistEntry> ArtistField(string field) => field switch
    {
        "born" => (a, b) => (a.Born > 0 ? a.Born : 9999).CompareTo(b.Born > 0 ? b.Born : 9999),
        "albums" => (a, b) => a.Albums.Count.CompareTo(b.Albums.Count),
        "tracks" => (a, b) => a.TrackCount.CompareTo(b.TrackCount),
        _ => (a, b) => Cmp.Compare(a.Name, b.Name),
    };

    public IReadOnlyList<ArtistEntry> GetArtists(string first, bool firstDesc, string second = "none", bool secondDesc = false) =>
        Cached($"artists|{artistSource}|{first}|{firstDesc}|{second}|{secondDesc}",
            () => SortBy(ArtistPool, ArtistField, first, firstDesc, second, secondDesc, (a, b) => Cmp.Compare(a.Name, b.Name)));

    // ---------------------------------------------------------------- álbuns

    private Comparison<AlbumInfo> AlbumField(string field) => field switch
    {
        // by any tag (the desktop's "Sort by a tag…"): its value, those without one last
        _ when field.StartsWith("tag:", StringComparison.Ordinal) =>
            (a, b) => Cmp.Compare(BlankLast(TrackTags.AlbumValue(a, field[4..])), BlankLast(TrackTags.AlbumValue(b, field[4..]))),
        "composed" => (a, b) => ((DetailsOf(a)?.FirstYear is int x && x > 0) ? x : 9999).CompareTo((DetailsOf(b)?.FirstYear is int y && y > 0) ? y : 9999),
        "form" => (a, b) => Array.IndexOf(FormOrder, a.IsWork ? a.Group : "other").CompareTo(Array.IndexOf(FormOrder, b.IsWork ? b.Group : "other")),
        "recordings" => (a, b) => a.DiscCount.CompareTo(b.DiscCount),
        "title" => (a, b) => Cmp.Compare(BlankLast(a.Title), BlankLast(b.Title)),
        "year" => (a, b) => string.CompareOrdinal(BlankLast(a.Year), BlankLast(b.Year)),
        "type" => (a, b) => Cmp.Compare(BlankLast(a.ReleaseType), BlankLast(b.ReleaseType)),
        "tracks" => (a, b) => a.Tracks.Count.CompareTo(b.Tracks.Count),
        _ => (a, b) => Cmp.Compare(a.Artist, b.Artist),
    };

    public IReadOnlyList<AlbumInfo> GetAlbums(string first, bool firstDesc, string second = "none", bool secondDesc = false) =>
        Cached($"albums|{albumSource}|{first}|{firstDesc}|{second}|{secondDesc}",
            () => SortBy(AlbumPool, AlbumField, first, firstDesc, second, secondDesc, (a, b) =>
            {
                int c = Cmp.Compare(a.Artist, b.Artist);
                if (c != 0) return c;
                c = string.CompareOrdinal(BlankLast(a.Year), BlankLast(b.Year));
                if (c != 0) return c;
                c = Cmp.Compare(a.Title, b.Title);
                return c != 0 ? c : Cmp.Compare(a.ReleaseType, b.ReleaseType);
            }));

    // ---------------------------------------------------------------- faixas

    private static Comparison<LibTrack> TrackField(string field) => field switch
    {
        "artist" => (a, b) => Cmp.Compare(a.Artist, b.Artist),
        "album" => (a, b) =>
        {
            int c = Cmp.Compare(a.Album, b.Album);
            if (c != 0) return c;
            c = a.DiscNo.CompareTo(b.DiscNo);
            return c != 0 ? c : a.TrackNo.CompareTo(b.TrackNo);
        },
        "year" => (a, b) => string.CompareOrdinal(BlankLast(a.Year), BlankLast(b.Year)),
        "rating" => (a, b) => a.Rating.CompareTo(b.Rating),
        "genre" => (a, b) => Cmp.Compare(BlankLast(a.Genre), BlankLast(b.Genre)),
        _ => (a, b) => Cmp.Compare(a.DisplayTitle, b.DisplayTitle),
    };

    public IReadOnlyList<LibTrack> GetTracks(string first, bool firstDesc, string second = "none", bool secondDesc = false) =>
        Cached($"tracks|{category}|{first}|{firstDesc}|{second}|{secondDesc}",
            () => SortBy(tracksSorted, TrackField, first, firstDesc, second, secondDesc, (a, b) =>
            {
                int c = Cmp.Compare(a.DisplayTitle, b.DisplayTitle);
                return c != 0 ? c : Cmp.Compare(a.Artist, b.Artist);
            }));
}
