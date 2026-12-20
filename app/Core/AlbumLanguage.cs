using System.Globalization;

namespace HtpcPlayer.Core;

/// <summary>The language an album is in: its LANGUAGE tag (a name or an ISO code), else a guess from the script its titles are written in.</summary>
public static class AlbumLanguage
{
    private static readonly Dictionary<string, string> ThreeLetters = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en", ["jpn"] = "ja", ["kor"] = "ko", ["zho"] = "zh", ["chi"] = "zh", ["spa"] = "es", ["por"] = "pt", ["fra"] = "fr", ["fre"] = "fr",
        ["deu"] = "de", ["ger"] = "de", ["ita"] = "it", ["rus"] = "ru", ["swe"] = "sv", ["nor"] = "nb", ["dan"] = "da", ["fin"] = "fi", ["nld"] = "nl",
        ["dut"] = "nl", ["pol"] = "pl", ["tur"] = "tr", ["ara"] = "ar", ["heb"] = "he", ["hin"] = "hi", ["tha"] = "th", ["vie"] = "vi", ["ukr"] = "uk",
        ["ces"] = "cs", ["cze"] = "cs", ["ell"] = "el", ["gre"] = "el", ["hun"] = "hu", ["ron"] = "ro", ["lat"] = "la", ["ind"] = "id",
    };

    public static string Of(AlbumInfo album)
    {
        string tag = album.Tracks.Select(t => t.Custom != null && t.Custom.TryGetValue("x_language", out string? v) ? v : "").FirstOrDefault(v => v.Length > 0) ?? "";
        if (tag.Length > 0) return Name(tag);
        string code = Guess(album.Tracks.Take(12).Select(t => t.Title).Append(album.Title));
        return code.Length > 0 ? Name(code) : "";
    }

    /// <summary>The language's name as it is written in the LANGUAGE tag ("English"), for the editor to fill in.</summary>
    public static string Detected(IEnumerable<string> texts)
    {
        string code = Guess(texts);
        if (code.Length == 0) return "";
        try { return CultureInfo.GetCultureInfo(code).EnglishName; }
        catch (CultureNotFoundException) { return ""; }
    }

    private static readonly Dictionary<string, HashSet<string>> StopWords = new()
    {
        ["en"] = new(StringComparer.OrdinalIgnoreCase) { "the", "of", "and", "you", "your", "my", "me", "in", "to", "is", "it", "for", "with", "on", "love", "time", "night", "we", "i", "a", "an", "all", "no", "be", "this", "that", "don't", "i'm", "can't", "baby", "heart", "dream", "world", "life", "feel" },
        ["es"] = new(StringComparer.OrdinalIgnoreCase) { "el", "la", "los", "las", "de", "del", "y", "que", "un", "una", "por", "con", "para", "mi", "tu", "amor", "te", "no", "se", "en", "es", "vida", "corazón", "noche" },
        ["pt"] = new(StringComparer.OrdinalIgnoreCase) { "o", "a", "os", "as", "de", "do", "da", "dos", "das", "e", "que", "um", "uma", "por", "com", "para", "meu", "minha", "amor", "não", "você", "em", "é", "vida", "coração", "noite" },
        ["fr"] = new(StringComparer.OrdinalIgnoreCase) { "le", "la", "les", "de", "des", "du", "et", "un", "une", "pour", "avec", "mon", "ma", "je", "tu", "il", "amour", "ne", "pas", "est", "dans", "nuit", "coeur", "vie" },
        ["de"] = new(StringComparer.OrdinalIgnoreCase) { "der", "die", "das", "und", "ein", "eine", "ich", "du", "nicht", "mit", "für", "von", "ist", "liebe", "nacht", "mein", "dein", "zu", "im", "auf" },
        ["it"] = new(StringComparer.OrdinalIgnoreCase) { "il", "lo", "la", "gli", "le", "di", "del", "della", "e", "che", "un", "una", "per", "con", "mio", "mia", "amore", "non", "sei", "è", "notte", "cuore", "vita" },
    };

    /// <summary>The language of some titles: by the script they are written in, and for the Latin script by the words (English when
    /// nothing says otherwise and no letter is accented). Empty when there is nothing to go by.</summary>
    public static string Guess(IEnumerable<string> texts)
    {
        string text = string.Concat(texts.Select(t => t + " "));
        int kana = 0, hangul = 0, han = 0, cyrillic = 0, arabic = 0, thai = 0, latin = 0, accented = 0;
        foreach (char c in text)
        {
            if (c is >= '\u3040' and <= '\u30FF') kana++;
            else if (c is >= '\uAC00' and <= '\uD7AF' or >= '\u1100' and <= '\u11FF') hangul++;
            else if (c is >= '\u4E00' and <= '\u9FFF') han++;
            else if (c is >= '\u0400' and <= '\u04FF') cyrillic++;
            else if (c is >= '\u0600' and <= '\u06FF') arabic++;
            else if (c is >= '\u0E00' and <= '\u0E7F') thai++;
            else if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')) latin++;
            else if (c is >= '\u00C0' and <= '\u024F') accented++;
        }
        if (kana + hangul + han + cyrillic + arabic + thai > 0)
            return kana > 0 ? "ja" : hangul > 0 ? "ko" : han > 0 ? "zh" : cyrillic > 0 ? "ru" : arabic > 0 ? "ar" : "th";
        if (latin < 3) return "";
        string[] words = text.Split(new[] { ' ', '-', '(', ')', '[', ']', ',', '.', '!', '?', ':', ';', '/', '"' }, StringSplitOptions.RemoveEmptyEntries);
        string best = "";
        int bestScore = 0;
        foreach ((string lang, HashSet<string> set) in StopWords)
        {
            int score = words.Count(w => set.Contains(w.Trim('\'')));
            if (score > bestScore) { best = lang; bestScore = score; }
        }
        if (bestScore > 0) return best;
        // (no clue in the words: plain letters without accents are most likely English)
        return accented == 0 ? "en" : "";
    }

    private static string Name(string tag)
    {
        string t = tag.Trim();
        string code = ThreeLetters.TryGetValue(t, out string? two) ? two : t;
        try
        {
            if (code.Length is 2 or 5 && !code.Any(char.IsDigit)) return EditionTags.Cap(CultureInfo.GetCultureInfo(code).DisplayName);
        }
        catch (CultureNotFoundException) { /* a name: shown as it is */ }
        return EditionTags.Cap(t);
    }
}
