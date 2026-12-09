using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>Onde a romanização pode aparecer (cada lugar liga e desliga separadamente nas configurações).</summary>
public enum RomanPlace { NowPlaying, Artists, Albums, Tracks, Queue }

/// <summary>
/// Romaniza nomes em escritas não latinas (japonês, chinês, coreano, russo, grego, árabe...) para mostrar ao lado do original.
///
/// • Hangul (revisão romanizada), kana (Hepburn), cirílico e grego: convertidos aqui, na hora, sem internet.
/// • Kanji/hanzi e outras escritas: precisam de dicionário; usam uma consulta online (Google Tradutor) que é GUARDADA em disco
///   (%AppData%\HtpcPlayer\romanization.json), então cada trecho é consultado uma única vez. Dá para desligar a consulta online.
///
/// O texto é dividido em trechos por escrita: só os trechos não latinos são romanizados ("王菲 Live" → "Wáng fēi Live").
/// Textos que já trazem uma palavra latina de 3+ letras (ex.: "王菲 (Faye Wong)") não são romanizados: já têm a forma latina.
/// </summary>
public sealed class Romanizer
{
    private enum Script { Neutral, Latin, Cjk, Hangul, Cyrillic, Greek, Other }

    private static readonly HttpClient Http = CreateHttp();

    private readonly Dictionary<string, string> runs = new();   // trecho → romanização ("" = nada a mostrar)
    private readonly Dictionary<string, string> custom = new();   // edições do usuário: nome inteiro → romanização ("-" = não mostrar)
    private readonly Dictionary<string, (int Version, string? Value, long Until)> composed = new();
    private readonly LinkedList<string> queue = new();
    private readonly HashSet<string> pending = new();
    private readonly object gate = new();
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private int version;
    private int workers;
    private int failures;
    private long offlineUntil;
    private bool notifyScheduled, saveScheduled, dirty;

    /// <summary>Permite a consulta online para kanji/hanzi e outras escritas.</summary>
    public bool UseOnline { get; set; } = true;

    /// <summary>Aumenta quando chegam novas romanizações (as células comparam para saber se precisam redesenhar).</summary>
    public int Version => Volatile.Read(ref version);

    /// <summary>Chegaram novas romanizações (na thread da interface, agrupado).</summary>
    public event Action? Updated;

    private static string CachePath => Path.Combine(AppConfig.DataDir, "romanization.json");
    private static string CustomPath => Path.Combine(AppConfig.DataDir, "romanization_custom.json");

    public Romanizer()
    {
        try
        {
            if (File.Exists(CachePath))
            {
                Dictionary<string, string>? saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(CachePath));
                if (saved != null) foreach (KeyValuePair<string, string> pair in saved) runs[pair.Key] = pair.Value;
            }
        }
        catch
        {
            // cache ilegível: recomeça vazio
        }

