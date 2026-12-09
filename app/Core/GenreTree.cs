namespace HtpcPlayer.Core;

/// <summary>
/// Genres and sub-genres: each genre may sit under a parent ("Art Pop", "K-Pop", "Synthpop" under "Pop"; "House", "Techno"
/// under "Electronic"). The parents are guessed (a genre whose words end with another genre's name, or a known family), and
/// can be set by hand (Settings: kept in <see cref="AppConfig.GenreParents"/>; "" there means "top level, not guessed").
/// </summary>
public static class GenreTree
{
    /// <summary>A genre tag's main genre: the first one ("Shoegaze, Dream Pop; Noise" → "Shoegaze").
    /// What follows are its secondary genres.</summary>
    public static string Primary(string tag) => All(tag).FirstOrDefault() ?? "";

    /// <summary>A genre tag's secondary genres: everything after the first (separated by commas or semicolons).</summary>
    public static IEnumerable<string> Secondary(string tag) => All(tag).Skip(1);

    /// <summary>
    /// Every genre in a genre tag, in order (separated by commas or semicolons; a slash is part of a name, as in
    /// "Singer/Songwriter").
    /// </summary>
    public static IEnumerable<string> All(string tag) =>
        tag.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // well-known families: a sub-genre's word → its family
    private static readonly (string Family, string[] Words)[] Families =
    {
        ("Electronic", new[] { "house", "techno", "trance", "dubstep", "edm", "electro", "drum and bass", "dnb", "breakbeat", "idm", "synthwave", "downtempo", "electronica", "garage", "ambient" }),
        ("Hip Hop", new[] { "rap", "trap", "boom bap", "drill", "grime" }),
        ("Rock", new[] { "grunge", "shoegaze", "post-punk", "punk", "emo", "britpop" }),
        ("Metal", new[] { "metalcore", "deathcore", "djent" }),
        ("Jazz", new[] { "bebop", "swing", "bossa nova", "fusion" }),
        ("R&B", new[] { "soul", "neo soul", "funk", "new jack swing" }),
        ("Classical", new[] { "baroque", "opera", "symphony", "chamber", "romantic" }),
        ("Folk", new[] { "americana", "bluegrass", "singer-songwriter" }),
    };

    private static string Plain(string s) => SearchText.Normalize(s).Replace("-", " ").Replace("  ", " ").Trim();

    /// <summary>Every genre's parent ("" for none), for the genres there are.</summary>
    public static Dictionary<string, string> Parents(IEnumerable<string> genres, IReadOnlyDictionary<string, string> chosen)
    {
        // (the choices looked up in any case; a parent chosen that no album has yet is a genre of the tree too)
        Dictionary<string, string> picked = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string k, string v) in chosen) picked[k.Trim()] = v.Trim();
        chosen = picked;
        List<string> all = genres.Concat(picked.Values).Where(g => g.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Dictionary<string, string> byPlain = new(StringComparer.Ordinal);
        foreach (string g in all) byPlain.TryAdd(Plain(g), g);
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (string g in all)
        {
            if (chosen.TryGetValue(g, out string? own)) { result[g] = own; continue; }
            result[g] = Guess(g, byPlain);
        }
        // no loops: where a guess would make one (a genre put under its own guessed child), the guess gives way — what
        // was chosen by hand always stands
        foreach (string g in all.ToList())
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase) { g };
            string p = result[g];
            while (p.Length > 0 && result.TryGetValue(p, out string? up))
            {
                if (!seen.Add(p))
                {
                    // the first guessed link in the loop is dropped (a chosen one only when every link was chosen)
                    string? guessed = seen.FirstOrDefault(x => !chosen.ContainsKey(x) && result.TryGetValue(x, out string? xp) && xp.Length > 0);
                    if (guessed != null) result[guessed] = "";
                    else result[g] = "";
                    break;
                }
                p = up;
            }
        }
        return result;
    }

    private static string Guess(string genre, Dictionary<string, string> byPlain)
    {
        string me = Plain(genre);
        string[] words = me.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // another genre that is this one's last word(s): "art pop" → "pop", "progressive rock" → "rock"; "kpop", "synthpop" → "pop"
        for (int skip = 1; skip < words.Length; skip++)
        {
            string tail = string.Join(' ', words.Skip(skip));
            if (byPlain.TryGetValue(tail, out string? parent)) return parent;
        }
        foreach ((string plain, string name) in byPlain)
            if (plain.Length >= 3 && plain != me && !plain.Contains(' ') && me.Replace(" ", "").EndsWith(plain, StringComparison.Ordinal) && me.Replace(" ", "").Length > plain.Length)
                return name;
        // a known family
        foreach ((string family, string[] members) in Families)
        {
            if (string.Equals(family, genre, StringComparison.OrdinalIgnoreCase)) return "";
            if (members.Any(m => me == m || words.Contains(m) || (m.Contains(' ') && me.Contains(m))))
                return byPlain.TryGetValue(Plain(family), out string? have) ? have : family;
        }
        return "";
    }

    /// <summary>A genre and everything under it (children, grandchildren...).</summary>
    public static HashSet<string> WithDescendants(string genre, Dictionary<string, string> parents)
    {
        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase) { genre };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach ((string g, string p) in parents)
                if (p.Length > 0 && set.Contains(p) && set.Add(g)) grew = true;
        }
        return set;
    }
}
