using System.IO;
using System.IO.Compression;
using System.Text.Json;
using HtpcPlayer.Theming;

namespace HtpcPlayer.Core;

public enum AddonKind { Theme, Sound, Icons, Plugin }

/// <summary>Um tema, pacote de sons, pacote de ícones ou plugin encontrado no computador.</summary>
public sealed record AddonEntry(AddonKind Kind, string Id, string Name, string? UserFolder, string? BundledFolder, bool Synth, bool Hidden)
{
    /// <summary>Foi instalado pelo usuário (pasta em %AppData%) e pode ser apagado de verdade.</summary>
    public bool IsUser => UserFolder != null;

    /// <summary>Vem com o programa (ou é sintetizado): só pode ser escondido.</summary>
    public bool IsBundled => BundledFolder != null || Synth;
}

public sealed class InstallResult
{
    public List<string> Installed { get; } = new();
    public List<string> Updated { get; } = new();
    public List<string> Warnings { get; } = new();
    public string? Error { get; set; }
    public bool Any => Installed.Count + Updated.Count > 0;
}

/// <summary>
/// Gerencia o que se instala no programa: temas (Themes), pacotes de sons (Sounds), pacotes de ícones (Icons) e plugins (Plugins).
/// O que vem com o programa fica ao lado do executável (pode ser só de leitura): para "apagar" isso, o item é ESCONDIDO.
/// O que o usuário instala vai para %AppData%\HtpcPlayer\&lt;tipo&gt;\&lt;id&gt; e é apagado de verdade.
/// O estado (escondidos, plugins desativados e permissões) fica em addons.json.
/// </summary>
public static class AddonManager
{
    private const long MaxUnpackedBytes = 400L * 1024 * 1024;
    private const int MaxFiles = 6000;

    private static readonly string[] SoundNames = { "move", "select", "back", "tab", "toggle", "open", "close", "error", "success", "startup" };
    private static readonly string[] AudioExtensions = { ".wav", ".mp3", ".flac", ".m4a", ".wma", ".aiff" };

    private sealed class State
    {
        public List<string> Hidden { get; set; } = new();            // "theme:id", "sound:id", "icons:id"
        public List<string> DisabledPlugins { get; set; } = new();
        public List<string> DisabledActions { get; set; } = new();   // "plugin:acao"
        public List<string> RunAllowed { get; set; } = new();        // plugins com permissão de executar programas
    }

    private static State state = Load();
    private static string StatePath => Path.Combine(AppConfig.DataDir, "addons.json");