        try
        {
            if (File.Exists(CustomPath))
            {
                Dictionary<string, string>? mine = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(CustomPath));
                if (mine != null) foreach (KeyValuePair<string, string> pair in mine) custom[pair.Key] = pair.Value;
            }
        }
        catch
        {
            // arquivo de edições ilegível: começa sem edições
        }
    }

    private static HttpClient CreateHttp()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) HtpcPlayer/1.0");
        return http;
    }

    // ================================================================ uso

    /// <summary>
    /// A romanização do texto, ou null se não há nada a mostrar (já é latino) ou se ainda está sendo consultada
    /// (as telas são avisadas por <see cref="Updated"/> quando ela chegar).
    /// </summary>
    public string? TryGet(string? text)
    {
        try
        {
            return TryGetCore(text);
        }
        catch
        {
            return null;   // a romanização nunca pode derrubar a tela
        }
    }

    /// <summary>
    /// A lyrics line's romanization: as <see cref="TryGet"/>, but a line with Latin words in it ("君の名は I love you") is
    /// romanized too (its Latin words kept), where a name with a Latin word already carries its Latin form.
    /// </summary>
    public string? TryGetLine(string? text)
    {
        try
        {
            return TryGetCore(text, mixed: true);
        }
        catch
        {
            return null;
        }
    }

    private string? TryGetCore(string? text, bool mixed = false)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 200) return null;

        // Uma edição do usuário vale mais que a romanização automática
        lock (gate)
        {
            if (custom.TryGetValue(text, out string? mine)) return mine == "-" ? null : mine;
        }

        int current = Version;
        long now = Environment.TickCount64;
        string key = mixed ? "\u0002" + text : text;
        if (composed.TryGetValue(key, out (int Version, string? Value, long Until) hit)
            && hit.Version == current && (hit.Value != null || now < hit.Until))
            return hit.Value;

        string? value = Compose(text, true, out _, mixed);
        composed[key] = (current, value, now + 4000);   // sem resultado: tenta de novo em alguns segundos
        if (composed.Count > 5000) composed.Clear();
        return value;
    }

    private readonly Dictionary<string, (int Version, string? Value)> peeked = new();

    /// <summary>
    /// A romanização que JÁ se conhece (edição do usuário, conversão local ou consulta já guardada), SEM iniciar nenhuma consulta online.
    /// Serve para a busca: ela passa por milhares de nomes e não pode disparar uma consulta para cada um.
    /// </summary>
    public string? Peek(string? text)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 200 || !HasNonLatin(text)) return null;

            lock (gate)
            {
                if (custom.TryGetValue(text, out string? mine)) return mine == "-" ? null : mine;
            }

            int current = Version;
            if (peeked.TryGetValue(text, out (int Version, string? Value) hit) && hit.Version == current) return hit.Value;

            string? value = Compose(text, allowOnline: false);
            peeked[text] = (current, value);
            if (peeked.Count > 8000) peeked.Clear();
            return value;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>O nome tem letras de uma escrita não latina (dá para romanizar ou editar a romanização).</summary>
    public static bool NeedsRomanization(string? text) => !string.IsNullOrWhiteSpace(text) && HasNonLatin(text);

    /// <summary>Quantos nomes têm uma romanização editada por você.</summary>
    public int CustomCount
    {
        get { lock (gate) return custom.Count; }
    }

    /// <summary>O que aparece hoje para o nome: a sua edição ("-" = oculto), ou a romanização automática (null se não há).</summary>
    public string? Current(string text)
    {
        lock (gate)
        {
            if (custom.TryGetValue(text, out string? mine)) return mine;
        }
        return TryGet(text);
    }

    /// <summary>Define a romanização deste nome (texto vazio = volta à automática; "-" = não mostrar nenhuma).</summary>
    public void SetCustom(string text, string value)
    {
        string trimmed = value.Trim();
        lock (gate)
        {
            if (trimmed.Length == 0) custom.Remove(text);
            else custom[text] = trimmed;
        }
        CustomChanged();
    }

    /// <summary>Desfaz todas as edições (volta tudo à romanização automática).</summary>
    public void ClearCustom()
    {
        lock (gate) custom.Clear();
        CustomChanged();
    }

    private void CustomChanged()
    {
        Dictionary<string, string> snapshot;
        lock (gate) snapshot = new Dictionary<string, string>(custom);
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            if (snapshot.Count == 0) File.Delete(CustomPath);
            else File.WriteAllText(CustomPath, JsonSerializer.Serialize(snapshot));
        }
        catch
        {
            // sem permissão de escrita: a edição só vale nesta sessão
        }
        composed.Clear();
        Interlocked.Increment(ref version);
        Updated?.Invoke();
    }

    /// <summary>Esquece tudo o que foi consultado (Configurações). As edições do usuário ficam.</summary>
    public void ClearCache()
    {
        lock (gate)
        {
            runs.Clear();
            queue.Clear();
            pending.Clear();
            dirty = false;
        }
        composed.Clear();
        Interlocked.Increment(ref version);
        try { File.Delete(CachePath); } catch { }
        Updated?.Invoke();
    }

    /// <summary>
    /// For the tag tools (any thread): the romanization of the whole name, waiting for the online lookup when one is needed
    /// (up to about 20 seconds). The user's edit wins ("-" = none). Null = nothing to romanize (already Latin) or not found.
    /// </summary>
    public async Task<string?> RomanizeAsync(string? text, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 300) return null;
        lock (gate)
        {
            if (custom.TryGetValue(text, out string? mine)) return mine == "-" ? null : mine;
        }
        for (int attempt = 0; attempt < 40; attempt++)
        {
            string? value = Compose(text, UseOnline, out bool missing);
            if (value != null || !missing || !UseOnline) return value;
            lock (gate)
            {
                if (Environment.TickCount64 < offlineUntil) return null;
            }
            await Task.Delay(500, token).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>Grava o que ainda não foi gravado (ao fechar o programa).</summary>
    public void Flush() => SaveNow();

    // ================================================================ composição

    private string? Compose(string text, bool allowOnline = true) => Compose(text, allowOnline, out _);

    private string? Compose(string text, bool allowOnline, out bool missing, bool mixed = false)
    {
        missing = false;
        if (!HasNonLatin(text) || !mixed && HasLatinWord(text)) return null;

        StringBuilder sb = new();
        foreach ((Script script, string run) in Split(text))
        {
            if (script is Script.Neutral or Script.Latin)
            {
                sb.Append(run);
                continue;
            }

            string? roman = RomanizeRun(run, script, allowOnline);
            if (roman == null)
            {
                missing = true;
                return null;   // falta uma consulta online (ou a consulta está desligada)
            }
            sb.Append(roman);
        }

        string result = Tidy(sb.ToString());
        return result.Length == 0 || string.Equals(result, text.Trim(), StringComparison.OrdinalIgnoreCase) ? null : result;
    }

    private string? RomanizeRun(string run, Script script, bool allowOnline = true)
    {
        lock (gate)
        {
            if (runs.TryGetValue(run, out string? cached)) return cached.Length == 0 ? run : cached;
        }

        string? local = script switch
        {
            Script.Hangul => Hangul(run),
            Script.Cyrillic => Cyrillic(run),
            Script.Greek => Greek(run),
            Script.Cjk => Kana(run),   // só kana puro; com kanji/hanzi precisa do dicionário (consulta online)
            _ => null,
        };
        if (local != null)
        {
            lock (gate) runs[run] = local;
            return local;
        }

        if (UseOnline && allowOnline) Enqueue(run);
        return null;
    }

    /// <summary>O texto tem uma palavra latina de 3 letras ou mais (já traz a forma latina do nome).</summary>
    private static bool HasLatinWord(string text)
    {
        int streak = 0;
        foreach (char c in text)
        {
            if (Classify(c) == Script.Latin) { if (++streak >= 3) return true; }
            else streak = 0;
        }
        return false;
    }

    private static bool HasNonLatin(string text)
    {
        foreach (char c in text)
        {
            Script script = Classify(c);
            if (script is Script.Cjk or Script.Hangul or Script.Cyrillic or Script.Greek or Script.Other) return true;
        }
        return false;
    }

    private static Script Classify(char c)
    {
        if (c < 0x0250) return char.IsLetter(c) ? Script.Latin : Script.Neutral;
        if (c is >= '\uFF21' and <= '\uFF5A' && char.IsLetter(c)) return Script.Latin;   // letras latinas de largura total
        if (c is >= '\u0370' and <= '\u03FF') return Script.Greek;
        if (c is >= '\u0400' and <= '\u052F') return Script.Cyrillic;
        if (c is >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F' or >= '\uAC00' and <= '\uD7AF') return Script.Hangul;
        if (c is >= '\u3040' and <= '\u30FF' or >= '\u31F0' and <= '\u31FF' or >= '\u3400' and <= '\u4DBF'
            or >= '\u4E00' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF66' and <= '\uFF9F') return Script.Cjk;
        if (c is >= '\u3000' and <= '\u303F') return Script.Neutral;   // pontuação CJK
        return char.IsLetter(c) ? Script.Other : Script.Neutral;
    }

    /// <summary>Divide em trechos da mesma escrita; espaços e sinais entre letras da mesma escrita ficam no trecho.</summary>
    private static List<(Script, string)> Split(string text)
    {
        List<(Script, string)> result = new();
        StringBuilder run = new();
        StringBuilder neutral = new();
        Script current = Script.Neutral;

        void Flush()
        {
            if (run.Length > 0) result.Add((current, run.ToString()));
            run.Clear();
        }

        foreach (char c in text)
        {
            Script script = Classify(c);
            if (script == Script.Neutral)
            {
                neutral.Append(c);
                continue;
            }

            if (run.Length > 0 && script == current)
            {
                run.Append(neutral).Append(c);   // o que havia no meio fica junto
                neutral.Clear();
                continue;
            }

            Flush();
            if (neutral.Length > 0) result.Add((Script.Neutral, neutral.ToString()));
            neutral.Clear();
            current = script;
            run.Append(c);
        }

        Flush();
        if (neutral.Length > 0) result.Add((Script.Neutral, neutral.ToString()));
        return result;
    }

    private static string Tidy(string text)
    {
        string collapsed = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        return collapsed.Length == 0 ? "" : char.ToUpperInvariant(collapsed[0]) + collapsed[1..];
    }

    // ================================================================ hangul (romanização revisada)

    private static readonly string[] HangulInitials = { "g", "kk", "n", "d", "tt", "r", "m", "b", "pp", "s", "ss", "", "j", "jj", "ch", "k", "t", "p", "h" };
    private static readonly string[] HangulMedials = { "a", "ae", "ya", "yae", "eo", "e", "yeo", "ye", "o", "wa", "wae", "oe", "yo", "u", "wo", "we", "wi", "yu", "eu", "ui", "i" };
    private static readonly string[] HangulFinals = { "", "k", "k", "k", "n", "n", "n", "t", "l", "k", "m", "l", "l", "l", "p", "l", "m", "p", "p", "t", "t", "ng", "t", "t", "k", "t", "p", "t" };

    // quando a sílaba seguinte começa com ㅇ (vogal), a consoante final "passa" para ela
    private static readonly Dictionary<int, string> HangulLiaison = new()
    {
        [1] = "g", [2] = "kk", [4] = "n", [7] = "d", [8] = "r", [16] = "m", [17] = "b", [19] = "s", [20] = "ss",
        [22] = "j", [23] = "ch", [24] = "k", [25] = "t", [26] = "p", [27] = "",
    };

    private static string? Hangul(string text)
    {
        StringBuilder sb = new();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is < '\uAC00' or > '\uD7AF')
            {
                if (Classify(c) == Script.Hangul) return null;   // jamo solto: deixa para a consulta online
                sb.Append(c);
                continue;
            }

            int code = c - 0xAC00;
            int initial = code / 588, medial = code % 588 / 28, final = code % 28;
            string tail = HangulFinals[final];

            if (final != 0 && i + 1 < text.Length && text[i + 1] is >= '\uAC00' and <= '\uD7AF'
                && (text[i + 1] - 0xAC00) / 588 == 11 && HangulLiaison.TryGetValue(final, out string? moved))
            {
                tail = "";
                sb.Append(HangulInitials[initial]).Append(HangulMedials[medial]).Append(moved);
                continue;
            }

            // a sílaba seguinte já recebeu a consoante (acima): sem ela, o início fica vazio (ㅇ)
            sb.Append(HangulInitials[initial]).Append(HangulMedials[medial]).Append(tail);
        }

        // Maiúscula no começo de cada palavra
        string[] words = sb.ToString().Split(' ');
        for (int i = 0; i < words.Length; i++)
            if (words[i].Length > 0) words[i] = char.ToUpperInvariant(words[i][0]) + words[i][1..];
        return string.Join(" ", words);
    }

    // ================================================================ kana (Hepburn)

    private static readonly Dictionary<char, string> KanaTable = BuildKana();

    private static Dictionary<char, string> BuildKana()
    {
        Dictionary<char, string> d = new();
        void Add(string chars, params string[] romaji)
        {
            for (int i = 0; i < chars.Length; i++) d[chars[i]] = romaji[i];
        }

        Add("あいうえお", "a", "i", "u", "e", "o");
        Add("かきくけこ", "ka", "ki", "ku", "ke", "ko");
        Add("がぎぐげご", "ga", "gi", "gu", "ge", "go");
        Add("さしすせそ", "sa", "shi", "su", "se", "so");
        Add("ざじずぜぞ", "za", "ji", "zu", "ze", "zo");
        Add("たちつてと", "ta", "chi", "tsu", "te", "to");
        Add("だぢづでど", "da", "ji", "zu", "de", "do");
        Add("なにぬねの", "na", "ni", "nu", "ne", "no");
        Add("はひふへほ", "ha", "hi", "fu", "he", "ho");
        Add("ばびぶべぼ", "ba", "bi", "bu", "be", "bo");
        Add("ぱぴぷぺぽ", "pa", "pi", "pu", "pe", "po");
        Add("まみむめも", "ma", "mi", "mu", "me", "mo");
        Add("やゆよ", "ya", "yu", "yo");
        Add("らりるれろ", "ra", "ri", "ru", "re", "ro");
        Add("わゐゑを", "wa", "i", "e", "o");
        Add("ぁぃぅぇぉ", "a", "i", "u", "e", "o");
        Add("ゃゅょゎ", "ya", "yu", "yo", "wa");
        d['ん'] = "n";
        d['ゔ'] = "vu";
        return d;
    }

    private static bool IsHan(char c) => c is >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF';

    /// <summary>Kana → romaji. Devolve null se o trecho tem kanji/hanzi (precisa de dicionário).</summary>
    private static string? Kana(string text)
    {
        text = text.Normalize(NormalizationForm.FormKC);   // katakana de meia largura → largura normal
        StringBuilder sb = new();
        bool doubleNext = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (IsHan(c)) return null;

            if (c == 'ヵ') c = 'か';
            else if (c == 'ヶ') c = 'け';
            char h = c is >= 'ァ' and <= 'ヶ' ? (char)(c - 0x60) : c;   // katakana → hiragana

            if (h == 'ー') { Lengthen(sb); continue; }
            if (h == 'っ') { doubleNext = true; continue; }

            if (!KanaTable.TryGetValue(h, out string? syllable))
            {
                sb.Append(c switch { '、' => ", ", '。' => ". ", '・' => " ", '　' => " ", _ => c.ToString() });
                doubleNext = false;
                continue;
            }

            if (i + 1 < text.Length)
            {
                char next = text[i + 1];
                char hn = next is >= 'ァ' and <= 'ヶ' ? (char)(next - 0x60) : next;

                if (hn is 'ゃ' or 'ゅ' or 'ょ' && syllable.Length >= 2)
                {
                    // きゃ → kya, しゃ → sha, ちゃ → cha, じゃ → ja
                    string stem = syllable[..^1];
                    string vowel = KanaTable[hn][1..];
                    syllable = stem is "sh" or "ch" or "j" ? stem + vowel : stem + "y" + vowel;
                    i++;
                }
                else if (hn is 'ぁ' or 'ぃ' or 'ぅ' or 'ぇ' or 'ぉ' && (syllable.Length >= 2 || syllable == "u"))
                {
                    // ファ → fa, ティ → ti, ウィ → wi
                    string stem = syllable.Length >= 2 ? syllable[..^1] : "w";
                    syllable = stem + KanaTable[hn];
                    i++;
                }
            }

            if (syllable == "n" && i + 1 < text.Length)
            {
                char nn = text[i + 1];
                char hn2 = nn is >= 'ァ' and <= 'ヶ' ? (char)(nn - 0x60) : nn;
                if (KanaTable.TryGetValue(hn2, out string? following) && "aiueoy".Contains(following[0])) syllable = "n'";
            }

            if (doubleNext)
            {
                syllable = syllable.StartsWith("ch") ? "t" + syllable : syllable[0] + syllable;
                doubleNext = false;
            }
            sb.Append(syllable);
        }
        return sb.ToString();
    }

    private static void Lengthen(StringBuilder sb)
    {
        if (sb.Length == 0) return;
        char last = sb[^1];
        char? macron = last switch { 'a' => 'ā', 'i' => 'ī', 'u' => 'ū', 'e' => 'ē', 'o' => 'ō', _ => null };
        if (macron is char m) sb[^1] = m;
    }

    // ================================================================ cirílico e grego

    private static readonly Dictionary<char, string> CyrillicTable = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
        ['у'] = "u", ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya", ['і'] = "i", ['ї'] = "yi", ['є'] = "ye", ['ґ'] = "g", ['ў'] = "u",
    };

    private static readonly Dictionary<char, string> GreekTable = new()
    {
        ['α'] = "a", ['β'] = "v", ['γ'] = "g", ['δ'] = "d", ['ε'] = "e", ['ζ'] = "z", ['η'] = "i", ['θ'] = "th", ['ι'] = "i", ['κ'] = "k",
        ['λ'] = "l", ['μ'] = "m", ['ν'] = "n", ['ξ'] = "x", ['ο'] = "o", ['π'] = "p", ['ρ'] = "r", ['σ'] = "s", ['ς'] = "s", ['τ'] = "t",
        ['υ'] = "y", ['φ'] = "f", ['χ'] = "ch", ['ψ'] = "ps", ['ω'] = "o",
    };

    private static string? Cyrillic(string text) => Map(text, CyrillicTable);

    private static string? Greek(string text)
    {
        // tira os acentos (ά → α) antes de converter
        StringBuilder plain = new();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
        return Map(plain.ToString(), GreekTable);
    }

    private static string? Map(string text, Dictionary<char, string> table)
    {
        StringBuilder sb = new();
        foreach (char c in text)
        {
            char lower = char.ToLowerInvariant(c);
            if (table.TryGetValue(lower, out string? latin))
            {
                if (char.IsUpper(c) && latin.Length > 0) latin = char.ToUpperInvariant(latin[0]) + latin[1..];
                sb.Append(latin);
            }
            else if (char.IsLetter(c) && Classify(c) is Script.Cyrillic or Script.Greek)
            {
                return null;   // letra que a tabela não conhece: deixa para a consulta online
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    // ================================================================ consulta online (com cache em disco)

    private void Enqueue(string run)
    {
        lock (gate)
        {
            if (pending.Contains(run))
            {
                LinkedListNode<string>? node = queue.Find(run);
                if (node != null && node != queue.First)
                {
                    queue.Remove(node);
                    queue.AddFirst(node);   // o que acabou de aparecer na tela é consultado primeiro
                }
            }
            else
            {
                pending.Add(run);
                queue.AddFirst(run);
                while (queue.Count > 600)
                {
                    pending.Remove(queue.Last!.Value);
                    queue.RemoveLast();
                }
            }

            if (workers < 2 && Environment.TickCount64 >= offlineUntil)
            {
                workers++;
                _ = Task.Run(PumpAsync);
            }
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            await PumpLoopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLog.Write("romanização (consulta)", ex);
            lock (gate) workers = 0;
        }
    }

    private async Task PumpLoopAsync()
    {
        while (true)
        {
            string? run = null;
            lock (gate)
            {
                if (queue.Count > 0 && Environment.TickCount64 >= offlineUntil)
                {
                    run = queue.First!.Value;
                    queue.RemoveFirst();
                }
                else
                {
                    workers--;
                }
            }
            if (run == null) return;

            string? result = await FetchOnlineAsync(run).ConfigureAwait(false);
            lock (gate)
            {
                pending.Remove(run);
                if (result != null)
                {
                    runs[run] = result;
                    failures = 0;
                    dirty = true;
                }
                else if (++failures >= 3)
                {
                    offlineUntil = Environment.TickCount64 + 60_000;   // sem internet (ou bloqueado): espera um minuto
                    failures = 0;
                }
            }

            if (result != null)
            {
                Interlocked.Increment(ref version);
                ScheduleNotify();
                ScheduleSave();
            }
            await Task.Delay(120).ConfigureAwait(false);   // sem martelar o serviço
        }
    }

    /// <summary>A romanização de um trecho ("" se o serviço não tem nada a mostrar; null se a consulta falhou).</summary>
    private static async Task<string?> FetchOnlineAsync(string run)
    {
        CrashLog.Mark("romanização: consultando " + run);
        try
        {
            string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=en&dt=t&dt=rm&q=" + Uri.EscapeDataString(run);
            using HttpResponseMessage response = await Http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array) return "";

            List<string> parts = new();
            foreach (JsonElement segment in root[0].EnumerateArray())
            {
                // o trecho de romanização: [null, null, "romanização do destino", "romanização da ORIGEM"]
                if (segment.ValueKind != JsonValueKind.Array || segment.GetArrayLength() < 3) continue;
                if (segment[0].ValueKind != JsonValueKind.Null || segment[1].ValueKind != JsonValueKind.Null) continue;

                string? source = segment.GetArrayLength() > 3 && segment[3].ValueKind == JsonValueKind.String ? segment[3].GetString() : null;
                string? other = segment[2].ValueKind == JsonValueKind.String ? segment[2].GetString() : null;
                string? chosen = !string.IsNullOrWhiteSpace(source) ? source : other;
                if (!string.IsNullOrWhiteSpace(chosen)) parts.Add(chosen!.Trim());
            }
            return string.Join(" ", parts);
        }
        catch
        {
            return null;
        }
    }

    private void ScheduleNotify()
    {
        lock (gate)
        {
            if (notifyScheduled) return;
            notifyScheduled = true;
        }
        _ = Task.Delay(450).ContinueWith(_ => ui.BeginInvoke(new Action(() =>
        {
            lock (gate) notifyScheduled = false;
            Updated?.Invoke();
        })));
    }

    private void ScheduleSave()
    {
        lock (gate)
        {
            if (saveScheduled) return;
            saveScheduled = true;
        }
        _ = Task.Delay(5000).ContinueWith(_ => SaveNow());
    }

    private void SaveNow()
    {
        Dictionary<string, string> snapshot;
        lock (gate)
        {
            saveScheduled = false;
            if (!dirty) return;
            dirty = false;
            snapshot = new Dictionary<string, string>(runs);
        }

        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(snapshot));
        }
        catch
        {
            // sem permissão de escrita: o cache só vale nesta sessão
        }
    }
}
