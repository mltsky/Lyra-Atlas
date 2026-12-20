using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HtpcPlayer.Theming;

namespace HtpcPlayer.Core;

/// <summary>plugin.json: o que o plugin é e as ações que ele coloca nos menus.</summary>
public sealed class PluginManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Homepage { get; set; } = "";
    public string MinAppVersion { get; set; } = "1.0.0";

    /// <summary>Permissões que o plugin pede. Hoje só existe "run" (executar programas); o usuário precisa liberar.</summary>
    public List<string> Permissions { get; set; } = new();
    public List<PluginAction> Actions { get; set; } = new();

    /// <summary>A plugin with a program of its own (a "service"): the app starts it when it's used, talks to it in lines
    /// of JSON on its standard input and output, and stops it when it's no longer needed (and always with the app).</summary>
    public PluginServiceInfo? Service { get; set; }

    /// <summary>The plugin's own settings (shown in its menu, and in its window): user names, passwords, switches...</summary>
    public List<PluginSetting> Settings { get; set; } = new();

    /// <summary>A feature built into the app that this plugin switches on ("youtube": the YouTube music videos): removed
    /// or turned off, the feature is hidden everywhere.</summary>
    public string Feature { get; set; } = "";

    /// <summary>The plugin's icon (a path in its folder, optional).</summary>
    public string Icon { get; set; } = "";

    /// <summary>A streaming service's web player the plugin adds as a tab of the desktop mode (YouTube Music, Spotify...).</summary>
    public PluginStreamInfo? Stream { get; set; }
}

/// <summary>A streaming plugin: the site the tab opens, and the script of the plugin that reads what the page plays and presses its buttons.</summary>
public sealed class PluginStreamInfo
{
    /// <summary>The page the tab opens (https only). The script runs only on this site's pages (and its sub-domains).</summary>
    public string Home { get; set; } = "";

    /// <summary>The script, relative to the plugin's folder (never outside it). It defines <c>window.__lyra</c> with
    /// <c>poll()</c> (a JSON text: title, artist, album, cover, pos, dur, vol, muted, playing, href) and <c>cmd(name, value)</c>
    /// (toggle, play, pause, next, prev, seek in seconds, volume 0..1).</summary>
    public string Script { get; set; } = "bridge.js";

    /// <summary>The button's icon (a name of the app's icons).</summary>
    public string Icon { get; set; } = "play";
}

/// <summary>A service plugin's program and what it can do.</summary>
public sealed class PluginServiceInfo
{
    /// <summary>The program, relative to the plugin's folder (never outside it).</summary>
    public string Command { get; set; } = "";

    /// <summary>"search" and "download" (a music source: the app's Find music window), "share" (it shares the library).</summary>
    public List<string> Capabilities { get; set; } = new();

    /// <summary>Its protocol's version: the app refuses a newer one than it knows.</summary>
    public int Protocol { get; set; } = 1;
}

/// <summary>One of a plugin's settings.</summary>
public sealed class PluginSetting
{
    public string Id { get; set; } = "";

    /// <summary>text | password (kept encrypted for this Windows user) | toggle | number | choice (one of its options).</summary>
    public string Type { get; set; } = "text";

    [JsonConverter(typeof(LocalizedTextConverter))]
    public Dictionary<string, string> Title { get; set; } = new();

    [JsonConverter(typeof(LocalizedTextConverter))]
    public Dictionary<string, string> Help { get; set; } = new();

    public string Default { get; set; } = "";
    public double Min { get; set; } = double.MinValue;
    public double Max { get; set; } = double.MaxValue;

    /// <summary>Needed before the plugin can start (e.g. the user name and password).</summary>
    public bool Required { get; set; }

    /// <summary>A "choice": its values and their names.</summary>
    public List<PluginOption> Options { get; set; } = new();
}

/// <summary>One of a "choice" setting's values.</summary>
public sealed class PluginOption
{
    public string Value { get; set; } = "";

    [JsonConverter(typeof(LocalizedTextConverter))]
    public Dictionary<string, string> Title { get; set; } = new();
}

