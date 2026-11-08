using System.IO;
using System.Windows.Media;

namespace HtpcPlayer.Core;

/// <summary>
/// Fontes para escolher nas configurações: uma lista de fontes comuns (só as instaladas) mais qualquer fonte colocada em
/// %AppData%\HtpcPlayer\Fonts (arquivos .ttf/.otf). "" significa "a do tema". Quem quiser outra fonte instalada pode
/// escrever o nome dela no config.json (menuFont / lyricsFont).
/// </summary>
public static class FontCatalog
{
    private static readonly string[] Preferred =
    {
        "Segoe UI", "Segoe UI Light", "Segoe UI Semilight", "Segoe UI Semibold", "Bahnschrift", "Calibri", "Candara",
        "Corbel", "Cambria", "Georgia", "Palatino Linotype", "Book Antiqua", "Trebuchet MS", "Verdana", "Tahoma", "Arial",
        "Franklin Gothic Medium", "Century Gothic", "Lucida Sans Unicode", "Sitka Text", "Constantia", "Consolas",
        "Yu Gothic UI", "Malgun Gothic", "Nirmala UI", "Leelawadee UI", "Ebrima",
    };

    private const string UserPrefix = "user:";

    public static string UserFontsDir => Path.Combine(AppConfig.DataDir, "Fonts");

    private static List<string>? cache;

    public static void Refresh() => cache = null;

    /// <summary>"" (tema) + fontes comuns instaladas + fontes do usuário ("user:Nome").</summary>
    public static List<string> Available()
    {
        if (cache != null) return cache;

        HashSet<string> installed = new(StringComparer.OrdinalIgnoreCase);
        foreach (FontFamily family in Fonts.SystemFontFamilies) installed.Add(family.Source);

        List<string> list = new() { "" };
        list.AddRange(Preferred.Where(installed.Contains));

        try
        {
            if (Directory.Exists(UserFontsDir))
            {
                Uri folder = new(Path.GetFullPath(UserFontsDir).TrimEnd('\\') + "\\");
                foreach (FontFamily family in Fonts.GetFontFamilies(folder))
                {
                    string name = family.FamilyNames.Values.FirstOrDefault() ?? family.Source;
                    string entry = UserPrefix + name;
                    if (!list.Contains(entry)) list.Add(entry);
                }
            }
        }
        catch
        {
            // pasta ilegível ou fonte inválida: ignora
        }

        cache = list;
        return list;
    }

    public static string DisplayName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        return name.StartsWith(UserPrefix, StringComparison.Ordinal) ? name[UserPrefix.Length..] + " ★" : name;
    }

    public static FontFamily Resolve(string name)
    {
        try
        {
            if (name.StartsWith(UserPrefix, StringComparison.Ordinal))
            {
                Uri folder = new(Path.GetFullPath(UserFontsDir).TrimEnd('\\') + "\\");
                return new FontFamily(folder, "./#" + name[UserPrefix.Length..]);
            }
            return new FontFamily(name);
        }
        catch
        {
            return new FontFamily("Segoe UI");
        }
    }
}
