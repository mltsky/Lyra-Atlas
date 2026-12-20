using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Soulseek;
using Directory = Soulseek.Directory;
using IOFile = System.IO.File;

namespace LyraSoulseek;

/// <summary>
/// The Soulseek side: signs in (and back in, when the connection drops), searches, downloads albums file by file into
/// the folder Lyra names (each file as ".part" until it's whole; a download started again goes on from there), shares
/// the library when that setting is on and sends what others ask for.
/// </summary>
public sealed class Session
{
    /// <summary>
    /// Lyra's own minor version for the Soulseek network: Soulseek.NET's license asks every application to sign in with
    /// one of its own (not 760–769999, kept for slskd).
    /// </summary>
    private const int MinorVersion = 3190;

    private SoulseekClient? client;
    private readonly Shares shares = new();
    private Dictionary<string, string> settings = new(StringComparer.OrdinalIgnoreCase);
    private string downloadRoot = "";
    private string user = "", password = "";
    private bool sharing;
    private int uploadSlots = 3;
    private volatile bool quitting;
    private TaskCompletionSource<bool> online = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> searches = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> downloads = new();
    private readonly SemaphoreSlim albumsAtOnce = new(3);
    private int uploadsActive, uploadsDone;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> uploadTokens = new();
    private readonly HashSet<string> banned = new(StringComparer.OrdinalIgnoreCase);   // people who may not download from here
    private readonly object bannedGate = new();
    private int reconnectTry;
    private int reconnecting;   // (one wait for the next try at a time)

    public void Handle(JsonElement c)
    {
        switch (Json.Str(c, "cmd"))
        {
            case "start":
                Start(c);
                break;
            case "share":
            {
                List<string> files = Json.Strings(c, "files");
                _ = Task.Run(() => LoadShares(files));
                break;
            }
            case "search":
                _ = Task.Run(() => SearchAsync(Json.Str(c, "id"), Json.Str(c, "query")));
                break;
            case "search_stop":
                if (searches.TryRemove(Json.Str(c, "id"), out CancellationTokenSource? stopSearch)) stopSearch.Cancel();
                break;
            case "download":
                StartDownload(c);
                break;
            case "upload_cancel":
                if (uploadTokens.TryGetValue(Json.Str(c, "id"), out CancellationTokenSource? stopUpload)) stopUpload.Cancel();
                break;
            case "bans":
                // (the whole list, from Lyra: sent after starting and when it changes)
                lock (bannedGate) { banned.Clear(); foreach (string name in Json.Strings(c, "users")) banned.Add(name); }
                foreach (var pair in uploadTokens.ToList())   // (a person just banned loses what is being sent to them)
                    if (IsBanned(uploadUsers.GetValueOrDefault(pair.Key, ""))) pair.Value.Cancel();
                break;
            case "download_cancel":
                if (downloads.TryRemove(Json.Str(c, "id"), out CancellationTokenSource? stopDownload)) stopDownload.Cancel();
                break;
        }
    }

    // ---------------------------------------------------------------- signing in

    private void Start(JsonElement c)
    {
        settings = Json.Map(c, "settings");
        downloadRoot = Json.Str(c, "download_dir");
        user = Setting("username").Trim();
        password = Setting("password");
        sharing = Setting("share").Equals("true", StringComparison.OrdinalIgnoreCase);
        uploadSlots = Math.Clamp(int.TryParse(Setting("upload_slots"), out int slots) ? slots : 3, 1, 20);
        int port = Math.Clamp(int.TryParse(Setting("listen_port"), out int p) ? p : 50300, 1024, 65535);
        if (user.Length == 0 || password.Length == 0)
        {
            Status("failed", "no user name or password");
            return;
        }

        SoulseekClientOptions options = new(
            enableListener: true,
            listenPort: port,
            enableDistributedNetwork: sharing,
            acceptDistributedChildren: false,
            maximumConcurrentUploads: uploadSlots,
            maximumConcurrentDownloads: 6,
            searchResponseResolver: SearchResponseResolver,
            browseResponseResolver: BrowseResponseResolver,
            enqueueDownload: EnqueueUpload);
        client = new SoulseekClient(minorVersion: MinorVersion, options: options);
        client.Disconnected += (_, _) =>
        {
            if (quitting) return;
            online = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Status("connecting", "reconnecting");
            _ = Task.Run(ConnectLaterAsync);
        };
        client.ExcludedSearchPhrasesReceived += (_, phrases) =>
        {
            shares.Exclude(phrases);
            Log.Write($"the server asks to leave out {phrases.Count} phrases");
        };
        _ = Task.Run(ConnectAsync);
    }

    private string Setting(string id) => settings.TryGetValue(id, out string? v) ? v : "";

