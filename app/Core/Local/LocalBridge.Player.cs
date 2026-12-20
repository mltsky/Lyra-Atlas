using System.Text.Json;
using LibVLCSharp.Shared;

namespace HtpcPlayer.Core.Local;

// Playback: VLC for the sound, the "Now playing" list (queue), shuffle, repeat, volume, play counts and the session that
// comes back when the app opens again.
public sealed partial class LocalBridge
{
    /// <summary>One place in the queue (the same song can be in it twice; each place is its own).</summary>
    private sealed class QEntry
    {
        public QEntry(string url) => Url = url;
        public string Url { get; set; }
    }

    public sealed class Session
    {
        public List<string> Queue { get; set; } = new();
        public int Current { get; set; } = -1;
        public string? Now { get; set; }
        public long Position { get; set; }
        public double Volume { get; set; } = 1;
        public bool Mute { get; set; }
        public bool Shuffle { get; set; }
        public string Repeat { get; set; } = "none";
    }

    private LibVLC? vlc;
    private MediaPlayer? mp;                     // the player whose song is "the one playing"
    // the app's own sound output (Settings › Sound: any driver but VLC's): two players, for cross-fades
    private Core.Audio.AudioPipeline? pipeline;
    private readonly List<MediaPlayer> players = new();
    private readonly Dictionary<MediaPlayer, (Media Media, IDisposable? Input)> loaded = new();
    private System.Threading.Timer? fadeTimer;
    private bool naturalAdvance;                 // the next song follows on its own (gapless: the last moments still play)
    private Media? media;
    private readonly List<QEntry> queue = new();
    private QEntry? currentEntry;
    private string? nowUrl;
    private volatile string? artworkFor;
    private string playState = "stopped";       // playing | paused | stopped
    private double volume = 1;
    private bool mute;
    private bool shuffle;
    private string repeat = "none";
    private bool equaliser;
    // the equalizer's settings (the app's: preamp and 10 bands in dB, VLC's bands 60 Hz to 16 kHz)
    private double eqPreamp;
    private double[] eqBands = new double[10];
    private long durationMs;
    private long resumeAtMs = -1;
    private int errorsInARow;
    private readonly HashSet<string> shufflePlayed = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<QEntry> history = new();
    private readonly Random random = new();
    private readonly Dictionary<string, StoredTrack> outside = new(StringComparer.OrdinalIgnoreCase);   // songs played that are not in the library

    private static string SessionPath => Path.Combine(MusicStore.Dir, "session.json");

    private int CurrentIndex => currentEntry == null ? -1 : queue.IndexOf(currentEntry);

    // ================================================================ VLC

    private void InitPlayer()
    {
        if (!HtpcVideo.VideoEngine.EnsureCore())
        {
            CrashLog.Mark("motor próprio: o VLC não carregou: " + HtpcVideo.VideoEngine.LoadError);
            Notice("local.no_vlc", HtpcVideo.VideoEngine.LoadError ?? "?");
            return;
        }
        try
        {
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            bool own = !config.AudioDriver.StartsWith("vlc", StringComparison.Ordinal);
            List<string> options = new()
            {
                "--no-video",                 // a cover inside the file would open a video window
                config.AudioDriver == "vlc_directsound" ? "--aout=directsound" : config.AudioDriver == "vlc_waveout" ? "--aout=waveout" : "--aout=mmdevice,directsound",
                "--no-sub-autodetect-file",
                "--no-osd",
                "--audio-replay-gain-mode=" + (config.ReplayGain is "track" or "album" ? config.ReplayGain : "none"),
                "--audio-replay-gain-preamp=" + Math.Clamp(config.ReplayGainPreamp, -20, 20).ToString("0.0", inv),
                "--audio-replay-gain-default=" + Math.Clamp(config.ReplayGainDefault, -20, 10).ToString("0.0", inv),
                config.ReplayGainPeakProtect ? "--audio-replay-gain-peak-protection" : "--no-audio-replay-gain-peak-protection",
                "--file-caching=" + Math.Clamp(config.AudioBufferMs, 40, 4000),
            };
            List<string> resampling = new();
            if (config.AudioResampleQuality is >= 0 and <= 4)
            {
                // (VLC resamples: to the rate chosen, or the device's) Speex's resampler, which VLC always has
                resampling.Add("--audio-resampler=speex_resampler");
                resampling.Add("--speex-resampler-quality=" + new[] { 0, 3, 5, 8, 10 }[config.AudioResampleQuality]);
            }
            try
            {
                vlc = new LibVLC(options.Concat(resampling).ToArray());
            }
            catch (Exception ex) when (resampling.Count > 0)
            {
                // (this VLC doesn't know the resampler's options: without them)
                CrashLog.Mark("sound: VLC refused the resampling options (" + ex.Message + "): VLC's own resampling");
                vlc = new LibVLC(options.ToArray());
            }
            if (own)
            {
                pipeline = new Core.Audio.AudioPipeline(Core.Audio.AudioSettings.From(config)) { Balance = (float)Math.Clamp(config.AudioBalance, -1, 1) };
                pipeline.FadedOut += p => Post(() =>
                {
                    if (ReferenceEquals(p, mp)) return;
                    try { p.Stop(); } catch { /* stopping */ }
                });
            }
            // one player (VLC's output), or two (the app's own: one fades out while the other comes in)
            for (int i = 0; i < (own ? 2 : 1); i++)
            {
                MediaPlayer player = new(vlc);
                Hook(player);
                pipeline?.Attach(player);
                players.Add(player);
            }
            mp = players[0];
            if (!own && !string.IsNullOrEmpty(config.AudioDevice))
            {
                try { mp.SetOutputDevice(config.AudioDevice); } catch { /* gone: the default one */ }
            }
            ApplyEq();
            fadeTimer = new System.Threading.Timer(_ => Post(CheckCrossfade), null, 250, 250);
            CrashLog.Mark("motor próprio: VLC pronto" + (own ? " (saída própria: " + config.AudioDriver + ")" : ""));
        }
        catch (Exception ex)
        {
            CrashLog.Write("motor próprio (VLC)", ex);
            Notice("local.no_vlc", ex.Message);
            mp = null;
            vlc = null;
        }
    }