/// <summary>Uma ação do plugin. O título pode ser um texto ou um objeto por idioma: {"en": "...", "pt-BR": "..."}.</summary>
public sealed class PluginAction
{
    public string Id { get; set; } = "";

    [JsonConverter(typeof(LocalizedTextConverter))]
    public Dictionary<string, string> Title { get; set; } = new();

    /// <summary>Título curto opcional (ex.: "Watch Music Video"), usado quando o usuário prefere os títulos curtos.</summary>
    [JsonConverter(typeof(LocalizedTextConverter))]
    public Dictionary<string, string> ShortTitle { get; set; } = new();

    /// <summary>Onde aparece: "track" (opções de faixa e da fila), "nowplaying" (opções da faixa tocando), "album", "artist".</summary>
    public List<string> Places { get; set; } = new() { "track" };

    /// <summary>
    /// "openUrl" (abre no navegador), "copy" (copia um texto), "toast" (mostra uma mensagem), "run" (executa um programa),
    /// "video" (procura e toca um vídeo DENTRO do player), "webview" (abre uma página dentro do player) e "source" (a service
    /// plugin's Find music window, searching for <see cref="Query"/>; places: album, artist, track, tools).
    /// </summary>
    public string Type { get; set; } = "openUrl";

    public string Url { get; set; } = "";          // openUrl: o endereço, com {campos}
    public string Text { get; set; } = "";         // copy / toast: o texto, com {campos}
    /// <summary>video: de onde vem o vídeo (hoje só "youtube") e o texto da busca, com {campos}.</summary>
    public string Source { get; set; } = "youtube";
    public string Query { get; set; } = "{artist} {title} official music video";

    public string Command { get; set; } = "";      // run: o programa (relativo à pasta do plugin, ou do PATH)
    public List<string> Args { get; set; } = new(); // run: um argumento por item, com {campos}

    /// <summary>Campos que precisam estar preenchidos para a ação aparecer (ex.: ["artist", "title"]).</summary>
    public List<string> Requires { get; set; } = new();
}