    private async Task ConnectAsync()
    {
        if (client == null || quitting) return;
        Status("connecting", "");
        try
        {
            await client.ConnectAsync(user, password);
            reconnectTry = 0;
            Status("online", "");
            online.TrySetResult(true);
            await ReportSharedAsync();
        }
        catch (Exception ex)
        {
            string why = ex.GetType().Name.Contains("LoginRejected", StringComparison.Ordinal)
                ? "the server refused this user name and password" : ex.Message;
            Log.Write("sign-in: " + ex.Message);
            Status("failed", why);
            // (a wrong password isn't tried again: anything else is, later and later)
            if (!ex.GetType().Name.Contains("LoginRejected", StringComparison.Ordinal)) _ = Task.Run(ConnectLaterAsync);
        }
    }

    private async Task ConnectLaterAsync()
    {
        if (Interlocked.Exchange(ref reconnecting, 1) == 1) return;
        try
        {
            int wait = Math.Min(300, 10 * (1 << Math.Min(reconnectTry, 5)));
            reconnectTry++;
            await Task.Delay(TimeSpan.FromSeconds(wait));
        }
        finally
        {
            Interlocked.Exchange(ref reconnecting, 0);
        }
        if (!quitting && client != null && !online.Task.IsCompleted) await ConnectAsync();
    }

    private async Task<bool> WaitOnlineAsync(CancellationToken cancel)
    {
        Task done = await Task.WhenAny(online.Task, Task.Delay(TimeSpan.FromMinutes(2), cancel));
        return done == online.Task && online.Task.Result;
    }

    private void Status(string state, string message) =>
        Out.Send(new { type = "status", state, message, user = state == "online" ? client?.Username ?? user : "" });

    // ---------------------------------------------------------------- searching

    private async Task SearchAsync(string id, string query)
    {
        CancellationTokenSource cancel = new();
        searches[id] = cancel;
        int count = 0;
        try
        {
            if (!await WaitOnlineAsync(cancel.Token) || client == null)
            {
                Out.Send(new { type = "notice", message = "not connected" });
                return;
            }
            SearchOptions options = new(
                searchTimeout: 12000,
                responseLimit: 300,
                filterResponses: true,
                minimumResponseFileCount: 1,
                fileLimit: 30000,
                responseReceived: e =>
                {
                    if (cancel.IsCancellationRequested) return;
                    count++;
                    SendResponse(id, e.Response);
                });
            await client.SearchAsync(SearchQuery.FromText(query), options: options, cancellationToken: cancel.Token);
        }
        catch (OperationCanceledException) { /* stopped */ }
        catch (Exception ex)
        {
            Log.Write("search: " + ex.Message);
            Out.Send(new { type = "notice", message = ex.Message });
        }
        finally
        {
            searches.TryRemove(id, out _);
            Out.Send(new { type = "search_done", id, count });
        }
    }

    /// <summary>One person's answer: a result for each folder in it.</summary>
    private static void SendResponse(string id, SearchResponse response)
    {
        foreach (IGrouping<string, Soulseek.File> folder in response.Files.GroupBy(f => FolderOf(f.Filename), StringComparer.OrdinalIgnoreCase))
        {
            Out.Send(new
            {
                type = "result", id, user = response.Username, folder = folder.Key,
                free = response.HasFreeUploadSlot, speed = response.UploadSpeed, queue = (long)response.QueueLength,
                files = folder.Select(f => new
                {
                    name = f.Filename, size = f.Size, bitrate = f.BitRate ?? 0, bitdepth = f.BitDepth ?? 0,
                    samplerate = f.SampleRate ?? 0, length = f.Length ?? 0,
                }).ToList(),
            });
        }
    }

    private static string FolderOf(string name)
    {
        int cut = name.LastIndexOfAny(new[] { '\\', '/' });
        return cut > 0 ? name[..cut] : "";
    }

    private static string LastPart(string name)
    {
        int cut = name.LastIndexOfAny(new[] { '\\', '/' });
        return cut >= 0 ? name[(cut + 1)..] : name;
    }

    // ---------------------------------------------------------------- downloading

    private sealed record Wanted(string Name, long Size);

