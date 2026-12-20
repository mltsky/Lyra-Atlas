using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core.Listening;

/// <summary>
/// Discord Rich Presence: the song playing (title, artist, cover, time elapsed) on the person's Discord profile, taken down
/// while paused or stopped. It talks to the Discord app running on this computer (a local pipe), with the person's own
/// application ID (discord.com/developers/applications); nothing about the song leaves the computer except the cover's look-up
/// (the album's name sent to Deezer to find a picture Discord can show).
/// </summary>
public sealed class DiscordPresence : IDisposable
{
    private readonly AppConfig config;
    private readonly SemaphoreSlim one = new(1, 1);
    private readonly Dictionary<string, string> covers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private NamedPipeClientStream? pipe;
    private string connectedTo = "";
    private DateTime retryAfter = DateTime.MinValue;

    public DiscordPresence(AppConfig config) => this.config = config;

    /// <summary>Why it is not showing (for the settings row), "" when it is or there is nothing to say.</summary>
    public string Problem { get; private set; } = "";

    /// <summary>The song playing, or nothing (paused, stopped, or the setting off: the presence is taken down).</summary>
    public async Task UpdateAsync(string title, string artist, string album, bool playing, double positionMs, byte[]? art = null, string line = "")
    {
        bool want = config.DiscordPresence && config.DiscordAppId.Trim().Length >= 15 && playing && title.Length > 0;
        if (!want && pipe == null) return;
        await one.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!want)
            {
                if (pipe != null) await SendActivityAsync(null).ConfigureAwait(false);
                if (!config.DiscordPresence) Close();
                return;
            }
            string coverUrl = await CoverAsync(artist, album, art).ConfigureAwait(false);
            long start = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)(positionMs / 1000);
            Dictionary<string, object> activity = new()
            {
                ["type"] = 2,   // "Listening to"
                ["status_display_type"] = 2,   // (the line under the user's name in the member list is the details line; the profile still says "Listening to Lyra")
                ["details"] = Pad(line.Length > 0 ? line : artist.Length > 0 ? artist + " - " + title : title),
                ["timestamps"] = new Dictionary<string, object> { ["start"] = start },
            };
            if (coverUrl.Length > 0)
                activity["assets"] = new Dictionary<string, object> { ["large_image"] = coverUrl, ["large_text"] = Pad(album.Length > 0 ? album : title) };
            await SendActivityAsync(activity).ConfigureAwait(false);
        }
        finally
        {
            one.Release();
        }
    }

    // (Discord wants two characters at least, and no more than 128)
    private static string Pad(string text) => text.Length < 2 ? text + " " : text.Length > 128 ? text[..127] + "…" : text;

    private static string CoversFile => Path.Combine(AppConfig.DataDir, "discord-covers.json");
    private bool coversRead;

    private void ReadCovers()
    {
        if (coversRead) return;
        coversRead = true;
        try
        {
            if (File.Exists(CoversFile))
                foreach (KeyValuePair<string, string> kv in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(CoversFile)) ?? new()) covers[kv.Key] = kv.Value;
        }
        catch
        {
            // damaged: looked up again
        }
    }

    private void SaveCovers()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(CoversFile, JsonSerializer.Serialize(covers.Where(kv => kv.Value.Length > 0).ToDictionary(kv => kv.Key, kv => kv.Value)));
        }
        catch
        {
            // not kept
        }
    }

    /// <summary>The cover Discord shows: the album's own picture uploaded to Imgur once (when the person gave a client ID), else what Deezer has.</summary>
    private async Task<string> CoverAsync(string artist, string album, byte[]? art)
    {
        if (album.Length == 0) return "";
        ReadCovers();
        string key = artist + "|" + album;
        if (covers.TryGetValue(key, out string? known) && known.Length > 0) return known;
        string url = "";
        string imgur = config.ImgurClientId.Trim();
        if (imgur.Length > 0 && art != null && art.Length > 0)
        {
            try
            {
                using HttpRequestMessage request = new(HttpMethod.Post, "https://api.imgur.com/3/image");
                request.Headers.TryAddWithoutValidation("Authorization", "Client-ID " + imgur);
                request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["image"] = Convert.ToBase64String(art), ["type"] = "base64", ["title"] = album });
                using HttpClient upload = new() { Timeout = TimeSpan.FromSeconds(20) };
                using HttpResponseMessage answer = await upload.SendAsync(request).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("data", out JsonElement data) && data.TryGetProperty("link", out JsonElement link)) url = link.GetString() ?? "";
            }
            catch
            {
                // no Imgur: Deezer below
            }
        }
        if (url.Length == 0) try
        {
            using HttpResponseMessage answer = await Http.GetAsync("https://api.deezer.com/search/album?limit=1&q=" + Uri.EscapeDataString($"artist:\"{artist}\" album:\"{album}\"")).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("data", out JsonElement list) && list.GetArrayLength() > 0)
                url = list[0].TryGetProperty("cover_big", out JsonElement big) ? big.GetString() ?? "" : "";
        }
        catch
        {
            // no cover: the song shows without one
        }
        covers[key] = url;
        if (url.Length > 0) SaveCovers();
        return url;
    }

    private async Task<bool> ConnectAsync()
    {
        string id = config.DiscordAppId.Trim();
        if (pipe is { IsConnected: true } && connectedTo == id) return true;
        Close();
        if (DateTime.UtcNow < retryAfter) return false;
        retryAfter = DateTime.UtcNow.AddSeconds(15);
        for (int n = 0; n < 10; n++)
        {
            NamedPipeClientStream trial = new(".", "discord-ipc-" + n, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                using CancellationTokenSource limit = new(800);
                await trial.ConnectAsync(limit.Token).ConfigureAwait(false);
            }
            catch
            {
                trial.Dispose();
                continue;
            }
            try
            {
                pipe = trial;
                await WriteAsync(0, JsonSerializer.Serialize(new { v = 1, client_id = id })).ConfigureAwait(false);
                (int op, string text) = await ReadAsync().ConfigureAwait(false);
                if (op == 1 && text.Contains("\"READY\"", StringComparison.Ordinal))
                {
                    connectedTo = id;
                    Problem = "";
                    return true;
                }
                Problem = text.Contains("Invalid Client ID", StringComparison.OrdinalIgnoreCase) ? "id" : "?";
            }
            catch
            {
                Problem = "?";
            }
            Close();
            return false;
        }
        Problem = "app";   // Discord isn't running (or not on this computer)
        return false;
    }

    private async Task SendActivityAsync(Dictionary<string, object>? activity)
    {
        if (!await ConnectAsync().ConfigureAwait(false)) return;
        try
        {
            string payload = JsonSerializer.Serialize(new
            {
                cmd = "SET_ACTIVITY",
                args = new { pid = Environment.ProcessId, activity },
                nonce = Guid.NewGuid().ToString(),
            });
            await WriteAsync(1, payload).ConfigureAwait(false);
            await ReadAsync().ConfigureAwait(false);   // (its answer: read so the pipe doesn't fill up)
        }
        catch
        {
            Close();   // (Discord closed: tried again with the next song)
        }
    }

    private async Task WriteAsync(int op, string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        byte[] frame = new byte[8 + body.Length];
        BitConverter.GetBytes(op).CopyTo(frame, 0);
        BitConverter.GetBytes(body.Length).CopyTo(frame, 4);
        body.CopyTo(frame, 8);
        await pipe!.WriteAsync(frame).ConfigureAwait(false);
        await pipe.FlushAsync().ConfigureAwait(false);
    }

    private async Task<(int, string)> ReadAsync()
    {
        byte[] head = new byte[8];
        using CancellationTokenSource limit = new(3000);
        await pipe!.ReadExactlyAsync(head, limit.Token).ConfigureAwait(false);
        int op = BitConverter.ToInt32(head, 0), len = BitConverter.ToInt32(head, 4);
        if (len < 0 || len > 1 << 20) throw new IOException("frame");
        byte[] body = new byte[len];
        await pipe.ReadExactlyAsync(body, limit.Token).ConfigureAwait(false);
        return (op, Encoding.UTF8.GetString(body));
    }

    private void Close()
    {
        try { pipe?.Dispose(); } catch { /* closed */ }
        pipe = null;
        connectedTo = "";
    }

    public void Dispose()
    {
        // (taken down when the app ends: Discord also does it when the pipe closes)
        Close();
    }
}
