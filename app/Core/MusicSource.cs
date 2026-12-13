using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>A file in a search result.</summary>
public sealed class SourceFile
{
    public string Name { get; init; } = "";        // the full name on the other side (its folders included)
    public long Size { get; init; }
    public int BitRate { get; init; }              // kbps (0: not told)
    public int BitDepth { get; init; }
    public int SampleRate { get; init; }
    public int Seconds { get; init; }

    public string FileName => MusicSource.LastPart(Name);
    public string Extension => Path.GetExtension(FileName).TrimStart('.').ToLowerInvariant();
    public bool IsAudio => MusicSource.AudioExtensions.Contains(Extension);

    /// <summary>Downloaded with the album: its songs, covers and booklets, cue sheets and rip logs.</summary>
    public bool Wanted => IsAudio || Extension is "jpg" or "jpeg" or "png" or "webp" or "gif" or "pdf" or "cue" or "log" or "txt" or "nfo" or "m3u" or "m3u8";
}

/// <summary>A folder (an album, usually) that someone has, as a search found it.</summary>
public sealed class SourceFolder
{
    public string User { get; init; } = "";
    public string Folder { get; init; } = "";      // the folder's full name on their side
    public List<SourceFile> Files { get; } = new();
    public bool FreeSlot { get; set; }
    public int Speed { get; set; }                 // their upload speed (bytes a second)
    public int Queue { get; set; }                 // how many wait before you
    public int Order { get; set; }                 // (in the order they came)

    public string Key => User + "\u001f" + Folder;
    public string Name => MusicSource.LastPart(Folder);

    /// <summary>The folder above it (the artist, often).</summary>
    public string Parent
    {
        get
        {
            string trimmed = Folder.TrimEnd('\\', '/');
            int cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            return cut > 0 ? MusicSource.LastPart(trimmed[..cut]) : "";
        }
    }

    public IEnumerable<SourceFile> Audio => Files.Where(f => f.IsAudio);
    public int AudioCount => Audio.Count();
    public long Size => Files.Where(f => f.Wanted).Sum(f => f.Size);
    public bool Lossless => Audio.Any() && Audio.All(f => MusicSource.LosslessExtensions.Contains(f.Extension));

    /// <summary>"FLAC 24/96", "MP3 320", "FLAC + MP3"...</summary>
    public string Quality
    {
        get
        {
            List<SourceFile> audio = Audio.ToList();
            if (audio.Count == 0) return "";
            List<string> kinds = audio.GroupBy(f => f.Extension).OrderByDescending(g => g.Count()).Select(g => g.Key.ToUpperInvariant()).ToList();
            if (kinds.Count > 1) return string.Join(" + ", kinds.Take(2));
            string kind = kinds[0];
            if (MusicSource.LosslessExtensions.Contains(kind.ToLowerInvariant()))
            {
                SourceFile? best = audio.FirstOrDefault(f => f.BitDepth > 0 && f.SampleRate > 0);
                return best == null ? kind : $"{kind} {best.BitDepth}/{MusicSource.Khz(best.SampleRate)}";
            }
            List<int> rates = audio.Where(f => f.BitRate > 0).Select(f => f.BitRate).ToList();
            if (rates.Count == 0) return kind;
            int common = rates.GroupBy(r => r).OrderByDescending(g => g.Count()).First().Key;
            bool same = rates.All(r => r == common);
            return same ? $"{kind} {common}" : $"{kind} ~{(int)rates.Average()}";
        }
    }

    /// <summary>Best first: a free slot, a short queue, then speed.</summary>
    public double Rank => (FreeSlot ? 1_000_000_000d : 0) - Math.Min(Queue, 9999) * 100_000d + Math.Min(Speed, 99_999_999) / 1000d;
}

