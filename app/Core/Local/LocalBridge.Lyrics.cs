using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// Lyrics from the internet: by themselves for a song that starts playing without any, for many songs at once (an album,
// the library, new music) and, for one song, every version found to pick from. Saved as a .lrc next to the song (.txt
// for plain text), in the song's lyrics tag, or both.
public sealed partial class LocalBridge
{
    private bool lyricsBusy;
    private CancellationTokenSource lyricsCancel = new();
    private Dictionary<string, string>? lyricsMisses;      // path → "yyyy-MM-dd|none" or "yyyy-MM-dd|instrumental"
    private string? lyricsAutoUrl;

    private static string LyricsMissesFile => Path.Combine(MusicStore.Dir, "lyrics-misses.json");

    private bool RunLyrics(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        switch (cmd)
        {
            case "search_lyrics":
                SearchLyrics(m);
                return true;
            case "suggest_lyrics":
                SuggestLyrics(m);
                return true;
            // songs marked "no lyrics": never looked up (an instrumental, a skit…)
            case "set_no_lyrics":
                {
                    string[] urls = Strings(m, "urls");
                    if (urls.Length == 0) { ok = false; error = "missing_urls"; return true; }
                    bool value = m.Bool("value");
                    foreach (string url in urls) NoLyricsMarks.Set(url, value);
                    return true;
                }
            case "lyrics_find":
                {
                    List<string> urls = Strings(m, "urls").ToList();
                    string saveAs = SaveMode(m.Str("save_as"));
                    ok = StartLyrics(urls, saveAs, replace: m.Bool("replace"), quiet: false, then: null, ref error);
                    return true;
                }
            case "lyrics_search":
                {
                    string url = m.Str("url") ?? "";
                    if (Info(url) is not StoredTrack t) { ok = false; error = "no_track"; return true; }
                    LyricsFinder.Query q = LyricsQuery(t);
                    List<string> sources = LyricsSourcesNow();
                    CancellationToken token = lyricsCancel.Token;
                    _ = Task.Run(async () =>
                    {
                        List<LyricsFinder.Found> found = new();
                        try { found = await LyricsFinder.All(q, sources, token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return; }
                        Emit(new Dictionary<string, object?>
                        {
                            ["type"] = "lyrics_results", ["url"] = url, ["title"] = q.Title,
                            ["items"] = found.Take(16).Select(f => new Dictionary<string, object?>
                            {
                                ["source"] = f.Source, ["source_name"] = LyricsFinder.SourceName(f.Source), ["synced"] = f.Synced,
                                ["preview"] = Preview(f.Text), ["lines"] = f.Text.Split('\n').Length, ["text"] = f.Text,
                            }).ToList(),
                        });
                    });
                    return true;
                }
            case "lyrics_save":
                {
                    string url = m.Str("url") ?? "";
                    string text = m.Str("text") ?? "";
                    if (url.Length == 0 || text.Trim().Length == 0) { ok = false; error = "missing_text"; return true; }
                    string saveAs = SaveMode(m.Str("save_as"));
                    bool synced = LyricsFinder.IsSynced(text);
                    bool playing = string.Equals(url, nowUrl, StringComparison.OrdinalIgnoreCase);
                    _ = Task.Run(() =>
                    {
                        string? failure = SaveLyrics(url, text, synced, saveAs, replace: true, playing);
                        Post(() =>
                        {
                            ForgetMiss(url);
                            if (failure != null) Notice("local.lyrics_save_failed", failure);
                            else
                            {
                                Notice("local.lyrics_saved");
                                ShowDownloaded(url, text, "download");
                            }
                        });
                    });
                    return true;
                }
            case "lyrics_publish":
                {
                    string url = m.Str("url") ?? "";
                    if (Info(url) is not StoredTrack t) { ok = false; error = "no_track"; return true; }
                    LyricsFinder.Query q = LyricsQuery(t);
                    if (q.Artist.Length == 0 || q.Album.Length == 0 || q.Seconds <= 0) { ok = false; error = "lrclib_missing_info"; return true; }
                    (string? synced, string plain) = OwnLyrics(url);
                    if (synced == null && plain.Length == 0) { ok = false; error = "no_lyrics"; return true; }
                    Notice("local.lrclib_sending", q.Title);
                    CancellationToken token = lyricsCancel.Token;
                    _ = Task.Run(async () =>
                    {
                        string? failure;
                        try { failure = await LyricsFinder.PublishToLrcLib(q.Title, q.Artist, q.Album, q.Seconds, synced, plain, token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return; }
                        CrashLog.Mark("lrclib: " + (failure ?? "publicada") + " (" + url + ")");
                        if (failure == null) Notice("local.lrclib_sent", q.Title);
                        else Notice("local.lrclib_failed", failure);
                    });
                    return true;
                }
            case "lyrics_cancel":
                lyricsCancel.Cancel();
                lyricsCancel = new CancellationTokenSource();
                return true;
        }
        return false;
    }

    private string SaveMode(string? asked) => (asked ?? config.LyricsSaveAs) is "embed" or "both" or "lrc" ? (asked ?? config.LyricsSaveAs) : "lrc";

    private List<string> LyricsSourcesNow()
    {
        List<string> order = (config.LyricsSources ?? new()).Where(s => LyricsFinder.AllSources.Contains(s)).ToList();
        foreach (string s in LyricsFinder.AllSources) if (!order.Contains(s)) order.Add(s);   // a source added in a new version
        HashSet<string> off = new(config.LyricsSourcesOff ?? new());
        return order.Where(s => !off.Contains(s)).ToList();
    }

    private static LyricsFinder.Query LyricsQuery(StoredTrack t)
    {
        string title = t.Tag("title").Length > 0 ? t.Tag("title") : Path.GetFileNameWithoutExtension(t.Path);
        return new LyricsFinder.Query(title.Trim(), t.Tag("artist").Trim(), t.Tag("album").Trim(), t.DurationMs / 1000.0);
    }

    private static string Preview(string text)
    {
        foreach (string raw in text.Split('\n'))
        {
            string line = System.Text.RegularExpressions.Regex.Replace(raw, @"^\s*(\[[^\]]*\])+", "").Trim();
            if (line.Length > 0 && !line.Contains(" : ") && !line.Contains('：')) return line.Length > 80 ? line[..80] + "…" : line;
        }
        return "";
    }

    // ================================================================ has it, saving it

    private static readonly string[] LyricsSidecars = { ".lrc", ".elrc", ".srt", ".vtt", ".txt" };

    /// <summary>Whether a song has lyrics already (a file next to it or the tag), read from disk.</summary>
    private static bool HasLyrics(string url)
    {
        try
        {
            foreach (string ext in LyricsSidecars)
                if (File.Exists(Path.ChangeExtension(url, ext)) || File.Exists(url + ext)) return true;
            return !string.IsNullOrWhiteSpace(TagIO.ReadLyricsTag(url)) || !string.IsNullOrWhiteSpace(TagIO.ReadSyncedLyrics(url));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Saves lyrics (off the engine's thread): a .lrc (synced) or .txt (plain) next to the song, and/or the song's lyrics
    /// tag. The playing song's tag is written once it stops (as tag edits are). Null = saved; else what went wrong.
    /// </summary>
    /// <summary>Saves a song's lyrics; the lyrics index (the search's) takes them at once.</summary>
    private string? SaveLyrics(string url, string text, bool synced, string saveAs, bool replace, bool playing)
    {
        string? failure = SaveLyricsNow(url, text, synced, saveAs, replace, playing);
        if (failure == null) ReindexLyrics(url);
        return failure;
    }

    private string? SaveLyricsNow(string url, string text, bool synced, string saveAs, bool replace, bool playing)
    {
        try
        {
            if (saveAs is "lrc" or "both")
            {
                string side = Path.ChangeExtension(url, synced ? ".lrc" : ".txt");
                if (replace || !File.Exists(side))
                {
                    if (replace && File.Exists(side)) File.Copy(side, side + ".bak", true);   // the old version is kept once
                    // a plain .txt beside a new .lrc would be shown instead of nothing; one with the old words would not
                    File.WriteAllText(side, text.Replace("\n", "\r\n") + "\r\n", new UTF8Encoding(true));
                    if (synced && replace)
                    {
                        string txt = Path.ChangeExtension(url, ".txt");
                        if (File.Exists(txt)) File.Delete(txt);
                    }
                }
            }
            // embedded synced lyrics (SYLT) would show instead of the new ones: they go when lyrics are replaced
            bool oldSynced = replace && !string.IsNullOrEmpty(TagIO.ReadSyncedLyrics(url));
            if (saveAs is "embed" or "both" || oldSynced)
            {
                Dictionary<string, string> change = new();
                if (saveAs is "embed" or "both") change["lyrics"] = text;
                if (oldSynced) change["synced_lyrics"] = "";
                if (!playing) TagIO.Write(url, change, null);
                Post(() => AfterWrite(url, change, null, playing));
            }
            return null;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("letras (salvar " + url + "): " + ex.Message);
            return ex.Message;
        }
    }

    /// <summary>The app shows lyrics just found for the song that is playing (before a tag written later is readable).</summary>
    private void ShowDownloaded(string url, string text, string source)
    {
        if (!string.Equals(url, nowUrl, StringComparison.OrdinalIgnoreCase)) return;
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "lyrics", ["url"] = url,
            ["candidates"] = new List<Dictionary<string, object?>> { new() { ["source"] = source, ["text"] = text } },
            ["sources"] = new List<Dictionary<string, object?>> { new() { ["source"] = source, ["chars"] = text.Length } },
        });
    }

    /// <summary>The lyrics a song has (synced first: its .lrc, the synced tag, a tag holding LRC; then plain text).</summary>
    internal static (string? Synced, string Plain) OwnLyrics(string url)
    {
        string? synced = null;
        foreach (string? text in new[] { ReadSidecar(url, ".lrc"), TagIO.ReadSyncedLyrics(url), TagIO.ReadLyricsTag(url) })
            if (!string.IsNullOrWhiteSpace(text) && LyricsFinder.IsSynced(text)) { synced = text.Replace("\r\n", "\n").Trim(); break; }
        if (synced != null) return (synced, LyricsFinder.PlainFrom(synced));
        foreach (string? text in new[] { ReadSidecar(url, ".txt"), TagIO.ReadLyricsTag(url) })
            if (!string.IsNullOrWhiteSpace(text)) return (null, text.Replace("\r\n", "\n").Trim());
        return (null, "");
    }

    // ================================================================ songs nothing was found for

    private Dictionary<string, string> Misses()
    {
        if (lyricsMisses != null) return lyricsMisses;
        lyricsMisses = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(LyricsMissesFile) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(LyricsMissesFile)) is { } saved)
                foreach ((string k, string v) in saved) lyricsMisses[k] = v;
        }
        catch { /* start over */ }
        return lyricsMisses;
    }