    private void StartDownload(JsonElement c)
    {
        string id = Json.Str(c, "id"), from = Json.Str(c, "user"), dest = Json.Str(c, "dest");
        List<Wanted> files = new();
        if (c.TryGetProperty("files", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
            foreach (JsonElement f in list.EnumerateArray())
                files.Add(new Wanted(Json.Str(f, "name"), Json.Long(f, "size")));
        // (only inside Lyra's downloads folder)
        string full = Path.GetFullPath(dest);
        if (downloadRoot.Length == 0 || !full.StartsWith(Path.GetFullPath(downloadRoot).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
        {
            Progress(id, "failed", message: "not in the downloads folder");
            return;
        }
        CancellationTokenSource cancel = new();
        downloads[id] = cancel;
        _ = Task.Run(() => DownloadAlbumAsync(id, from, full, files, cancel.Token));
    }

    private async Task DownloadAlbumAsync(string id, string from, string dest, List<Wanted> files, CancellationToken cancel)
    {
        long total = files.Sum(f => f.Size), doneBytes = 0;
        int doneFiles = 0;
        bool slot = false;
        try
        {
            Progress(id, "queued", total: total);
            if (!await WaitOnlineAsync(cancel) || client == null)
            {
                Progress(id, "failed", message: "not connected");
                return;
            }
            await albumsAtOnce.WaitAsync(cancel);
            slot = true;
            System.IO.Directory.CreateDirectory(dest);
            HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
            foreach (Wanted file in files)
            {
                cancel.ThrowIfCancellationRequested();
                string name = SafeName(LastPart(file.Name));
                while (!used.Add(name)) name = "_" + name;
                string local = Path.Combine(dest, name), part = local + ".part";
                if (IOFile.Exists(local) && new FileInfo(local).Length == file.Size)
                {
                    doneFiles++;
                    doneBytes += file.Size;
                    continue;
                }
                string? failure = null;
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        await DownloadFileAsync(id, from, file, part, doneBytes, doneFiles, files.Count, total, cancel);
                        failure = null;
                        break;
                    }
                    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failure = ex.Message;
                        Log.Write($"download {LastPart(file.Name)} from {from} (try {attempt}): {ex.Message}");
                        if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(5 * attempt), cancel);
                    }
                }
                if (failure != null)
                {
                    Progress(id, "failed", doneFiles, files.Count, doneBytes, total, message: failure, file: file.Name);
                    return;
                }
                IOFile.Move(part, local, overwrite: true);
                doneFiles++;
                doneBytes += file.Size;
                Progress(id, "downloading", doneFiles, files.Count, doneBytes, total, file: file.Name);
            }
            Progress(id, "done", doneFiles, files.Count, total, total);
        }
        catch (OperationCanceledException)
        {
            Progress(id, "cancelled", doneFiles, files.Count, doneBytes, total);
        }
        catch (Exception ex)
        {
            Log.Write("download " + id + ": " + ex);
            Progress(id, "failed", doneFiles, files.Count, doneBytes, total, message: ex.Message);
        }
        finally
        {
            if (slot) albumsAtOnce.Release();
            downloads.TryRemove(id, out _);
        }
    }

