using System.Globalization;
using System.Text;

namespace HtpcPlayer.Core;

/// <summary>
/// Cleaning up genres: the library's genres spelled in slightly different ways ("Hip-Hop", "Hip Hop", "hiphop";
/// "Synthpop", "Synth-Pop"; "R&amp;B", "RnB"; "Electronica", "Electronic"; "Alternative Rock", "Alt Rock") found and joined
/// into one name, written into the songs' genre tags.
/// </summary>
public static class GenreCleanup
{
    /// <summary>One genre name as the songs have it, and how many songs have it.</summary>
    public sealed record Variant(string Name, int Songs);

    /// <summary>Names that look like the same genre; Target is the one they all become (the most used, at first).</summary>
    public sealed class Group
    {
        public List<Variant> Variants { get; } = new();
        public string Target { get; set; } = "";
        public bool Apply { get; set; } = true;
        /// <summary>Variants left as they are (unticked by hand).</summary>
        public HashSet<string> Left { get; } = new(StringComparer.Ordinal);
        public int Songs => Variants.Where(v => !Left.Contains(v.Name)).Sum(v => v.Songs);
        public int SongsChanged => Variants.Where(v => v.Name != Target && !Left.Contains(v.Name)).Sum(v => v.Songs);
    }

    /// <summary>The genres of a song's tag, one by one ("Rock; Pop", "Rock/Pop").</summary>
    public static IEnumerable<string> Split(string genre) =>
        genre.Split(new[] { ';', '/', '|', '\\' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(g => g.Length > 0);

    /// <summary>Every genre name and how many songs have it.</summary>
    public static List<Variant> Census(IEnumerable<LibTrack> tracks)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (LibTrack t in tracks)
            foreach (string g in Split(t.Genre).Distinct(StringComparer.Ordinal))
                counts[g] = counts.GetValueOrDefault(g) + 1;
        return counts.Select(kv => new Variant(kv.Key, kv.Value)).OrderByDescending(v => v.Songs).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // the same genre said otherwise (after the key is made: lower case, no accents, no spaces or signs)
    private static readonly Dictionary<string, string> Same = new()
    {
        ["rb"] = "rnb", ["randb"] = "rnb", ["rhythmandblues"] = "rnb", ["rhythmnblues"] = "rnb",
        ["hiphoprap"] = "hiphop", ["altrock"] = "alternativerock", ["alternrock"] = "alternativerock", ["alt"] = "alternative",
        ["electronica"] = "electronic", ["electro"] = "electronic", ["edm"] = "electronicdancemusic", ["dnb"] = "drumandbass", ["drumnbass"] = "drumandbass",
        ["rocknroll"] = "rockandroll", ["rockroll"] = "rockandroll", ["poprock"] = "poprock", ["ost"] = "soundtrack", ["soundtracks"] = "soundtrack",
        ["originalsoundtrack"] = "soundtrack", ["scores"] = "score", ["filmscore"] = "score", ["moviescore"] = "score",
        ["kpop"] = "kpop", ["koreanpop"] = "kpop", ["jpop"] = "jpop", ["japanesepop"] = "jpop", ["jrock"] = "jrock", ["japaneserock"] = "jrock",
        ["cpop"] = "cpop", ["mandopop"] = "cpop", ["mpb"] = "mpb", ["musicapopularbrasileira"] = "mpb",
        ["classic"] = "classical", ["classicalmusic"] = "classical", ["erudita"] = "classical", ["musicaclassica"] = "classical",
        ["videogame"] = "videogamemusic", ["vgm"] = "videogamemusic", ["gamemusic"] = "videogamemusic", ["videogames"] = "videogamemusic",
        ["indiepop"] = "indiepop", ["synthpop"] = "synthpop", ["electropop"] = "electropop", ["popmusic"] = "pop", ["rockmusic"] = "rock",
        ["lofi"] = "lofi", ["lofihiphop"] = "lofihiphop", ["singersongwriter"] = "singersongwriter",
    };

    /// <summary>A genre's key: names with the same key are the same genre.</summary>
    public static string KeyOf(string name)
    {
        string s = name.Trim().ToLowerInvariant().Replace("&", " and ").Replace("'n'", " and ").Replace(" n ", " and ").Replace("+", " and ");
        // no accents
        string decomposed = s.Normalize(NormalizationForm.FormD);
        StringBuilder sb = new();
        foreach (char c in decomposed)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        string key = sb.ToString().Normalize(NormalizationForm.FormC);
        if (key.Length == 0) return name.Trim().ToLowerInvariant();
        if (Same.TryGetValue(key, out string? same)) return same;
        // "music" at the end ("Pop Music"), a plural ("Ballads")
        if (key.Length > 8 && key.EndsWith("music", StringComparison.Ordinal) && Same.TryGetValue(key[..^5], out same)) return same;
        if (key.Length > 8 && key.EndsWith("music", StringComparison.Ordinal)) key = key[..^5];
        if (key.Length > 4 && key.EndsWith('s') && !key.EndsWith("ss", StringComparison.Ordinal) && !key.EndsWith("blues", StringComparison.Ordinal)) key = key[..^1];
        return Same.TryGetValue(key, out same) ? same : key;
    }

    /// <summary>The library's genres that look like the same one, in groups of two or more names (most songs first).</summary>
    public static List<Group> FindGroups(IEnumerable<LibTrack> tracks)
    {
        List<Variant> all = Census(tracks);
        // first the names with the same key; then keys a letter or two apart ("Electronic" / "Eletronic")
        Dictionary<string, List<Variant>> byKey = new(StringComparer.Ordinal);
        foreach (Variant v in all)
        {
            string k = KeyOf(v.Name);
            if (!byKey.TryGetValue(k, out List<Variant>? list)) byKey[k] = list = new();
            list.Add(v);
        }
        List<string> keys = byKey.Keys.OrderByDescending(k => byKey[k].Sum(v => v.Songs)).ToList();
        Dictionary<string, string> joinedTo = new(StringComparer.Ordinal);
        for (int i = 0; i < keys.Count; i++)
        {
            if (joinedTo.ContainsKey(keys[i])) continue;
            for (int j = i + 1; j < keys.Count; j++)
            {
                if (joinedTo.ContainsKey(keys[j])) continue;
                if (Close(keys[i], keys[j])) joinedTo[keys[j]] = keys[i];
            }
        }
        foreach ((string from, string to) in joinedTo)
        {
            byKey[to].AddRange(byKey[from]);
            byKey.Remove(from);
        }

        List<Group> groups = new();
        foreach (List<Variant> variants in byKey.Values)
        {
            if (variants.Count < 2) continue;
            Group g = new();
            g.Variants.AddRange(variants.OrderByDescending(v => v.Songs).ThenBy(v => v.Name, StringComparer.Ordinal));
            g.Target = BestName(g.Variants);
            groups.Add(g);
        }
        return groups.OrderByDescending(g => g.SongsChanged).ToList();
    }

    /// <summary>The name they become: the most used, its capitals looking right ("Hip Hop" over "hip hop", "HIP HOP").</summary>
    private static string BestName(IReadOnlyList<Variant> variants)
    {
        static int Looks(string n)
        {
            bool allLower = n == n.ToLowerInvariant(), allUpper = n == n.ToUpperInvariant() && n.Length > 4;
            return allLower || allUpper ? 0 : 1;
        }
        return variants.OrderByDescending(v => Looks(v.Name)).ThenByDescending(v => v.Songs).ThenBy(v => v.Name.Length).First().Name;
    }

    /// <summary>Two keys a typo apart (long enough not to join "Pop" and "Hop").</summary>
    private static bool Close(string a, string b)
    {
        int shorter = Math.Min(a.Length, b.Length);
        if (shorter < 6 || Math.Abs(a.Length - b.Length) > 2) return false;
        // different numbers are different genres ("80s" / "90s", "Top 40" / "Top 20")
        if (new string(a.Where(char.IsDigit).ToArray()) != new string(b.Where(char.IsDigit).ToArray())) return false;
        int allowed = shorter >= 10 ? 2 : 1;
        return Distance(a, b, allowed) <= allowed;
    }

    private static int Distance(string a, string b, int max)
    {
        int[] prev = new int[b.Length + 1], cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int best = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                best = Math.Min(best, cur[j]);
            }
            if (best > max) return max + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>
    /// What the songs' genre tags become: name → new name for every name to change (from the groups applied, and
    /// any merge made by hand), then each song whose tag changes, grouped by its new tag (one write for each).
    /// </summary>
    public static Dictionary<string, List<LibTrack>> Plan(IEnumerable<LibTrack> tracks, IReadOnlyDictionary<string, string> renames)
    {
        Dictionary<string, List<LibTrack>> plan = new(StringComparer.Ordinal);
        foreach (LibTrack t in tracks)
        {
            List<string> parts = Split(t.Genre).ToList();
            if (parts.Count == 0 || !parts.Any(renames.ContainsKey)) continue;
            string now = string.Join("; ", parts.Select(p => renames.TryGetValue(p, out string? to) ? to : p).Distinct(StringComparer.OrdinalIgnoreCase));
            if (now == t.Genre) continue;
            if (!plan.TryGetValue(now, out List<LibTrack>? list)) plan[now] = list = new();
            list.Add(t);
        }
        return plan;
    }

    /// <summary>The renames the groups make (ticked groups, their names not left out, into their target).</summary>
    public static Dictionary<string, string> RenamesOf(IEnumerable<Group> groups)
    {
        Dictionary<string, string> renames = new(StringComparer.Ordinal);
        foreach (Group g in groups.Where(g => g.Apply && g.Target.Trim().Length > 0))
            foreach (Variant v in g.Variants)
                if (!g.Left.Contains(v.Name) && v.Name != g.Target.Trim()) renames[v.Name] = g.Target.Trim();
        return renames;
    }
}
