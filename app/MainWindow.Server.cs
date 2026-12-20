using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

/// <summary>
/// Server plugins (the media server): started with Lyra when they're on, allowed and set up; given the library (a file
/// written for them, again a little after it changes), Lyra's VLC for converting and the video libraries' files (Lyra's
/// and Atlas'); their questions answered (Lyra's playlists, a song made a favorite or rated from a phone). Desktop mode
/// shows them in a window of their own (Tools), TV mode in Settings › Sharing and control.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, MediaServerLink> servers = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? serverLibraryLater;
    private int serverLibraryVersion;

    private void InitServers()
    {
        if (AppMode.Movies) return;
        PluginService.ServerHandler = plugin =>
        {
            OpenServer(plugin);
            return true;
        };
        library.Changed += () =>
        {
            if (!servers.Values.Any(s => s.Running)) return;
            serverLibraryLater ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            serverLibraryLater.Tick -= SendServerLibraryTick;
            serverLibraryLater.Tick += SendServerLibraryTick;
            serverLibraryLater.Stop();
            serverLibraryLater.Start();
        };
        // (once the window is up: the servers start, and get the library as soon as it's read)
        Dispatcher.BeginInvoke(new Action(StartServers), DispatcherPriority.ApplicationIdle);
    }

    private void SendServerLibraryTick(object? sender, EventArgs e)
    {
        serverLibraryLater?.Stop();
        SendServerLibrary();
    }

    /// <summary>
    /// For the paired phone (Lyra Remote), to watch videos on it: the media server's port and a sign-in for it (the user
    /// and a salted token, as Subsonic apps sign in: not the password), and which libraries it serves. Null when no media
    /// server is online. The phone reaches it at the address it reaches the PC at.
    /// </summary>
    private Dictionary<string, object?>? PhoneStreamServer()
    {
        MediaServerLink? link = servers.Values.FirstOrDefault(s => s.Online && s.Port > 0);
        if (link == null) return null;
        string user = PluginSettings.Get(link.Plugin, "username").Trim(), password = PluginSettings.Get(link.Plugin, "password");
        if (user.Length == 0 || password.Length == 0) return null;
        string salt = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        string token = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(password + salt))).ToLowerInvariant();
        return new Dictionary<string, object?>
        {
            ["port"] = link.Port,
            ["user"] = user,
            ["token"] = token,
            ["salt"] = salt,
            ["name"] = PluginSettings.Get(link.Plugin, "server_name") is { Length: > 0 } name ? name : "Lyra",
            ["musicVideos"] = PluginSettings.Get(link.Plugin, "music_videos") != "false",
            ["atlas"] = PluginSettings.Get(link.Plugin, "atlas") != "false",
        };
    }

    public IReadOnlyList<PluginInfo> ServerPlugins => PluginService.All.Where(p => p.Enabled && p.IsServer).ToList();

    public MediaServerLink ServerFor(PluginInfo plugin)
    {
        if (servers.TryGetValue(plugin.Manifest.Id, out MediaServerLink? had) && ReferenceEquals(had.Plugin.Manifest, plugin.Manifest)) return had;
        had?.Dispose();
        MediaServerLink link = new(plugin, Dispatcher);
        link.Asked += m => _ = AnswerServerAsync(link, m);
        link.Changed += () => desktopWindow?.MediaServer.Refresh();
        servers[plugin.Manifest.Id] = link;
        return link;
    }

    /// <summary>Starts the servers that are on, allowed and set up (not running yet).</summary>
    private void StartServers()
    {
        if (AppMode.Movies) return;
        foreach (PluginInfo plugin in ServerPlugins)
        {
            MediaServerLink link = ServerFor(plugin);
            if (!link.Running && ServerWanted(plugin)) StartServer(link);
        }
    }

    private bool ServerWanted(PluginInfo plugin) =>
        SourceAllowed(plugin) && PluginSettings.Ready(plugin) && PluginSettings.GetBool(plugin, "enabled");

    private void StartServer(MediaServerLink link)
    {
        string vlc = !string.IsNullOrEmpty(HtpcVideo.VideoEngine.VlcFolder) ? HtpcVideo.VideoEngine.VlcFolder
            : Path.Combine(AppContext.BaseDirectory, "libvlc", Environment.Is64BitProcess ? "win-x64" : "win-x86");
        string musicVideos = Path.Combine(AppConfig.DataDir, "Videos", "library.json");
        string atlas = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HtpcMovies", "Videos", "library.json");
        link.Start(BuildId, vlc, musicVideos, atlas);
        if (library.Loaded) SendServerLibrary();
    }

    /// <summary>A server's setting changed (or it was allowed): started again with it, or stopped.</summary>
    public void ApplyServer(PluginInfo plugin)
    {
        MediaServerLink link = ServerFor(plugin);
        if (ServerWanted(plugin)) StartServer(link);
        else if (link.Running) link.Stop();
    }

    private void StopServers()
    {
        foreach (MediaServerLink s in servers.Values) s.Dispose();
        servers.Clear();
    }

    /// <summary>Writes the library for the servers (songs with their tags, album keys, categories, marks; artists'
    /// photos), then tells them where it is.</summary>
    private void SendServerLibrary()
    {
        List<MediaServerLink> running = servers.Values.Where(s => s.Running).ToList();
        if (running.Count == 0 || !library.Loaded) return;
        library.FillForPhone();   // (classical works, parts and movements read from the titles; soundtracks' franchises)
        List<LibTrack> songs = library.AllTracks.Where(t => t.Url.Length > 3 && t.Url[1] == ':').ToList();
        List<(string Category, string Name)> folders = library.Categories.Select(c => (c, loc["category." + c])).ToList();
        int version = ++serverLibraryVersion;
        string file = Path.Combine(AppConfig.DataDir, "plugin-data", "library-for-servers.json");
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string temp = file + ".tmp";
                using (FileStream stream = File.Create(temp))
                using (Utf8JsonWriter w = new(stream))
                {
                    w.WriteStartObject();
                    w.WriteStartArray("folders");
                    foreach ((string category, string name) in folders)
                    {
                        w.WriteStartObject();
                        w.WriteString("category", category);
                        w.WriteString("name", name);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("tracks");
                    foreach (LibTrack t in songs)
                    {
                        w.WriteStartObject();
                        w.WriteString("url", t.Url);
                        w.WriteString("title", t.Title);
                        w.WriteString("artist", t.Artist);
                        w.WriteString("album", t.Album);
                        w.WriteString("album_artist", t.AlbumArtist);
                        w.WriteString("year", t.Year);
                        w.WriteString("genre", t.Genre);
                        w.WriteNumber("track", t.TrackNo);
                        w.WriteNumber("disc", t.DiscNo);
                        w.WriteNumber("rating", t.Rating);
                        w.WriteBoolean("favorite", t.Favorite);
                        w.WriteString("category", t.Category);
                        w.WriteString("composer", t.Composer);
                        if (t.Category == "classical" && t.Work.Length > 0)
                        {
                            // its work, the part (act) it's in and its movement (number), and the kind of work
                            w.WriteString("work", t.Work);
                            if (t.Section.Length > 0) w.WriteString("section", t.Section);
                            if (t.MovementName.Length > 0) w.WriteString("movement_name", t.MovementName);
                            if (t.Movement > 0) w.WriteNumber("movement", t.Movement);
                            w.WriteString("form", WorkStructure.FormOf(t.Genre, t.Work));
                        }
                        w.WriteString("album_key", t.ArtistKey + "\u0001" + t.Album + "\u0001" + t.MediaType);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("artists");
                    foreach (string name in songs.Select(t => t.ArtistKey).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        string folder = ArtistService.FolderFor(name);
                        string? image = new[] { "custom.jpg", "thumb.jpg", "musicbee.jpg" }.Select(f => Path.Combine(folder, f)).FirstOrDefault(File.Exists);
                        if (image == null) continue;
                        w.WriteStartObject();
                        w.WriteString("name", name);
                        w.WriteString("image", image);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                File.Move(temp, file, overwrite: true);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != serverLibraryVersion) return;   // (a newer one is being written)
                    foreach (MediaServerLink s in servers.Values.Where(s => s.Running)) s.SendLibrary(file);
                }));
            }
            catch (Exception ex)
            {
                CrashLog.Mark("server library: " + ex.Message);
            }
        });
    }

    /// <summary>What a server asks: Lyra's playlists (with their songs), a song made a favorite, rated, played.</summary>
    private async Task AnswerServerAsync(MediaServerLink link, JsonElement m)
    {
        string id = m.TryGetProperty("id", out JsonElement i) ? i.GetString() ?? "" : "";
        string what = m.TryGetProperty("what", out JsonElement w) ? w.GetString() ?? "" : "";
        string url = m.TryGetProperty("url", out JsonElement u) ? u.GetString() ?? "" : "";
        try
        {
            switch (what)
            {
                case "playlists":
                {
                    List<object> lists = new();
                    JsonElement? answer = await PhoneAsk("playlists", () => client.Send(new { cmd = "get_playlists" }), 20);
                    if (answer is JsonElement all)
                        foreach (JsonElement pl in all.Arr("playlists"))
                        {
                            string plUrl = pl.Str("url") ?? "";
                            JsonElement? tracks = await PhoneAsk("playlist_tracks|" + plUrl, () => client.Send(new { cmd = "get_playlist_tracks", url = plUrl, offset = 0, limit = 10000 }), 30);
                            List<string> urls = tracks is JsonElement t ? t.Arr("tracks").Select(LibraryService.ParseTrack).Select(x => x.Url).ToList() : new List<string>();
                            lists.Add(new { url = plUrl, name = pl.Str("name") ?? "", songs = urls });
                        }
                    link.Answer(id, new { playlists = lists });
                    break;
                }
                case "set_favorite":
                {
                    bool value = m.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.True;
                    if (url.Length > 0) client.Send(new { cmd = "set_favorite", urls = new[] { url }, value });
                    link.Answer(id, new { ok = true });
                    break;
                }
                case "set_rating":
                {
                    double stars = m.TryGetProperty("rating", out JsonElement r) && r.TryGetDouble(out double d) ? d : 0;
                    if (url.Length > 0) client.Send(new { cmd = "set_rating", urls = new[] { url }, value = RatingText((int)Math.Round(Math.Clamp(stars, 0, 5) * 2)) });
                    link.Answer(id, new { ok = true });
                    break;
                }
                default:
                    link.Answer(id, new { ok = false });
                    break;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark($"server ask {what}: {ex.Message}");
            link.Answer(id, new { ok = false });
        }
    }

    /// <summary>Its window (desktop mode) or its menu (TV mode).</summary>
    private void OpenServer(PluginInfo plugin)
    {
        MediaServerLink link = ServerFor(plugin);
        if (DesktopVisible && desktopWindow != null)
        {
            desktopWindow.OpenMediaServer(link);
            return;
        }
        ShowServerTv(link);
    }

    long Controls.Desktop.IDesktopHost.ConvertedVideosSize() => servers.Values.Sum(s => s.ConvertedSize());

    int Controls.Desktop.IDesktopHost.DeleteConvertedVideos() => servers.Values.Sum(s => s.DeleteConverted());

    /// <summary>"http://192.168.0.10:4040" for each of the computer's addresses (Tailscale's last).</summary>
    public IReadOnlyList<string> ServerAddresses(MediaServerLink link) =>
        link.Addresses.Select(a => $"http://{a}:{link.Port}").ToList();

    public string ServerStateText(MediaServerLink link) => link.State switch
    {
        "online" => link.Streams > 0 ? loc.Format("server.state_streaming", link.Streams, link.LastClient.Length > 0 ? link.LastClient : "?") : loc["server.state_online"],
        "starting" => loc["server.state_starting"],
        "failed" => loc["server.state_failed"] + (link.StatusMessage.Length > 0 ? ": " + link.StatusMessage : ""),
        _ => loc["server.state_off"],
    };

    private void ShowServerTv(MediaServerLink link, int selected = 0)
    {
        PluginInfo plugin = link.Plugin;
        if (!SourceAllowed(plugin))
        {
            menuPopup.Show(plugin.Manifest.Name, new List<PopupItem>
            {
                new() { Label = loc.Format("source.allow", plugin.Manifest.Name), Activate = () =>
                {
                    AllowSource(plugin);
                    ShowServerTv(link);
                } },
                new() { Label = loc["tags.cancel"], Activate = () => { } },
            });
            return;
        }
        if (!PluginSettings.Ready(plugin))
        {
            ShowSourceSettingsTv(plugin, () => { ApplyServer(plugin); ShowServerTv(link); });
            return;
        }
        List<PopupItem> items = new()
        {
            new() { Label = loc["source.status"], Value = () => ServerStateText(link), KeepOpen = true, Activate = () => { } },
            new()
            {
                Label = loc["server.on"], Value = () => OnOff(PluginSettings.GetBool(plugin, "enabled")), KeepOpen = true,
                Activate = () =>
                {
                    PluginSettings.Set(plugin, "enabled", PluginSettings.GetBool(plugin, "enabled") ? "false" : "true");
                    ApplyServer(plugin);
                },
            },
        };
        foreach (string address in ServerAddresses(link))
            items.Add(new() { Label = loc["server.address"], Value = () => address, KeepOpen = true, Activate = () => { } });
        items.Add(new() { Label = loc["server.away"], Value = () => link.Anywhere ? loc["server.away_anyone"] : "Tailscale", KeepOpen = true,
            Activate = () => ShowToast(loc[link.Anywhere ? "server.away_help_anyone" : "server.away_help_tailscale"]) });
        // the videos converted for phones: how much space they take, and deleting them
        items.Add(new()
        {
            Label = loc["server.converted"], Value = () => MusicSource.FormatSize(link.ConvertedSize()),
            Activate = () =>
            {
                int gone = link.DeleteConverted();
                ShowToast(loc.Format("server.converted_gone", gone));
                ShowServerTv(link, items.Count - 1);
            },
        });
        items.Add(new()
        {
            Label = loc["server.converted_in_tools"], Value = () => OnOff(config.ServerCleanupInTools), KeepOpen = true,
            Activate = () => { config.ServerCleanupInTools = !config.ServerCleanupInTools; config.Save(); },
        });
        items.Add(new() { Label = loc["plugin.settings"], Value = () => "›", IsGroup = true, Activate = () => ShowSourceSettingsTv(plugin, () => ShowServerTv(link, 2)) });
        menuPopup.Show(plugin.Manifest.Name, items, selected);
    }
}