    private async Task DownloadFileAsync(string id, string from, Wanted file, string part, long before, int doneFiles, int files, long total, CancellationToken cancel)
    {
        long start = IOFile.Exists(part) ? new FileInfo(part).Length : 0;
        if (start >= file.Size && file.Size > 0) start = 0;   // (a part as long as the file, or longer: it's made again)
        DateTime lastSent = DateTime.MinValue;
        TransferOptions options = new(
            stateChanged: e =>
            {
                if (e.Transfer.State.HasFlag(TransferStates.Queued))
                    Progress(id, "waiting", doneFiles, files, before, total, file: file.Name);
                else if (e.Transfer.State.HasFlag(TransferStates.InProgress))
                    Progress(id, "downloading", doneFiles, files, before + e.Transfer.BytesTransferred, total, file: file.Name);
            },
            progressUpdated: e =>
            {
                if (DateTime.UtcNow - lastSent < TimeSpan.FromMilliseconds(700)) return;
                lastSent = DateTime.UtcNow;
                Progress(id, "downloading", doneFiles, files, before + e.Transfer.BytesTransferred, total, speed: (long)e.Transfer.AverageSpeed, file: file.Name);
            });
        await client!.DownloadAsync(
            from, file.Name,
            () => Task.FromResult<Stream>(new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read)),
            file.Size, startOffset: start, options: options, cancellationToken: cancel);
    }

    private static string SafeName(string name)
    {
        char[] bad = Path.GetInvalidFileNameChars();
        string safe = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return safe.Length == 0 ? "file" : safe;
    }

    private static void Progress(string id, string state, int filesDone = 0, int files = 0, long bytes = 0, long total = 0, long speed = 0, string message = "", string file = "") =>
        Out.Send(new { type = "download", id, state, files_done = filesDone, files, bytes, total, speed, message, file });

    // ---------------------------------------------------------------- sharing

    private void LoadShares(List<string> files)
    {
        try
        {
            shares.Load(sharing ? files : new List<string>());
            Out.Send(new { type = "shared", files = shares.Files, folders = shares.Folders });
            Log.Write($"sharing {shares.Files} files");
            _ = ReportSharedAsync();
        }
        catch (Exception ex)
        {
            Log.Write("shares: " + ex.Message);
        }
    }

    private async Task ReportSharedAsync()
    {
        try
        {
            if (client != null && online.Task.IsCompleted) await client.SetSharedCountsAsync(shares.Folders, shares.Files);
        }
        catch (Exception ex)
        {
            Log.Write("shared counts: " + ex.Message);
        }
    }

    private Task<SearchResponse> SearchResponseResolver(string username, int token, SearchQuery query)
    {
        if (!sharing || client == null) return Task.FromResult<SearchResponse>(null!);
        List<Soulseek.File> files = shares.Search(query.Query);
        if (files.Count == 0) return Task.FromResult<SearchResponse>(null!);
        return Task.FromResult(new SearchResponse(
            client.Username,
            token,
            hasFreeUploadSlot: uploadsActive < uploadSlots,
            uploadSpeed: 0,
            queueLength: Math.Max(0, uploadsActive - uploadSlots),
            fileList: files));
    }

    private Task<BrowseResponse> BrowseResponseResolver(string username, IPEndPoint endpoint) =>
        Task.FromResult(new BrowseResponse(sharing ? shares.Browse() : new List<Directory>()));

    private readonly ConcurrentDictionary<string, string> uploadUsers = new();

    private bool IsBanned(string name) { lock (bannedGate) return banned.Contains(name); }

    /// <summary>Someone asks for one of the shared files: it's sent (in turn, as many at once as the setting allows).</summary>
    private Task EnqueueUpload(string username, IPEndPoint endpoint, string filename)
    {
        if (IsBanned(username)) throw new DownloadEnqueueException("You are not allowed to download from this user.");
        if (!sharing || client == null || shares.Resolve(filename) is not { } file) throw new DownloadEnqueueException("File not shared.");
        string id = Guid.NewGuid().ToString("N");
        CancellationTokenSource cancel = new();
        uploadTokens[id] = cancel;
        uploadUsers[id] = username;
        Upload(id, username, filename, file.Size, "queued", 0, 0, "");
        _ = Task.Run(async () =>
        {
            Interlocked.Increment(ref uploadsActive);
            SendUploads();
            string state = "done", message = "";
            long sent = 0;
            DateTime lastSent = DateTime.MinValue;
            try
            {
                TransferOptions options = new(
                    stateChanged: e =>
                    {
                        if (e.Transfer.State.HasFlag(TransferStates.InProgress)) Upload(id, username, filename, file.Size, "sending", e.Transfer.BytesTransferred, 0, "");
                    },
                    progressUpdated: e =>
                    {
                        sent = e.Transfer.BytesTransferred;
                        if (DateTime.UtcNow - lastSent < TimeSpan.FromMilliseconds(700)) return;
                        lastSent = DateTime.UtcNow;
                        Upload(id, username, filename, file.Size, "sending", sent, (long)e.Transfer.AverageSpeed, "");
                    });
                await client.UploadAsync(username, filename, file.Size,
                    _ => Task.FromResult<Stream>(new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)),
                    options: options, cancellationToken: cancel.Token);
                sent = file.Size;
            }
            catch (OperationCanceledException)
            {
                state = "cancelled";
            }
            catch (Exception ex)
            {
                state = cancel.IsCancellationRequested ? "cancelled" : "failed";
                message = ex.Message;
                Log.Write($"upload to {username}: {ex.Message}");
            }
            finally
            {
                uploadTokens.TryRemove(id, out _);
                uploadUsers.TryRemove(id, out _);
                Interlocked.Decrement(ref uploadsActive);
                Interlocked.Increment(ref uploadsDone);
                Upload(id, username, filename, file.Size, state, sent, 0, message);
                SendUploads();
            }
        });
        return Task.CompletedTask;
    }

    /// <summary>One upload's state, for the uploads list.</summary>
    private static void Upload(string id, string user, string file, long size, string state, long sent, long speed, string message) =>
        Out.Send(new { type = "upload", id, user, file, size, state, sent, speed, message });

    private void SendUploads() => Out.Send(new { type = "uploads", active = uploadsActive, done = uploadsDone });

    // ---------------------------------------------------------------- the end

    public async Task ShutdownAsync()
    {
        quitting = true;
        foreach (CancellationTokenSource c in searches.Values.Concat(downloads.Values)) c.Cancel();
        await Task.Delay(300);
        try
        {
            client?.Disconnect("quitting");
            client?.Dispose();
        }
        catch { /* gone */ }
    }
}
