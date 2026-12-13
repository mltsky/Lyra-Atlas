using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace LyraServer;

/// <summary>The plugin's settings, as Lyra sends them at start.</summary>
public sealed class Settings
{
    public string User = "", Password = "", Name = "Lyra";
    public int Port = 4040;
    public bool Anywhere;                 // false: the home network and Tailscale only
    public string TranscodeFormat = "opus";
    public int TranscodeCacheMb = 2048;
    public bool MusicVideos = true, Atlas = true;
    public bool Upnp;                     // the music as a UPnP / DLNA server too (home network)
    public int CoverMax;                  // the largest album picture sent (0: the original file, as it is)
    public string DataDir = "", VlcDir = "", AppVersion = "";
    public string MusicVideoLibrary = "", AtlasLibrary = "";

    public static Settings From(JsonElement c)
    {
        Dictionary<string, string> s = Json.Map(c, "settings");
        string Get(string id, string fallback = "") => s.TryGetValue(id, out string? v) && v.Length > 0 ? v : fallback;
        return new Settings
        {
            User = Get("username").Trim(),
            Password = Get("password"),
            Name = Get("server_name", "Lyra"),
            Port = Math.Clamp(int.TryParse(Get("port"), out int p) ? p : 4040, 1024, 65535),
            Anywhere = Get("reach") == "anywhere",
            TranscodeFormat = Get("transcode_format", "opus") == "mp3" ? "mp3" : "opus",
            TranscodeCacheMb = Math.Clamp(int.TryParse(Get("transcode_cache_mb"), out int mb) ? mb : 2048, 100, 100_000),
            MusicVideos = Get("music_videos", "true") == "true",
            Atlas = Get("atlas", "true") == "true",
            Upnp = Get("upnp", "false") == "true",
            CoverMax = int.TryParse(Get("cover_size", "original"), out int cover) ? Math.Clamp(cover, 300, 6000) : 0,
            DataDir = Json.Str(c, "data_dir"),
            VlcDir = Json.Str(c, "vlc_dir"),
            AppVersion = Json.Str(c, "app"),
            MusicVideoLibrary = Json.Str(c, "music_video_library"),
            AtlasLibrary = Json.Str(c, "atlas_library"),
        };
    }
}

/// <summary>
/// The server: its web host (Kestrel) on the port chosen, who may use it (the home network and Tailscale, or anyone with
/// the password), the library Lyra sends, and Lyra's answers to what it asks (playlists, marks).
/// </summary>
public sealed class Server
{
    private WebApplication? web;
    public Settings Settings { get; private set; } = new();
    public MusicIndex Music { get; } = new();
    public VideoIndex Videos { get; } = new();
    public MediaFiles Media { get; }
    private Dlna? dlna;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> asks = new();
    private int askId;
    private int streams;
    private string lastClient = "";

    public Server() => Media = new MediaFiles(this);

    public async Task HandleAsync(string cmd, JsonElement c)
    {
        switch (cmd)
        {
            case "start":
                Settings = Settings.From(c);
                Media.Configure();
                Videos.Configure(Settings);
                await StartWebAsync();
                break;
            case "library":
            {
                string file = Json.Str(c, "file");
                _ = Task.Run(() =>
                {
                    try
                    {
                        Music.Load(file);
                        Out.Send(new { type = "library", songs = Music.SongCount, albums = Music.AlbumCount, artists = Music.ArtistCount });
                        dlna?.LibraryChanged();
                        Music.ReadDetailsInBackground(Path.Combine(Settings.DataDir, "details.json"));
                    }
                    catch (Exception ex)
                    {
                        Log.Write("library: " + ex);
                    }
                });
                break;
            }
            case "answer":
            {
                if (asks.TryRemove(Json.Str(c, "id"), out TaskCompletionSource<JsonElement>? wait))
                    wait.TrySetResult(c.TryGetProperty("data", out JsonElement data) ? data.Clone() : default);
                break;
            }
        }
    }

