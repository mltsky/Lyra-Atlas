using System.Globalization;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>
/// How a classical work is built, and what its levels are called for its kind:
///   a symphony, concerto, sonata, suite…: work › movement ("I. Allegro con brio");
///   a Passion, oratorio, cantata:          work › part ("Part One", "Erster Teil") › number ("No. 1 Chorus: Kommt, ihr Töchter");
///   an opera, a ballet:                    work › act ("Act II", "Prologue") › number (aria, recitative, chorus…);
///   a mass, a requiem:                     work › part › movement (Kyrie, Gloria…);
///   a song cycle:                          work › part › song.
/// The kind (the form) comes from the genre first (Opera, Symphony, Passion… as you tag it), else from the work's title.
/// Titles are read the way taggers and MusicBrainz write them: "Work: Part: No. 1 Name", "Work: I. Name", "Act 1: Scene…".
/// </summary>
public static class WorkStructure
{
    /// <summary>The forms in the order a composer's works are listed.</summary>
    public static readonly string[] FormOrder =
        { "symphony", "concerto", "sonata", "quartet", "piano", "suite", "song", "opera", "ballet", "passion", "oratorio", "cantata", "mass", "other" };

    private static readonly (string Key, string[] Words)[] Forms =
    {
        // (the vocal and stage forms first: "Cantata BWV 4: Sinfonia" is a cantata)
        ("passion", new[] { "passion", "passio " }),
        ("oratorio", new[] { "oratori", "messiah", "the creation", "die schöpfung", "die jahreszeiten" }),
        ("cantata", new[] { "cantata", "kantate", "cantate" }),
        ("opera", new[] { "opera", "oper ", "operetta", "operette", "singspiel", "zarzuela", "music drama", "musikdrama" }),
        ("ballet", new[] { "ballet", "ballett", "balletto" }),
        ("mass", new[] { "mass", "messe", "missa", "requiem", "vespers", "vesperae", "stabat mater", "magnificat", "te deum", "sacred" }),
        ("symphony", new[] { "symphon", "sinfonia", "sinfonie" }),
        ("concerto", new[] { "concert" }),
        ("sonata", new[] { "sonat" }),
        ("quartet", new[] { "quartet", "quatuor", "quartett", "trio", "quintet", "chamber" }),
        ("suite", new[] { "suite", "partita" }),
        ("song", new[] { "lieder", "liederkreis", "song cycle", "songs", "mélodies", "winterreise", "dichterliebe" }),
        ("piano", new[] { "prelude", "étude", "etude", "nocturne", "waltz", "valse", "mazurka", "ballade", "impromptu", "variations", "fugue", "piano" }),
    };

    /// <summary>A form from a text (a genre, a work's title): symphony, opera, passion…; "other" when none.</summary>
    public static string FormOf(string text)
    {
        string t = " " + text.ToLowerInvariant() + " ";
        foreach ((string key, string[] words) in Forms)
            if (words.Any(w => t.Contains(w, StringComparison.Ordinal))) return key;
        return "other";
    }

