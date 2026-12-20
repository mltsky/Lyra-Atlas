using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>
/// A server plugin (the media server) as the app sees it: its program, started with the app while it's on; how it is
/// (its addresses, who may connect, how many streams play now and from which app); what it asks the app (Lyra's
/// playlists, to mark a song as a favorite or rate it), answered by the app.
/// </summary>
public sealed class MediaServerLink : IDisposable
{
    public PluginInfo Plugin { get; }
    private readonly ServicePlugin program;
    private readonly DispatcherTimer changedLater;

    /// <summary>off | starting | online | failed.</summary>
    public string State { get; private set; } = "off";
    public string StatusMessage { get; private set; } = "";
    public int Port { get; private set; }
    public bool Anywhere { get; private set; }
    public List<string> Addresses { get; private set; } = new();
    public int Streams { get; private set; }
    public string LastClient { get; private set; } = "";
    public int Songs { get; private set; }
    public int Albums { get; private set; }

    public event Action? Changed;

    /// <summary>It asks something: the message (with "id" and "what"); answer with <see cref="Answer"/>.</summary>
    public event Action<JsonElement>? Asked;

    public MediaServerLink(PluginInfo plugin, Dispatcher dispatcher)
    {
        Plugin = plugin;
        program = new ServicePlugin(plugin, dispatcher);
        program.Message += OnMessage;
        program.Exited += code =>
        {
            if (State != "off")
            {
                State = "failed";
                if (StatusMessage.Length == 0) StatusMessage = "the server's program ended (" + code + ")";
                // (it crashed: started again by itself, a few seconds later — three times in ten minutes at most)
                restarts.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(10));
                if (code != 0 && lastStart != null && restarts.Count < 3)
                {
                    restarts.Add(DateTime.UtcNow);
                    var again = lastStart.Value;
                    DispatcherTimer wait = new(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
                    wait.Tick += (_, _) =>
                    {
                        wait.Stop();
                        if (State == "failed" && !program.Running)
                        {
                            CrashLog.Mark("plugin media-server: started again after it ended");
                            Start(again.App, again.Vlc, again.Music, again.Atlas);
                        }
                    };
                    wait.Start();
                }
            }
            Streams = 0;
            Raise();
        };
        changedLater = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        changedLater.Tick += (_, _) =>
        {
            changedLater.Stop();
            Changed?.Invoke();
        };
    }

    public bool Running => program.Running;
    public bool Online => State == "online";

    /// <summary>Its own folder for what it keeps (converted songs, pictures, the files' details).</summary>
    public string DataDir => Path.Combine(AppConfig.DataDir, "plugin-data", Plugin.Manifest.Id);

    /// <summary>Where the videos converted for phones are kept (the server's own cache).</summary>
    public string ConvertedDir => Path.Combine(DataDir, "cache", "transcoded");

    /// <summary>How much space they take, in bytes.</summary>
    public long ConvertedSize()
    {
        try
        {
            return Directory.Exists(ConvertedDir)
                ? new DirectoryInfo(ConvertedDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Deletes them (the ones in use are kept: the server has them open). How many went.</summary>
    public int DeleteConverted()
    {
        int gone = 0;
        try
        {
            if (!Directory.Exists(ConvertedDir)) return 0;
            foreach (FileInfo f in new DirectoryInfo(ConvertedDir).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { f.Delete(); gone++; }
                catch { /* in use: it stays */ }
            }
        }
        catch
        {
            // (nothing to delete)
        }
        return gone;
    }

    private void Raise()
    {
        if (!changedLater.IsEnabled) changedLater.Start();
    }

    private (string App, string Vlc, string Music, string Atlas)? lastStart;
    private readonly List<DateTime> restarts = new();

    public void Start(string appVersion, string vlcDir, string musicVideoLibrary, string atlasLibrary)
    {
        lastStart = (appVersion, vlcDir, musicVideoLibrary, atlasLibrary);
        if (program.Running) program.Stop();
        try
        {
            Directory.CreateDirectory(DataDir);
            State = "starting";
            StatusMessage = "";
            program.Start();
            program.Send(new
            {
                cmd = "start",
                protocol = PluginService.ServiceProtocol,
                app = "Lyra " + appVersion,
                settings = PluginSettings.All(Plugin),
                data_dir = DataDir,
                vlc_dir = vlcDir,
                music_video_library = musicVideoLibrary,
                atlas_library = atlasLibrary,
            });
        }
        catch (Exception ex)
        {
            State = "failed";
            StatusMessage = ex.Message;
            CrashLog.Mark($"plugin {Plugin.Manifest.Id}: can't start: {ex.Message}");
        }
        Raise();
    }

    public void Stop()
    {
        program.Stop();
        State = "off";
        Streams = 0;
        Raise();
    }

    /// <summary>The library to serve (a file the app wrote).</summary>
    public void SendLibrary(string file) => program.Send(new { cmd = "library", file });

    public void Answer(string id, object data) => program.Send(new { cmd = "answer", id, data });

    private void OnMessage(JsonElement m)
    {
        switch (m.TryGetProperty("type", out JsonElement t) ? t.GetString() : "")
        {
            case "status":
                State = Str(m, "state") is { Length: > 0 } s ? s : State;
                StatusMessage = Str(m, "message");
                if (m.TryGetProperty("port", out JsonElement port) && port.TryGetInt32(out int p)) Port = p;
                Anywhere = m.TryGetProperty("anywhere", out JsonElement any) && any.ValueKind == JsonValueKind.True;
                if (m.TryGetProperty("addresses", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                    Addresses = list.EnumerateArray().Select(a => a.GetString() ?? "").Where(a => a.Length > 0).ToList();
                CrashLog.Mark($"plugin {Plugin.Manifest.Id}: {State}" + (StatusMessage.Length > 0 ? " (" + StatusMessage + ")" : "") + (Port > 0 ? $", port {Port}" : ""));
                break;
            case "activity":
                Streams = m.TryGetProperty("streams", out JsonElement n) && n.TryGetInt32(out int streams) ? streams : 0;
                if (Str(m, "client") is { Length: > 0 } client) LastClient = client;
                break;
            case "library":
                Songs = m.TryGetProperty("songs", out JsonElement songs) && songs.TryGetInt32(out int sc) ? sc : 0;
                Albums = m.TryGetProperty("albums", out JsonElement albums) && albums.TryGetInt32(out int ac) ? ac : 0;
                break;
            case "ask":
                Asked?.Invoke(m);
                break;
        }
        Raise();
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public void Dispose()
    {
        changedLater.Stop();
        program.Dispose();
    }
}
