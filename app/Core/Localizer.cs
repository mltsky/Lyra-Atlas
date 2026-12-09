using System.IO;
using System.Globalization;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// Idiomas em arquivos JSON simples (chave: texto). Procura em Languages\ ao lado do executável
/// e em %AppData%\HtpcPlayer\Languages (este último tem prioridade e permite novos idiomas).
/// </summary>
public sealed class Localizer
{
    private Dictionary<string, string> current = new();
    private Dictionary<string, string> fallback = new();

    public string Language { get; private set; } = "en";

    /// <summary>Opção "maiúscula na interface": off | words (toda palavra) | second (palavras depois da primeira).</summary>
    public static string Capitalize { get; set; } = "off";

    private static readonly string[] CapitalizePrefixes = { "settings.", "hint.", "library.", "queue.", "rate.", "mini.", "action.", "tags.", "menu.", "search." };

    public string this[string key]
    {
        get
        {
            string text = current.TryGetValue(key, out string? v) ? v :
                fallback.TryGetValue(key, out string? f) ? f : key;
            return Capitalize == "off" ? text : CapitalizeLabel(key, text);
        }
    }

    public bool Has(string key) => current.ContainsKey(key) || fallback.ContainsKey(key);

    /// <summary>Só rótulos curtos (não frases, avisos nem textos de ajuda).</summary>
    private static string CapitalizeLabel(string key, string text)
    {
        if (text.Length == 0 || text.Length > 52 || text.EndsWith('.') || key.Contains(".desc") || key.Contains(".help")) return text;
        if (!CapitalizePrefixes.Any(key.StartsWith)) return text;

        char[] chars = text.ToCharArray();
        bool atWordStart = true, firstWord = true;
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsWhiteSpace(chars[i]))
            {
                atWordStart = true;
                continue;
            }
            if (!atWordStart) continue;
            atWordStart = false;
            if (char.IsLetter(chars[i]) && (Capitalize == "words" || !firstWord)) chars[i] = char.ToUpperInvariant(chars[i]);
            firstWord = false;
        }
        return new string(chars);
    }

    public string Format(string key, params object[] args)
    {
        try { return string.Format(this[key], args); }
        catch (FormatException) { return this[key]; }
    }

    /// <summary>O nome do idioma escrito no próprio idioma (chave "language.name" do arquivo), ex.: "Português (Brasil)".</summary>
    public static string NativeName(string code)
    {
        Dictionary<string, string> data = ReadMerged(code);
        return data.TryGetValue("language.name", out string? name) && name.Length > 0 ? name : code;
    }

    private static IEnumerable<string> Dirs()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "Languages");
        yield return Path.Combine(AppConfig.DataDir, "Languages");
    }

    public static List<string> Available()
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in Dirs())
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir, "*.json"))
                names.Add(Path.GetFileNameWithoutExtension(file));
        }
        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Load(string requested)
    {
        List<string> available = Available();
        string wanted = requested.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.CurrentUICulture.Name
            : requested;
        string wantedBase = wanted.Split('-')[0];

        string pick =
            available.FirstOrDefault(a => a.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            ?? available.FirstOrDefault(a => a.Split('-')[0].Equals(wantedBase, StringComparison.OrdinalIgnoreCase))
            ?? "en";

        fallback = ReadMerged("en");
        current = pick.Equals("en", StringComparison.OrdinalIgnoreCase) ? fallback : ReadMerged(pick);
        Language = pick;
    }

    private static Dictionary<string, string> ReadMerged(string name)
    {
        Dictionary<string, string> result = new();
        foreach (string dir in Dirs())
        {
            string path = Path.Combine(dir, name + ".json");
            if (!File.Exists(path)) continue;
            try
            {
                Dictionary<string, string>? data = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(path),
                    new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (data != null)
                    foreach (KeyValuePair<string, string> kv in data) result[kv.Key] = kv.Value;
            }
            catch
            {
                // idioma com erro de sintaxe: ignora este arquivo
            }
        }
        return result;
    }
}
