using System.Globalization;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Lyrics;

/// <summary>
/// Lê letras em vários formatos:
///  • LRC padrão: [mm:ss.xx] texto  (fração com 1 a 3 dígitos; "." ou ":" como separador)
///  • várias marcas na mesma linha: [00:12.00][01:05.50] texto
///  • LRC "enhanced" com tempo por palavra: [00:12.00] &lt;00:12.00&gt;Palavra &lt;00:12.40&gt;outra
///  • metadados [ti:] [ar:] e [offset:±ms]
///  • legendas SRT e WebVTT
///  • texto puro, sem tempos (rolagem proporcional ao andamento da música)
/// </summary>
public static class LyricsParser
{
    private static readonly Regex TimeTag = new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex LeadingTags = new(@"^(?:\s*\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\])+", RegexOptions.Compiled);
    private static readonly Regex WordTag = new(@"<(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?>", RegexOptions.Compiled);
    private static readonly Regex MetaTag = new(@"^\s*\[([A-Za-z#]+):(.*)\]\s*$", RegexOptions.Compiled);
    private static readonly Regex AnyTimeTag = new(@"\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]", RegexOptions.Compiled);
    private static readonly Regex SubtitleTime = new(
        @"(?:(\d{1,2}):)?(\d{1,2}):(\d{2})[,.](\d{1,3})\s*-->\s*(?:(\d{1,2}):)?(\d{1,2}):(\d{2})[,.](\d{1,3})",
        RegexOptions.Compiled);
    private static readonly Regex MarkupTag = new(@"<[^>]+>|\{[^}]*\}", RegexOptions.Compiled);

