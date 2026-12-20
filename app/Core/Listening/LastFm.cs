using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core.Listening;

/// <summary>
/// Last.fm: the song playing, the songs listened to (scrobbles, kept and sent later while offline), loved songs, and the
/// history imported. The person types their own API key and secret (last.fm/api/account/create) and signs in once: the
/// password is sent to Last.fm and never kept — only the session key it gives back, encrypted for this Windows user.
/// </summary>
public sealed class LastFm
{
    private const string Endpoint = "https://ws.audioscrobbler.com/2.0/";
    private static readonly HttpClient Http = MakeHttp();
    private readonly AppConfig config;
    private readonly object gate = new();
    private readonly List<Listen> waiting = new();   // listens not sent yet (offline, or Last.fm was down)
    private bool sending;

    public LastFm(AppConfig config)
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

    private static string QueueFile => Path.Combine(AppConfig.DataDir, "lastfm-queue.json");

    /// <summary>Signed in (a session key was given), with the key and secret still there.</summary>
    public bool Connected => config.LastFmSession.Length > 0 && HasKey;

    /// <summary>The key and secret in use: the person's own if given, else the app's (LastFmApp).</summary>
    public string Key => config.LastFmKey.Trim().Length > 0 && config.LastFmSecret.Trim().Length > 0 ? config.LastFmKey.Trim() : LastFmApp.Key;
    private string Secret => config.LastFmKey.Trim().Length > 0 && config.LastFmSecret.Trim().Length > 0 ? config.LastFmSecret.Trim() : LastFmApp.Secret;
    public bool HasKey => Key.Length > 0 && Secret.Length > 0;

    /// <summary>The last problem (for the settings row); "" when it went well.</summary>
    public string LastError { get; private set; } = "";