    private void RememberMiss(string url, bool instrumental)
    {
        Misses()[url] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + (instrumental ? "instrumental" : "none");
        SaveMisses();
    }

    private void ForgetMiss(string url)
    {
        if (Misses().Remove(url)) SaveMisses();
    }

    private void SaveMisses()
    {
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(LyricsMissesFile, JsonSerializer.Serialize(Misses()));
        }
        catch { /* ignore */ }
    }

    /// <summary>Not looked up by itself: an instrumental, or nothing was found lately.</summary>
    private bool RecentlyMissed(string url)
    {
        if (!Misses().TryGetValue(url, out string? entry)) return false;
        if (entry.EndsWith("|instrumental", StringComparison.Ordinal)) return true;
        if (config.LyricsRetryDays <= 0) return true;
        return DateTime.TryParseExact(entry.Split('|')[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when)
               && (DateTime.Now - when).TotalDays < config.LyricsRetryDays;
    }

    private bool SkippedGenre(StoredTrack t)
    {
        string genre = t.Tag("genre");
        if (genre.Length == 0) return false;
        foreach (string skip in (config.LyricsSkipGenres ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (genre.Contains(skip, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ================================================================ by themselves, when a song starts

    /// <summary>A song just started: if it has no lyrics, they are looked up in the background, saved and shown.</summary>
    private void LyricsOnPlay(string url)
    {
        if (!config.LyricsDownload || lyricsAutoUrl == url) return;
        if (store.Get(url) is not StoredTrack t || SkippedGenre(t) || RecentlyMissed(url)) return;
        lyricsAutoUrl = url;
        LyricsFinder.Query q = LyricsQuery(t);
        List<string> sources = LyricsSourcesNow();
        string saveAs = SaveMode(null);
        bool preferSynced = config.LyricsPreferSynced;
        bool toast = config.LyricsAutoToast;
        CancellationToken token = lyricsCancel.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, token).ConfigureAwait(false);   // a song skipped at once is not looked up
                if (!string.Equals(Volatile.Read(ref nowUrl), url, StringComparison.OrdinalIgnoreCase) || HasLyrics(url)) return;
                if (NoLyricsMarks.Has(url)) return;   // marked "no lyrics"
                LyricsFinder.Found? found = await LyricsFinder.Best(q, sources, preferSynced, token).ConfigureAwait(false);
                if (found == null || found.Instrumental)
                {
                    bool instrumental = found?.Instrumental == true;
                    Post(() => RememberMiss(url, instrumental));
                    if (toast) Notice(instrumental ? "local.lyrics_auto_instrumental" : "local.lyrics_auto_none", q.Title);
                    return;
                }
                bool playing = string.Equals(Volatile.Read(ref nowUrl), url, StringComparison.OrdinalIgnoreCase);
                string? failure = SaveLyrics(url, found.Text, found.Synced, saveAs, replace: false, playing);
                CrashLog.Mark("letras: " + LyricsFinder.SourceName(found.Source) + (found.Synced ? " (sincronizada)" : "") + " para " + url);
                if (failure == null) Post(() => ShowDownloaded(url, found.Text, "download:" + found.Source));
                if (toast)
                {
                    if (failure != null) Notice("local.lyrics_save_failed", failure);
                    else Notice(found.Synced ? "local.lyrics_auto_synced" : "local.lyrics_auto_plain", q.Title, LyricsFinder.SourceName(found.Source));
                }
            }
            catch (OperationCanceledException) { /* cancelled */ }
            catch (Exception ex)
            {
                CrashLog.Mark("letras (automático): " + ex.Message);
            }
        });
    }

    // ================================================================ many songs at once

    /// <summary>
    /// Lyrics for many songs, one after another, saved as chosen. <paramref name="replace"/>: songs that have lyrics get
    /// the best version found too (off: only songs without any). Ends with files_done (kind "lyrics").
    /// </summary>
    private bool StartLyrics(List<string> urls, string saveAs, bool replace, bool quiet, Action? then, ref string? error)
    {
        if (lyricsBusy) { error = "busy"; return false; }
        List<(string Url, LyricsFinder.Query Query)> items = urls.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(u => store.Get(u)).OfType<StoredTrack>().Select(t => (t.Path, LyricsQuery(t))).ToList();
        if (items.Count == 0) { error = "nothing_to_do"; return false; }
        lyricsBusy = true;
        List<string> sources = LyricsSourcesNow();
        bool preferSynced = config.LyricsPreferSynced;
        string? playing = nowUrl;
        CancellationToken token = lyricsCancel.Token;
        if (!quiet) Emit(new Dictionary<string, object?> { ["type"] = "files_started", ["kind"] = "lyrics", ["total"] = items.Count });
        _ = Task.Run(async () =>
        {
            int found = 0, synced = 0, had = 0, missing = 0, failed = 0;
            List<string> missed = new(), instrumentals = new(), gotten = new();
            for (int i = 0; i < items.Count; i++)
            {
                (string url, LyricsFinder.Query q) = items[i];
                try
                {
                    // marked "no lyrics": skipped even when they're asked for again
                    if (NoLyricsMarks.Has(url)) { had++; continue; }
                    if (!replace && HasLyrics(url)) { had++; continue; }
                    LyricsFinder.Found? best = await LyricsFinder.Best(q, sources, preferSynced, token).ConfigureAwait(false);
                    if (best == null || best.Instrumental)
                    {
                        missing++;
                        (best?.Instrumental == true ? instrumentals : missed).Add(url);
                        continue;
                    }
                    if (SaveLyrics(url, best.Text, best.Synced, saveAs, replace, string.Equals(url, playing, StringComparison.OrdinalIgnoreCase)) != null) { failed++; continue; }
                    found++;
                    if (best.Synced) synced++;
                    gotten.Add(url);
                    if (string.Equals(url, playing, StringComparison.OrdinalIgnoreCase))
                    {
                        string text = best.Text, source = best.Source;
                        Post(() => ShowDownloaded(url, text, "download:" + source));
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    failed++;
                    CrashLog.Mark("letras (" + url + "): " + ex.Message);
                }
                finally
                {
                    if (!quiet && (i % 5 == 4 || i == items.Count - 1))
                        Emit(new Dictionary<string, object?> { ["type"] = "files_progress", ["kind"] = "lyrics", ["done"] = i + 1, ["total"] = items.Count });
                }
            }
            Post(() =>
            {
                lyricsBusy = false;
                foreach (string url in missed) RememberMiss(url, false);
                foreach (string url in instrumentals) RememberMiss(url, true);
                foreach (string url in gotten) ForgetMiss(url);
                if (!quiet)
                    Emit(new Dictionary<string, object?>
                    {
                        ["type"] = "files_done", ["kind"] = "lyrics", ["ok_count"] = found, ["synced"] = synced, ["had"] = had,
                        ["missing"] = missing, ["failed_count"] = failed,
                    });
                then?.Invoke();
            });
        });
        return true;
    }
}
