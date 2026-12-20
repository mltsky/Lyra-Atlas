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
    public List<SourceFile> Items { get; init; } = new();   // the files asked for (kept so it can go on after the app was closed)

    public bool Active => State is "queued" or "waiting" or "downloading";
    public double Fraction => Total > 0 ? Math.Clamp((double)Bytes / Total, 0, 1) : 0;
}

/// <summary>One upload (a file somebody asked for from what is shared).</summary>
public sealed class SourceUpload
{
    public string Id { get; init; } = "";
    public string User { get; init; } = "";
    public string File { get; init; } = "";       // the name they asked for (with its folders)
    public long Size { get; init; }
    public string State { get; set; } = "queued";  // queued | sending | done | failed | cancelled
    public long Sent { get; set; }
    public double Speed { get; set; }
    public string Message { get; set; } = "";
    public DateTime When { get; set; } = DateTime.Now;

    public bool Active => State is "queued" or "sending";
    public double Fraction => Size > 0 ? Math.Clamp((double)Sent / Size, 0, 1) : 0;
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
    public List<SourceUpload> Uploads { get; } = new();          // the ones going on, then the history (newest first)
    public HashSet<string> Banned { get; } = new(StringComparer.OrdinalIgnoreCase);   // people who may not download from here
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
            LoadUploadFiles();
            program.Send(new { cmd = "bans", users = Banned.ToList() });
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
    /// <param name="only">Which files to take (their full names); null: everything worth having in the folder.</param>
    public SourceDownload Download(SourceFolder folder, IReadOnlyCollection<string>? only = null)
    {
        Touch();
        SourceDownload? already = Downloads.FirstOrDefault(d => d.Folder.Key == folder.Key && (d.Active || d.State is "done" or "moved"));
        if (already != null) return already;
        string id = "d" + Interlocked.Increment(ref nextId) + "-" + DateTime.UtcNow.ToString("HHmmss");
        string safe = string.Concat(folder.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (safe.Length == 0) safe = "album";
        List<SourceFile> files = folder.Files.Where(f => f.Wanted && (only == null || only.Contains(f.Name))).ToList();
        if (files.Count == 0) files = folder.Files.Where(f => f.Wanted).ToList();
        SourceDownload download = new()
        {
            Id = id, Folder = folder, LocalFolder = Path.Combine(DownloadRoot, id, safe),
            Files = files.Count, Total = files.Sum(f => f.Size), Items = files,
        };
        Downloads.Insert(0, download);
        SavePending();
        if (!program.Running) Start(AppVersion);
        program.Send(new
        {
            cmd = "download", id, user = folder.User, folder = folder.Folder, dest = download.LocalFolder,
            files = files.Select(f => new { name = f.Name, size = f.Size }).ToList(),
        });
        Raise();
        return download;
    }

    // ---- downloads that go on after the app was closed: what is still being downloaded is kept in a file, and asked for again
    //      when the app opens (the part of each file already there is kept: the program goes on from where it stopped)
    private string PendingFile => Path.Combine(DownloadRoot, "pending.json");

    private void SavePending()
    {
        try
        {
            var jobs = Downloads.Where(d => d.Active).Select(d => new
            {
                id = d.Id, user = d.Folder.User, folder = d.Folder.Folder, local = d.LocalFolder, total = d.Total,
                files = d.Items.Select(f => new { name = f.Name, size = f.Size }).ToList(),
            }).ToList();
            Directory.CreateDirectory(DownloadRoot);
            if (jobs.Count == 0) { if (File.Exists(PendingFile)) File.Delete(PendingFile); return; }
            File.WriteAllText(PendingFile, System.Text.Json.JsonSerializer.Serialize(jobs));
        }
        catch { /* not saved: the downloads still run now */ }
    }

    /// <summary>There are downloads left from the last time.</summary>
    public bool HasPending => File.Exists(PendingFile);

    /// <summary>Asks again for the downloads that were not finished when the app was closed.</summary>
    public void ResumePending()
    {
        try
        {
            if (!File.Exists(PendingFile)) return;
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(PendingFile));
            bool any = false;
            foreach (System.Text.Json.JsonElement job in doc.RootElement.EnumerateArray())
            {
                string id = Str(job, "id");
                if (id.Length == 0 || Downloads.Any(d => d.Id == id)) continue;
                SourceFolder folder = new() { User = Str(job, "user"), Folder = Str(job, "folder") };
                List<SourceFile> items = new();
                if (job.TryGetProperty("files", out System.Text.Json.JsonElement list) && list.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (System.Text.Json.JsonElement f in list.EnumerateArray())
                    {
                        SourceFile file = new() { Name = Str(f, "name"), Size = Long(f, "size") };
                        items.Add(file);
                        folder.Files.Add(file);
                    }
                if (items.Count == 0) continue;
                SourceDownload download = new()
                {
                    Id = id, Folder = folder, LocalFolder = Str(job, "local"), Files = items.Count, Total = items.Sum(f => f.Size), Items = items,
                };
                Downloads.Add(download);
                if (!program.Running) Start(AppVersion);
                program.Send(new
                {
                    cmd = "download", id, user = folder.User, folder = folder.Folder, dest = download.LocalFolder,
                    files = items.Select(f => new { name = f.Name, size = f.Size }).ToList(),
                });
                any = true;
            }
            if (any) Raise();
        }
        catch { /* unreadable: left alone */ }
    }

    /// <summary>The app's version (for the program's start message).</summary>
    public static string AppVersion { get; set; } = "";

    // ---- uploads: the list of what is being sent and what was, and who may not download

    private string UploadHistoryFile => Path.Combine(DownloadRoot, "uploads.json");
    private string BannedFile => Path.Combine(DownloadRoot, "banned.json");

    /// <summary>Reads the history and the banned list (once, when the program starts).</summary>
    private void LoadUploadFiles()
    {
        try
        {
            if (Uploads.Count == 0 && File.Exists(UploadHistoryFile))
                foreach (System.Text.Json.JsonElement e in System.Text.Json.JsonDocument.Parse(File.ReadAllText(UploadHistoryFile)).RootElement.EnumerateArray())
                    Uploads.Add(new SourceUpload
                    {
                        Id = Str(e, "id"), User = Str(e, "user"), File = Str(e, "file"), Size = Long(e, "size"), State = Str(e, "state"),
                        Sent = Long(e, "sent"), Message = Str(e, "message"), When = DateTime.TryParse(Str(e, "when"), out DateTime w) ? w : DateTime.Now,
                    });
            if (Banned.Count == 0 && File.Exists(BannedFile))
                foreach (System.Text.Json.JsonElement e in System.Text.Json.JsonDocument.Parse(File.ReadAllText(BannedFile)).RootElement.EnumerateArray())
                    if (e.GetString() is { Length: > 0 } name) Banned.Add(name);
        }
        catch { /* unreadable: starts empty */ }
    }

    private void SaveUploadHistory()
    {
        try
        {
            // (the finished ones only, the last 300)
            List<SourceUpload> done = Uploads.Where(u => !u.Active).Take(300).ToList();
            while (Uploads.Count(u => !u.Active) > 300) Uploads.RemoveAt(Uploads.FindLastIndex(u => !u.Active));
            Directory.CreateDirectory(DownloadRoot);
            File.WriteAllText(UploadHistoryFile, System.Text.Json.JsonSerializer.Serialize(done.Select(u => new
            {
                id = u.Id, user = u.User, file = u.File, size = u.Size, state = u.State, sent = u.Sent, message = u.Message, when = u.When.ToString("o"),
            })));
        }
        catch { /* not saved */ }
    }

    public void CancelUpload(SourceUpload upload)
    {
        Touch();
        if (upload.Active) program.Send(new { cmd = "upload_cancel", id = upload.Id });
    }

    /// <summary>The person may not download from here any more (what is being sent to them stops).</summary>
    public void Ban(string user)
    {
        if (user.Length == 0) return;
        Banned.Add(user);
        SaveBanned();
    }

    public void Unban(string user)
    {
        Banned.Remove(user);
        SaveBanned();
    }

    private void SaveBanned()
    {
        try
        {
            Directory.CreateDirectory(DownloadRoot);
            File.WriteAllText(BannedFile, System.Text.Json.JsonSerializer.Serialize(Banned.ToList()));
        }
        catch { /* not saved */ }
        if (program.Running) program.Send(new { cmd = "bans", users = Banned.ToList() });
        Raise();
    }

    /// <summary>Forgets the uploads that are over (the ones being sent stay).</summary>
    public void ClearUploadHistory()
    {
        Uploads.RemoveAll(u => !u.Active);
        SaveUploadHistory();
        try { if (File.Exists(UploadHistoryFile)) File.Delete(UploadHistoryFile); } catch { /* left */ }
        Raise();
    }

    public void Cancel(SourceDownload download)
    {
        Touch();
        if (download.Active) program.Send(new { cmd = "download_cancel", id = download.Id });
        download.State = "cancelled";
        SavePending();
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
                if (state is "done" or "failed" or "cancelled") SavePending();
                if (state == "done") Finished?.Invoke(d);
                else if (state == "failed") Notice?.Invoke(d.Folder.Name + ": " + d.Message);
                break;
            }
            case "shared":
                SharedFiles = Int(m, "files");
                SharedFolders = Int(m, "folders");
                break;
            case "upload":
            {
                SourceUpload? u = Uploads.FirstOrDefault(x => x.Id == Str(m, "id"));
                if (u == null)
                {
                    u = new SourceUpload { Id = Str(m, "id"), User = Str(m, "user"), File = Str(m, "file"), Size = Long(m, "size") };
                    Uploads.Insert(0, u);
                }
                u.State = Str(m, "state");
                u.Sent = Long(m, "sent");
                u.Speed = Long(m, "speed");
                u.Message = Str(m, "message");
                if (!u.Active) { u.When = DateTime.Now; SaveUploadHistory(); }
                break;
            }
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
        foreach (SourceUpload u in Uploads.Where(u => u.Active)) { u.State = "cancelled"; u.Message = "stopped"; }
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