    private string Session
    {
        get
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(config.LastFmSession), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }   // (another Windows user's: signed in again)
        }
    }

    private static string Sign(SortedDictionary<string, string> p, string secret)
    {
        StringBuilder text = new();
        foreach (KeyValuePair<string, string> kv in p) text.Append(kv.Key).Append(kv.Value);
        text.Append(secret);
        return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    private async Task<JsonDocument?> CallAsync(string method, Dictionary<string, string> args, bool signed, bool post)
    {
        SortedDictionary<string, string> p = new(args, StringComparer.Ordinal) { ["method"] = method, ["api_key"] = Key };
        if (signed) p["api_sig"] = Sign(p, Secret);
        p["format"] = "json";
        try
        {
            HttpResponseMessage answer;
            if (post) answer = await Http.PostAsync(Endpoint, new FormUrlEncodedContent(p)).ConfigureAwait(false);
            else answer = await Http.GetAsync(Endpoint + "?" + string.Join("&", p.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)))).ConfigureAwait(false);
            string text = await answer.Content.ReadAsStringAsync().ConfigureAwait(false);
            JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("error", out JsonElement code))
            {
                LastError = doc.RootElement.TryGetProperty("message", out JsonElement msg) ? msg.GetString() ?? "" : "error " + code.GetInt32();
                // (the key or the session no longer works: 4 sign-in, 9 session, 10 key, 26 key suspended)
                if (code.GetInt32() is 9) config.LastFmSession = "";
                doc.Dispose();
                return null;
            }
            LastError = "";
            return doc;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    /// <summary>Signs in: the session key is kept (encrypted), the password is not. "" when it worked, else what went wrong.</summary>
    public async Task<string> SignInAsync(string user, string password)
    {
        using JsonDocument? doc = await CallAsync("auth.getMobileSession", new Dictionary<string, string> { ["username"] = user.Trim(), ["password"] = password }, true, true);
        if (doc == null) return LastError.Length > 0 ? LastError : "?";
        string? key = doc.RootElement.GetProperty("session").GetProperty("key").GetString();
        if (string.IsNullOrEmpty(key)) return "?";
        config.LastFmUser = doc.RootElement.GetProperty("session").GetProperty("name").GetString() ?? user.Trim();
        config.LastFmSession = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        config.Save();
        _ = FlushAsync();
        return "";
    }

    public void SignOut()
    {
        config.LastFmSession = "";
        config.Save();
    }

    /// <summary>"Now playing" (only while the song plays; not sent when scrobbling is off).</summary>
    public async Task NowPlayingAsync(string artist, string title, string album, int seconds, string url = "", string albumArtist = "")
    {
        if (!config.LastFmScrobble || !Connected || artist.Length == 0 || title.Length == 0) return;
        (artist, string sentAlbumArtist) = Names(url, artist, albumArtist);
        Dictionary<string, string> p = new() { ["artist"] = artist, ["track"] = title, ["sk"] = Session };
        if (sentAlbumArtist.Length > 0) p["albumArtist"] = sentAlbumArtist;
        if (album.Length > 0) p["album"] = album;
        if (seconds > 0) p["duration"] = seconds.ToString();
        (await CallAsync("track.updateNowPlaying", p, true, true))?.Dispose();
    }

    /// <summary>Finds the song of the library by its file (the composer and the folder's category come from it).</summary>
    public Func<string, LibTrack?>? Lookup { get; set; }

    /// <summary>The artist and album artist to send (Settings › Listening): the song's artist, the album artist, or both fields; a song
    /// of a Classical folder with a composer is sent with the composer as the artist, when that is on.</summary>
    private (string Artist, string AlbumArtist) Names(string url, string artist, string albumArtist) => PickNames(config, Lookup, url, artist, albumArtist);

    /// <summary>The same choice for every service that is told the listens (Last.fm, ListenBrainz).</summary>
    public static (string Artist, string AlbumArtist) PickNames(AppConfig config, Func<string, LibTrack?>? lookup, string url, string artist, string albumArtist)
    {
        string sent = artist, field = albumArtist;
        switch (config.LastFmArtist)
        {
            case "track": field = ""; break;
            case "album": if (albumArtist.Length > 0) sent = albumArtist; field = ""; break;
        }
        if (config.LastFmComposerClassical && url.Length > 0 && lookup?.Invoke(url) is LibTrack song
            && song.Category == "classical" && song.Composer.Length > 0)
        {
            sent = song.Composer;
            field = config.LastFmArtist == "both" ? albumArtist : "";
        }
        return (sent, field);
    }

    private void OnListen(Listen one)
    {
        if (!config.LastFmScrobble || !Connected || one.Artist.Length == 0 || one.Title.Length == 0) return;
        lock (gate)
        {
            waiting.Add(one);
            SaveQueue();
        }
        _ = FlushAsync();
    }

    /// <summary>Sends what is waiting (up to 50 at a time); what fails stays for the next try.</summary>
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
                lock (gate) batch = waiting.Take(50).ToList();
                if (batch.Count == 0) break;
                Dictionary<string, string> p = new() { ["sk"] = Session };
                for (int i = 0; i < batch.Count; i++)
                {
                    (string sentArtist, string sentAlbumArtist) = Names(batch[i].Url, batch[i].Artist, batch[i].AlbumArtist);
                    p[$"artist[{i}]"] = sentArtist;
                    p[$"track[{i}]"] = batch[i].Title;
                    p[$"timestamp[{i}]"] = batch[i].At.ToString();
                    if (batch[i].Album.Length > 0) p[$"album[{i}]"] = batch[i].Album;
                    if (sentAlbumArtist.Length > 0) p[$"albumArtist[{i}]"] = sentAlbumArtist;
                }
                using JsonDocument? doc = await CallAsync("track.scrobble", p, true, true);
                if (doc == null) break;   // offline, or refused: tried again with the next listen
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

    /// <summary>A song loved (or not any more) on Last.fm too.</summary>
    public async Task LoveAsync(string artist, string title, bool love, string url = "", string albumArtist = "")
    {
        if (!config.LastFmLove || !Connected || artist.Length == 0 || title.Length == 0) return;
        artist = Names(url, artist, albumArtist).Artist;
        (await CallAsync(love ? "track.love" : "track.unlove", new Dictionary<string, string> { ["artist"] = artist, ["track"] = title, ["sk"] = Session }, true, true))?.Dispose();
    }

    /// <summary>
    /// Brings the person's Last.fm history into the listening history (the listens already there are not doubled).
    /// progress gets the pages done and the total; the answer is how many listens were new (-1: it failed).
    /// </summary>
    public async Task<int> ImportAsync(Action<int, int>? progress, CancellationToken cancel)
    {
        if (!HasKey || config.LastFmUser.Length == 0) return -1;
        int page = 1, pages = 1, added = 0;
        while (page <= pages && !cancel.IsCancellationRequested)
        {
            using JsonDocument? doc = await CallAsync("user.getRecentTracks", new Dictionary<string, string> { ["user"] = config.LastFmUser, ["limit"] = "200", ["page"] = page.ToString() }, false, false);
            if (doc == null) return added > 0 ? added : -1;
            JsonElement recent = doc.RootElement.GetProperty("recenttracks");
            if (recent.TryGetProperty("@attr", out JsonElement attr) && int.TryParse(attr.GetProperty("totalPages").GetString(), out int total)) pages = total;
            List<Listen> got = new();
            if (recent.TryGetProperty("track", out JsonElement tracks) && tracks.ValueKind == JsonValueKind.Array)
                foreach (JsonElement t in tracks.EnumerateArray())
                {
                    if (!t.TryGetProperty("date", out JsonElement date) || !long.TryParse(date.GetProperty("uts").GetString(), out long at)) continue;   // (the one playing now has no date)
                    got.Add(new Listen
                    {
                        At = at, From = "lastfm",
                        Title = t.GetProperty("name").GetString() ?? "",
                        Artist = t.GetProperty("artist").GetProperty("#text").GetString() ?? "",
                        Album = t.TryGetProperty("album", out JsonElement al) ? al.GetProperty("#text").GetString() ?? "" : "",
                    });
                }
            added += ListenLog.AddMany(got);
            progress?.Invoke(page, pages);
            page++;
            try { await Task.Delay(250, cancel).ConfigureAwait(false); }   // (gently: Last.fm asks for about 5 calls a second at most)
            catch (OperationCanceledException) { break; }
        }
        return added;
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