    private static State Load()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath), ThemeService.JsonOptions) ?? new State();
        }
        catch
        {
            // arquivo corrompido: começa vazio
        }
        return new State();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            CrashLog.Write("addons.json", ex);
        }
    }

    // ---------------------------------------------------------------- pastas e nomes

    public static string FolderName(AddonKind kind) => kind switch
    {
        AddonKind.Theme => "Themes",
        AddonKind.Sound => "Sounds",
        AddonKind.Icons => "Icons",
        _ => "Plugins",
    };

    public static string UserRoot(AddonKind kind) => Path.Combine(AppConfig.DataDir, FolderName(kind));
    public static string BundledRoot(AddonKind kind) => Path.Combine(AppContext.BaseDirectory, FolderName(kind));

    private static string Key(AddonKind kind, string id) => kind.ToString().ToLowerInvariant() + ":" + id.ToLowerInvariant();

    public static string SafeId(string text)
    {
        char[] chars = text.Trim().Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-').ToArray();
        string id = new string(chars).Trim('-', '.');
        return id.Length == 0 ? "addon" : id.Length > 60 ? id[..60] : id;
    }

    // ---------------------------------------------------------------- escondidos / plugins

    public static bool IsHidden(AddonKind kind, string id) => state.Hidden.Contains(Key(kind, id));

    public static void SetHidden(AddonKind kind, string id, bool hidden)
    {
        string key = Key(kind, id);
        state.Hidden.RemoveAll(h => h == key);
        if (hidden) state.Hidden.Add(key);
        Save();
    }

    public static bool IsPluginEnabled(string id) => !state.DisabledPlugins.Contains(id.ToLowerInvariant());

    public static void SetPluginEnabled(string id, bool enabled)
    {
        state.DisabledPlugins.RemoveAll(p => p == id.ToLowerInvariant());
        if (!enabled) state.DisabledPlugins.Add(id.ToLowerInvariant());
        Save();
    }

    public static bool IsActionEnabled(string pluginId, string actionId) =>
        !state.DisabledActions.Contains((pluginId + ":" + actionId).ToLowerInvariant());

    public static void SetActionEnabled(string pluginId, string actionId, bool enabled)
    {
        string key = (pluginId + ":" + actionId).ToLowerInvariant();
        state.DisabledActions.RemoveAll(a => a == key);
        if (!enabled) state.DisabledActions.Add(key);
        Save();
    }

    public static bool RunAllowed(string id) => state.RunAllowed.Contains(id.ToLowerInvariant());

    public static void SetRunAllowed(string id, bool allowed)
    {
        state.RunAllowed.RemoveAll(p => p == id.ToLowerInvariant());
        if (allowed) state.RunAllowed.Add(id.ToLowerInvariant());
        Save();
    }

    // ---------------------------------------------------------------- listagem

    /// <summary>Plugins that come with Music Player for songs only (music videos on YouTube): Media Center leaves them out.</summary>
    public static readonly HashSet<string> MusicOnlyPlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "media-server",   // (Lyra runs it: it serves Atlas' library too)
        "youtube",
        "soulseek",
        "ytmusic",
        "spotify",
    };

    /// <summary>Plugins that were replaced by something built in: never loaded, never listed, and their folders deleted
    /// ("youtube-mv": the music videos are built in since 2.17).</summary>
    public static readonly HashSet<string> ObsoletePlugins = new(StringComparer.OrdinalIgnoreCase) { "youtube-mv" };

    /// <summary>Deletes the obsolete plugins' folders (beside the program, and the user's copies).</summary>
    public static void RemoveObsoletePlugins()
    {
        foreach (string root in new[] { BundledRoot(AddonKind.Plugin), UserRoot(AddonKind.Plugin) })
            foreach (string id in ObsoletePlugins)
            {
                string folder = Path.Combine(root, id);
                try
                {
                    if (Directory.Exists(folder)) Directory.Delete(folder, true);
                }
                catch
                {
                    // (in use, or no permission: it's skipped anyway)
                }
            }
    }

    /// <summary>Tudo o que existe de um tipo (inclusive escondidos, marcados como tal), ordenado pelo nome.</summary>
    public static List<AddonEntry> List(AddonKind kind)
    {
        Dictionary<string, (string? User, string? Bundled)> folders = new(StringComparer.OrdinalIgnoreCase);
        void Scan(string root, bool user)
        {
            if (!Directory.Exists(root)) return;
            foreach (string folder in Directory.GetDirectories(root))
            {
                if (!IsAddonFolder(kind, folder)) continue;
                string id = Path.GetFileName(folder);
                if (kind == AddonKind.Plugin && (ObsoletePlugins.Contains(id) || (AppMode.Movies && MusicOnlyPlugins.Contains(id)))) continue;
                folders.TryGetValue(id, out var current);
                folders[id] = user ? (folder, current.Bundled) : (current.User, folder);
            }
        }
        Scan(BundledRoot(kind), user: false);
        Scan(UserRoot(kind), user: true);

        List<AddonEntry> list = new();
        foreach ((string id, (string? user, string? bundled)) in folders)
            list.Add(new AddonEntry(kind, id, NameOf(kind, user ?? bundled!, id), user, bundled, false, IsHidden(kind, id)));

        return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string NameOf(AddonKind kind, string folder, string fallback)
    {
        try
        {
            if (kind == AddonKind.Theme)
                return JsonSerializer.Deserialize<ThemeDefinition>(File.ReadAllText(Path.Combine(folder, "theme.json")), ThemeService.JsonOptions)?.Name is { Length: > 0 } n ? n : fallback;
            if (kind == AddonKind.Plugin)
                return PluginService.ReadManifest(folder)?.Name is { Length: > 0 } p ? p : fallback;
        }
        catch
        {
            // nome ilegível: usa o da pasta
        }
        return fallback;
    }

    private static bool IsAddonFolder(AddonKind kind, string folder) => kind switch
    {
        AddonKind.Theme => File.Exists(Path.Combine(folder, "theme.json")),
        AddonKind.Icons => File.Exists(Path.Combine(folder, "icons.json")),
        AddonKind.Plugin => File.Exists(Path.Combine(folder, "plugin.json")),
        _ => HasSoundFiles(folder),
    };

    private static bool HasSoundFiles(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder).Any(f =>
                AudioExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)
                && SoundNames.Contains(Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- apagar / esconder

    /// <summary>
    /// Instalado pelo usuário: apaga a pasta. Se também há uma versão que vem com o programa, ela volta a valer. Que vem com
    /// o programa (só leitura): esconde. Devolve "deleted", "hidden" ou null se falhou.
    /// </summary>
    public static string? Remove(AddonEntry entry)
    {
        try
        {
            if (entry.UserFolder != null)
            {
                if (!IsInside(UserRoot(entry.Kind), entry.UserFolder)) return null;   // segurança: só apaga dentro da pasta do usuário
                Directory.Delete(entry.UserFolder, recursive: true);
                if (entry.Kind == AddonKind.Plugin)
                {
                    SetRunAllowed(entry.Id, false);
                    SetPluginEnabled(entry.Id, true);
                }
                return "deleted";
            }
            SetHidden(entry.Kind, entry.Id, true);
            return "hidden";
        }
        catch (Exception ex)
        {
            CrashLog.Write("apagar " + entry.Kind + " " + entry.Id, ex);
            return null;
        }
    }

    private static bool IsInside(string root, string path)
    {
        string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- instalar

    /// <summary>An add-on package: a .zip named .lyraplugin (or .lyraaddon), which a double-click installs.</summary>
    public static bool IsPackage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".lyraplugin" or ".lyraaddon";

    /// <summary>Instala tudo o que houver no arquivo .zip ou na pasta: temas, sons, ícones e plugins (o tipo é detectado).</summary>
    public static InstallResult Install(string path)
    {
        InstallResult result = new();
        string? temp = null;
        try
        {
            string source = path;
            if (File.Exists(path))
            {
                // (.lyraplugin, .lyratheme...: a .zip under its own name, which Windows opens with the app)
                if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !IsPackage(path))
                {
                    result.Error = "notzip";
                    return result;
                }
                temp = Path.Combine(Path.GetTempPath(), "htpc-addon-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                Unpack(path, temp);
                source = temp;
            }
            else if (!Directory.Exists(path))
            {
                result.Error = "missing";
                return result;
            }

            string fallbackName = SafeId(Path.GetFileNameWithoutExtension(path.TrimEnd(Path.DirectorySeparatorChar)));
            List<(AddonKind Kind, string Folder)> found = FindAddons(source, 0);
            if (found.Count == 0)
            {
                result.Error = "nothing";
                return result;
            }

            foreach ((AddonKind kind, string folder) in found)
            {
                string id = PickId(kind, folder, ReferenceEquals(folder, source) || folder == source ? fallbackName : Path.GetFileName(folder));
                string name = NameOf(kind, folder, id);

                if (kind == AddonKind.Plugin)
                {
                    PluginManifest? manifest = PluginService.ReadManifest(folder);
                    if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
                    {
                        result.Warnings.Add(name + ": plugin.json");
                        continue;
                    }
                    if (!PluginService.IsCompatible(manifest))
                    {
                        result.Warnings.Add(name + ": needs Lyra " + manifest.MinAppVersion + " or newer");
                        continue;
                    }
                }

                string target = Path.Combine(UserRoot(kind), id);
                bool existed = Directory.Exists(target);
                if (existed) Directory.Delete(target, recursive: true);
                CopyDirectory(folder, target);
                SetHidden(kind, id, false);
                (existed ? result.Updated : result.Installed).Add(name);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("instalar add-on", ex);
            result.Error = "failed";
        }
        finally
        {
            if (temp != null)
            {
                try { Directory.Delete(temp, recursive: true); } catch { /* ficou na pasta temporária */ }
            }
        }
        return result;
    }

    private static string PickId(AddonKind kind, string folder, string fallback)
    {
        if (kind == AddonKind.Plugin && PluginService.ReadManifest(folder)?.Id is { Length: > 0 } pluginId) return SafeId(pluginId);
        return SafeId(fallback);
    }

    /// <summary>Pastas que são add-ons (até 3 níveis). Uma pasta que já é um add-on não é varrida por dentro.</summary>
    private static List<(AddonKind, string)> FindAddons(string folder, int depth)
    {
        List<(AddonKind, string)> found = new();
        foreach (AddonKind kind in new[] { AddonKind.Plugin, AddonKind.Theme, AddonKind.Icons })
        {
            if (IsAddonFolder(kind, folder))
                found.Add((kind, folder));
        }
        if (HasSoundFiles(folder) && found.Count == 0) found.Add((AddonKind.Sound, folder));
        if (found.Count > 0 || depth >= 3) return found;

        foreach (string child in Directory.GetDirectories(folder))
            found.AddRange(FindAddons(child, depth + 1));
        return found;
    }

    private static void Unpack(string zipPath, string destination)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > MaxFiles) throw new InvalidDataException("arquivos demais");
        long total = 0;
        string root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;   // pasta
            total += entry.Length;
            if (total > MaxUnpackedBytes) throw new InvalidDataException("grande demais");

            string full = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("caminho inválido");   // "zip slip"

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            entry.ExtractToFile(full, overwrite: true);
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (string dir in Directory.GetDirectories(from))
            CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