/// <summary>Aceita "título" (texto) ou {"en": "...", "pt-BR": "..."}.</summary>
public sealed class LocalizedTextConverter : JsonConverter<Dictionary<string, string>>
{
    public override Dictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        if (reader.TokenType == JsonTokenType.String)
        {
            result["en"] = reader.GetString() ?? "";
        }
        else if (reader.TokenType == JsonTokenType.StartObject)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string key = reader.GetString() ?? "";
                reader.Read();
                result[key] = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? "" : "";
            }
        }
        else
        {
            reader.Skip();
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>Os dados da faixa/álbum/artista sobre o qual a ação roda.</summary>
public sealed class PluginContext
{
    public string Place { get; init; } = "track";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string AlbumArtist { get; init; } = "";
    public string Album { get; init; } = "";
    public string Year { get; init; } = "";
    public string Genre { get; init; } = "";
    public string Path { get; init; } = "";
    /// <summary>The song's length in seconds (0 = unknown): helps pick its music video.</summary>
    public double Seconds { get; init; }

    public static PluginContext FromTrack(LibTrack t, string place = "track") => new()
    {
        Place = place, Title = t.Title, Artist = t.Artist, AlbumArtist = t.AlbumArtist, Album = t.Album, Year = t.Year, Genre = t.Genre, Path = t.Url,
        Seconds = YoutubeSearch.ParseLength(t.Length),
    };

    public static PluginContext FromAlbum(AlbumInfo a) => new() { Place = "album", Artist = a.Artist, AlbumArtist = a.Artist, Album = a.Title, Year = a.Year };

    public static PluginContext FromArtist(string name) => new() { Place = "artist", Artist = name, AlbumArtist = name };

    public string Field(string name) => name.ToLowerInvariant() switch
    {
        "title" => Title,
        "artist" => string.IsNullOrWhiteSpace(Artist) ? AlbumArtist : Artist,
        "albumartist" => string.IsNullOrWhiteSpace(AlbumArtist) ? Artist : AlbumArtist,
        "album" => Album,
        "year" => Year,
        "genre" => Genre,
        "path" => Path,
        "file" => string.IsNullOrEmpty(Path) ? "" : System.IO.Path.GetFileName(Path),
        _ => "",
    };
}

public sealed record PluginInfo(PluginManifest Manifest, string Folder, bool Bundled)
{
    /// <summary>It has a program of its own that searches and downloads music (Soulseek, ...).</summary>
    public bool IsSource => Manifest.Service != null
        && Manifest.Service.Capabilities.Any(c => c.Equals("search", StringComparison.OrdinalIgnoreCase));

    /// <summary>It serves the library (a media server: Subsonic apps, Lyra's apps), started with the app.</summary>
    public bool IsServer => Manifest.Service?.Capabilities.Any(c => c.Equals("server", StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>It shares the library with others (its settings say whether).</summary>
    public bool CanShare => Manifest.Service?.Capabilities.Any(c => c.Equals("share", StringComparison.OrdinalIgnoreCase)) == true;

    public bool Enabled => AddonManager.IsPluginEnabled(Manifest.Id);
    public bool WantsRun => Manifest.Permissions.Any(p => p.Equals("run", StringComparison.OrdinalIgnoreCase));
    public bool CanRun => WantsRun && AddonManager.RunAllowed(Manifest.Id);
}

/// <summary>
/// Plugins por manifesto (plugin.json): colocam ações nos menus de opções (faixa, álbum, artista, tocando agora).
/// Não carregam código: só abrem um endereço, copiam um texto, mostram uma mensagem ou (com a permissão "run" liberada pelo
/// usuário) executam um programa que já está no computador.
/// </summary>
public static class PluginService
{
    private static List<PluginInfo> plugins = new();

    /// <summary>
    /// Quem sabe abrir vídeos e páginas dentro do player (a janela principal). Devolve false se não puder (ex.: o WebView2 não
    /// está instalado, ou o mini player está em uso): aí a ação abre no navegador.
    /// </summary>
    public static Func<PluginInfo, PluginAction, PluginContext, bool>? InAppHandler { get; set; }

    public static IReadOnlyList<PluginInfo> All => plugins;

    /// <summary>A built-in feature is on: a plugin that brings it is installed (or comes with the app) and turned on.</summary>
    public static bool FeatureOn(string feature) =>
        plugins.Any(p => p.Enabled && p.Manifest.Feature.Equals(feature, StringComparison.OrdinalIgnoreCase));

    /// <summary>The streaming plugins that are on: a button each beside the desktop mode's settings.</summary>
    public static IEnumerable<PluginInfo> StreamPlugins => plugins.Where(p => p.Enabled && p.Manifest.Stream is { Home.Length: > 0 }
        && Uri.TryCreate(p.Manifest.Stream.Home, UriKind.Absolute, out Uri? home) && home.Scheme == Uri.UriSchemeHttps);

    public static PluginInfo? StreamPlugin(string id) => StreamPlugins.FirstOrDefault(p => p.Manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opens a source plugin's Find music window ("source" actions), searching for the text given ("" = none yet).</summary>
    public static Func<PluginInfo, string, bool>? SourceHandler { get; set; }

    /// <summary>Opens a server plugin's window (its state, addresses and settings): "server" actions.</summary>
    public static Func<PluginInfo, bool>? ServerHandler { get; set; }

    /// <summary>The service protocol this app speaks (a plugin asking for a newer one isn't started).</summary>
    public const int ServiceProtocol = 1;

    /// <summary>A text given in several languages (the app's language, its first part, English, or any).</summary>
    public static string Localized(Dictionary<string, string> texts, string language, string fallback) => Pick(texts, language, fallback);

    public static PluginManifest? ReadManifest(string folder)
    {
        try
        {
            string file = System.IO.Path.Combine(folder, "plugin.json");
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(file), ThemeService.JsonOptions);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("plugin.json " + folder + ": " + ex.Message);
            return null;
        }
    }

    public static bool IsCompatible(PluginManifest manifest)
    {
        Version app = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
        return !Version.TryParse(manifest.MinAppVersion, out Version? min) || app >= min;
    }

    /// <summary>Lê de novo as pastas Plugins (ao lado do programa e em %AppData%). A do usuário substitui a de mesmo id.</summary>
    public static void Reload()
    {
        AddonManager.RemoveObsoletePlugins();
        Dictionary<string, PluginInfo> found = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string root, bool bundled) in new[] { (AddonManager.BundledRoot(AddonKind.Plugin), true), (AddonManager.UserRoot(AddonKind.Plugin), false) })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.GetDirectories(root))
            {
                PluginManifest? manifest = ReadManifest(folder);
                if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id) || !IsCompatible(manifest)) continue;
                if (AddonManager.ObsoletePlugins.Contains(manifest.Id) || AddonManager.ObsoletePlugins.Contains(System.IO.Path.GetFileName(folder))) continue;
                if (AddonManager.IsHidden(AddonKind.Plugin, System.IO.Path.GetFileName(folder))) continue;
                if (AppMode.Movies && (AddonManager.MusicOnlyPlugins.Contains(manifest.Id) || AddonManager.MusicOnlyPlugins.Contains(System.IO.Path.GetFileName(folder)))) continue;
                found[manifest.Id] = new PluginInfo(manifest, folder, bundled);
            }
        }
        plugins = found.Values.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Usa o título curto (<c>shortTitle</c>) das ações que têm um.</summary>
    public static bool UseShortTitles { get; set; }

    /// <summary>Texto de busca do usuário para vídeos (vazio = o padrão da ação).</summary>
    public static string? VideoQueryOverride { get; set; }

    public const string DefaultVideoQuery = "{artist} {title} official music video";

    /// <summary>O texto procurado no YouTube: o do usuário, ou o padrão, com os campos preenchidos.</summary>
    public static string SearchText(PluginContext context) =>
        Expand(string.IsNullOrWhiteSpace(VideoQueryOverride) ? DefaultVideoQuery : VideoQueryOverride, context, encode: false).Trim();

    public static string TitleOf(PluginAction action, string language)
    {
        if (UseShortTitles && action.ShortTitle.Count > 0) return Pick(action.ShortTitle, language, action.Id);
        return Pick(action.Title, language, action.Id);
    }

    private static string Pick(Dictionary<string, string> titles, string language, string fallback)
    {
        PluginAction action = new() { Title = titles, Id = fallback };
        if (action.Title.TryGetValue(language, out string? exact) && exact.Length > 0) return exact;
        string neutral = language.Split('-')[0];
        foreach (KeyValuePair<string, string> pair in action.Title)
            if (pair.Key.Split('-')[0].Equals(neutral, StringComparison.OrdinalIgnoreCase) && pair.Value.Length > 0) return pair.Value;
        if (action.Title.TryGetValue("en", out string? english) && english.Length > 0) return english;
        return action.Title.Values.FirstOrDefault(v => v.Length > 0) ?? action.Id;
    }

    /// <summary>As ações ativas que valem para este lugar e cujos campos obrigatórios existem.</summary>
    public static List<(PluginInfo Plugin, PluginAction Action)> ActionsFor(PluginContext context)
    {
        List<(PluginInfo, PluginAction)> list = new();
        foreach (PluginInfo plugin in plugins)
        {
            if (!plugin.Enabled) continue;
            foreach (PluginAction action in plugin.Manifest.Actions)
            {
                if (!AddonManager.IsActionEnabled(plugin.Manifest.Id, action.Id)) continue;
                bool here = action.Places.Any(p => p.Equals(context.Place, StringComparison.OrdinalIgnoreCase))
                            || (context.Place == "nowplaying" && action.Places.Any(p => p.Equals("track", StringComparison.OrdinalIgnoreCase)));
                if (!here) continue;
                if (action.Requires.Any(r => string.IsNullOrWhiteSpace(context.Field(r)))) continue;
                if (action.Type.Equals("run", StringComparison.OrdinalIgnoreCase) && !plugin.CanRun) continue;
                if (action.Type.Equals("source", StringComparison.OrdinalIgnoreCase) && !plugin.IsSource) continue;
                if (action.Type.Equals("server", StringComparison.OrdinalIgnoreCase) && !plugin.IsServer) continue;
                list.Add((plugin, action));
            }
        }
        return list;
    }

    /// <summary>Troca {campo} pelo valor. Com <paramref name="encode"/>, o valor vira parte segura de um endereço.</summary>
    public static string Expand(string template, PluginContext context, bool encode)
    {
        StringBuilder result = new();
        for (int i = 0; i < template.Length; i++)
        {
            if (template[i] == '{')
            {
                int end = template.IndexOf('}', i + 1);
                if (end > i)
                {
                    string name = template.Substring(i + 1, end - i - 1).Trim();
                    bool raw = false;
                    int colon = name.IndexOf(':');
                    if (colon > 0)
                    {
                        raw = name[(colon + 1)..].Equals("raw", StringComparison.OrdinalIgnoreCase);
                        name = name[..colon];
                    }
                    string value = name.Equals("query", StringComparison.OrdinalIgnoreCase)
                        ? (context.Field("artist") + " " + context.Field("title")).Trim()
                        : name.Equals("search", StringComparison.OrdinalIgnoreCase) ? SearchText(context)
                        : context.Field(name);
                    result.Append(encode && !raw ? Uri.EscapeDataString(value) : value);
                    i = end;
                    continue;
                }
            }
            result.Append(template[i]);
        }
        return result.ToString();
    }

    /// <summary>Abre um endereço http/https no navegador padrão (outros tipos de endereço são recusados).</summary>
    public static void OpenInBrowser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("only http/https links are allowed");
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>Executa a ação. Devolve a mensagem para mostrar (pode ser vazia) ou lança se algo deu errado.</summary>
    public static string Run(PluginInfo plugin, PluginAction action, PluginContext context)
    {
        switch (action.Type.ToLowerInvariant())
        {
            case "openurl":
            {
                OpenInBrowser(Expand(action.Url, context, encode: true));
                return "";
            }
            case "video":
            {
                if (InAppHandler?.Invoke(plugin, action, context) == true) return "";
                string query = action.Source.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? SearchText(context) : Expand(action.Query, context, encode: false);
                OpenInBrowser("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query));
                return "";
            }
            case "webview":
            {
                if (InAppHandler?.Invoke(plugin, action, context) == true) return "";
                OpenInBrowser(Expand(action.Url, context, encode: true));
                return "";
            }
            case "source":
            {
                // (its window asks first, the first time, whether the plugin may run its program)
                string query = string.IsNullOrWhiteSpace(action.Query) || action.Query == DefaultVideoQuery ? "" : Expand(action.Query, context, encode: false).Trim();
                if (SourceHandler?.Invoke(plugin, query) == true) return "";
                throw new InvalidOperationException("this window can't open here");
            }
            case "server":
                if (ServerHandler?.Invoke(plugin) == true) return "";
                throw new InvalidOperationException("this window can't open here");
            case "copy":
                System.Windows.Clipboard.SetText(Expand(action.Text, context, encode: false));
                return "";
            case "toast":
                return Expand(action.Text, context, encode: false);
            case "run":
            {
                if (!plugin.CanRun) throw new InvalidOperationException("permission 'run' not granted");
                string command = action.Command;
                string local = System.IO.Path.GetFullPath(System.IO.Path.Combine(plugin.Folder, command));
                string root = System.IO.Path.GetFullPath(plugin.Folder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
                if (local.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(local)) command = local;

                ProcessStartInfo info = new(command) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = plugin.Folder };
                foreach (string arg in action.Args) info.ArgumentList.Add(Expand(arg, context, encode: false));
                Process.Start(info);
                return "";
            }
            default:
                throw new InvalidOperationException("unknown action type: " + action.Type);
        }
    }
}
