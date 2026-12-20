using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// The player's own engine (the standalone mode): it answers the same commands as the MusicBee plugin and sends the same
/// messages, so every screen works the same with either one. Music plays through VLC (already in the app, for the videos),
/// tags are read and written with TagLib#, and the library is the app's own (see <see cref="MusicStore"/>).
///
/// All the engine's state lives on one worker thread: commands, VLC's events and the results of background work (scanning,
/// tag writing, the MusicBee import) are queued to it, so nothing needs locks.
/// </summary>
public sealed partial class LocalBridge : IDisposable
{
    public const string EngineVersion = "2.70.0";

    private readonly AppConfig config;
    private readonly BlockingCollection<Action> work = new();
    private readonly Thread thread;
    private readonly MusicStore store = new();
    private System.Threading.Timer? tickTimer;
    private DateTime lastSave = DateTime.UtcNow;
    private DateTime lastSessionSave = DateTime.UtcNow;
    private bool sessionDirty;
    private int disposed;

    /// <summary>Raised on the worker thread (or a background one): the listener moves the work to its own thread.</summary>
    public event Action<JsonElement>? MessageReceived;

    public bool Running { get; private set; }

    public LocalBridge(AppConfig config)
    {
        this.config = config;
        thread = new Thread(Loop) { IsBackground = true, Name = "HTPC music engine" };
        StoredTrack.CategoryOf = CategoryOf;   // songs carry their category to the app
        CoverFinder.DiscFallback = DiscArtOf;    // a song of a disc whose artwork sits in the disc's first song
    }

    public void Start()
    {
        if (Running) return;
        Running = true;
        TagIO.NameOverrides = new Dictionary<string, string>(config.TagFieldNames ?? new(), StringComparer.OrdinalIgnoreCase);
        // LANGUAGE is a tag of its own in the editor: added once to the custom tags, and read from the files
        bool seedLanguage = !config.LanguageTagSeeded;
        if (seedLanguage)
        {
            config.LanguageTagSeeded = true;
            if (!config.CustomTags.Any(t => string.Equals(t, "LANGUAGE", StringComparison.OrdinalIgnoreCase))) config.CustomTags.Insert(0, "LANGUAGE");
            config.Save();
        }
        TagIO.SetCustomTags(config.CustomTags);
        TagTools.VersionFolders = config.VersionFolders;
        thread.Start();
        Post(() =>
        {
            CrashLog.Mark("motor próprio: iniciando");
            store.Load();
            InitPlayer();
            RestoreSession();
            // "At the start: play": the song goes on from where it was
            if (config.ResumeSong == "play" && nowUrl != null) PlayUrl(nowUrl, resumeAtMs);
            Emit(Hello());
            EmitState();
            EmitArtwork();
            StartupWork();
            if (seedLanguage) ReadCustomTagsInBackground();
        });
        tickTimer = new System.Threading.Timer(_ => Post(OnTick), null, 1000, 1000);
    }

    private void Loop()
    {
        foreach (Action action in work.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                CrashLog.Write("motor de música", ex);
            }
        }
    }

    /// <summary>Runs the action on the engine's thread (in order).</summary>
    private void Post(Action action)
    {
        if (work.IsAddingCompleted) return;
        try { work.Add(action); }
        catch (InvalidOperationException) { /* closing */ }
    }

    /// <summary>Runs on the engine's thread and gives back the result (for background work that needs a look at the library).</summary>
    private Task<T> Ask<T>(Func<T> f)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { done.TrySetResult(f()); }
            catch (Exception ex) { done.TrySetException(ex); }
        });
        return done.Task;
    }

    /// <summary>A command from the app (the same JSON the plugin receives).</summary>
    public void Handle(JsonElement message) => Post(() => Dispatch(message));

    private static readonly JsonSerializerOptions EmitOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private void Emit(object message)
    {
        if (Volatile.Read(ref disposed) != 0) return;
        try
        {
            JsonElement element = JsonSerializer.SerializeToElement(message, EmitOptions);
            MessageReceived?.Invoke(element);
        }
        catch (Exception ex)
        {
            CrashLog.Write("motor de música (mensagem)", ex);
        }
    }

    private void Notice(string key, params object[] args) =>
        Emit(new Dictionary<string, object?> { ["type"] = "local_notice", ["key"] = key, ["args"] = args.Select(a => Convert.ToString(a, CultureInfo.CurrentCulture)).ToArray() });

    private void EmitEvent(string name) => Emit(new Dictionary<string, object?> { ["type"] = "event", ["name"] = name });

    private Dictionary<string, object?> Hello() => new()
    {
        ["type"] = "hello",
        ["protocol"] = 1,
        ["plugin_version"] = EngineVersion,
        ["engine"] = "standalone",
    };

    // ================================================================ commands

    private void Dispatch(JsonElement m)
    {
        string cmd = m.Str("cmd") ?? "";
        string? error = null;
        bool ok;
        try
        {
            ok = Run(cmd, m, ref error);
        }
        catch (Exception ex)
        {
            CrashLog.Write("motor de música: " + cmd, ex);
            ok = false;
            error = ex.Message;
        }
        Emit(new Dictionary<string, object?> { ["type"] = "ack", ["id"] = m.Str("id"), ["cmd"] = cmd, ["ok"] = ok, ["error"] = error });
    }

    private bool Run(string cmd, JsonElement m, ref string? error)
    {
        if (RunPlayer(cmd, m, ref error, out bool ok)) return ok;
        if (RunLibrary(cmd, m, ref error, out ok)) return ok;
        if (RunTags(cmd, m, ref error, out ok)) return ok;
        if (RunSync(cmd, m, ref error, out ok)) return ok;
        if (RunFiles(cmd, m, ref error, out ok)) return ok;
        if (RunRemove(cmd, m, ref error, out ok)) return ok;
        if (RunBooklets(cmd, m, ref error, out ok)) return ok;
        if (RunLyrics(cmd, m, ref error, out ok)) return ok;
        if (RunReview(cmd, m, ref error, out ok)) return ok;

        switch (cmd)
        {
            case "quit_musicbee":
                return true;   // nothing to close
            default:
                error = "unknown_command";
                return false;
        }
    }

    private static string[] Strings(JsonElement m, string name) =>
        m.Arr(name).Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.ToString()).Where(s => s.Length > 0).ToArray();

    // ================================================================ timer, saving, closing

    private void OnTick()
    {
        if (playState == "playing") Emit(BuildPosition());
        PollPendingWrites();
        InboxTick();
        OrganizeLaterTick();
        PurgeRemovals();
        AutoPlaylistsTick();

        DateTime now = DateTime.UtcNow;
        if (sessionDirty || (playState == "playing" && now - lastSessionSave > TimeSpan.FromSeconds(6)))
        {
            if (now - lastSessionSave > TimeSpan.FromSeconds(5)) SaveSession();
        }
        if (store.Dirty && now - lastSave > TimeSpan.FromSeconds(30) && !scanning)
        {
            store.Save();
            lastSave = now;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try { tickTimer?.Dispose(); } catch { /* closing */ }
        scanCancel.Cancel();
        syncCancel?.Cancel();
        mbCancel.Cancel();
        lyricsCancel.Cancel();
        try { inboxWatcher?.Dispose(); } catch { /* closing */ }
        foreach (FileSystemWatcher w in inboxWatchers)
        {
            try { w.Dispose(); } catch { /* closing */ }
        }
        if (Running)
        {
            Post(() =>
            {
                SaveSession();
                store.Save();
                ClosePlayer();
            });
        }
        work.CompleteAdding();
        if (Running) thread.Join(5000);
        Running = false;
    }
}
