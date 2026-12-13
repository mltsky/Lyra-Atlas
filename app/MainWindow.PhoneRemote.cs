using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;
using HtpcPlayer.Lyrics;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The phone remote (the Android app): the same control API, but on the home network, for phones paired with a code shown here.
// Besides the controls it lists the library (every category), sends covers and artist photos made small, the lyrics of any song,
// the queue and the playlists, and lets the phone download songs with their folders (and the lyrics and pictures beside them).
// Off until turned on in Settings › Sharing. See docs/control-api.md › Phone remote.
public partial class MainWindow
{
    private const int PhoneDiscoveryPort = 8978;
    private const string PhoneDiscoverText = "HTPC-PLAYER-DISCOVER";

    private ControlServer? phoneServer;
    private UdpClient? phoneDiscovery;
    private CancellationTokenSource? phoneCancel;
    private readonly object phoneLock = new();
    private HashSet<string> phoneHashes = new(StringComparer.Ordinal);            // the paired phones' key hashes (read off the UI thread)
    private readonly ConcurrentDictionary<string, DateTime> phoneSeen = new();   // hash → last request (saved with the list)
    private readonly Dictionary<string, TaskCompletionSource<JsonElement>> phoneWaits = new();   // answers from the engine (UI thread)
    private int phoneRev = 1;              // the library's version: the phone reads the songs again when it changes
    private static readonly string PhoneSession = DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);   // with rev: the same library as the phone kept
    private int phoneSearchId = 1_000_000;

    // pairing: a 6-digit code, for 5 minutes, at most 5 wrong tries
    private string? pairCode;
    private DateTime pairUntil;
    private int pairWrong;
    private bool pairMenuShown;

    // what the phone may read: the library's songs, their folders (lyrics and pictures beside them) and the folders above
    private sealed record PhoneFiles(int Rev, HashSet<string> Urls, HashSet<string> Dirs, List<string> Roots, List<(string Folder, string Category)> CategoryFolders);
    private PhoneFiles? phoneFiles;

    private static readonly HashSet<string> PhoneSidecarExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lrc", ".txt", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".json", ".nfo", ".cue",
    };

    private static readonly HashSet<string> PhonePassThrough = new(StringComparer.Ordinal)
    {
        "/api/state", "/api/cover", "/api/play", "/api/pause", "/api/playpause", "/api/toggle", "/api/next", "/api/prev",
        "/api/previous", "/api/stop", "/api/seek", "/api/volume", "/api/volume/up", "/api/volume/down", "/api/mute",
        "/api/favorite", "/api/love", "/api/ban", "/api/rating", "/api/shuffle", "/api/repeat",
    };

    private int PhonePort => config.PhoneRemotePort is >= 1024 and < 65536 ? config.PhoneRemotePort : 8977;

    // ================================================================ start and stop

    private void InitPhoneRemote()
    {
        if (AppMode.Movies || !config.PhoneRemote || phoneServer != null) return;
        lock (phoneLock) phoneHashes = new HashSet<string>(config.PairedPhones.Select(d => d.TokenHash), StringComparer.Ordinal);
        ControlServer server = new(PhonePort, "", HandlePhoneAsync, new ControlServerOptions
        {
            Bind = IPAddress.Any,
            Authorize = PhoneAuthorized,
            OpenPaths = new HashSet<string> { "/api/hello", "/api/pair", "/remote.apk", "/app" },
            MaxBody = 8 * 1024 * 1024,   // a download's list of songs can be long
            Name = "Controle pelo celular",
        });
        if (!server.Start())
        {
            ShowToast(loc.Format("phone.port_busy", PhonePort));
            return;
        }
        phoneServer = server;
        phoneCancel = new CancellationTokenSource();
        StartPhoneDiscovery(phoneCancel.Token);
        EnsureRemoteTimer();
    }

    private void StopPhoneRemote()
    {
        SavePhoneSeen();
        phoneCancel?.Cancel();
        phoneCancel = null;
        try { phoneDiscovery?.Dispose(); } catch { /* ignore */ }
        phoneDiscovery = null;
        phoneServer?.Dispose();
        phoneServer = null;
        pairCode = null;
        if (controlServer == null)
        {
            remoteTimer?.Stop();
            remoteTimer = null;
        }
    }

    private void SetPhoneRemote(bool on)
    {
        config.PhoneRemote = on;
        config.Save();
        StopPhoneRemote();
        if (on) InitPhoneRemote();
        if (page == ScreenId.Settings) RefreshSettings();
    }

    /// <summary>Lyra Remote (the Android app), as it comes with Lyra.</summary>
    private static string RemoteApkPath => Path.Combine(AppContext.BaseDirectory, "Remote", "Lyra-Remote.apk");

    /// <summary>Settings › Get the phone app: the address to open in the phone's browser (the phone remote must be on).</summary>
    private string RemoteApkValue()
    {
        if (!File.Exists(RemoteApkPath)) return loc["phone.apk_missing"];
        if (phoneServer == null) return loc["phone.apk_turn_on"];
        string? address = LocalAddresses().FirstOrDefault();
        return address == null ? loc["value.on"] : $"http://{address}:{phoneServer.Port}/app";
    }

    /// <summary>Settings › Phone remote: off, or the address the phone uses.</summary>
    private string PhoneRemoteValue()
    {
        if (!config.PhoneRemote) return loc["value.off"];
        if (phoneServer == null) return loc["remote.not_running"];
        string where = string.Join(", ", LocalAddresses().Take(2).Select(a => a + ":" + phoneServer.Port));
        return where.Length > 0 ? where : loc["value.on"];
    }

    /// <summary>The timer that pushes the state every second, while the control API or the phone remote runs.</summary>
    private void EnsureRemoteTimer()
    {
        if (remoteTimer != null || (controlServer == null && phoneServer == null)) return;
        remoteTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        remoteTimer.Tick += (_, _) => PushRemoteState(force: true);
        remoteTimer.Start();
    }

    /// <summary>Answers "where is the player?" from the phone (a UDP broadcast on the home network) with the address and port.</summary>
    private void StartPhoneDiscovery(CancellationToken cancel)
    {
        try
        {
            UdpClient udp = new();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, PhoneDiscoveryPort));
            phoneDiscovery = udp;
            string hello = PhoneHelloJson();
            _ = Task.Run(async () =>
            {
                byte[] answer = Encoding.UTF8.GetBytes(hello);
                while (!cancel.IsCancellationRequested)
                {
                    UdpReceiveResult got;
                    try { got = await udp.ReceiveAsync(cancel).ConfigureAwait(false); }
                    catch
                    {
                        if (cancel.IsCancellationRequested) return;
                        await Task.Delay(200).ConfigureAwait(false);
                        continue;
                    }
                    if (Encoding.ASCII.GetString(got.Buffer).Trim() != PhoneDiscoverText) continue;
                    try { await udp.SendAsync(answer, answer.Length, got.RemoteEndPoint).ConfigureAwait(false); }
                    catch { /* the phone went away */ }
                }
            });
        }
        catch (Exception ex)
        {
            // the phone can still be given the address by hand
            CrashLog.Mark("controle pelo celular: descoberta (UDP " + PhoneDiscoveryPort + "): " + ex.Message);
        }
    }

    private string PhoneHelloJson() => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["app"] = "htpc-player",
        ["api"] = 1,
        ["name"] = Environment.MachineName,
        ["version"] = BuildId,
        ["port"] = PhonePort,
        ["pairing"] = pairCode != null && DateTime.UtcNow < pairUntil,
    });

    // ================================================================ pairing

    private static string HashKey(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private bool PhoneAuthorized(string key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        string hash = HashKey(key);
        bool ok;
        lock (phoneLock) ok = phoneHashes.Contains(hash);
        if (ok) phoneSeen[hash] = DateTime.Now;
        return ok;
    }

    private void SavePhoneSeen()
    {
        bool changed = false;
        foreach (PairedPhone phone in config.PairedPhones)
            if (phoneSeen.TryGetValue(phone.TokenHash, out DateTime seen) && phone.LastSeen != seen)
            {
                phone.LastSeen = seen;
                changed = true;
            }
        if (changed) config.Save();
    }

    /// <summary>Shows a new code to type on the phone (turning the phone remote on first, if it is off).</summary>
    private void StartPairing()
    {
        if (!config.PhoneRemote) SetPhoneRemote(true);
        if (phoneServer == null) return;   // the port is busy: the toast said so
        pairCode = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        pairUntil = DateTime.UtcNow.AddMinutes(5);
        pairWrong = 0;
        ShowPairMenu();
    }

    private void ShowPairMenu()
    {
        if (pairCode == null) return;
        string addresses = string.Join("   ", LocalAddresses().Select(a => a + ":" + PhonePort));
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc.Format("phone.pair_code", pairCode[..3] + " " + pairCode[3..]), KeepOpen = true, Activate = () => { } },
            new PopupItem { Label = loc.Format("phone.pair_address", addresses.Length > 0 ? addresses : "—"), KeepOpen = true, Activate = () => { } },
            new PopupItem { Label = loc["phone.pair_hint"], KeepOpen = true, Activate = () => { } },
            new PopupItem { Label = loc["phone.pair_cancel"], Activate = () => { pairCode = null; pairMenuShown = false; } },
        };
        menuPopup.Show(loc["phone.pair_title"], items);
        pairMenuShown = true;
        RefreshHints();
    }

    private void ClosePairMenu()
    {
        if (pairMenuShown && menuPopup.IsOpen) menuPopup.Close();
        pairMenuShown = false;
    }

    /// <summary>POST /api/pair?code=123456&amp;name=Pixel 8 → a key for this phone (kept by it; only its hash is kept here).</summary>
    private ApiReply PairPhone(Dictionary<string, string> p)
    {
        string code = new((p.TryGetValue("code", out string? c) ? c : "").Where(char.IsDigit).ToArray());
        string name = (p.TryGetValue("name", out string? n) ? n : "").Trim();
        if (name.Length == 0) name = loc["phone.unnamed"];
        if (name.Length > 60) name = name[..60];
        if (pairCode == null || DateTime.UtcNow > pairUntil) return ApiReply.Error(409, "no_pairing_code");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(pairCode)))
        {
            if (++pairWrong >= 5)
            {
                pairCode = null;
                ClosePairMenu();
                ShowToast(loc["phone.pair_too_many"]);
            }
            return ApiReply.Error(403, "wrong_code");
        }

        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string hash = HashKey(key);
        config.PairedPhones.Add(new PairedPhone { Name = name, TokenHash = hash, Added = DateTime.Now, LastSeen = DateTime.Now });
        config.Save();
        lock (phoneLock) phoneHashes.Add(hash);
        pairCode = null;
        ClosePairMenu();
        ShowToast(loc.Format("phone.paired", name));
        if (page == ScreenId.Settings) RefreshSettings();
        return ApiReply.Json(JsonSerializer.Serialize(new { ok = true, token = key, name = Environment.MachineName, version = BuildId }));
    }

    /// <summary>Settings › Paired phones: each one, to forget (its key stops working at once).</summary>
    private void PairedPhonesMenu()
    {
        SavePhoneSeen();
        List<PopupItem> items = new();
        foreach (PairedPhone phone in config.PairedPhones.ToList())
        {
            string seen = phone.LastSeen is DateTime d ? d.ToString("g", CultureInfo.CurrentCulture) : "—";
            items.Add(new PopupItem
            {
                Label = loc.Format("phone.forget", phone.Name, seen),
                Activate = () =>
                {
                    config.PairedPhones.Remove(phone);
                    config.Save();
                    lock (phoneLock) phoneHashes.Remove(phone.TokenHash);
                    ShowToast(loc.Format("phone.forgotten", phone.Name));
                    if (page == ScreenId.Settings) RefreshSettings();
                },
            });
        }
        if (items.Count == 0) items.Add(new PopupItem { Label = loc["phone.none_paired"], Activate = () => { } });
        else
            items.Add(new PopupItem
            {
                Label = loc["phone.forget_all"],
                Activate = () =>
                {
                    config.PairedPhones.Clear();
                    config.Save();
                    lock (phoneLock) phoneHashes.Clear();
                    ShowToast(loc["phone.forgotten_all"]);
                    if (page == ScreenId.Settings) RefreshSettings();
                },
            });
        menuPopup.Show(loc["settings.phone_paired"], items);
        RefreshHints();
    }

    /// <summary>This computer's addresses on the home network (IPv4), to type on the phone when it can't find it by itself.</summary>
    private static List<string> LocalAddresses()
    {
        List<string> found = new();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)
                        && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                        found.Add(a.Address.ToString());
            }
        }
        catch { /* none */ }
        return found.Distinct().ToList();
    }

    // ================================================================ requests

    private Task<ApiReply> HandlePhoneAsync(string method, string path, Dictionary<string, string> p)
    {
        if (path == "/api/hello") return Task.FromResult(ApiReply.Json(PhoneHelloJson()));
        // Lyra Remote itself, for the phone's browser (it comes with the app, in its Remote folder)
        if (path is "/remote.apk" or "/app")
            return Task.FromResult(File.Exists(RemoteApkPath)
                ? ApiReply.File(RemoteApkPath, "application/vnd.android.package-archive")
                : ApiReply.Error(404, "the app's Remote folder has no Lyra-Remote.apk"));
        if (path == "/api/pair") return Dispatcher.InvokeAsync(() => PairPhone(p)).Task;
        if (path == "/api/events" || PhonePassThrough.Contains(path)) return HandleRemoteAsync(method, path, p);
        if (path.StartsWith("/api/phone/", StringComparison.Ordinal)) return HandlePhone(path[11..], p);
        return Task.FromResult(ApiReply.Error(404, "unknown_endpoint"));
    }

    private async Task<ApiReply> HandlePhone(string what, Dictionary<string, string> p)
    {
        string Param(string name, string fallback = "") => p.TryGetValue(name, out string? v) ? v.Trim() : fallback;
        int Int(string name, int fallback) => int.TryParse(Param(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        switch (what)
        {
            case "info":
                return await Dispatcher.InvokeAsync(() => ApiReply.Json(JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["name"] = Environment.MachineName,
                    ["version"] = BuildId,
                    ["engine"] = client.IsLocal ? "standalone" : "musicbee",
                    ["connected"] = connected,
                    ["rev"] = phoneRev,
                    ["session"] = PhoneSession,
                    ["loaded"] = library.Loaded,
                    ["categories"] = PhoneCategories(),
                    ["lyricSearch"] = client.IsLocal,
                    ["lyricsEdit"] = true,   // (POST /api/phone/lyrics-save)
                    ["folders"] = config.MusicFolders.Select(RootName).ToList(),
                    ["theme"] = PhoneTheme(),
                    ["streamServer"] = PhoneStreamServer(),   // (videos watched on the phone: the media server, if it's on)
                })));

            case "stream-server":
                return await Dispatcher.InvokeAsync(() => ApiReply.Json(JsonSerializer.Serialize(new { server = PhoneStreamServer() })));

            case "tracks":
                {
                    string category = Param("category").ToLowerInvariant();
                    int offset = Math.Max(0, Int("offset", 0));
                    int limit = Math.Clamp(Int("limit", 2000), 1, 20000);
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        if (!library.Loaded)
                        {
                            if (connected) library.EnsureLoaded(client);
                            return ApiReply.Json(JsonSerializer.Serialize(new { loading = true, loaded = library.LoadedCount, total = library.TotalCount, rev = phoneRev }));
                        }
                        if (offset == 0) library.FillForPhone();   // franchises and works as the library shows them
                        List<LibTrack> all = (category.Length == 0 ? library.AllTracks : library.AllTracks.Where(t => t.Category == category)).ToList();
                        List<Dictionary<string, object>> chunk = all.Skip(offset).Take(limit).Select(PhoneTrack).ToList();
                        return ApiReply.Json(JsonSerializer.Serialize(new { rev = phoneRev, total = all.Count, offset, tracks = chunk }));
                    });
                }

            case "art":
                {
                    string url = Param("url");
                    int size = Math.Clamp(Int("size", 300), 64, 1600);
                    PhoneFiles files = await PhoneAllowed();
                    if (!files.Urls.Contains(url)) return ApiReply.Error(404, "not_in_library");
                    byte[]? bytes = await Task.Run(() => PhoneArt(url, size, () => CoverFinder.Find(url)));
                    return bytes == null ? ApiReply.Error(404, "no_cover") : new ApiReply(200, "image/jpeg", bytes);
                }

            case "backdrop":
                {
                    // a soundtrack's picture (the game's, show's or franchise's): for the phone's background
                    string url = Param("url");
                    int size = Math.Clamp(Int("size", 600), 64, 1600);
                    int index = Math.Max(0, Int("i", 0));
                    PhoneFiles files = await PhoneAllowed();
                    if (!files.Urls.Contains(url)) return ApiReply.Error(404, "not_in_library");
                    // icon=1: the one for a small square picture (a franchise in the phone's lists)
                    bool icon = Param("icon") is "1" or "true";
                    List<string> pictures = await Task.Run(() => SoundtrackPicturesFor(url));
                    if (pictures.Count == 0) return ApiReply.Error(404, "no_picture");
                    string file = icon ? (SoundtrackArt.IconFor(url) ?? pictures[0]) : pictures[index % pictures.Count];
                    byte[]? bytes = await Task.Run(() => PhoneArt(file, size, () => File.ReadAllBytes(file)));
                    return bytes == null ? ApiReply.Error(404, "no_picture") : new ApiReply(200, "image/jpeg", bytes);
                }

            case "videos":
                // the video library, for the phone's Videos page (its tabs: the kinds; its groups: the artists, the shows)
                return await Dispatcher.InvokeAsync(() =>
                {
                    List<Dictionary<string, object?>> list = ((HtpcPlayer.Controls.Desktop.IDesktopHost)this).DesktopVideos.Select(i =>
                    {
                        Dictionary<string, object?> v = RemoteVideo(i);
                        v["artist"] = i.Artist;
                        v["set"] = i.SetName;
                        v["collection"] = i.Collection;
                        v["hasPoster"] = !string.IsNullOrEmpty(i.Poster ?? i.Fanart);
                        v.Remove("plot");
                        v.Remove("poster");
                        v.Remove("backdrop");
                        return v;
                    }).ToList();
                    return ApiReply.Json(JsonSerializer.Serialize(new { videos = list, playing = moviePlayer.IsOpen ? moviePlayer.CurrentItem?.Id : null }));
                });

            case "play-video":
                {
                    string id = Param("id");
                    bool resume = Param("resume", "1") is "1" or "true";
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        HtpcVideo.VideoItem? item = videoLibrary?.Items.FirstOrDefault(i => i.Id == id);
                        if (item == null || item.Missing || item.Parts.Count == 0) return ApiReply.Error(404, "not_in_library");
                        CrashLog.Mark("phone: play video " + id);
                        if (DesktopVisible && desktopWindow != null)
                        {
                            // the desktop mode plays it in its Videos tab
                            ((HtpcPlayer.Controls.Desktop.IDesktopHost)this).PlayVideoHere(item, resume);
                            desktopWindow.SetView("videos");
                        }
                        else if (resume && item.InProgress) PlayMovie(item, item.ResumePart, item.ResumeTitle, true);
                        else PlayMovie(item, 0, -1, false);
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "video-art":
                {
                    // a video's poster (or its fanart: kind=fanart), for the phone's Now Playing and its background
                    string id = Param("id");
                    int size = Math.Clamp(Int("size", 300), 64, 1600);
                    bool wide = Param("kind") == "fanart";
                    HtpcVideo.VideoItem? item = videoLibrary?.Items.FirstOrDefault(i => i.Id == id);
                    if (item == null && moviePlayer.CurrentItem?.Id == id) item = moviePlayer.CurrentItem;
                    string? file = item == null ? null : wide ? item.Fanart ?? item.Poster : item.Poster ?? item.Fanart;
                    if (file == null || !File.Exists(file))
                    {
                        // no picture: a still of the video playing
                        if (item != null && ReferenceEquals(item, moviePlayer.CurrentItem))
                        {
                            byte[]? still = await Dispatcher.InvokeAsync(() =>
                            {
                                if (moviePlayer.FrameSnapshot() is not System.Windows.Media.Imaging.BitmapSource frame) return null;
                                System.Windows.Media.Imaging.JpegBitmapEncoder jpg = new() { QualityLevel = 85 };
                                jpg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
                                using MemoryStream ms = new();
                                jpg.Save(ms);
                                return ms.ToArray();
                            });
                            if (still != null) return new ApiReply(200, "image/jpeg", still);
                        }
                        return ApiReply.Error(404, "no_picture");
                    }
                    byte[]? bytes = await Task.Run(() => PhoneArt(file, size, () => File.ReadAllBytes(file)));
                    return bytes == null ? ApiReply.Error(404, "no_picture") : new ApiReply(200, "image/jpeg", bytes);
                }

            case "artist-art":
                {
                    string name = Param("name");
                    int size = Math.Clamp(Int("size", 300), 64, 1600);
                    if (name.Length == 0) return ApiReply.Error(400, "name_required");
                    string folder = ArtistService.FolderFor(name);
                    string? file = new[] { "custom.jpg", "thumb.jpg", "musicbee.jpg" }.Select(f => Path.Combine(folder, f)).FirstOrDefault(File.Exists);
                    if (file == null) return ApiReply.Error(404, "no_picture");
                    byte[]? bytes = await Task.Run(() => PhoneArt(file, size, () => File.ReadAllBytes(file)));
                    return bytes == null ? ApiReply.Error(404, "no_picture") : new ApiReply(200, "image/jpeg", bytes);
                }

            case "lyrics":
                {
                    (string url, LyricsDoc? shown) = await Dispatcher.InvokeAsync(() =>
                    {
                        string asked = Param("url");
                        string playing = state.Track?.Url ?? "";
                        string chosen = asked.Length > 0 ? asked : playing;
                        return (chosen, chosen == playing ? lyrics : null);
                    });
                    if (url.Length == 0) return ApiReply.Error(409, "nothing_playing");
                    PhoneFiles files = await PhoneAllowed();
                    LyricsDoc? doc = null;
                    string source = "file";
                    if (files.Urls.Contains(url) && File.Exists(url))
                    {
                        (string? synced, string plain) = await Task.Run(() =>
                        {
                            try { return LocalBridge.OwnLyrics(url); }
                            catch { return ((string?)null, ""); }
                        });
                        string text = synced ?? plain;
                        if (text.Length > 0) doc = LyricsParser.Parse(text);
                    }
                    if ((doc == null || doc.Lines.Count == 0) && shown != null && shown.Lines.Count > 0)
                    {
                        doc = shown;   // the lyrics shown here (downloaded, not saved beside the song)
                        source = string.IsNullOrEmpty(shown.Source) ? "app" : shown.Source;
                    }
                    return ApiReply.Json(JsonSerializer.Serialize(PhoneLyrics(url, doc, source)));
                }

            case "lyrics-save":
                {
                    // lyrics edited on the phone: saved as the PC saves them (Settings › Lyrics › Save as: .lrc, the song file,
                    // or both; the phone may say which), then shown again if the song is playing
                    string url = Param("url");
                    string text = p.TryGetValue("text", out string? raw) ? raw.Replace("\r\n", "\n") : "";
                    if (url.Length == 0) return ApiReply.Error(400, "url_required");
                    PhoneFiles files = await PhoneAllowed();
                    if (!files.Urls.Contains(url) || !File.Exists(url)) return ApiReply.Error(403, "not_allowed");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        string mode = Param("mode") is "lrc" or "embed" or "both" ? Param("mode") : config.LyricsSaveAs;
                        ((Controls.Desktop.IDesktopHost)this).SaveLyricsText(url, text, mode, () => { });
                        if (url == state.Track?.Url)
                            Dispatcher.BeginInvoke(new Action(RequestLyrics), System.Windows.Threading.DispatcherPriority.Background);
                        ShowToast(loc["phone.lyrics_saved"]);
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "lyric-search":
                {
                    string query = Param("q");
                    if (query.Length == 0) return ApiReply.Json("{\"items\":[]}");
                    if (!await Dispatcher.InvokeAsync(() => client.IsLocal)) return ApiReply.Error(409, "standalone_only");
                    int id = Interlocked.Increment(ref phoneSearchId);
                    JsonElement? answer = await PhoneAsk("lyric_search_results|" + id, () => client.Send(new { cmd = "search_lyrics", id, query }), 120);
                    if (answer is not JsonElement m) return ApiReply.Error(504, "timeout");
                    List<object> items = m.Arr("items").Select(i => (object)new { url = i.Str("url") ?? "", line = i.Str("line") ?? "" }).ToList();
                    return ApiReply.Json(JsonSerializer.Serialize(new { query, items }));
                }

            case "play":
                {
                    List<string> urls = UrlList(p);
                    int start = Math.Max(0, Int("start", 0));
                    if (urls.Count == 0) return ApiReply.Error(400, "urls_required");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        if (!connected) return ApiReply.Error(409, "player_not_connected");
                        PlayTracksCore(urls, Math.Min(start, urls.Count - 1));
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "queue-add":
                {
                    List<string> urls = UrlList(p);
                    if (urls.Count == 0) return ApiReply.Error(400, "urls_required");
                    QueueMode mode = Param("mode", "last").ToLowerInvariant() switch
                    {
                        "now" => QueueMode.Now,
                        "next" => QueueMode.Next,
                        "shuffle" => QueueMode.Shuffle,
                        _ => QueueMode.Last,
                    };
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        if (!connected) return ApiReply.Error(409, "player_not_connected");
                        QueueWithCore(mode, urls);
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "queue":
                {
                    int offset = Math.Max(0, Int("offset", 0));
                    int limit = Math.Clamp(Int("limit", 200), 1, 2000);
                    JsonElement? answer = await PhoneAsk("queue", () => RequestQueue("phone", offset, limit), 20);
                    if (answer is not JsonElement m) return ApiReply.Error(504, "timeout");
                    return ApiReply.Json(JsonSerializer.Serialize(new
                    {
                        offset = (int)m.Num("offset"),
                        current = (int)m.Num("current_index", -1),
                        hasMore = m.Bool("has_more"),
                        tracks = m.Arr("tracks").Select(LibraryService.ParseTrack).Select(PhoneTrack).ToList(),
                    }));
                }

            case "queue-jump":
                {
                    int index = Int("index", -1);
                    if (index < 0) return ApiReply.Error(400, "index_required");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        client.Send(new { cmd = "queue_jump", index, keep = config.QueueJumpKeepsPrevious, in_place = true });
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "queue-move":
                {
                    int source = Int("from", -1), target = Int("to", -1);
                    if (source < 0 || target < 0) return ApiReply.Error(400, "from_and_to_required");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        if (!connected) return ApiReply.Error(409, "player_not_connected");
                        client.Send(new { cmd = "queue_move_item", @from = source, to = target });
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "queue-clear":
                {
                    // upcoming=true: only the songs after the one playing
                    bool upcoming = Param("upcoming", "false").ToLowerInvariant() is "true" or "1";
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        if (!connected) return ApiReply.Error(409, "player_not_connected");
                        if (!client.IsLocal) return ApiReply.Error(409, "standalone_only");
                        client.Send(new { cmd = upcoming ? "queue_clear_upcoming" : "queue_clear" });
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "queue-remove":
                {
                    int index = Int("index", -1);
                    if (index < 0) return ApiReply.Error(400, "index_required");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        if (!connected) return ApiReply.Error(409, "player_not_connected");
                        client.Send(new { cmd = "queue_remove", index });
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "playlists":
                {
                    JsonElement? answer = await PhoneAsk("playlists", () => client.Send(new { cmd = "get_playlists" }), 20);
                    if (answer is not JsonElement m) return ApiReply.Error(504, "timeout");
                    List<object> lists = m.Arr("playlists").Select(l => (object)new { url = l.Str("url") ?? "", name = l.Str("name") ?? "" }).ToList();
                    return ApiReply.Json(JsonSerializer.Serialize(new { playlists = lists }));
                }

            case "playlist":
                {
                    string url = Param("url");
                    if (url.Length == 0) return ApiReply.Error(400, "url_required");
                    JsonElement? answer = await PhoneAsk("playlist_tracks|" + url, () => client.Send(new { cmd = "get_playlist_tracks", url, offset = 0, limit = 10000 }), 30);
                    if (answer is not JsonElement m) return ApiReply.Error(504, "timeout");
                    return ApiReply.Json(JsonSerializer.Serialize(new { url, tracks = m.Arr("tracks").Select(LibraryService.ParseTrack).Select(PhoneTrack).ToList() }));
                }

            case "favorite":
                {
                    string url = Param("url");
                    bool? value = Flag(Param("value", "true"), false);
                    if (url.Length == 0 || value == null) return ApiReply.Error(400, "url_and_value_required");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        client.Send(new { cmd = "set_favorite", urls = new[] { url }, value = value.Value });
                        if (library.Find(url) is LibTrack t) t.Favorite = value.Value;
                        if (state.Track is TrackInfo current && current.Url == url)
                        {
                            state.Track = current with { Favorite = value.Value };
                            RefreshControls();
                            PushRemoteState(force: false);
                        }
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "rating":
                {
                    string url = Param("url");
                    if (url.Length == 0 || !double.TryParse(Param("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out double stars) || stars < 0 || stars > 5)
                        return ApiReply.Error(400, "url_and_value_0_to_5_required");
                    return await Dispatcher.InvokeAsync(() =>
                    {
                        ((IScreenHost)this).SetTrackRating(url, (int)Math.Round(stars * 2));
                        if (library.Find(url) is LibTrack t) t.Rating = stars;
                        PushRemoteState(force: false);
                        return ApiReply.Json("{\"ok\":true}");
                    });
                }

            case "manifest":
                {
                    List<string> urls = UrlList(p);
                    bool extras = Param("extras", "true").ToLowerInvariant() is not ("false" or "0" or "no");
                    if (urls.Count == 0) return ApiReply.Error(400, "urls_required");
                    PhoneFiles files = await PhoneAllowed();
                    return await Task.Run(() => ApiReply.Json(JsonSerializer.Serialize(PhoneManifest(urls, extras, files))));
                }

            case "file":
                {
                    string asked = Param("path");
                    string path;
                    try { path = Path.GetFullPath(asked); }
                    catch { return ApiReply.Error(400, "bad_path"); }
                    PhoneFiles files = await PhoneAllowed();
                    if (!PhoneMayRead(path, files)) return ApiReply.Error(403, "not_in_library");
                    if (!File.Exists(path)) return ApiReply.Error(404, "no_such_file");
                    return ApiReply.File(path, ContentTypeOf(path));
                }
        }
        return ApiReply.Error(404, "unknown_endpoint");
    }

    // ================================================================ answers from the engine

    /// <summary>Sends a command and waits (off the UI thread) for the engine's answer with this key. Null: no answer in time.</summary>
    private async Task<JsonElement?> PhoneAsk(string key, Action send, int seconds)
    {
        TaskCompletionSource<JsonElement> wait = await Dispatcher.InvokeAsync(() =>
        {
            if (!phoneWaits.TryGetValue(key, out TaskCompletionSource<JsonElement>? same))
            {
                same = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
                phoneWaits[key] = same;
                if (connected) send();
                else same.TrySetCanceled();
            }
            return same;
        });
        Task finished = await Task.WhenAny(wait.Task, Task.Delay(TimeSpan.FromSeconds(seconds))).ConfigureAwait(false);
        if (finished == wait.Task && wait.Task.IsCompletedSuccessfully) return wait.Task.Result;
        await Dispatcher.InvokeAsync(() =>
        {
            if (phoneWaits.TryGetValue(key, out TaskCompletionSource<JsonElement>? now) && now == wait) phoneWaits.Remove(key);
        });
        return null;
    }

    /// <summary>Every engine message passes here first (UI thread): an answer a phone waits for is handed to it.</summary>
    private void PhoneReplyArrived(JsonElement m)
    {
        if (phoneWaits.Count == 0) return;
        string type = m.Str("type") ?? "";
        string key = type switch
        {
            "playlists" => "playlists",
            "playlist_tracks" => "playlist_tracks|" + (m.Str("url") ?? ""),
            "lyric_search_results" => "lyric_search_results|" + (int)m.Num("id"),
            _ => "",
        };
        CompletePhoneWait(key, m);
    }

    /// <summary>The queue a phone asked for (OnQueueMessage, kind "phone").</summary>
    private void PhoneQueueArrived(JsonElement m) => CompletePhoneWait("queue", m);

    private void CompletePhoneWait(string key, JsonElement m)
    {
        if (key.Length == 0 || !phoneWaits.Remove(key, out TaskCompletionSource<JsonElement>? wait)) return;
        wait.TrySetResult(m.Clone());
    }

    /// <summary>The library changed: phones listening are told to read the songs again.</summary>
    private void OnLibraryChangedForPhone()
    {
        phoneRev++;
        phoneFiles = null;
        phoneServer?.Broadcast("library", JsonSerializer.Serialize(new { rev = phoneRev }));
    }

    // ================================================================ what is sent

    private List<string> PhoneCategories()
    {
        HashSet<string> present = new(library.AllTracks.Select(t => t.Category));
        return new[] { "modern", "classical", "soundtracks" }.Where(c => c == "modern" || present.Contains(c)).ToList();
    }

    /// <summary>The PC's colors and the mini player's background, so the phone looks the same.</summary>
    private Dictionary<string, object?> PhoneTheme()
    {
        static string Hex(System.Windows.Media.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        ScreenTheme t = screenTheme;
        return new Dictionary<string, object?>
        {
            ["accent"] = Hex(t.Accent),
            ["text"] = Hex(t.Text),
            ["secondary"] = Hex(t.Secondary),
            ["dim"] = Hex(t.Dim),
            ["panel"] = Hex(t.PanelFill),
            ["accentFromAlbum"] = config.AccentFromAlbum,
            ["miniBackground"] = config.MiniBackground,
            ["miniDim"] = config.MiniDim,
        };
    }

    /// <summary>A song for the phone: only the fields it has (the phone groups artists, albums, works and franchises itself).</summary>
    private Dictionary<string, object> PhoneTrack(LibTrack t)
    {
        Dictionary<string, object> d = new() { ["url"] = t.Url, ["title"] = t.DisplayTitle };
        void S(string key, string value) { if (!string.IsNullOrWhiteSpace(value)) d[key] = value; }
        void N(string key, int value) { if (value > 0) d[key] = value; }
        S("artist", t.Artist);
        S("album", t.Album);
        S("albumArtist", t.AlbumArtist);
        // the artists' names in Latin letters, when written in another script (shown small beside the name)
        if (Romanizer.NeedsRomanization(t.Artist) && romanizer.TryGet(t.Artist) is { Length: > 0 } ra) d["artistRoman"] = ra;
        if (Romanizer.NeedsRomanization(t.AlbumArtist) && romanizer.TryGet(t.AlbumArtist) is { Length: > 0 } raa) d["albumArtistRoman"] = raa;
        S("year", t.Year);
        S("genre", t.Genre);
        N("track", t.TrackNo);
        N("disc", t.DiscNo);
        N("discs", t.DiscTotal);
        S("discName", t.DiscName);
        S("releaseType", t.ReleaseType);
        S("mediaType", t.MediaType);
        if (t.Rating > 0) d["rating"] = t.Rating;
        if (t.Favorite) d["favorite"] = true;
        if (t.Banned) d["banned"] = true;
        S("length", t.Length);
        d["category"] = t.Category;
        S("composer", t.Composer);
        // the composer's period (by their years), for the phone's Periods tab
        if (t.Category == "classical" && t.Composer.Length > 0 && library.PeriodOfComposer(t.Composer) is { Length: > 0 } period) d["period"] = loc["period." + period];
        S("conductor", t.Conductor);
        S("work", t.Work);
        S("movementName", t.MovementName);
        N("movement", t.Movement);
        // a big work's part or act, and the kind of work (by its genre, else its title) and what its levels are called
        S("section", t.Section);
        if (t.Category == "classical" && t.Work.Length > 0)
        {
            string form = WorkStructure.FormOf(t.Genre, t.Work);
            d["form"] = form;
            d["sectionNoun"] = WorkStructure.SectionNoun(form);
            d["itemNoun"] = WorkStructure.ItemNoun(form);
        }
        S("opus", t.Opus);
        S("orchestra", t.Orchestra);
        S("soloists", t.Soloists);
        S("franchise", t.Franchise);
        S("soundtrackType", t.SoundtrackType);
        S("soundtrackFor", t.SoundtrackFor);
        // marked "Not part of a franchise": the phone leaves it out of Franchises, as the library does
        if (t.Category == "soundtracks" && library.TitleInfoOf(t.Album)?.NoFranchise == true) d["standalone"] = true;
        if (!string.IsNullOrEmpty(t.CoverUrl) && t.CoverUrl != t.Url) d["cover"] = t.CoverUrl;
        return d;
    }

    /// <summary>A line's romanization (the app's romanizer), for the phone.</summary>
    private static Func<string, string?>? PhoneRomanize;

    private static Dictionary<string, object?> PhoneLyrics(string url, LyricsDoc? doc, string source) => new()
    {
        ["url"] = url,
        ["found"] = doc != null && doc.Lines.Count > 0,
        ["synced"] = doc?.IsSynced ?? false,
        ["source"] = doc == null ? null : source,
        ["lines"] = doc?.Lines.Select(l => new Dictionary<string, object?>
        {
            ["t"] = l.TimeMs >= 0 ? (long)l.TimeMs : -1,
            ["text"] = l.Text,
            // the line in Latin letters, when written in another script and its romanization is known
            ["roman"] = Romanizer.NeedsRomanization(l.Text) ? PhoneRomanize?.Invoke(l.Text) : null,
            ["words"] = l.Words?.Select(w => new { t = (long)w.TimeMs, text = w.Text }).ToList(),
        }).ToList() ?? new List<Dictionary<string, object?>>(),
    };

    /// <summary>"urls" as a JSON array (or one "url"): the songs a request is about.</summary>
    private static List<string> UrlList(Dictionary<string, string> p)
    {
        if (p.TryGetValue("urls", out string? raw) && raw.TrimStart().StartsWith('['))
        {
            try { return (JsonSerializer.Deserialize<List<string>>(raw) ?? new()).Where(u => !string.IsNullOrWhiteSpace(u)).ToList(); }
            catch { return new(); }
        }
        if (p.TryGetValue("url", out string? one) && one.Trim().Length > 0) return new List<string> { one.Trim() };
        return new();
    }

    /// <summary>A small JPEG of a picture, kept in PhoneArt (made again when the file changes).</summary>
    private static byte[]? PhoneArt(string file, int size, Func<byte[]?> read)
    {
        try
        {
            string dir = Path.Combine(AppConfig.DataDir, "PhoneArt");
            long stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks : 0;
            string name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(file.ToLowerInvariant() + "|" + size + "|" + stamp)))[..24] + ".jpg";
            string cached = Path.Combine(dir, name);
            if (File.Exists(cached)) return File.ReadAllBytes(cached);
            byte[]? original = read();
            if (original == null) return null;
            byte[]? small = SafeDecoder.ToSmallJpeg(original, size);
            if (small == null) return null;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(cached, small);
            return small;
        }
        catch
        {
            return null;
        }
    }

    // ================================================================ downloads

    /// <summary>What the phone may read, made again (on the UI thread) when the library changed.</summary>
    private async Task<PhoneFiles> PhoneAllowed()
    {
        PhoneFiles? now = phoneFiles;
        if (now != null && now.Rev == phoneRev) return now;
        return await Dispatcher.InvokeAsync(() =>
        {
            if (phoneFiles != null && phoneFiles.Rev == phoneRev) return phoneFiles;
            HashSet<string> urls = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> dirs = new(StringComparer.OrdinalIgnoreCase);
            foreach (LibTrack t in library.AllTracks)
            {
                if (t.Url.Length == 0) continue;
                urls.Add(t.Url);
                if (Path.GetDirectoryName(t.Url) is string dir) dirs.Add(dir);
            }
            List<string> roots = config.MusicFolders.Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.TrimEnd('\\', '/')).OrderByDescending(f => f.Length).ToList();
            // the folders that say a category (a music folder's own, or where a category's music is organized), deepest first
            List<(string Folder, string Category)> categoryFolders = new();
            foreach (string root in roots) categoryFolders.Add((root, "modern"));
            foreach ((string folder, string cat) in config.FolderCategories ?? new())
                if (!string.IsNullOrWhiteSpace(folder)) categoryFolders.Add((folder.TrimEnd('\\', '/'), cat.ToLowerInvariant()));
            foreach ((string cat, string folder) in config.CategoryRoots ?? new())
                if (!string.IsNullOrWhiteSpace(folder)) categoryFolders.Add((folder.Trim().TrimEnd('\\', '/'), cat.ToLowerInvariant()));
            foreach ((string cat, string folder) in config.CategoryInbox ?? new())
                if (!string.IsNullOrWhiteSpace(folder)) categoryFolders.Add((folder.Trim().TrimEnd('\\', '/'), cat.ToLowerInvariant()));
            categoryFolders = categoryFolders
                .Where(f => f.Category is "modern" or "classical" or "soundtracks")
                .GroupBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).Select(g => g.Last())
                .OrderByDescending(f => f.Folder.Length).ToList();
            phoneFiles = new PhoneFiles(phoneRev, urls, dirs, roots, categoryFolders);
            return phoneFiles;
        });
    }

    /// <summary>A library song, or a lyrics file or picture in a song's folder or the folder above it (the artist's).</summary>
    private static bool PhoneMayRead(string path, PhoneFiles files)
    {
        if (files.Urls.Contains(path)) return true;
        if (!PhoneSidecarExt.Contains(Path.GetExtension(path))) return false;
        string? dir = Path.GetDirectoryName(path);
        if (dir == null) return false;
        if (files.Dirs.Contains(dir)) return true;
        // the folder above a song's folder, but not a music folder itself
        return files.Dirs.Any(d => string.Equals(Path.GetDirectoryName(d), dir, StringComparison.OrdinalIgnoreCase))
               && !files.Roots.Any(r => string.Equals(r, dir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The files to download for these songs, each with the path it gets on the phone: the music folder's name, then the same
    /// folders as here ("Music/Artist/Album/01 Song.flac"). With extras: the song's own .lrc or .txt, and the pictures and
    /// details (.json, .nfo, .cue) in its folder and in the folder above it.
    /// </summary>
    private static Dictionary<string, object?> PhoneManifest(List<string> urls, bool extras, PhoneFiles files)
    {
        List<Dictionary<string, object?>> list = new();
        HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        void Add(string path, string kind)
        {
            if (!added.Add(path)) return;
            FileInfo info;
            try
            {
                info = new FileInfo(path);
                if (!info.Exists) return;
            }
            catch { return; }
            total += info.Length;
            (string Folder, string Category) place = files.CategoryFolders.FirstOrDefault(f =>
                path.StartsWith(f.Folder + "\\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(f.Folder + "/", StringComparison.OrdinalIgnoreCase));
            list.Add(new Dictionary<string, object?>
            {
                ["path"] = path,
                ["rel"] = RelativeForPhone(path, files.Roots),
                ["size"] = info.Length,
                ["mtime"] = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                ["kind"] = kind,
                // the folder that says the category, as the start of "rel" ("Música/Clássica"): the phone can name it its own way
                ["base"] = place.Folder == null ? null : RelativeForPhone(place.Folder + "\\x", files.Roots)[..^2],
                ["category"] = place.Category,
            });
        }

        foreach (string url in urls)
        {
            if (!files.Urls.Contains(url)) continue;
            Add(url, "track");
            if (!extras) continue;
            string stem = Path.Combine(Path.GetDirectoryName(url) ?? "", Path.GetFileNameWithoutExtension(url));
            Add(stem + ".lrc", "lyrics");
            Add(stem + ".txt", "lyrics");
            if (Path.GetDirectoryName(url) is string dir) folders.Add(dir);
        }

        if (extras)
            foreach (string dir in folders.ToList())
            {
                AddExtras(dir);
                string? parent = Path.GetDirectoryName(dir);
                if (parent != null && !files.Roots.Any(r => string.Equals(r, parent.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    && folders.Add(parent + "\u0001"))   // once per parent
                    AddExtras(parent, picturesOnly: true);
            }

        void AddExtras(string dir, bool picturesOnly = false)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is ".lrc" or ".txt") continue;   // only the songs' own (above)
                    bool picture = ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif";
                    if (picture) Add(file, "picture");
                    else if (!picturesOnly && PhoneSidecarExt.Contains(ext)) Add(file, "info");
                }
            }
            catch { /* no access */ }
        }

        return new Dictionary<string, object?> { ["count"] = list.Count, ["totalBytes"] = total, ["files"] = list };
    }

    /// <summary>"D:\Music\Artist\Album\01.flac" with the music folder D:\Music → "Music/Artist/Album/01.flac".</summary>
    private static string RelativeForPhone(string path, List<string> roots)
    {
        foreach (string root in roots)
            if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                return RootName(root) + "/" + path[(root.Length + 1)..].Replace('\\', '/');
        // not in a music folder (MusicBee's files): the folders from the drive's root
        string full = path.Replace('\\', '/');
        if (full.Length > 2 && full[1] == ':') return char.ToUpperInvariant(full[0]) + full[2..];
        return full.TrimStart('/');
    }

    /// <summary>A music folder's name on the phone: its own name ("Music"), or the drive's letter ("D") for a whole drive.</summary>
    private static string RootName(string root)
    {
        string trimmed = root.TrimEnd('\\', '/');
        string name = Path.GetFileName(trimmed);
        if (name.Length > 0) return name;
        return trimmed.Length > 0 ? trimmed[0].ToString().ToUpperInvariant() : "Music";
    }

    private static string ContentTypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp3" => "audio/mpeg",
        ".flac" => "audio/flac",
        ".ogg" or ".oga" => "audio/ogg",
        ".opus" => "audio/opus",
        ".m4a" or ".m4b" or ".aac" or ".alac" => "audio/mp4",
        ".wav" => "audio/wav",
        ".wma" => "audio/x-ms-wma",
        ".ape" => "audio/x-ape",
        ".wv" => "audio/x-wavpack",
        ".dsf" or ".dff" => "audio/x-dsd",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".json" => "application/json",
        ".lrc" or ".txt" or ".nfo" or ".cue" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    };
}
