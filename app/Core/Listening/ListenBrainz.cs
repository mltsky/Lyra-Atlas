using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core.Listening;

/// <summary>
/// ListenBrainz: the song playing and the songs listened to (kept and sent later while offline). It signs in with the person's
/// user token (listenbrainz.org/settings): no password is involved, and the token is kept encrypted for this Windows user.
/// </summary>
public sealed class ListenBrainz
{
    private const string Endpoint = "https://api.listenbrainz.org/1/";
    private static readonly HttpClient Http = MakeHttp();
    private readonly AppConfig config;
    private readonly object gate = new();
    private readonly List<Listen> waiting = new();   // listens not sent yet (offline, or the server was busy)
    private bool sending;

    public ListenBrainz(AppConfig config)
    {
        this.config = config;
        LoadQueue();
        ListenLog.Added += OnListen;
    }

    private static HttpClient MakeHttp()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HtpcPlayer/1.0 (personal media player)");
        return http;
    }

    private static string QueueFile => Path.Combine(AppConfig.DataDir, "listenbrainz-queue.json");

    /// <summary>Signed in (a token was given and checked).</summary>
    public bool Connected => config.ListenBrainzToken.Length > 0 && Token.Length > 0;

    /// <summary>The last problem (for the settings row); "" when it went well.</summary>
    public string LastError { get; private set; } = "";

    /// <summary>Finds the song of the library by its file (the composer and the folder's category come from it).</summary>
    public Func<string, LibTrack?>? Lookup { get; set; }

    private string Token
    {
        get
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(config.ListenBrainzToken), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }   // (another Windows user's: signed in again)
        }
    }

    /// <summary>Signs in with a user token: it is checked with ListenBrainz and kept (encrypted). "" when it worked, else what went wrong.</summary>
    public async Task<string> SignInAsync(string token)
    {
        token = token.Trim();
        if (token.Length == 0) return "?";
        try
        {
            using HttpRequestMessage ask = new(HttpMethod.Get, Endpoint + "validate-token");
            ask.Headers.Authorization = new AuthenticationHeaderValue("Token", token);
            using HttpResponseMessage answer = await Http.SendAsync(ask).ConfigureAwait(false);
            string text = await answer.Content.ReadAsStringAsync().ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(text);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("valid", out JsonElement valid) || !valid.GetBoolean())
            {
                LastError = root.TryGetProperty("message", out JsonElement msg) ? msg.GetString() ?? "" : "invalid token";
                return LastError.Length > 0 ? LastError : "?";
            }
            config.ListenBrainzUser = root.TryGetProperty("user_name", out JsonElement name) ? name.GetString() ?? "" : "";
            config.ListenBrainzToken = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
            config.Save();
            LastError = "";
            _ = FlushAsync();
            return "";
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return ex.Message;
        }
    }

    public void SignOut()
    {
        config.ListenBrainzToken = "";
        config.Save();
    }

    private static Dictionary<string, object> Metadata(string artist, string title, string album, int seconds)
    {
        Dictionary<string, object> info = new() { ["media_player"] = "Lyra", ["submission_client"] = "Lyra", ["submission_client_version"] = typeof(ListenBrainz).Assembly.GetName().Version?.ToString(3) ?? "2.0.0" };
        if (seconds > 0) info["duration"] = seconds;
        Dictionary<string, object> meta = new() { ["artist_name"] = artist, ["track_name"] = title, ["additional_info"] = info };
        if (album.Length > 0) meta["release_name"] = album;
        return meta;
    }

    private async Task<HttpStatusCode?> PostAsync(string type, List<Dictionary<string, object>> payload)
    {
        try
        {
            string json = JsonSerializer.Serialize(new Dictionary<string, object> { ["listen_type"] = type, ["payload"] = payload });
            using HttpRequestMessage ask = new(HttpMethod.Post, Endpoint + "submit-listens") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            ask.Headers.Authorization = new AuthenticationHeaderValue("Token", Token);
            using HttpResponseMessage answer = await Http.SendAsync(ask).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.Unauthorized)
            {
                LastError = "token";
                config.ListenBrainzToken = "";   // (no longer valid: signed in again)
            }
            else if (!answer.IsSuccessStatusCode) LastError = ((int)answer.StatusCode).ToString();
            else LastError = "";
            return answer.StatusCode;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    /// <summary>"Now playing" (only while the song plays; not sent when ListenBrainz is off).</summary>
    public async Task NowPlayingAsync(string artist, string title, string album, int seconds, string url = "", string albumArtist = "")
    {
        if (!config.ListenBrainzScrobble || !Connected || artist.Length == 0 || title.Length == 0) return;
        artist = LastFm.PickNames(config, Lookup, url, artist, albumArtist).Artist;
        await PostAsync("playing_now", new() { new() { ["track_metadata"] = Metadata(artist, title, album, seconds) } }).ConfigureAwait(false);
    }

    private void OnListen(Listen one)
    {
        if (!config.ListenBrainzScrobble || !Connected || one.Artist.Length == 0 || one.Title.Length == 0) return;
        lock (gate)
        {
            waiting.Add(one);
            SaveQueue();
        }
        _ = FlushAsync();
    }

    /// <summary>Sends what is waiting (up to 100 at a time); what fails stays for the next try.</summary>
    public async Task FlushAsync()
    {
        if (!Connected) return;
        lock (gate)
        {
            if (sending || waiting.Count == 0) return;
            sending = true;
        }
        try
        {
            while (true)
            {
                List<Listen> batch;
                lock (gate) batch = waiting.Take(100).ToList();
                if (batch.Count == 0) break;
                List<Dictionary<string, object>> payload = new();
                foreach (Listen l in batch)
                {
                    string artist = LastFm.PickNames(config, Lookup, l.Url, l.Artist, l.AlbumArtist).Artist;
                    payload.Add(new() { ["listened_at"] = l.At, ["track_metadata"] = Metadata(artist, l.Title, l.Album, l.Seconds) });
                }
                HttpStatusCode? code = await PostAsync(batch.Count == 1 ? "single" : "import", payload).ConfigureAwait(false);
                // (offline, busy, or the token no longer works: tried again later; a batch the server calls invalid is dropped, or it would stay forever)
                if (code is not (HttpStatusCode.OK or HttpStatusCode.BadRequest)) break;
                lock (gate)
                {
                    waiting.RemoveAll(w => batch.Contains(w));
                    SaveQueue();
                }
            }
        }
        finally
        {
            lock (gate) sending = false;
        }
    }

    private void LoadQueue()
    {
        try
        {
            if (File.Exists(QueueFile))
                waiting.AddRange(JsonSerializer.Deserialize<List<Listen>>(File.ReadAllText(QueueFile)) ?? new List<Listen>());
        }
        catch
        {
            // damaged: starts empty
        }
    }

    private void SaveQueue()
    {
        try
        {
            if (waiting.Count == 0) File.Delete(QueueFile);
            else File.WriteAllText(QueueFile, JsonSerializer.Serialize(waiting));
        }
        catch
        {
            // not saved: it stays in memory
        }
    }
}