    /// <summary>A work's form: its genre says it first (each of the genre tag's genres), else its title.</summary>
    public static string FormOf(string genre, string title)
    {
        foreach (string g in genre.Split(new[] { ';', ',', '/', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (FormOf(g) is var f && f != "other") return f;
        return FormOf(title);
    }

    /// <summary>An album's or a work's kind: a work's form (worked out when the library was built), else its genre or title.</summary>
    public static string FormOf(AlbumInfo album) => album.IsWork && album.Group.Length > 0 ? album.Group
        : FormOf(album.Tracks.Select(t => t.Genre).FirstOrDefault(g => g.Length > 0) ?? "", album.IsWork ? album.Title : AlbumWork(album.Title));

    /// <summary>The composer's period key (baroque, romantic…) for an album or work, "" when not known.</summary>
    public static string PeriodOf(AlbumInfo album, LibraryService library)
    {
        string composer = album.IsWork ? album.Artist : album.Tracks.Select(t => t.Composer).FirstOrDefault(c => c.Length > 0) ?? "";
        return composer.Length > 0 ? library.PeriodOfComposer(composer) : "";
    }

    /// <summary>What its big parts are called: "act" (opera, ballet) or "part".</summary>
    public static string SectionNoun(string form) => form is "opera" or "ballet" ? "act" : "part";

    /// <summary>What its pieces are called: "number" (opera, ballet, Passion, oratorio, cantata), "song" (song cycles) or "movement".</summary>
    public static string ItemNoun(string form) => form switch
    {
        "opera" or "ballet" or "passion" or "oratorio" or "cantata" => "number",
        "song" => "song",
        _ => "movement",
    };

    /// <summary>A piece's number as its kind writes it: movements in Roman numerals (I, II…), numbers and songs in figures.</summary>
    public static string NumberText(int n, string form)
    {
        if (n <= 0) return "";
        if (ItemNoun(form) != "movement" || n > 39) return n.ToString(CultureInfo.InvariantCulture);
        string[] tens = { "", "X", "XX", "XXX" }, ones = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX" };
        return tens[n / 10] + ones[n % 10];
    }

    // ---------------------------------------------------------------- reading titles

    // a part's name: "Part One", "Part 2", "Teil I", "Erster Teil", "Act II", "Akt 3", "Atto primo", "Prologue", "Book 1"…
    private const string SectionWords =
        @"(?:(?:Part|Teil|Parte|Partie|Act|Akt|Atto|Acte|Acto|Ato|Book|Buch|Livre|Libro|Tableau|Bild|Day|Tag|Cantata|Kantate)\s+(?:[IVX]+|\d{1,2}|One|Two|Three|Four|Five|Six|First|Second|Third|primo|secondo|terzo|quarto|premier|deuxième|troisième|primero|segundo|tercero)"
        + @"|(?:Erster|Zweiter|Dritter|Vierter|Fünfter|Erste|Zweite|Dritte|First|Second|Third|Fourth|Fifth|Prima|Seconda|Terza|Primo|Secondo|Terzo|Première|Deuxième|Troisième|Primera|Segunda|Tercera|Primeira|Terceira)\s+(?:Teil|Part|Parte|Partie|Akt|Act|Atto|Acte|Acto|Ato|Aufzug|Tag)"
        + @"|Prolog(?:ue|o)?|Epilog(?:ue|o)?|Vorspiel)";

    private static readonly Regex SectionStart = new(@"^(?<sec>" + SectionWords + @")\s*(?::|\.|,|–|—|\s-)\s*(?<rest>.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SectionAlone = new(@"^(?<sec>" + SectionWords + @")\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SectionAtEnd = new(@"^(?<work>.{3,}?)(?::|,)\s+(?<sec>" + SectionWords + @")\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RomanStart = new(@"^(?<n>[IVX]+|\d{1,2})[.):]\s+(?<rest>.+)$", RegexOptions.Compiled);
    private static readonly Regex NumberStart = new(@"^(?:No|Nr|N[°º]|Num|Núm|n)\.?\s*(?<n>\d{1,3})[a-z]?\b\.?\s*(?:[-–—:.]\s*)?(?<rest>.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex WorkSplit = new(@"^(?<work>.{3,}?)(?::\s+|\s+[-–—]\s+)(?<rest>.+)$", RegexOptions.Compiled);
    private static readonly Regex ComposerPrefix = new(@"^[^:]{2,40}:\s+", RegexOptions.Compiled);
    private static readonly Regex Catalogue = new(@"\b(?:BWV|HWV|RV|KV|K\.|D\.|Op\.|Opus|Hob\.|WoO|TWV|SWV|BuxWV|Wq\.|L\.|Sz\.|FP)\s*[IVX\d]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Collection = new(@"\b(?:works|werke|œuvres|oeuvres|obras|best of|greatest|collection|essential|hits|anthology|complete|sämtliche|edition|box|portrait|favourite|favorite|music of|masterpieces)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public sealed record Parsed(string? Work, string Section, int Number, string Name, bool Loose);

    /// <summary>
    /// A title read into its levels: "St Matthew Passion, BWV 244: Part One: No. 1 Chorus: Kommt…" → the work, "Part One",
    /// 1, "Chorus: Kommt…". Work null: the title starts at a part or a number (the work is the album's). Loose: nothing in it
    /// but a name ("Kommt, ihr Töchter, helft mir klagen").
    /// </summary>
    public static Parsed Parse(string title, params string[] whoNames)
    {
        title = title.Trim();
        string? work = null;
        string rest = title;
        bool structured = StartsStructured(title);
        if (!structured && WorkSplit.Match(title) is { Success: true } split)
        {
            work = split.Groups["work"].Value.Trim().TrimEnd(',', ';');
            rest = split.Groups["rest"].Value.Trim();
            // "Beethoven - Für Elise": the part before is who, not the work
            if (whoNames.Any(n => n.Length > 0 && string.Equals(n, work, StringComparison.OrdinalIgnoreCase)))
            {
                work = rest;
                return new Parsed(work, "", 0, "", false);
            }
            // "Work, Part One: …" written with the part inside the work's side
            if (SectionAtEnd.Match(work) is { Success: true } inWork)
            {
                (string w, string sec) = (inWork.Groups["work"].Value.Trim(), inWork.Groups["sec"].Value.Trim());
                (int n0, string name0) = Number(rest);
                return new Parsed(w, Tidy(sec), n0, name0, false);
            }
        }
        else if (!structured)
        {
            return new Parsed(title, "", 0, "", true);
        }
        string section = "";
        // the part (one level; "Act 1, Scene 2: …" keeps the scene with the number)
        if (SectionStart.Match(rest) is { Success: true } s)
        {
            section = Tidy(s.Groups["sec"].Value);
            rest = s.Groups["rest"].Value.Trim();
            // "Part One: Part …"? no; but "Work: Part One: No. 1 …" may still have a work's name before ("Work: Part: ")
        }
        else if (work != null && SectionAlone.IsMatch(rest))
        {
            // "Messiah: Part One" — the part itself (a whole part on one track)
            return new Parsed(work, Tidy(rest), 0, "", false);
        }
        (int number, string name) = Number(rest);
        return new Parsed(work, section, number, name, false);
    }

    /// <summary>A WORK tag that ends with a part ("Matthäus-Passion, BWV 244: Erster Teil"): the work and the part.</summary>
    public static (string Work, string Section)? SplitTrailingSection(string work)
    {
        Match m = SectionAtEnd.Match(work.Trim());
        return m.Success ? (m.Groups["work"].Value.Trim().TrimEnd(',', ';'), Tidy(m.Groups["sec"].Value)) : null;
    }

    /// <summary>A disc's name that is a part ("Part One", "Act II"): its tidy name, else null.</summary>
    public static string? SectionOfDiscName(string discName)
    {
        string d = discName.Trim();
        if (d.Length == 0) return null;
        if (SectionAlone.IsMatch(d)) return Tidy(d);
        return SectionStart.Match(d) is { Success: true } m ? Tidy(m.Groups["sec"].Value) : null;
    }

    /// <summary>An album that holds one work (a Passion, an opera, a symphony): its catalogue number or form is in its title,
    /// and it isn't a collection ("Complete Symphonies", "Best of…").</summary>
    public static bool AlbumIsOneWork(string album) =>
        AlbumWork(album) is { Length: > 2 } w && !Collection.IsMatch(w) && (Catalogue.IsMatch(w) || FormOf(w) != "other");

    /// <summary>The work an album is named for: its title without "Composer: " in front.</summary>
    public static string AlbumWork(string album) => ComposerPrefix.Replace(album.Trim(), "").Trim();

    private static bool StartsStructured(string title) =>
        RomanStart.IsMatch(title) || NumberStart.IsMatch(title) || SectionStart.IsMatch(title);

    private static (int Number, string Name) Number(string rest)
    {
        if (RomanStart.Match(rest) is { Success: true } r) return (NumberOf(r.Groups["n"].Value), r.Groups["rest"].Value.Trim());
        if (NumberStart.Match(rest) is { Success: true } n && n.Groups["rest"].Value.Trim().Length > 0)
            return (NumberOf(n.Groups["n"].Value), n.Groups["rest"].Value.Trim());
        return (0, rest);
    }

    private static string Tidy(string section)
    {
        string s = section.Trim().TrimEnd('.', ':', ',');
        return s.Length > 0 ? char.ToUpper(s[0], CultureInfo.InvariantCulture) + s[1..] : s;
    }

    public static int NumberOf(string text)
    {
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return n;
        Dictionary<char, int> values = new() { ['I'] = 1, ['V'] = 5, ['X'] = 10, ['L'] = 50, ['C'] = 100 };
        int total = 0;
        string up = text.ToUpperInvariant();
        for (int i = 0; i < up.Length; i++)
        {
            int v = values.GetValueOrDefault(up[i]);
            int next = i + 1 < up.Length ? values.GetValueOrDefault(up[i + 1]) : 0;
            total += v < next ? -v : v;
        }
        return total;
    }

    /// <summary>The order parts come in (Prologue first, Epilogue last, then by their number), for sorting.</summary>
    public static int SectionRank(string section)
    {
        string s = section.ToLowerInvariant();
        if (s.StartsWith("prolog") || s.StartsWith("vorspiel")) return 0;
        if (s.StartsWith("epilog")) return 900;
        string[] words = { "one", "two", "three", "four", "five", "six" };
        string[] ordinals = { "erst", "zweit", "dritt", "viert", "fünft", "first", "second", "third", "fourth", "fifth", "prim", "second", "terz", "quart" };
        foreach (string token in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(token, out int n)) return n * 10;
            if (Regex.IsMatch(token, "^[ivx]+$")) return NumberOf(token) * 10;
            int w = Array.IndexOf(words, token);
            if (w >= 0) return (w + 1) * 10;
        }
        for (int i = 0; i < ordinals.Length; i++)
            if (s.StartsWith(ordinals[i])) return (i % 5 + 1) * 10;
        return 500;
    }
}
