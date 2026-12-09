using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// A genre's description: a short summary from Wikipedia (in the app's language, else English), kept in
/// genre-descriptions.json. One can be written by hand (kept as it is, never searched over) or searched again.
/// </summary>
public static class GenreInfo
{
    public sealed record Entry(string Text, bool Custom, string Source, DateTime When);

    private static readonly HttpClient Http = CreateHttp();
    private static Dictionary<string, Entry>? cache;
    private static readonly Dictionary<string, Task<Entry?>> running = new(StringComparer.OrdinalIgnoreCase);
    private static string FilePath => Path.Combine(AppConfig.DataDir, "genre-descriptions.json");

    private static HttpClient CreateHttp()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HtpcPlayer/1.0 (personal media player)");
        return http;
    }

    private static Dictionary<string, Entry> Cache
    {
        get
        {
            if (cache != null) return cache;
            try
            {
                cache = File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(FilePath)) ?? new()
                    : new();
            }
            catch (Exception ex)
            {
                CrashLog.Write("genre descriptions: reading", ex);
                cache = new();
            }
            cache = new Dictionary<string, Entry>(cache, StringComparer.OrdinalIgnoreCase);
            return cache;
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Cache, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            CrashLog.Write("genre descriptions: saving", ex);
        }
    }

    /// <summary>The description kept for a genre (null: none yet; "" : searched, nothing found).</summary>
    public static Entry? Known(string genre) => Cache.TryGetValue(genre.Trim(), out Entry? e) ? e : null;

    /// <summary>A description written by hand (empty: the written one removed, so it's searched again).</summary>
    public static void SetCustom(string genre, string text)
    {
        genre = genre.Trim();
        if (string.IsNullOrWhiteSpace(text)) Cache.Remove(genre);
        else Cache[genre] = new Entry(text.Trim(), true, "", DateTime.UtcNow);
        Save();
    }

    /// <summary>The description, searched when there's none yet (again: the kept one forgotten first; a written one stays).</summary>
    public static Task<Entry?> GetAsync(string genre, string language, bool again = false)
    {
        genre = genre.Trim();
        if (genre.Length == 0) return Task.FromResult<Entry?>(null);
        if (Known(genre) is Entry kept && (!again || kept.Custom)) return Task.FromResult<Entry?>(kept);
        if (running.TryGetValue(genre, out Task<Entry?>? busy)) return busy;
        Task<Entry?> task = SearchAsync(genre, language);
        running[genre] = task;
        _ = task.ContinueWith(_ => running.Remove(genre), TaskScheduler.FromCurrentSynchronizationContext());
        return task;
    }

    private static async Task<Entry?> SearchAsync(string genre, string language)
    {
        string lang = (language.Length >= 2 ? language[..2] : "en").ToLowerInvariant();
        // (a genre's article is usually "X (music)" or "X music"; the bare name may be something else, so its text must be
        // about music)
        string[] musicWords = { "music", "genre", "música", "musical", "género", "gênero", "style", "estilo" };
        foreach (string site in lang == "en" ? new[] { "en" } : new[] { lang, "en" })
        {
            string[] titles = site switch
            {
                "pt" => new[] { genre + " (gênero musical)", genre + " (música)", genre },
                "es" => new[] { genre + " (género musical)", genre + " (música)", genre },
                _ => new[] { genre + " (music)", genre + " (music genre)", genre + " music", genre },
            };
            foreach (string title in titles)
            {
                try
                {
                    string url = $"https://{site}.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(title.Replace(' ', '_'));
                    using HttpResponseMessage response = await Http.GetAsync(url);
                    if (!response.IsSuccessStatusCode) continue;
                    using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                    JsonElement root = doc.RootElement;
                    if (root.TryGetProperty("type", out JsonElement type) && type.GetString() == "disambiguation") continue;
                    string text = root.TryGetProperty("extract", out JsonElement ex) ? ex.GetString() ?? "" : "";
                    if (text.Length < 40) continue;
                    bool aboutMusic = title != genre || musicWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
                    if (!aboutMusic) continue;
                    string page = root.TryGetProperty("content_urls", out JsonElement links) && links.TryGetProperty("desktop", out JsonElement d)
                        && d.TryGetProperty("page", out JsonElement p) ? p.GetString() ?? "" : "";
                    Entry found = new(Shorten(text), false, page, DateTime.UtcNow);
                    Cache[genre] = found;
                    Save();
                    return found;
                }
                catch (Exception ex)
                {
                    CrashLog.Mark("genre description: " + title + ": " + ex.Message);
                    break;   // (no internet, or the site is down: not every title again)
                }
            }
        }
        Entry none = new("", false, "", DateTime.UtcNow);
        Cache[genre] = none;
        Save();
        return none;
    }

    /// <summary>The summary's first sentences, up to about 420 characters.</summary>
    private static string Shorten(string text)
    {
        text = text.Trim();
        if (text.Length <= 420) return text;
        int cut = text.LastIndexOf(". ", 420, StringComparison.Ordinal);
        return cut > 120 ? text[..(cut + 1)] : text[..420].TrimEnd() + "…";
    }
}