    /// <summary>VLC calls these on its own threads: the work goes to the engine's thread (calling VLC from inside them
    /// would hang). Only the player of the song playing counts (the other may be fading out).</summary>
    private void Hook(MediaPlayer player)
    {
        player.EndReached += (_, _) => Post(() => { if (ReferenceEquals(player, mp)) OnEnded(); });
        player.EncounteredError += (_, _) => Post(() => { if (ReferenceEquals(player, mp)) OnPlayError(); });
        player.Playing += (_, _) => Post(() => { if (ReferenceEquals(player, mp)) OnPlaying(); });
        player.Paused += (_, _) => Post(() => { if (ReferenceEquals(player, mp) && playState != "stopped") SetPlayState("paused"); });
        player.LengthChanged += (_, e) =>
        {
            long length = e.Length;
            Post(() => { if (ReferenceEquals(player, mp) && length > 0) durationMs = length; });
        };
    }

    private void ClosePlayer()
    {
        try { fadeTimer?.Dispose(); } catch { /* closing */ }
        fadeTimer = null;
        foreach (MediaPlayer p in players)
        {
            try { p.Stop(); } catch { /* closing */ }
        }
        try { pipeline?.Dispose(); } catch { /* closing */ }
        pipeline = null;
        foreach (MediaPlayer p in players)
        {
            try { p.Dispose(); } catch { /* closing */ }
        }
        foreach ((Media m, IDisposable? input) in loaded.Values)
        {
            try { m.Dispose(); } catch { /* closing */ }
            try { input?.Dispose(); } catch { /* closing */ }
        }
        loaded.Clear();
        players.Clear();
        try { vlc?.Dispose(); } catch { /* closing */ }
        mp = null;
        vlc = null;
        media = null;
    }

    /// <summary>Settings › Sound changed: VLC and the output made again, the song going on where it was.</summary>
    private void ReconfigureAudio(Action? whileClosed = null)
    {
        string? url = nowUrl;
        long at = Position;
        string state = playState;
        CrashLog.Mark("sound: making the output again (" + config.AudioDriver + ")");
        ClosePlayer();
        CrashLog.Mark("sound: the old output closed");
        try { whileClosed?.Invoke(); } catch (Exception ex) { CrashLog.Mark("sound: " + ex.Message); }
        InitPlayer();
        ApplyVolume();
        if (url == null) return;
        if (state == "playing") PlayUrl(url, at);
        else
        {
            resumeAtMs = at;
            playState = "stopped";
            EmitState();
        }
    }

    /// <summary>The volume as heard: straight, or along a curve (Settings › Sound › Logarithmic volume: the slider's
    /// middle sounds half as loud, its lower part is finer).</summary>
    private double VolumeGain(double v)
    {
        v = Math.Clamp(v, 0, 1);
        if (!config.VolumeLog) return v;
        return v < 0.01 ? 0 : Math.Pow(10, (v - 1) * 2.5);   // (50 dB from the bottom to the top)
    }

    // ================================================================ cross-fades (the app's own output)

    private bool fadingNow;

    /// <summary>Near a song's end, the next one starts on the other player while this one fades out.</summary>
    private void CheckCrossfade()
    {
        if (pipeline == null || mp == null || config.CrossfadeSec <= 0 || playState != "playing" || fadingNow) return;
        if (repeat == "one" || nowUrl == null) return;
        long duration = Duration;
        if (duration <= 0) return;
        double fadeMs = Math.Min(config.CrossfadeSec * 1000, duration / 3.0);
        if (duration - Position > fadeMs) return;
        int next = NextIndex();
        if (next < 0 && repeat == "all" && queue.Count > 0) next = 0;
        if (next < 0) return;
        // an album's songs in a row (gapless albums, live albums) are not cross-faded
        if (config.CrossfadeKeepAlbums && Info(nowUrl) is StoredTrack a && Info(queue[next].Url) is StoredTrack b
            && a.Tag("album").Length > 0 && a.Tag("album") == b.Tag("album") && a.Tag("album_artist") == b.Tag("album_artist")
            && int.TryParse(a.Tag("track_no").Split('/')[0], out int ta) && int.TryParse(b.Tag("track_no").Split('/')[0], out int tb) && tb == ta + 1)
            return;
        // the song ends here: counted as played
        if (Info(nowUrl) is StoredTrack t) CountPlayed(t);
        listenStart = null;
        PlayFaded(next, fadeMs);
    }

    /// <summary>A song on the other player, coming in over ms while the one playing fades out.</summary>
    private void PlayFaded(int index, double ms)
    {
        if (pipeline == null || mp == null || players.Count < 2) { PlayIndex(index); return; }
        MediaPlayer old = mp;
        MediaPlayer other = players.First(p => !ReferenceEquals(p, old));
        try { other.Stop(); } catch { /* not playing */ }
        pipeline.Drop(other);
        pipeline.FadeOut(old, ms);
        mp = other;
        fadingNow = true;
        naturalAdvance = true;   // (the other player is empty: nothing to cut)
        try { PlayIndex(index); }
        finally { naturalAdvance = false; }
        pipeline.FadeIn(other, ms);
        System.Threading.Tasks.Task.Delay(TimeSpan.FromMilliseconds(ms + 300)).ContinueWith(_ => Post(() => fadingNow = false));
    }

