using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>An artist's country, years and kind of music, as TheAudioDB has them (kept in the data folder: asked once).</summary>
public sealed class ArtistFact
{
    public string Country { get; set; } = "";
    public string Formed { get; set; } = "";    // the year the band formed, or the person was born
    public string Ended { get; set; } = "";     // disbanded or died
    public bool Person { get; set; }            // born/died rather than formed/disbanded
    public string Style { get; set; } = "";
    public string Genre { get; set; } = "";
    public long Checked { get; set; }
}

public static class ArtistFacts
{
    private static readonly HttpClient Http = MakeHttp();
    private static readonly object Gate = new();
    private static Dictionary<string, ArtistFact>? known;
    private static string FilePath => Path.Combine(AppConfig.DataDir, "artist-facts.json");

    private static HttpClient MakeHttp()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HtpcPlayer/1.0 (personal media player)");
        return http;
    }

    private static Dictionary<string, ArtistFact> Known()
    {
        if (known != null) return known;
        known = new Dictionary<string, ArtistFact>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FilePath))
                known = new Dictionary<string, ArtistFact>(JsonSerializer.Deserialize<Dictionary<string, ArtistFact>>(File.ReadAllText(FilePath)) ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            // damaged: asked again
        }
        return known;
    }

    /// <summary>The artist's facts (null: none found, or offline; an artist found to have none is not asked again for 30 days).</summary>
    public static async Task<ArtistFact?> GetAsync(string artist, string apiKey)
    {
        string name = artist.Trim();
        if (name.Length == 0) return null;
        lock (Gate)
        {
            if (Known().TryGetValue(name, out ArtistFact? have) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - have.Checked < 30L * 86400)
                return have.Country.Length + have.Formed.Length + have.Genre.Length == 0 ? null : have;
        }
        foreach (string key in new[] { apiKey.Trim(), "123" })
        {
            if (key.Length == 0) continue;
            try
            {
                using HttpResponseMessage answer = await Http.GetAsync($"https://www.theaudiodb.com/api/v1/json/{key}/search.php?s={Uri.EscapeDataString(name)}").ConfigureAwait(false);
                if (!answer.IsSuccessStatusCode) continue;
                using JsonDocument doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
                ArtistFact fact = new() { Checked = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                if (doc.RootElement.TryGetProperty("artists", out JsonElement list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
                {
                    JsonElement a = list[0];
                    string Get(string field) => a.TryGetProperty(field, out JsonElement v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
                    fact.Country = Get("strCountry");
                    string born = Get("intBornYear");
                    fact.Person = born.Length > 0 && born != "0";
                    fact.Formed = fact.Person ? born : Get("intFormedYear");
                    fact.Ended = fact.Person ? Get("intDiedYear") : Get("intDisbandedYear");
                    if (fact.Formed == "0") fact.Formed = "";
                    if (fact.Ended == "0") fact.Ended = "";
                    fact.Genre = Get("strGenre");
                    fact.Style = Get("strStyle");
                }
                lock (Gate)
                {
                    Known()[name] = fact;
                    try
                    {
                        Directory.CreateDirectory(AppConfig.DataDir);
                        File.WriteAllText(FilePath, JsonSerializer.Serialize(Known()));
                    }
                    catch
                    {
                        // not kept: asked again next time
                    }
                }
                return fact.Country.Length + fact.Formed.Length + fact.Genre.Length == 0 ? null : fact;
            }
            catch
            {
                // offline, or the key refused: the next one
            }
        }
        return null;
    }
}