    /// <summary>Escolhe a melhor entre várias fontes: a primeira sincronizada, senão a primeira com texto.</summary>
    public static LyricsDoc? ParseBest(IEnumerable<(string Source, string Text)> candidates)
    {
        LyricsDoc? firstPlain = null;
        foreach ((string source, string text) in candidates)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;

            LyricsDoc doc = Parse(text);
            doc.Source = source;
            if (doc.Lines.Count == 0) continue;
            if (doc.IsSynced) return doc;
            firstPlain ??= doc;
        }
        return firstPlain;
    }

    public static LyricsDoc Parse(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF');

        if (SubtitleTime.IsMatch(text))
        {
            LyricsDoc subtitles = ParseSubtitles(text);
            if (subtitles.Lines.Count > 0) return subtitles;
        }

        LyricsDoc lrc = ParseLrc(text);
        return lrc.IsSynced ? lrc : ParsePlain(text);
    }

    /// <summary>Várias linhas vazias seguidas (marcadores de trecho instrumental) viram uma só.</summary>
    private static List<LyricsLine> CollapseBlanks(IEnumerable<LyricsLine> lines)
    {
        List<LyricsLine> result = new();
        foreach (LyricsLine line in lines)
        {
            bool blank = string.IsNullOrWhiteSpace(line.Text) && line.Words is not { Count: > 0 };
            if (blank && result.Count > 0 && string.IsNullOrWhiteSpace(result[^1].Text)) continue;
            result.Add(line);
        }
        return result;
    }

    // ---------------------------------------------------------------- LRC

    private static LyricsDoc ParseLrc(string text)
    {
        LyricsDoc doc = new();
        double offset = 0;
        List<LyricsLine> entries = new();

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Length == 0) continue;

            Match meta = MetaTag.Match(line);
            if (meta.Success)
            {
                string key = meta.Groups[1].Value.ToLowerInvariant();
                string value = meta.Groups[2].Value.Trim();
                switch (key)
                {
                    case "offset":
                        double.TryParse(value, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out offset);
                        break;
                    case "ti": doc.Title = value; break;
                    case "ar": doc.Artist = value; break;
                }
                continue;
            }

            Match lead = LeadingTags.Match(line);
            if (!lead.Success) continue;

            List<double> times = TimeTag.Matches(lead.Value).Select(m => ToMs(m, 1)).ToList();
            string body = line[lead.Length..];
            (string plain, List<LyricsWord>? words) = ParseWords(body);

            foreach (double t in times)
            {
                LyricsLine entry = new() { TimeMs = t, Text = plain };
                if (words != null)
                {
                    entry.Words = words.Select(w => new LyricsWord { TimeMs = w.TimeMs < 0 ? t : w.TimeMs, Text = w.Text }).ToList();
                }
                entries.Add(entry);
            }
        }

        // [offset:+500]: valor positivo faz a letra aparecer mais cedo.
        foreach (LyricsLine entry in entries)
        {
            entry.TimeMs = Math.Max(0, entry.TimeMs - offset);
            if (entry.Words != null)
                foreach (LyricsWord w in entry.Words) w.TimeMs = Math.Max(0, w.TimeMs - offset);
        }

        doc.Lines.AddRange(CollapseBlanks(entries.OrderBy(l => l.TimeMs))); // OrderBy é estável
        doc.IsSynced = doc.Lines.Count > 0;
        return doc;
    }

    private static (string text, List<LyricsWord>? words) ParseWords(string body)
    {
        MatchCollection marks = WordTag.Matches(body);
        if (marks.Count == 0) return (body.Trim(), null);

        List<LyricsWord> words = new();
        double current = -1;
        int last = 0;

        foreach (Match m in marks)
        {
            string segment = body[last..m.Index];
            if (segment.Length > 0) words.Add(new LyricsWord { TimeMs = current, Text = segment });
            current = ToMs(m, 1);
            last = m.Index + m.Length;
        }

        string tail = body[last..];
        if (tail.Length > 0) words.Add(new LyricsWord { TimeMs = current, Text = tail });

        string text = string.Concat(words.Select(w => w.Text)).Trim();
        if (words.Count == 0) return (text, null);
        return (text, words);
    }

    // Grupos: 1 = minutos, 2 = segundos, 3 = fração (opcional), começando em firstGroup.
    private static double ToMs(Match m, int firstGroup)
    {
        double minutes = double.Parse(m.Groups[firstGroup].Value, CultureInfo.InvariantCulture);
        double seconds = double.Parse(m.Groups[firstGroup + 1].Value, CultureInfo.InvariantCulture);
        return (minutes * 60 + seconds) * 1000 + FractionMs(m.Groups[firstGroup + 2].Value);
    }

    private static double FractionMs(string digits)
    {
        if (string.IsNullOrEmpty(digits)) return 0;
        double value = double.Parse(digits, CultureInfo.InvariantCulture);
        return digits.Length switch { 1 => value * 100, 2 => value * 10, _ => value };
    }

    // ---------------------------------------------------------------- SRT / VTT

    private static LyricsDoc ParseSubtitles(string text)
    {
        LyricsDoc doc = new();

        foreach (string block in Regex.Split(text, @"\n\s*\n"))
        {
            string[] lines = block.Split('\n');
            int timeIndex = Array.FindIndex(lines, l => SubtitleTime.IsMatch(l));
            if (timeIndex < 0) continue;

            Match m = SubtitleTime.Match(lines[timeIndex]);
            double hours = m.Groups[1].Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            double start = ((hours * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) * 60
                            + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)) * 1000
                           + FractionMs(m.Groups[4].Value);

            string body = string.Join(" ", lines.Skip(timeIndex + 1).Select(l => MarkupTag.Replace(l, "").Trim()).Where(l => l.Length > 0));
            doc.Lines.Add(new LyricsLine { TimeMs = start, Text = body });
        }

        doc.Lines.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
        List<LyricsLine> merged = CollapseBlanks(doc.Lines);
        doc.Lines.Clear();
        doc.Lines.AddRange(merged);
        doc.IsSynced = doc.Lines.Count > 0;
        return doc;
    }

    // ---------------------------------------------------------------- texto puro

    private static LyricsDoc ParsePlain(string text)
    {
        LyricsDoc doc = new() { IsSynced = false };
        foreach (string raw in text.Split('\n'))
        {
            string line = AnyTimeTag.Replace(raw, "").TrimEnd();
            if (MetaTag.IsMatch(line)) continue;
            doc.Lines.Add(new LyricsLine { TimeMs = -1, Text = line });
        }

        while (doc.Lines.Count > 0 && doc.Lines[^1].Text.Length == 0) doc.Lines.RemoveAt(doc.Lines.Count - 1);
        return doc;
    }
}