    /// <summary>The other player (fading out), stopped now: a pause, a stop, another song chosen.</summary>
    private void StopFading()
    {
        if (pipeline == null) return;
        foreach (MediaPlayer p in players)
        {
            if (ReferenceEquals(p, mp)) continue;
            try { p.Stop(); } catch { /* not playing */ }
            pipeline.Drop(p);
        }
        fadingNow = false;
    }

    private void OnPlaying()
    {
        if (mp == null) return;
        errorsInARow = 0;
        ApplyVolume();
        if (resumeAtMs > 0)
        {
            try { mp.Time = resumeAtMs; } catch { /* not seekable */ }
            resumeAtMs = -1;
        }
        SetPlayState("playing");
    }

    private void ApplyVolume()
    {
        if (mp == null) return;
        if (pipeline != null)
        {
            // the app's own output: the volume is applied after the mix (VLC gives everything at full volume)
            pipeline.Volume = (float)VolumeGain(volume);
            pipeline.Mute = mute;
            foreach (MediaPlayer p in players)
            {
                try
                {
                    p.Volume = 100;
                    p.Mute = false;
                }
                catch { /* no sound yet */ }
            }
            return;
        }
        try
        {
            mp.Volume = (int)Math.Round(VolumeGain(volume) * 100);
            mp.Mute = mute;
        }
        catch { /* no sound output yet: set again when it plays */ }
    }

    private void SetPlayState(string name)
    {
        if (playState == name) return;
        playState = name;
        sessionDirty = true;
        EmitState();
    }

    private long Position
    {
        get
        {
            if (mp == null || nowUrl == null) return 0;
            if (playState == "stopped") return Math.Max(0, resumeAtMs);
            // (the app's own output: what is heard is behind what VLC has decoded, by what waits in the buffer)
            try { return Math.Max(0, mp.Time - (long)(pipeline?.BufferedMs(mp) ?? 0)); }
            catch { return 0; }
        }
    }

    private long Duration => durationMs > 0 ? durationMs : (Info(nowUrl)?.DurationMs ?? 0);

    // ================================================================ messages

    private Dictionary<string, object?> BuildPosition() => new()
    {
        ["type"] = "position",
        ["position"] = Position,
        ["duration"] = Duration,
    };

    private void EmitState() => Emit(BuildState());

    private Dictionary<string, object?> BuildState()
    {
        StoredTrack? t = Info(nowUrl);
        Dictionary<string, object?>? track = null;
        if (t != null)
        {
            track = new()
            {
                ["url"] = t.Path,
                ["title"] = t.DisplayTitle,
                ["artist"] = t.Tag("artist"),
                ["album"] = t.Tag("album"),
                ["album_artist"] = t.Tag("album_artist").Length > 0 ? t.Tag("album_artist") : t.Tag("artist"),
                ["year"] = t.Tag("year"),
                ["genre"] = t.Tag("genre"),
                ["rating"] = t.RatingText,
                ["track_no"] = t.Tag("track_no"),
                ["disc_no"] = t.Tag("disc_no"),
                ["favorite"] = t.Love,
                ["banned"] = t.Ban,
            };
        }
        return new()
        {
            ["type"] = "state",
            ["play_state"] = playState,
            ["position"] = Position,
            ["duration"] = Duration,
            ["volume"] = volume,
            ["mute"] = mute,
            ["shuffle"] = shuffle,
            ["repeat"] = repeat,
            ["equaliser"] = equaliser,
            ["crossfade"] = pipeline != null && config.CrossfadeSec > 0,
            ["scrobble"] = false,
            ["track"] = track,
        };
    }

    /// <summary>The playing song's cover, read in the background (a slow drive does not hold the engine).</summary>
    private void EmitArtwork()
    {
        string? url = nowUrl;
        artworkFor = url;
        if (url == null)
        {
            Emit(new Dictionary<string, object?> { ["type"] = "artwork", ["track_url"] = null, ["data"] = null });
            return;
        }
        _ = Task.Run(() =>
        {
            string? data = null;
            try
            {
                byte[]? bytes = CoverFinder.Find(url);
                if (bytes != null && bytes.Length > 6 * 1024 * 1024) bytes = CoverFinder.ResizeToJpeg(bytes, 1400);
                if (bytes != null) data = Convert.ToBase64String(bytes);
            }
            catch (Exception ex)
            {
                CrashLog.Mark("capa da música tocando: " + ex.Message);
            }
            if (artworkFor != url) return;   // another song started meanwhile
            Emit(new Dictionary<string, object?> { ["type"] = "artwork", ["track_url"] = url, ["data"] = data });
        });
    }

    /// <summary>The library's entry for a song, or (a song outside the library) its tags read once.</summary>
    private StoredTrack? Info(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        StoredTrack? t = store.Get(url);
        if (t != null) return t;
        if (!outside.TryGetValue(url, out t))
        {
            t = TagIO.Read(url);
            if (outside.Count > 500) outside.Clear();
            outside[url] = t;
        }
        return t;
    }

    // ================================================================ playing