/// <summary>An album being downloaded (or done, failed...).</summary>
public sealed class SourceDownload
{
    public string Id { get; init; } = "";
    public SourceFolder Folder { get; init; } = new();
    public string LocalFolder { get; init; } = "";
    public string State { get; set; } = "queued";  // queued | waiting (in their queue) | downloading | done | failed | cancelled | moved
    public int Files { get; set; }
    public int FilesDone { get; set; }
    public long Bytes { get; set; }
    public long Total { get; set; }
    public double Speed { get; set; }               // bytes a second
    public int Place { get; set; }                  // their queue's place (waiting)
    public string Message { get; set; } = "";
    public string CurrentFile { get; set; } = "";
    public string MovedTo { get; set; } = "";

    public bool Active => State is "queued" or "waiting" or "downloading";
    public double Fraction => Total > 0 ? Math.Clamp((double)Bytes / Total, 0, 1) : 0;
}

/// <summary>
/// A music source plugin (Soulseek...) as the app sees it: its program's state, the search going on and its results,
/// the downloads, and what it shares. Both the desktop window and TV mode's menus show this.
/// </summary>
public sealed class MusicSource : IDisposable
{
    public static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "flac", "mp3", "m4a", "aac", "ogg", "oga", "opus", "wav", "aif", "aiff", "ape", "wv", "alac", "wma", "dsf", "dff", "mpc", "tta",
    };

    public static readonly HashSet<string> LosslessExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "flac", "wav", "aif", "aiff", "ape", "wv", "alac", "dsf", "dff", "tta",
    };

    public static string LastPart(string path)
    {
        string trimmed = path.TrimEnd('\\', '/');
        int cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0") + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0") + " MB",
        >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0") + " KB",
        _ => bytes + " B",
    };

    public static string Khz(int hz) => hz % 1000 == 0 ? (hz / 1000).ToString() : (hz / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    public PluginInfo Plugin { get; }
    private readonly ServicePlugin program;
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer changedLater;
    private int nextId;
    private string? pendingSearch;

    /// <summary>off | starting | connecting | online | failed.</summary>
    public string State { get; private set; } = "off";
    public string StatusMessage { get; private set; } = "";
    public string UserName { get; private set; } = "";

    public string Query { get; private set; } = "";
    public string? SearchId { get; private set; }
    public bool Searching { get; private set; }
    private readonly Dictionary<string, SourceFolder> results = new();
    public IReadOnlyCollection<SourceFolder> Results => results.Values;
    public List<SourceDownload> Downloads { get; } = new();

    public int SharedFiles { get; private set; }
    public int SharedFolders { get; private set; }
    public int Uploading { get; private set; }
    public int UploadsDone { get; private set; }

    /// <summary>The last time it was used (a window open, a search, a download...): an unused program is stopped.</summary>
    public DateTime LastUsed { get; private set; } = DateTime.UtcNow;

    /// <summary>Something changed (several changes close together: once).</summary>
    public event Action? Changed;

    /// <summary>A message for the person (a toast).</summary>
    public event Action<string>? Notice;

    /// <summary>An album finished downloading (its folder is complete).</summary>
    public event Action<SourceDownload>? Finished;

    /// <summary>The program asks for the list of what to share (it's connected and sharing is on).</summary>
    public event Action? ShareWanted;

    public MusicSource(PluginInfo plugin, Dispatcher dispatcher)
    {
        Plugin = plugin;
        this.dispatcher = dispatcher;
        program = new ServicePlugin(plugin, dispatcher);
        program.Message += OnMessage;
        program.Exited += OnExited;
        changedLater = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        changedLater.Tick += (_, _) =>
        {
            changedLater.Stop();
            Changed?.Invoke();
        };
    }

    public bool Running => program.Running;
    public bool Online => State == "online";
    public bool Busy => Downloads.Any(d => d.Active) || Uploading > 0;

    /// <summary>Where downloads are put while they come (then moved to the new-music folder).</summary>
    public string DownloadRoot => Path.Combine(AppConfig.DataDir, "downloads", Plugin.Manifest.Id);

    public void Touch() => LastUsed = DateTime.UtcNow;

    private void Raise()
    {
        if (!changedLater.IsEnabled) changedLater.Start();
    }

    /// <summary>Starts the program and signs in (with the plugin's settings).</summary>
    public void Start(string appVersion)
    {
        Touch();
        if (program.Running) return;
        try
        {
            State = "starting";
            StatusMessage = "";
            Raise();
            program.Start();
            Directory.CreateDirectory(DownloadRoot);
            program.Send(new
            {
                cmd = "start",
                protocol = PluginService.ServiceProtocol,
                app = "Lyra " + appVersion,
                settings = PluginSettings.All(Plugin),
                download_dir = DownloadRoot,
            });
            State = "connecting";
        }
        catch (Exception ex)
        {
            State = "failed";
            StatusMessage = ex.Message;
            CrashLog.Mark($"plugin {Plugin.Manifest.Id}: can't start: {ex.Message}");
        }
        Raise();
    }

    /// <summary>Ends the program (downloads under way stop: they start again from where they were next time).</summary>
    public void Stop()
    {
        program.Stop();
        State = "off";
        Searching = false;
        Raise();
    }

    /// <summary>The settings changed (a new password...): signs in again.</summary>
    public void Restart(string appVersion)
    {
        if (program.Running) program.Stop();
        Start(appVersion);
    }

    public void Search(string query)
    {
        Touch();
        query = query.Trim();
        if (query.Length == 0) return;
        Query = query;
        results.Clear();
        SearchId = "s" + Interlocked.Increment(ref nextId);
        Searching = true;
        if (Online) program.Send(new { cmd = "search", id = SearchId, query });
        else pendingSearch = query;
        Raise();
    }

    public void StopSearch()
    {
        if (SearchId != null) program.Send(new { cmd = "search_stop", id = SearchId });
        Searching = false;
        Raise();
    }

    /// <summary>Downloads an album: its songs, covers, booklets and logs (not other files).</summary>
    public SourceDownload Download(SourceFolder folder)
    {
        Touch();
        SourceDownload? already = Downloads.FirstOrDefault(d => d.Folder.Key == folder.Key && (d.Active || d.State is "done" or "moved"));
        if (already != null) return already;
        string id = "d" + Interlocked.Increment(ref nextId) + "-" + DateTime.UtcNow.ToString("HHmmss");
        string safe = string.Concat(folder.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (safe.Length == 0) safe = "album";
        List<SourceFile> files = folder.Files.Where(f => f.Wanted).ToList();
        SourceDownload download = new()
        {
            Id = id, Folder = folder, LocalFolder = Path.Combine(DownloadRoot, id, safe),
            Files = files.Count, Total = files.Sum(f => f.Size),
        };
        Downloads.Insert(0, download);
        if (!program.Running) Start(AppVersion);
        program.Send(new
        {
            cmd = "download", id, user = folder.User, folder = folder.Folder, dest = download.LocalFolder,
            files = files.Select(f => new { name = f.Name, size = f.Size }).ToList(),
        });
        Raise();
        return download;
    }

    /// <summary>The app's version (for the program's start message).</summary>
    public static string AppVersion { get; set; } = "";

    public void Cancel(SourceDownload download)
    {
        Touch();
        if (download.Active) program.Send(new { cmd = "download_cancel", id = download.Id });
        download.State = "cancelled";
        Raise();
    }

    /// <summary>Tries a failed (or cancelled) download again: the files already there are kept.</summary>
    public void Retry(SourceDownload download)
    {
        Downloads.Remove(download);
        SourceDownload again = Download(download.Folder);
        Raise();
        _ = again;
    }

    public void Forget(SourceDownload download)
    {
        if (download.Active) return;
        Downloads.Remove(download);
        Raise();
    }

    /// <summary>The library's files to share (an empty list: nothing shared).</summary>
    public void Share(IReadOnlyCollection<string> files)
    {
        program.Send(new { cmd = "share", files });
    }

    // ---------------------------------------------------------------- what the program says

    private void OnMessage(JsonElement m)
    {
        string type = Str(m, "type");
        switch (type)
        {
            case "status":
            {
                string was = State;
                State = Str(m, "state") is { Length: > 0 } s ? s : State;
                StatusMessage = Str(m, "message");
                if (Str(m, "user") is { Length: > 0 } user) UserName = user;
                if (State == "online" && was != "online")
                {
                    if (PluginSettings.GetBool(Plugin, "share") && Plugin.CanShare) ShareWanted?.Invoke();
                    if (pendingSearch != null && SearchId != null)
                    {
                        program.Send(new { cmd = "search", id = SearchId, query = pendingSearch });
                        pendingSearch = null;
                    }
                }
                if (State == "failed") Searching = false;
                break;
            }
            case "result":
            {
                if (Str(m, "id") != SearchId) break;
                SourceFolder folder = new()
                {
                    User = Str(m, "user"), Folder = Str(m, "folder"),
                    FreeSlot = Bool(m, "free"), Speed = Int(m, "speed"), Queue = Int(m, "queue"), Order = results.Count,
                };
                if (m.TryGetProperty("files", out JsonElement files) && files.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement f in files.EnumerateArray())
                        folder.Files.Add(new SourceFile
                        {
                            Name = Str(f, "name"), Size = Long(f, "size"), BitRate = Int(f, "bitrate"), BitDepth = Int(f, "bitdepth"),
                            SampleRate = Int(f, "samplerate"), Seconds = Int(f, "length"),
                        });
                if (folder.AudioCount == 0) break;   // (no music in it: not shown)
                results[folder.Key] = folder;
                break;
            }
            case "search_done":
                if (Str(m, "id") == SearchId) Searching = false;
                break;
            case "download":
            {
                SourceDownload? d = Downloads.FirstOrDefault(x => x.Id == Str(m, "id"));
                if (d == null || d.State is "cancelled" or "moved") break;
                string state = Str(m, "state");
                if (state.Length > 0) d.State = state;
                if (m.TryGetProperty("files_done", out _)) d.FilesDone = Int(m, "files_done");
                if (m.TryGetProperty("bytes", out _)) d.Bytes = Long(m, "bytes");
                if (m.TryGetProperty("total", out _) && Long(m, "total") > 0) d.Total = Long(m, "total");
                if (m.TryGetProperty("speed", out _)) d.Speed = Long(m, "speed");
                if (m.TryGetProperty("place", out _)) d.Place = Int(m, "place");
                d.CurrentFile = Str(m, "file");
                d.Message = Str(m, "message");
                if (state == "done") Finished?.Invoke(d);
                else if (state == "failed") Notice?.Invoke(d.Folder.Name + ": " + d.Message);
                break;
            }
            case "shared":
                SharedFiles = Int(m, "files");
                SharedFolders = Int(m, "folders");
                break;
            case "uploads":
                Uploading = Int(m, "active");
                UploadsDone = Int(m, "done");
                break;
            case "notice":
                Notice?.Invoke(Str(m, "message"));
                break;
        }
        Raise();
    }

    private void OnExited(int code)
    {
        bool unexpected = State is not ("off" or "failed");
        if (unexpected)
        {
            State = "failed";
            if (StatusMessage.Length == 0) StatusMessage = "the plugin's program ended (" + code + ")";
        }
        Searching = false;
        Uploading = 0;
        foreach (SourceDownload d in Downloads.Where(d => d.Active))
        {
            d.State = "failed";
            d.Message = "stopped";
        }
        Raise();
    }

    public void Dispose()
    {
        changedLater.Stop();
        program.Dispose();
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? (int)Math.Clamp(n, int.MinValue, int.MaxValue) : 0;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;
}