    /// <summary>Asks Lyra something (its playlists, to mark a song...); null when it doesn't answer in time.</summary>
    public async Task<JsonElement?> AskAsync(string what, Dictionary<string, object?> fields, int seconds = 20)
    {
        string id = "q" + Interlocked.Increment(ref askId);
        TaskCompletionSource<JsonElement> wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        asks[id] = wait;
        fields["type"] = "ask";
        fields["id"] = id;
        fields["what"] = what;
        Out.Send(fields);
        Task done = await Task.WhenAny(wait.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        asks.TryRemove(id, out _);
        return done == wait.Task ? wait.Task.Result : null;
    }

    private async Task StartWebAsync()
    {
        if (web != null) await StopAsync();
        if (Settings.User.Length == 0 || Settings.Password.Length == 0)
        {
            Out.Send(new { type = "status", state = "failed", message = "no user name or password" });
            return;
        }
        try
        {
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();   // (nothing on the standard output but the messages to Lyra)
            builder.WebHost.ConfigureKestrel(k =>
            {
                k.ListenAnyIP(Settings.Port);
                k.Limits.MaxRequestBodySize = 4 * 1024 * 1024;
                k.AddServerHeader = false;
            });
            WebApplication app = builder.Build();
            Subsonic subsonic = new(this);
            LyraApi lyra = new(this);
            app.Use(async (context, next) =>
            {
                if (!Allowed(context.Connection.RemoteIpAddress))
                {
                    context.Response.StatusCode = 403;
                    await context.Response.WriteAsync("Lyra's media server answers the home network only (Settings › Who can connect).");
                    return;
                }
                await next(context);
            });
            app.Map("/rest/{method}", (RequestDelegate)subsonic.HandleAsync);
            app.Map("/lyra/v1/{**path}", (RequestDelegate)lyra.HandleAsync);
            if (Settings.Upnp)
            {
                dlna = new Dlna(this);
                app.Map("/dlna/{**path}", (RequestDelegate)dlna.HandleAsync);
            }
            app.MapGet("/", (HttpContext context) => context.Response.WriteAsync($"{Settings.Name}: Lyra's media server. Use a Subsonic app, with this address."));
            await app.StartAsync();
            web = app;
            dlna?.Start();
            Out.Send(new { type = "status", state = "online", port = Settings.Port, addresses = Addresses(), anywhere = Settings.Anywhere });
            Log.Write($"listening on port {Settings.Port} ({(Settings.Anywhere ? "anyone with the password" : "home network and Tailscale")})");
        }
        catch (Exception ex)
        {
            string why = ex is IOException || ex.InnerException is SocketException ? $"port {Settings.Port} is in use" : ex.Message;
            Out.Send(new { type = "status", state = "failed", message = why });
            Log.Write("web: " + ex);
        }
    }

    public async Task StopAsync()
    {
        dlna?.Stop();
        dlna = null;
        if (web == null) return;
        try
        {
            await web.StopAsync(TimeSpan.FromSeconds(2));
            await web.DisposeAsync();
        }
        catch { /* stopped */ }
        web = null;
    }

    /// <summary>This computer's addresses on its networks (the home network's, and Tailscale's 100.x one).</summary>
    public static List<string> Addresses()
    {
        List<string> list = new();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork) list.Add(a.Address.ToString());
            }
        }
        catch { /* none */ }
        return list.Distinct().OrderBy(a => a.StartsWith("100.") ? 1 : 0).ToList();
    }

    /// <summary>Who may connect: anyone (with the password), or only this computer, the home network and Tailscale.</summary>
    private bool Allowed(IPAddress? ip) => Settings.Anywhere || ip == null || LocalNetwork(ip);

    /// <summary>This computer, the home network or Tailscale (UPnP, which has no password, answers only these).</summary>
    public bool LocalNetwork(IPAddress? ip)
    {
        if (ip == null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] b6 = ip.GetAddressBytes();
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b6[0] & 0xFE) == 0xFC      // fc00::/7 (unique local, Tailscale's fd7a:...)
                || (b6[0] == 0xFD && b6[1] == 0x7A);
        }
        byte[] b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);   // 100.64.0.0/10: Tailscale
    }

    /// <summary>A stream started or ended (Lyra shows how many play now, and from which app).</summary>
    public void StreamChanged(int delta, string client)
    {
        int now = Interlocked.Add(ref streams, delta);
        if (client.Length > 0) lastClient = client;
        Out.Send(new { type = "activity", streams = Math.Max(0, now), client = lastClient });
    }
}