    private bool PlayUrl(string url, long startMs = 0)
    {
        if (mp == null || vlc == null)
        {
            Notice("local.no_vlc", HtpcVideo.VideoEngine.LoadError ?? "?");
            return false;
        }
        CountListen();
        // the whole file in memory (Settings › Sound): a slow or sleeping drive doesn't interrupt the song
        IDisposable? input = null;
        Media next;
        try
        {
            FileInfo file = new(url);
            if (config.AudioLoadToMemory && file.Exists && file.Length < 400L * 1024 * 1024)
            {
                // (read in the background while it already plays: a long hi-res file doesn't hold everything up first)
                PreloadStream preload = new(url);
                StreamMediaInput streamInput = new(preload);
                input = new DisposeBoth(streamInput, preload);
                next = new Media(vlc, streamInput);
            }
            else next = new Media(vlc, url, FromType.FromPath);
        }
        catch
        {
            next = new Media(vlc, url, FromType.FromPath);
        }
        if (pipeline != null)
        {
            // the app's own output: VLC's format for this song (the output opened again if it needs another rate)
            if (!naturalAdvance && !fadingNow) StopFading();
            if (!naturalAdvance) pipeline.Drop(mp);   // (chosen: the song before stops now; on its own: its last moments still play)
            StoredTrack? info = Info(url);
            if (!pipeline.Prepare(mp, info?.SampleRate ?? 0, info?.Channels ?? 0))
                Notice("local.audio_failed", pipeline.Error ?? "?");
        }
        (Media Media, IDisposable? Input) before = loaded.TryGetValue(mp, out var was) ? was : (null!, null);
        mp.Media = next;
        media = next;
        loaded[mp] = (next, input);
        try { before.Media?.Dispose(); } catch { /* ignore */ }
        try { before.Input?.Dispose(); } catch { /* ignore */ }

        nowUrl = url;
        listenStart = DateTime.UtcNow;
        durationMs = Info(url)?.DurationMs ?? 0;
        resumeAtMs = startMs > 0 ? startMs : -1;
        if (!mp.Play())
        {
            Post(() => HandlePlayError(true));
            return false;
        }
        playState = "playing";
        sessionDirty = true;
        EmitState();
        EmitArtwork();
        LyricsOnPlay(url);
        return true;
    }

    private void PlayIndex(int index)
    {
        if (index < 0 || index >= queue.Count) return;
        if (currentEntry != null && !ReferenceEquals(currentEntry, queue[index]))
        {
            history.Add(currentEntry);
            if (history.Count > 500) history.RemoveAt(0);
        }
        currentEntry = queue[index];
        if (shuffle) shufflePlayed.Add(currentEntry.Url);
        PlayUrl(currentEntry.Url);
    }

    private void Stop()
    {
        CountListen();
        StopFading();
        try { mp?.Stop(); } catch { /* ignore */ }
        if (mp != null) pipeline?.Drop(mp);
        resumeAtMs = -1;
        playState = "stopped";
        sessionDirty = true;
        EmitState();
    }

    private void OnEnded()
    {
        if (mp == null || mp.State != VLCState.Ended) return;   // an old song's end, arriving after a new one started
        if (Info(nowUrl) is StoredTrack t) CountPlayed(t);
        listenStart = null;   // already counted
        if (repeat == "one" && nowUrl != null)
        {
            naturalAdvance = true;
            try { PlayUrl(nowUrl); }
            finally { naturalAdvance = false; }
            return;
        }
        int next = NextIndex();
        if (next < 0)
        {
            nowUrl ??= currentEntry?.Url;
            playState = "stopped";
            resumeAtMs = -1;
            EmitState();
            return;
        }
        naturalAdvance = true;   // (gapless: the song before's last moments, still in the buffer, play first)
        try { PlayIndex(next); }
        finally { naturalAdvance = false; }
    }

    private void OnPlayError() => HandlePlayError(false);

    private void HandlePlayError(bool certain)
    {
        if (!certain && mp != null && mp.State != VLCState.Error) return;   // an old song's error
        CrashLog.Mark("motor próprio: não tocou " + nowUrl);
        errorsInARow++;
        if (errorsInARow > Math.Max(3, Math.Min(queue.Count, 50)))
        {
            Notice("local.play_failed", Path.GetFileName(nowUrl ?? ""));
            Stop();
            return;
        }
        int next = NextIndex();
        if (next < 0) Stop();
        else PlayIndex(next);
    }

    private DateTime? listenStart;

    /// <summary>A song counted as played: its count, its date and a line in the listening history.</summary>
    private void CountPlayed(StoredTrack t)
    {
        t.PlayCount++;
        t.LastPlayed = DateTime.UtcNow;
        store.MarkDirty();
        try
        {
            long seconds = Math.Max(0, (t.DurationMs > 0 ? t.DurationMs : Duration) / 1000);
            HtpcPlayer.Core.Listening.ListenLog.Add(new HtpcPlayer.Core.Listening.Listen
            {
                At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seconds / 2,   // (it counts from its half: about when it started)
                Title = t.Tag("title"), Artist = t.Tag("artist"), Album = t.Tag("album"), AlbumArtist = t.Tag("album_artist"),
                Url = t.Path, Seconds = (int)seconds,
            });
        }
        catch (Exception ex)
        {
            CrashLog.Write("listening history: count", ex);
        }
    }

    /// <summary>Leaving a song: past half of it counts as played, before that as skipped.</summary>
    private void CountListen()
    {
        if (listenStart == null || nowUrl == null) return;
        listenStart = null;
        if (Info(nowUrl) is not StoredTrack t) return;
        long pos = Position;
        long dur = Duration;
        if (dur > 0 && pos >= dur / 2) CountPlayed(t);
        else if (pos >= 1000)
        {
            t.SkipCount++;
            store.MarkDirty();
        }
    }

