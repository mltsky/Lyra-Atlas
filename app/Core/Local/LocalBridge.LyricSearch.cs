using System.IO;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// "Search lyrics": the words looked for in every song's own lyrics (its .lrc or .txt beside it, the lyrics in its tags,
// synced or plain). What each song says is kept in library/lyrics-index.json, read again only for a song whose file or
// lyrics file changed, so a search after the first is quick.
public sealed partial class LocalBridge
{
    private sealed class LyricsEntry
    {
        public long Stamp { get; set; }
        public string Text { get; set; } = "";
    }

    private Dictionary<string, LyricsEntry>? lyricsIndex;
    private DateTime lyricsIndexChecked = DateTime.MinValue;
    private CancellationTokenSource lyricSearchCancel = new();
    private readonly object lyricsIndexLock = new();
    private static string LyricsIndexFile => Path.Combine(MusicStore.Dir, "lyrics-index.json");

    private void SearchLyrics(JsonElement m)
    {
        int id = (int)m.Num("id");
        string query = (m.Str("query") ?? "").Trim();
        lyricSearchCancel.Cancel();
        lyricSearchCancel = new CancellationTokenSource();
        CancellationToken token = lyricSearchCancel.Token;
        List<string> paths = store.Tracks.Select(t => t.Path).ToList();   // a copy, on the engine's thread
        _ = Task.Run(() =>
        {
            List<Dictionary<string, object?>> items = new();
            try
            {
                Dictionary<string, string> index = UpdateLyricsIndex(paths, id, token);
                string[] tokens = SearchText.Tokens(query);
                string phrase = string.Join(' ', tokens);
                // the words together ("my gun") first: when some songs have them that way, only those are listed;
                // when none does, the songs with all the words anywhere
                List<Dictionary<string, object?>> together = new(), apart = new();
                if (tokens.Length > 0)
                    foreach (string path in paths)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!index.TryGetValue(path, out string? text)) continue;
                        string key = Flat(SearchText.Normalize(text));
                        if (!SearchText.Matches(key, tokens)) continue;
                        bool joined = tokens.Length > 1 && key.Contains(phrase, StringComparison.Ordinal);
                        (joined ? together : apart).Add(new() { ["url"] = path, ["line"] = LineWith(text, tokens, phrase) });
                    }
                items = together.Count > 0 ? together : apart;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Write("search lyrics", ex); }
            Emit(new Dictionary<string, object?> { ["type"] = "lyric_search_results", ["id"] = id, ["query"] = query, ["items"] = items });
        });
    }

    /// <summary>Spaces and line breaks as one space (so the words together are found across a line break too).</summary>
    private static string Flat(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");

    /// <summary>
    /// The line to show under the song: the one with the words together, else the one with all of them, else the one with the
    /// most of them (the later words counting a little more: the first is often a common one, "my").
    /// </summary>
    private static string LineWith(string text, string[] tokens, string phrase)
    {
        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string best = lines.Length > 0 ? lines[0] : "";
        double bestScore = -1;
        foreach (string line in lines)
        {
            string key = Flat(SearchText.Normalize(line));
            if (tokens.Length > 1 && key.Contains(phrase, StringComparison.Ordinal)) return line;
            double score = 0;
            for (int i = 0; i < tokens.Length; i++)
                if (key.Contains(tokens[i], StringComparison.Ordinal)) score += 1 + i * 0.1;
            if (score > bestScore) { bestScore = score; best = line; }
        }
        return best;
    }

    // ---------------------------------------------------------------- the keyboard's suggestions in the lyrics

    private Dictionary<string, int>? lyricWords;

    /// <summary>The words of the lyrics that start like the last word typed, the most used first.</summary>
    private void SuggestLyrics(JsonElement m)
    {
        int id = (int)m.Num("id");
        string text = m.Str("text") ?? "";
        List<string> paths = store.Tracks.Select(t => t.Path).ToList();
        _ = Task.Run(() =>
        {
            List<string> words = new();
            try
            {
                string[] tokens = SearchText.Tokens(text);
                string last = text.EndsWith(' ') || tokens.Length == 0 ? "" : tokens[^1];
                if (last.Length > 0)
                {
                    Dictionary<string, int> vocabulary;
                    lock (lyricsIndexLock)
                    {
                        if (lyricWords == null)
                        {
                            Dictionary<string, string> index = UpdateLyricsIndex(paths, -1, CancellationToken.None);
                            Dictionary<string, int> counts = new(StringComparer.Ordinal);
                            foreach (string lyrics in index.Values)
                                foreach (System.Text.RegularExpressions.Match w in System.Text.RegularExpressions.Regex.Matches(SearchText.Normalize(lyrics), @"[\p{L}\p{N}']{2,}"))
                                    counts[w.Value] = counts.GetValueOrDefault(w.Value) + 1;
                            lyricWords = counts;
                        }
                        vocabulary = lyricWords;
                    }
                    words = vocabulary.Where(kv => kv.Key.Length > last.Length && kv.Key.StartsWith(last, StringComparison.Ordinal))
                        .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.Length).Take(8).Select(kv => kv.Key).ToList();
                }
            }
            catch (Exception ex) { CrashLog.Mark("lyrics suggestions: " + ex.Message); }
            Emit(new Dictionary<string, object?> { ["type"] = "lyric_suggestions", ["id"] = id, ["text"] = text, ["words"] = words });
        });
    }

    /// <summary>A song's lyrics were just saved: the index takes them now (not at the next check, minutes later).</summary>
    private void ReindexLyrics(string path)
    {
        _ = Task.Run(() =>
        {
            try
            {
                lock (lyricsIndexLock)
                {
                    if (lyricsIndex == null) return;   // (not read yet: the first search reads everything)
                    string text = "";
                    try { text = OwnLyrics(path).Plain; } catch { }
                    lyricsIndex[path] = new LyricsEntry { Stamp = LyricsStamp(path), Text = text };
                    lyricWords = null;
                    string temp = LyricsIndexFile + ".tmp";
                    File.WriteAllText(temp, JsonSerializer.Serialize(lyricsIndex));
                    File.Move(temp, LyricsIndexFile, true);
                }
            }
            catch (Exception ex) { CrashLog.Mark("lyrics index: " + ex.Message); }
        });
    }

    /// <summary>When a song's lyrics may have changed: its own date and its lyrics files' dates together.</summary>
    private static long LyricsStamp(string path)
    {
        long stamp = 0;
        try
        {
            stamp = File.GetLastWriteTimeUtc(path).Ticks;
            foreach (string ext in LyricsSidecars)
            {
                string side = Path.ChangeExtension(path, ext);
                if (File.Exists(side)) stamp ^= File.GetLastWriteTimeUtc(side).Ticks * 31 + ext.Length;
                else if (File.Exists(path + ext)) stamp ^= File.GetLastWriteTimeUtc(path + ext).Ticks * 37 + ext.Length;
            }
        }
        catch { }
        return stamp;
    }

    /// <summary>
    /// The index brought up to date (off the engine's thread): new songs are read; the others are checked for changes at most
    /// every few minutes (so typing a search doesn't read the disk each time). Tells the app how far it is when it reads many.
    /// </summary>
    private Dictionary<string, string> UpdateLyricsIndex(List<string> paths, int id, CancellationToken token)
    {
        lock (lyricsIndexLock)
        {
            if (lyricsIndex == null)
            {
                try
                {
                    lyricsIndex = File.Exists(LyricsIndexFile)
                        ? JsonSerializer.Deserialize<Dictionary<string, LyricsEntry>>(File.ReadAllText(LyricsIndexFile)) ?? new()
                        : new();
                }
                catch { lyricsIndex = new(); }
                lyricsIndex = new Dictionary<string, LyricsEntry>(lyricsIndex, StringComparer.OrdinalIgnoreCase);
            }
            bool recheck = DateTime.UtcNow - lyricsIndexChecked > TimeSpan.FromMinutes(5);
            List<string> toRead = recheck ? paths : paths.Where(p => !lyricsIndex.ContainsKey(p)).ToList();
            int changed = 0, done = 0;
            DateTime lastTold = DateTime.MinValue;
            foreach (string path in toRead)
            {
                token.ThrowIfCancellationRequested();
                done++;
                long stamp = LyricsStamp(path);
                if (lyricsIndex.TryGetValue(path, out LyricsEntry? known) && known.Stamp == stamp) continue;
                string text = "";
                try { text = OwnLyrics(path).Plain; }
                catch { }
                lyricsIndex[path] = new LyricsEntry { Stamp = stamp, Text = text };
                changed++;
                if (id >= 0 && DateTime.UtcNow - lastTold > TimeSpan.FromMilliseconds(400))
                {
                    lastTold = DateTime.UtcNow;
                    Emit(new Dictionary<string, object?> { ["type"] = "lyric_search_progress", ["id"] = id, ["done"] = done, ["total"] = toRead.Count });
                }
            }
            if (recheck)
            {
                // songs no longer in the library go
                HashSet<string> present = new(paths, StringComparer.OrdinalIgnoreCase);
                foreach (string gone in lyricsIndex.Keys.Where(k => !present.Contains(k)).ToList()) { lyricsIndex.Remove(gone); changed++; }
                lyricsIndexChecked = DateTime.UtcNow;
            }
            if (changed > 0) lyricWords = null;   // the keyboard's words are counted again
            if (changed > 0)
                try
                {
                    string temp = LyricsIndexFile + ".tmp";
                    File.WriteAllText(temp, JsonSerializer.Serialize(lyricsIndex));
                    File.Move(temp, LyricsIndexFile, true);
                }
                catch (Exception ex) { CrashLog.Mark("lyrics index: " + ex.Message); }
            // a copy of the songs that have lyrics: the search reads it while the next one may update the index
            return lyricsIndex.Where(kv => kv.Value.Text.Length > 0).ToDictionary(kv => kv.Key, kv => kv.Value.Text, StringComparer.OrdinalIgnoreCase);
        }
    }
}
