using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// Translations of names (titles, albums, artists) for the tag tools: "translated" versions for file names and tags.
/// They come from the same Google Translate web endpoint the romanization uses, once per name and language, and are kept
/// in %AppData%\HtpcPlayer\translations.json. The user's own translations (translation_custom.json) always win.
/// </summary>
public sealed class NameTranslator
{
    private static readonly HttpClient Http = CreateHttp();
    private readonly Dictionary<string, string> cache = new();    // "lang|text" → translation ("" = the same as the text)
    private readonly Dictionary<string, string> custom = new();   // text → the user's translation
    private readonly object gate = new();
    private readonly SemaphoreSlim online = new(1, 1);
    private bool dirty;
    private long offlineUntil;

    private static string CachePath => Path.Combine(AppConfig.DataDir, "translations.json");
    private static string CustomPath => Path.Combine(AppConfig.DataDir, "translation_custom.json");

    public NameTranslator()
    {
        Load(CachePath, cache);
        Load(CustomPath, custom);
    }

    private static HttpClient CreateHttp()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Lyra/2.0");
        return http;
    }

    private static void Load(string path, Dictionary<string, string> into)
    {
        try
        {
            if (!File.Exists(path)) return;
            Dictionary<string, string>? saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (saved != null) foreach (KeyValuePair<string, string> pair in saved) into[pair.Key] = pair.Value;
        }
        catch
        {
            // unreadable: start over
        }
    }

    /// <summary>What is known now, without asking online: the user's translation, or one already looked up (null = none).</summary>
    public string? Current(string text, string lang)
    {
        lock (gate)
        {
            if (custom.TryGetValue(text.Trim(), out string? mine)) return mine;
            return cache.TryGetValue(lang + "|" + text.Trim(), out string? known) && known.Length > 0 ? known : null;
        }
    }

    /// <summary>The user's own translation of a name (empty = back to the automatic one).</summary>
    public void SetCustom(string text, string value)
    {
        Dictionary<string, string> snapshot;
        lock (gate)
        {
            if (value.Trim().Length == 0) custom.Remove(text.Trim());
            else custom[text.Trim()] = value.Trim();
            snapshot = new Dictionary<string, string>(custom);
        }
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            if (snapshot.Count == 0) File.Delete(CustomPath);
            else File.WriteAllText(CustomPath, JsonSerializer.Serialize(snapshot));
        }
        catch
        {
            // no write permission: only for this session
        }
    }

    /// <summary>
    /// The name in <paramref name="lang"/> ("en", "pt"...), looked up online the first time. Null when it is the same, when
    /// the service has nothing, or when offline.
    /// </summary>
    public async Task<string?> TranslateAsync(string text, string lang, CancellationToken token)
    {
        string t = text.Trim();
        if (t.Length == 0 || t.Length > 300) return null;
        string key = lang + "|" + t;
        lock (gate)
        {
            if (custom.TryGetValue(t, out string? mine)) return mine;
            if (cache.TryGetValue(key, out string? known)) return known.Length > 0 ? known : null;
            if (Environment.TickCount64 < offlineUntil) return null;
        }

        await online.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (gate)
                if (cache.TryGetValue(key, out string? known)) return known.Length > 0 ? known : null;
            string? result = await FetchAsync(t, lang, token).ConfigureAwait(false);
            await Task.Delay(150, token).ConfigureAwait(false);   // without hammering the service
            lock (gate)
            {
                if (result == null)
                {
                    offlineUntil = Environment.TickCount64 + 60_000;
                    return null;
                }
                string value = string.Equals(result, t, StringComparison.OrdinalIgnoreCase) ? "" : result;
                cache[key] = value;
                dirty = true;
                return value.Length > 0 ? value : null;
            }
        }
        finally
        {
            online.Release();
        }
    }

    private static async Task<string?> FetchAsync(string text, string lang, CancellationToken token)
    {
        CrashLog.Mark("tradução: consultando " + text);
        try
        {
            string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=" + Uri.EscapeDataString(lang) + "&dt=t&q=" + Uri.EscapeDataString(text);
            using HttpResponseMessage response = await Http.GetAsync(url, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array) return "";
            System.Text.StringBuilder sb = new();
            foreach (JsonElement segment in root[0].EnumerateArray())
                if (segment.ValueKind == JsonValueKind.Array && segment.GetArrayLength() > 0 && segment[0].ValueKind == JsonValueKind.String)
                    sb.Append(segment[0].GetString());
            return sb.ToString().Trim();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Writes what was looked up (after a batch, and when the app closes).</summary>
    public void Flush()
    {
        Dictionary<string, string> snapshot;
        lock (gate)
        {
            if (!dirty) return;
            dirty = false;
            snapshot = new Dictionary<string, string>(cache);
        }
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(snapshot));
        }
        catch
        {
            // no write permission: only for this session
        }
    }
}