    /// <summary>The next place to play (-1: the end). Shuffle picks among the songs not played yet in this round.</summary>
    private int NextIndex()
    {
        int first = NextIndexRaw();
        if (first < 0 || !IsBanned(first)) return first;
        // banned songs are skipped (as MusicBee does): the next one that isn't
        if (shuffle)
        {
            for (int guard = 0; guard < queue.Count && first >= 0 && IsBanned(first); guard++)
            {
                shufflePlayed.Add(queue[first].Url);
                first = NextIndexRaw();
            }
            return first >= 0 && IsBanned(first) ? -1 : first;
        }
        int current = CurrentIndex;
        for (int k = 1; k <= queue.Count; k++)
        {
            int i = current + k;
            if (i >= queue.Count)
            {
                if (repeat != "all") return -1;
                i %= queue.Count;
            }
            if (!IsBanned(i)) return i;
        }
        return -1;
    }

    private bool IsBanned(int index) => index >= 0 && index < queue.Count && Info(queue[index].Url) is StoredTrack t && t.Ban;

    private int NextIndexRaw()
    {
        if (queue.Count == 0) return -1;
        int current = CurrentIndex;
        if (shuffle)
        {
            if (currentEntry != null) shufflePlayed.Add(currentEntry.Url);
            List<int> left = Enumerable.Range(0, queue.Count).Where(i => !shufflePlayed.Contains(queue[i].Url)).ToList();
            if (left.Count == 0)
            {
                if (repeat != "all") return -1;
                shufflePlayed.Clear();
                left = Enumerable.Range(0, queue.Count).Where(i => i != current || queue.Count == 1).ToList();
            }
            return left[random.Next(left.Count)];
        }
        int n = current + 1;
        if (n >= queue.Count) return repeat == "all" ? 0 : -1;
        return n;
    }

    private void Next()
    {
        int next = NextIndex();
        if (next < 0)
        {
            if (repeat == "all" && queue.Count > 0) next = 0;
            else { Stop(); return; }
        }
        // (Settings › Sound › Cross-fade when skipping: a short fade into the next song)
        if (pipeline != null && config.CrossfadeOnSkip && playState == "playing" && !fadingNow)
        {
            PlayFaded(next, Math.Clamp(config.CrossfadeSec * 1000, 300, 1500));
            return;
        }
        PlayIndex(next);
    }

    /// <summary>The song before; past its first 3 s it starts again instead (direct: always the song before).</summary>
    private void Prev(bool direct = false)
    {
        if ((!direct && Position > 3000) || queue.Count == 0)
        {
            Seek(0);
            return;
        }
        if (shuffle)
        {
            while (history.Count > 0)
            {
                QEntry back = history[^1];
                history.RemoveAt(history.Count - 1);
                int at = queue.IndexOf(back);
                if (at < 0) continue;
                currentEntry = back;
                PlayUrl(back.Url);
                return;
            }
            Seek(0);
            return;
        }
        int prev = CurrentIndex - 1;
        if (prev < 0) prev = repeat == "all" ? queue.Count - 1 : -1;
        if (prev < 0) { Seek(0); return; }
        currentEntry = queue[prev];
        PlayUrl(currentEntry.Url);
    }

    /// <summary>The first song of the next (or previous) album in the queue.</summary>
    private void JumpAlbum(int direction)
    {
        int i = CurrentIndex;
        if (i < 0) { Next(); return; }
        string Key(int at) => Info(queue[at].Url) is StoredTrack t ? (t.Tag("album_artist") + "|" + t.Tag("album")).ToLowerInvariant() : "";
        string here = Key(i);
        int j = i;
        if (direction > 0)
        {
            while (j < queue.Count && Key(j) == here) j++;
            if (j >= queue.Count) { if (repeat == "all") j = 0; else { Stop(); return; } }
        }
        else
        {
            // back to the start of this album; already there: the start of the one before
            while (j > 0 && Key(j - 1) == here) j--;
            if (j == i || Position < 3000)
            {
                if (j == 0) { Seek(0); return; }
                string before = Key(j - 1);
                j--;
                while (j > 0 && Key(j - 1) == before) j--;
            }
        }
        PlayIndex(j);
    }

    private void Seek(long ms)
    {
        if (mp == null || nowUrl == null) return;
        if (playState == "stopped") resumeAtMs = Math.Max(0, ms);
        else
        {
            pipeline?.ExpectFlush(mp);   // (the sound waiting is from before the seek)
            try { mp.Time = Math.Max(0, ms); } catch { /* not seekable */ }
        }
        Emit(new Dictionary<string, object?> { ["type"] = "position", ["position"] = Math.Max(0, ms), ["duration"] = Duration });
    }

    private void PlayPause()
    {
        if (mp == null) return;
        switch (playState)
        {
            case "playing":
                StopFading();
                mp.SetPause(true);
                pipeline?.Release();
                SetPlayState("paused");
                break;
            case "paused":
                pipeline?.Reopen();
                mp.SetPause(false);
                SetPlayState("playing");
                break;
            default:
                if (nowUrl != null) PlayUrl(nowUrl, resumeAtMs);
                else if (queue.Count > 0) PlayIndex(Math.Max(0, CurrentIndex));
                break;
        }
    }

    // ================================================================ queue

    private void QueueChanged()
    {
        sessionDirty = true;
        EmitEvent("queue_changed");
    }

    private void ReplaceQueue(IEnumerable<string> urls, int start)
    {
        queue.Clear();
        queue.AddRange(urls.Select(u => new QEntry(u)));
        history.Clear();
        shufflePlayed.Clear();
        currentEntry = null;
        QueueChanged();
        if (queue.Count == 0) return;
        start = Math.Clamp(start, 0, queue.Count - 1);
        // shuffle: the tracks before the chosen one count as already played in this round
        if (shuffle) for (int i = 0; i < start; i++) shufflePlayed.Add(queue[i].Url);
        PlayIndex(start);
    }

