using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// "Search lyrics" or "Search music": which one the library searches (the main one and the mini player's), and the songs whose
/// own lyrics (.lrc, .txt, the tags) have the words, with the line that has them. The engine reads the lyrics; this keeps the
/// answer for the words asked last. Not in the settings' search.
/// </summary>
public sealed class LyricSearch
{
    private readonly AppConfig config;
    private readonly Action<object> send;
    private readonly Func<bool> available;
    private int id;

    public LyricSearch(AppConfig config, Action<object> send, Func<bool> available)
    {
        this.config = config;
        this.send = send;
        this.available = available;
    }

    /// <summary>The searches look in the lyrics (only with the app's own library: the MusicBee mode doesn't read files).</summary>
    // only while the app is open: it opens searching music again
    private bool lyricsOn;
    public bool On => lyricsOn && available();

    /// <summary>The lyrics can be searched (the app's own library; not with MusicBee).</summary>
    public bool Available => available();

    /// <summary>The words the hits are for.</summary>
    public string Query { get; private set; } = "";

    /// <summary>Still reading (the first time, every song's lyrics): how far, "120 / 4000".</summary>
    public bool Busy { get; private set; }
    public string Progress { get; private set; } = "";

    /// <summary>The songs found (their address → the line with the words).</summary>
    public IReadOnlyDictionary<string, string> Hits { get; private set; } = new Dictionary<string, string>();

    public event Action? Changed;

    public bool Has(string url) => Hits.ContainsKey(url);
    public string LineOf(string url) => Hits.TryGetValue(url, out string? line) ? line : "";

    /// <summary>Search lyrics ↔ search music (remembered).</summary>
    public void Toggle()
    {
        lyricsOn = !lyricsOn;
        Query = "\u0001";   // asked again for the words shown now
        Changed?.Invoke();
    }

    /// <summary>The words to look for in the lyrics (again only when they changed, or the library did).</summary>
    public void Ask(string query)
    {
        if (!On) return;
        query = query.Trim();
        if (query == Query) return;
        Query = query;
        Hits = new Dictionary<string, string>();
        Busy = query.Length > 0;
        Progress = "";
        if (Busy) send(new { cmd = "search_lyrics", id = ++id, query });
        Changed?.Invoke();
    }

    // ---- the quick search's own (typing \l): its own numbers, so the library's lyrics search isn't touched
    private int quickId = 1_000_000;
    private Action<IReadOnlyDictionary<string, string>>? quickAnswer;

    /// <summary>The quick search asks for the songs whose lyrics have these words (answered once, when found).</summary>
    public void AskQuick(string query, Action<IReadOnlyDictionary<string, string>> answer)
    {
        if (!Available || query.Trim().Length == 0) return;
        quickAnswer = answer;
        send(new { cmd = "search_lyrics", id = ++quickId, query = query.Trim() });
    }

    /// <summary>The library changed (songs added, lyrics downloaded): the next search reads again.</summary>
    public void Forget() => Query = "\u0001";

    // ---- the keyboard's suggestions: the lyrics' words that start like the last word typed
    private int suggestId;
    private Action<string, IReadOnlyList<string>>? suggestAnswer;

    public void Suggest(string text, Action<string, IReadOnlyList<string>> answer)
    {
        suggestAnswer = answer;
        send(new { cmd = "suggest_lyrics", id = ++suggestId, text });
    }

    /// <summary>
    /// The search keyboard's autofill: searching music, the library's names (taken whole); searching lyrics, the lyrics' words
    /// for the last word typed (it is replaced). For TextEntryPopup.SetSuggestions.
    /// </summary>
    public void SuggestFor(LibraryService library, string text, Action<IReadOnlyList<string>> answer)
    {
        if (On) Suggest(text, (_, words) => answer(words));
        else answer(library.SuggestNames(text));
    }

    public string ApplySuggestion(string text, string suggestion)
    {
        if (!On) return suggestion;
        int cut = text.TrimEnd().LastIndexOf(' ');
        return (cut < 0 ? "" : text[..(cut + 1)]) + suggestion + " ";
    }

    public bool OnMessage(string type, JsonElement m)
    {
        switch (type)
        {
            case "lyric_suggestions":
                if ((int)m.Num("id") != suggestId) return true;
                suggestAnswer?.Invoke(m.Str("text") ?? "", m.Arr("words").Select(w => w.ValueKind == JsonValueKind.String ? w.GetString() ?? "" : "").Where(w => w.Length > 0).ToList());
                return true;
            case "lyric_search_progress":
                if ((int)m.Num("id") != id) return true;   // (the quick search's: no progress shown)
                Progress = $"{(int)m.Num("done")} / {(int)m.Num("total")}";
                Changed?.Invoke();
                return true;
            case "lyric_search_results":
                if ((int)m.Num("id") == quickId && quickAnswer != null)
                {
                    Dictionary<string, string> quick = new(StringComparer.OrdinalIgnoreCase);
                    foreach (JsonElement item in m.Arr("items"))
                        if (item.Str("url") is { Length: > 0 } u) quick[u] = item.Str("line") ?? "";
                    quickAnswer(quick);
                    return true;
                }
                if ((int)m.Num("id") != id) return true;
                Dictionary<string, string> hits = new(StringComparer.OrdinalIgnoreCase);
                foreach (JsonElement item in m.Arr("items"))
                    if (item.Str("url") is { Length: > 0 } url) hits[url] = item.Str("line") ?? "";
                Hits = hits;
                Busy = false;
                Progress = "";
                Changed?.Invoke();
                return true;
        }
        return false;
    }
}
