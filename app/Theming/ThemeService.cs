using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace HtpcPlayer.Theming;

public sealed record ThemeInfo(string Id, string Folder, ThemeDefinition Definition);

/// <summary>
/// Descobre temas e pacotes de ícones. Procura ao lado do executável e em %AppData%\HtpcPlayer
/// (instalar um tema = copiar a pasta dele para %AppData%\HtpcPlayer\Themes).
/// </summary>
public sealed class ThemeService
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static IEnumerable<string> Roots(string kind)
    {
        yield return System.IO.Path.Combine(AppContext.BaseDirectory, kind);
        yield return System.IO.Path.Combine(Core.AppConfig.DataDir, kind);
    }

    public static string UserThemesDir => System.IO.Path.Combine(Core.AppConfig.DataDir, "Themes");

    public List<ThemeInfo> Discover(bool includeHidden = false)
    {
        Dictionary<string, ThemeInfo> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (string root in Roots("Themes"))
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.GetDirectories(root))
            {
                string file = System.IO.Path.Combine(folder, "theme.json");
                if (!File.Exists(file)) continue;
                try
                {
                    ThemeDefinition? def = JsonSerializer.Deserialize<ThemeDefinition>(File.ReadAllText(file), JsonOptions);
                    if (def == null) continue;
                    string id = System.IO.Path.GetFileName(folder);
                    if (!includeHidden && Core.AddonManager.IsHidden(Core.AddonKind.Theme, id)) continue;
                    found[id] = new ThemeInfo(id, folder, def); // a pasta do usuário vem depois e substitui
                }
                catch
                {
                    // theme.json com erro: ignora este tema
                }
            }
        }
        return found.Values.OrderBy(t => t.Definition.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public ThemeInfo Get(string id)
    {
        List<ThemeInfo> all = Discover(includeHidden: true);
        return all.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
               ?? Discover().FirstOrDefault() ?? all.FirstOrDefault()
               ?? new ThemeInfo("builtin", AppContext.BaseDirectory, new ThemeDefinition());
    }

    public List<string> DiscoverIconPackIds()
    {
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (string root in Roots("Icons"))
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.GetDirectories(root))
                if (File.Exists(System.IO.Path.Combine(folder, "icons.json")) && !Core.AddonManager.IsHidden(Core.AddonKind.Icons, System.IO.Path.GetFileName(folder))) ids.Add(System.IO.Path.GetFileName(folder));
        }
        return ids.OrderBy(i => i, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IconPack? LoadPackById(string id)
    {
        IconPack? result = null;
        foreach (string root in Roots("Icons"))
        {
            IconPack? pack = IconPack.Load(System.IO.Path.Combine(root, id));
            if (pack != null) result = pack; // pasta do usuário substitui
        }
        return result;
    }

    /// <summary>
    /// Ordem de prioridade: pacote escolhido pelo usuário → ícones dentro da própria pasta do tema →
    /// pacote indicado pelo tema → "material" (que sempre existe e cobre todos os nomes).
    /// </summary>
    public IconResolver BuildIcons(ThemeInfo theme, string userPackId)
    {
        List<IconPack> packs = new();

        if (!string.IsNullOrWhiteSpace(userPackId) && LoadPackById(userPackId) is IconPack chosen) packs.Add(chosen);
        if (IconPack.Load(theme.Folder) is IconPack bundled) packs.Add(bundled);
        if (LoadPackById(theme.Definition.IconPack) is IconPack themed) packs.Add(themed);
        if (LoadPackById("material") is IconPack baseline) packs.Add(baseline);

        return new IconResolver(packs);
    }

    // ---------------------------------------------------------------- utilidades

    public static Color ParseColor(string? text, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return fallback; }
    }

    /// <summary>Aceita "Segoe UI" ou uma fonte dentro da pasta do tema no formato "fonts/#Nome da Fonte".</summary>
    public static FontFamily MakeFont(string family, string themeFolder)
    {
        try
        {
            if (family.Contains('#'))
            {
                string folder = System.IO.Path.GetFullPath(themeFolder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
                return new FontFamily(new Uri(folder), "./" + family);
            }
            return new FontFamily(family);
        }
        catch
        {
            return new FontFamily("Segoe UI");
        }
    }
}