    private void InsertNext(IReadOnlyList<string> urls)
    {
        bool wasEmpty = queue.Count == 0 && nowUrl == null;
        int at = CurrentIndex + 1;
        queue.InsertRange(Math.Clamp(at, 0, queue.Count), urls.Select(u => new QEntry(u)));
        QueueChanged();
        if (wasEmpty || (playState == "stopped" && nowUrl == null)) PlayIndex(0);
    }

    private void AddLast(IReadOnlyList<string> urls)
    {
        bool wasEmpty = queue.Count == 0 && nowUrl == null;
        int first = queue.Count;
        queue.AddRange(urls.Select(u => new QEntry(u)));
        QueueChanged();
        if (wasEmpty) PlayIndex(first);
    }

    private bool RemoveAt(int index)
    {
        if (index < 0 || index >= queue.Count) return false;
        QEntry removed = queue[index];
        queue.RemoveAt(index);
        history.RemoveAll(e => ReferenceEquals(e, removed));
        if (ReferenceEquals(removed, currentEntry))
        {
            // the song keeps playing; "next" goes on from where it was in the list
            currentEntry = index > 0 ? queue[index - 1] : null;
        }
        QueueChanged();
        return true;
    }

    private bool MoveItem(int from, int to)
    {
        if (from < 0 || from >= queue.Count) return false;
        to = Math.Clamp(to, 0, queue.Count - 1);
        if (from == to) return true;
        QEntry item = queue[from];
        queue.RemoveAt(from);
        queue.Insert(to, item);
        QueueChanged();
        return true;
    }

    private bool MoveMany(int[] from, int to)
    {
        List<int> picked = from.Where(i => i >= 0 && i < queue.Count).Distinct().OrderBy(i => i).ToList();
        if (picked.Count == 0) return false;
        List<QEntry> items = picked.Select(i => queue[i]).ToList();
        int before = picked.Count(i => i < to);
        for (int k = picked.Count - 1; k >= 0; k--) queue.RemoveAt(picked[k]);
        queue.InsertRange(Math.Clamp(to - before, 0, queue.Count), items);
        QueueChanged();
        return true;
    }

    private bool Jump(int index, bool keep)
    {
        if (index < 0 || index >= queue.Count) return false;
        List<QEntry> rotated = queue.Skip(index).ToList();
        if (keep) rotated.AddRange(queue.Take(index));
        queue.Clear();
        queue.AddRange(rotated);
        history.Clear();
        shufflePlayed.Clear();
        currentEntry = null;
        QueueChanged();
        PlayIndex(0);
        return true;
    }

    private Dictionary<string, object?> QueuePage(int offset, int limit)
    {
        List<Dictionary<string, object?>> items = new();
        int end = Math.Min(queue.Count, offset + limit);
        for (int i = offset; i < end; i++)
        {
            StoredTrack? t = Info(queue[i].Url);
            Dictionary<string, object?> d = t?.ToMessage(withLength: true) ?? new() { ["url"] = queue[i].Url, ["title"] = Path.GetFileNameWithoutExtension(queue[i].Url) };
            d["index"] = i;
            items.Add(d);
        }
        return new()
        {
            ["type"] = "queue",
            ["offset"] = offset,
            ["current_index"] = CurrentIndex,
            ["has_more"] = end < queue.Count,
            ["tracks"] = items,
        };
    }

    /// <summary>The files' custom tags read (the library had none of them), in the background.</summary>
    private void ReadCustomTagsInBackground()
    {
        string[] keys = TagIO.CustomKeys;
        if (keys.Length == 0) return;
        List<string> paths = store.Tracks.Select(t => t.Path).ToList();
        CrashLog.Mark("custom tags: reading " + string.Join(", ", keys) + " from " + paths.Count + " files");
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            Dictionary<string, Dictionary<string, string>> found = new(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                Dictionary<string, string> values = TagIO.ReadCustom(path);
                if (values.Values.Any(v => v.Length > 0)) found[path] = values;
            }
            Post(() =>
            {
                foreach (StoredTrack t in store.Tracks)
                    if (found.TryGetValue(t.Path, out Dictionary<string, string>? values))
                        foreach ((string key, string value) in values) t.SetTag(key, value);
                store.MarkDirty();
                CrashLog.Mark("custom tags: " + found.Count + " songs have them");
                EmitEvent("library_changed");
            });
        });
    }

    private bool RunPlayer(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "get_state": EmitState(); return true;
            case "get_artwork": EmitArtwork(); return true;
            case "play_pause": PlayPause(); return true;
            case "play":
                if (playState != "playing") PlayPause();
                return true;
            case "pause":
                if (playState == "playing") PlayPause();
                return true;
            case "stop": Stop(); return true;
            case "next": Next(); return true;
            case "prev": Prev(m.Bool("direct")); return true;
            case "next_album": JumpAlbum(1); return true;
            case "prev_album": JumpAlbum(-1); return true;
            case "seek": Seek((long)m.Num("position")); return true;
            case "set_volume":
                volume = Math.Clamp(m.Num("value", volume), 0, 1);
                ApplyVolume();
                sessionDirty = true;
                return true;
            case "set_mute":
                mute = m.Bool("value");
                ApplyVolume();
                EmitState();
                return true;
            case "set_shuffle":
                shuffle = m.Bool("value");
                shufflePlayed.Clear();
                if (shuffle && currentEntry != null) shufflePlayed.Add(currentEntry.Url);
                sessionDirty = true;
                EmitState();
                return true;
            case "set_repeat":
                repeat = m.Str("value") is "all" or "one" ? m.Str("value")! : "none";
                sessionDirty = true;
                EmitState();
                return true;
            case "set_equaliser":
                equaliser = m.Bool("value");
                ApplyEq();
                EmitState();
                return true;
            case "set_eq":
                // the equalizer: on or off, its preamp and bands (dB)
                equaliser = m.Bool("enabled");
                eqPreamp = Math.Clamp(m.Num("preamp"), -20, 20);
                config.AudioBalance = Math.Clamp(m.Num("balance"), -1, 1);
                if (pipeline != null) pipeline.Balance = (float)config.AudioBalance;
                {
                    double[] bands = m.Arr("bands").Select(b => b.ValueKind == System.Text.Json.JsonValueKind.Number ? b.GetDouble() : 0).ToArray();
                    for (int i = 0; i < eqBands.Length; i++) eqBands[i] = i < bands.Length ? Math.Clamp(bands[i], -20, 20) : 0;
                }
                ApplyEq();
                EmitState();
                return true;
            case "set_crossfade":
                EmitState();   // (Settings › Sound: the app's own output cross-fades)
                return true;
            case "audio_reconfigure":
                ReconfigureAudio();
                return true;
            // every tag name the files have (a sample of them): the library's "+" offers them all
            case "tag_names":
                {
                    List<string> paths = store.Tracks.Select(t => t.Path).Where(File.Exists).ToList();
                    // a spread sample, not the first few (one album's files all have the same tags)
                    int step = Math.Max(1, paths.Count / 400);
                    List<string> sample = paths.Where((_, i) => i % step == 0).Take(400).ToList();
                    _ = System.Threading.Tasks.Task.Run(() =>
                    {
                        Dictionary<string, int> found = new(StringComparer.OrdinalIgnoreCase);
                        foreach (string path in sample)
                            foreach (string name in TagIO.NamesIn(path))
                                found[name] = found.TryGetValue(name, out int n) ? n + 1 : 1;
                        List<string> names = found.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
                            .Select(kv => kv.Key).Take(300).ToList();
                        Post(() => Emit(new Dictionary<string, object?> { ["type"] = "tag_names", ["names"] = names }));
                    });
                    return true;
                }
            case "custom_tags":
                TagIO.SetCustomTags(config.CustomTags);
                ReadCustomTagsInBackground();
                return true;
            case "audio_panel":
                // the ASIO driver's own settings window (through the output playing, or on its own)
                if (pipeline?.ShowDriverPanel() != true && config.AudioDriver == "asio") Core.Audio.StaAsio.ShowPanelAlone(config.AudioDevice ?? "");
                return true;
            case "audio_asio_auto":
                // the ASIO driver asked what it runs at (with the output closed: one user at a time), and that used:
                // its own rate (no switching, no resampling in the driver), 32-bit float, a buffer a little over its own
                ReconfigureAudio(() =>
                {
                    config.AudioDriver = "asio";
                    Core.Audio.StaAsio.Info? info = Core.Audio.StaAsio.Probe(config.AudioDevice ?? "");
                    if (info == null)
                    {
                        Notice("local.asio_none");
                        return;
                    }
                    CrashLog.Mark($"sound: ASIO {info.Name}: now {info.CurrentRate} Hz, takes {string.Join("/", info.Rates)}, buffer {info.BufferFrames} frames, {info.Outputs} outputs, {info.SampleType}");
                    int rate = info.CurrentRate > 0 ? info.CurrentRate : info.Rates.Contains(48000) ? 48000 : info.Rates.Contains(44100) ? 44100 : info.Rates.FirstOrDefault();
                    config.AudioDevice = info.Name;
                    config.AudioSampleRate = rate;
                    config.AudioBits = info.SampleType.Contains("Int16") ? 16 : info.SampleType.Contains("Int24") ? 24 : 32;
                    int driverMs = rate > 0 && info.BufferFrames > 0 ? info.BufferFrames * 1000 / rate : 0;
                    config.AudioBufferMs = Math.Clamp(Math.Max(300, driverMs * 6), 300, 2000);
                    config.AudioChannels = info.Outputs == 1 ? "mono" : "stereo";
                    if (info.Outputs < 4) config.AudioUpmix = "off";
                    config.Save();
                    Notice("local.asio_auto", info.Name, rate > 0 ? rate.ToString(System.Globalization.CultureInfo.InvariantCulture) : "?", config.AudioBits == 32 ? "32 bits float" : config.AudioBits + " bits", config.AudioBufferMs);
                });
                return true;
            case "audio_refresh":
                ApplyVolume();   // (the volume curve)
                return true;
            case "get_output_devices":
                {
                    List<string> names = new();
                    try { if (mp != null) names.AddRange(mp.AudioOutputDeviceEnum.Select(d => d.Description ?? d.DeviceIdentifier ?? "")); }
                    catch { /* none */ }
                    Emit(new Dictionary<string, object?> { ["type"] = "output_devices", ["devices"] = names, ["active"] = outputDevice ?? "" });
                    return true;
                }
            case "set_output_device":
                {
                    string wanted = m.Str("value") ?? "";
                    ok = false;
                    error = "no_such_device";
                    try
                    {
                        if (mp == null) return true;
                        foreach (var device in mp.AudioOutputDeviceEnum)
                        {
                            if (device.Description != wanted && device.DeviceIdentifier != wanted) continue;
                            mp.SetOutputDevice(device.DeviceIdentifier);
                            outputDevice = device.Description;
                            ok = true;
                            error = null;
                            break;
                        }
                    }
                    catch (Exception ex) { ok = false; error = ex.Message; }
                    return true;
                }

            // ---- queue
            case "get_queue":
                {
                    int offset = Math.Max(0, (int)m.Num("offset"));
                    int limit = Math.Clamp((int)m.Num("limit", 500), 1, 2000);
                    Emit(QueuePage(offset, limit));
                    return true;
                }
            case "play_now":
                {
                    string? url = m.Str("url");
                    if (string.IsNullOrEmpty(url)) { ok = false; error = "missing_url"; return true; }
                    int at = CurrentIndex + 1;
                    queue.Insert(Math.Clamp(at, 0, queue.Count), new QEntry(url));
                    QueueChanged();
                    PlayIndex(Math.Clamp(at, 0, queue.Count - 1));
                    return true;
                }
            case "play_tracks":
                {
                    string[] urls = Strings(m, "urls");
                    int start = Math.Max(0, (int)m.Num("start_index"));
                    if (urls.Length == 0 || start >= urls.Length) { ok = false; error = "missing_urls"; return true; }
                    ReplaceQueue(urls, start);   // the tracks before the chosen one stay in the queue (already "listened")
                    return true;
                }
            case "queue_next": InsertNext(Strings(m, "urls")); return true;
            case "queue_last": AddLast(Strings(m, "urls")); return true;
            case "queue_clear_upcoming":
                {
                    // the songs after the one playing go; it and the ones before stay
                    int at = currentEntry == null ? -1 : queue.IndexOf(currentEntry);
                    if (at < 0) queue.Clear();
                    else if (at < queue.Count - 1) queue.RemoveRange(at + 1, queue.Count - at - 1);
                    QueueChanged();
                    return true;
                }
            case "queue_clear":
                queue.Clear();
                currentEntry = null;
                history.Clear();
                QueueChanged();
                return true;
            case "queue_remove":
                ok = RemoveAt((int)m.Num("index", -1));
                if (!ok) error = "no_such_index";
                return true;
            case "queue_move_item":
                {
                    ok = MoveItem((int)m.Num("from", -1), (int)Math.Min(m.Num("to", -1), int.MaxValue / 2));
                    if (!ok) error = "no_such_index";
                    Emit(new Dictionary<string, object?>
                    {
                        ["type"] = "queue_move_result", ["ok"] = ok, ["method"] = "local", ["error"] = error, ["log_dir"] = AppConfig.DataDir,
                    });
                    return true;
                }
            case "queue_move":
                ok = MoveMany(m.Arr("from").Select(e => e.TryGetInt32(out int v) ? v : -1).ToArray(), (int)m.Num("to"));
                return true;
            case "queue_jump":
                if (m.Bool("in_place"))
                {
                    // the queue stays as it is: only the playing track changes
                    int at = (int)m.Num("index", -1);
                    ok = at >= 0 && at < queue.Count;
                    if (ok) PlayIndex(at);
                    else error = "no_such_index";
                    return true;
                }
                ok = Jump((int)m.Num("index", -1), m.Bool("keep"));
                if (!ok) error = "no_such_index";
                return true;
        }
        return false;
    }

    private string? outputDevice;

    // ================================================================ session

    private void SaveSession()
    {
        sessionDirty = false;
        lastSessionSave = DateTime.UtcNow;
        try
        {
            Session s = new()
            {
                Queue = queue.Select(e => e.Url).ToList(),
                Current = CurrentIndex,
                Now = nowUrl,
                Position = Position,
                Volume = volume,
                Mute = mute,
                Shuffle = shuffle,
                Repeat = repeat,
            };
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(SessionPath, JsonSerializer.Serialize(s));
        }
        catch (Exception ex)
        {
            CrashLog.Mark("motor próprio: sessão não salva: " + ex.Message);
        }
    }

    private void RestoreSession()
    {
        try
        {
            if (!File.Exists(SessionPath)) return;
            Session? s = JsonSerializer.Deserialize<Session>(File.ReadAllText(SessionPath));
            if (s == null) return;
            queue.Clear();
            queue.AddRange(s.Queue.Select(u => new QEntry(u)));
            currentEntry = s.Current >= 0 && s.Current < queue.Count ? queue[s.Current] : null;
            nowUrl = !string.IsNullOrEmpty(s.Now) ? s.Now : currentEntry?.Url;
            // where the song was (Settings › General › "At the start"): there, or from its start
            resumeAtMs = s.Position > 0 && config.ResumeSong != "off" ? s.Position : -1;
            volume = Math.Clamp(s.Volume, 0, 1);
            mute = s.Mute;
            shuffle = s.Shuffle;
            repeat = s.Repeat is "all" or "one" ? s.Repeat : "none";
            durationMs = Info(nowUrl)?.DurationMs ?? 0;
            playState = "stopped";
        }
        catch (Exception ex)
        {
            CrashLog.Mark("motor próprio: sessão não lida: " + ex.Message);
        }
    }

    /// <summary>The equalizer on the player as set (it stays on the player from song to song).</summary>
    private void ApplyEq()
    {
        foreach (MediaPlayer player in players)
        {
            try
            {
                if (!equaliser)
                {
                    player.UnsetEqualizer();
                    continue;
                }
                using Equalizer eq = new();
                eq.SetPreamp((float)eqPreamp);
                for (uint band = 0; band < Math.Min(eq.BandCount, (uint)eqBands.Length); band++) eq.SetAmp((float)eqBands[band], band);
                player.SetEqualizer(eq);
            }
            catch (Exception ex)
            {
                CrashLog.Mark("equalizer: " + ex.Message);
            }
        }
    }
}

/// <summary>Two things let go of together (the song's input for VLC, and the memory it reads from).</summary>
internal sealed class DisposeBoth(IDisposable first, IDisposable second) : IDisposable
{
    public void Dispose()
    {
        try { first.Dispose(); } catch { /* ignore */ }
        try { second.Dispose(); } catch { /* ignore */ }
    }
}
