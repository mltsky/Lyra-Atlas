using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Lyrics from the internet, synced (LRC) when a source has them: LRCLIB, NetEase Cloud Music, Musixmatch, QQ Music,
/// Kugou, Megalobiz, Genius and lyrics.ovh. Only LRCLIB is an open API; the others are the services' own web endpoints
/// and may stop working at any time, so every source fails quietly and the next one is tried.
/// </summary>
public static class LyricsFinder
{
    /// <summary>Every source, in the default order (synced sources first).</summary>
    public static readonly string[] AllSources = { "lrclib", "netease", "musixmatch", "qqmusic", "kugou", "megalobiz", "genius", "lyricsovh" };

    public static string SourceName(string id) => id switch
    {
        "lrclib" => "LRCLIB",
        "netease" => "NetEase Cloud Music",
        "musixmatch" => "Musixmatch",
        "qqmusic" => "QQ Music",
        "kugou" => "Kugou",
        "megalobiz" => "Megalobiz",
        "genius" => "Genius",
        "lyricsovh" => "lyrics.ovh",
        _ => id,
    };

    public sealed record Query(string Title, string Artist, string Album, double Seconds);

    /// <summary>One version found. <see cref="Instrumental"/>: the source says the song has no words.</summary>
    public sealed record Found(string Source, string Text, bool Synced, bool Instrumental, double Score);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        HttpClient c = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        return c;
    }

    private static async Task<string?> GetText(string url, CancellationToken token, params (string Name, string Value)[] headers)
    {
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            foreach ((string name, string value) in headers) request.Headers.TryAddWithoutValidation(name, value);
            using HttpResponseMessage response = await Http.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<JsonElement?> GetJson(string url, CancellationToken token, params (string Name, string Value)[] headers)
    {
        string? text = await GetText(url, token, headers).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    private static string Q(string s) => Uri.EscapeDataString(s);

    // ================================================================ finding

    /// <summary>
    /// The best lyrics, trying the sources in order: the first synced version wins; plain text is kept in case no source
    /// has synced ones (or taken at once when <paramref name="preferSynced"/> is off). Null when nothing was found; a
    /// result with <see cref="Found.Instrumental"/> when a source says there are no words.
    /// </summary>
    public static async Task<Found?> Best(Query q, IReadOnlyList<string> sources, bool preferSynced, CancellationToken token)
    {
        Found? plain = null;
        bool instrumental = false;
        foreach (string source in sources)
        {
            token.ThrowIfCancellationRequested();
            List<Found> found = await FromSource(source, q, token).ConfigureAwait(false);
            if (found.Any(f => f.Instrumental)) instrumental = true;
            Found? synced = found.Where(f => f.Synced && !f.Instrumental).OrderByDescending(f => f.Score).FirstOrDefault();
            if (synced != null) return synced;
            Found? text = found.Where(f => !f.Instrumental && f.Text.Length > 0).OrderByDescending(f => f.Score).FirstOrDefault();
            if (text != null)
            {
                if (!preferSynced) return text;
                plain ??= text;
            }
        }
        if (plain != null) return plain;
        return instrumental ? new Found("", "", false, true, 1) : null;
    }

    /// <summary>Every version every source has (at the same time), synced first, the closest matches first.</summary>
    public static async Task<List<Found>> All(Query q, IReadOnlyList<string> sources, CancellationToken token)
    {
        List<Task<List<Found>>> tasks = sources.Select(s => FromSource(s, q, token)).ToList();
        List<Found>[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        HashSet<string> seen = new();
        return results.SelectMany(r => r).Where(f => !f.Instrumental && f.Text.Length > 0 && seen.Add(Normalize(f.Text)))
                      .OrderByDescending(f => f.Synced).ThenByDescending(f => f.Score).ToList();
    }

    private static string Normalize(string text) => Regex.Replace(Regex.Replace(text, @"\[[^\]]*\]", ""), @"\s+", " ").Trim().ToLowerInvariant();

    public static async Task<List<Found>> FromSource(string source, Query q, CancellationToken token)
    {
        if (q.Title.Trim().Length == 0) return new();
        try
        {
            List<Found> list = source switch
            {
                "lrclib" => await LrcLib(q, token).ConfigureAwait(false),
                "netease" => await NetEase(q, token).ConfigureAwait(false),
                "musixmatch" => await Musixmatch(q, token).ConfigureAwait(false),
                "qqmusic" => await QqMusic(q, token).ConfigureAwait(false),
                "kugou" => await Kugou(q, token).ConfigureAwait(false),
                "megalobiz" => await Megalobiz(q, token).ConfigureAwait(false),
                "genius" => await Genius(q, token).ConfigureAwait(false),
                "lyricsovh" => await LyricsOvh(q, token).ConfigureAwait(false),
                _ => new(),
            };
            return list.Select(f => f with { Text = Tidy(f.Text), Synced = f.Synced && IsSynced(f.Text) }).ToList();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("letras (" + source + "): " + ex.Message);
            return new();
        }
    }

    /// <summary>Lyrics with timestamps on most lines ([01:23.45]).</summary>
    public static bool IsSynced(string text) =>
        Regex.Matches(text, @"^\s*\[\d{1,3}:\d{2}(?:[.:]\d{1,3})?\]", RegexOptions.Multiline).Count >= 3;

    private static string Tidy(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n', ' ', '﻿');

    // ================================================================ matching

    /// <summary>How well a found song fits (0 to 1); 0 when the title or the length is clearly another song's.</summary>
    private static double Fit(Query q, string title, string artist, double seconds)
    {
        double t = MusicBrainzLookup.Likeness(q.Title, title);
        double a = q.Artist.Length == 0 || artist.Length == 0 ? 0.5 : MusicBrainzLookup.Likeness(q.Artist, artist);
        double diff = q.Seconds > 0 && seconds > 0 ? Math.Abs(q.Seconds - seconds) : -1;
        if (diff > 12) return 0;
        double d = diff < 0 ? 0.5 : diff <= 2 ? 1 : diff <= 5 ? 0.7 : 0.3;
        // a title in another script (a romanized one here, the original there) can still match by artist and length
        if (t < 0.7 && !(a >= 0.8 && diff >= 0 && diff <= 2)) return 0;
        if (a < 0.4 && !(t >= 0.9 && diff >= 0 && diff <= 3)) return 0;
        return 0.5 * t + 0.3 * a + 0.2 * d;
    }

    private static string Search(Query q) => (q.Artist.Length > 0 ? MusicBrainzLookup.MainArtist(q.Artist) + " " : "") + q.Title;

    // ================================================================ the sources

    private static async Task<List<Found>> LrcLib(Query q, CancellationToken token)
    {
        List<Found> list = new();
        string url = "https://lrclib.net/api/get?track_name=" + Q(q.Title) + "&artist_name=" + Q(q.Artist)
                   + (q.Album.Length > 0 ? "&album_name=" + Q(q.Album) : "") + (q.Seconds > 0 ? "&duration=" + Math.Round(q.Seconds).ToString(CultureInfo.InvariantCulture) : "");
        if (await GetJson(url, token, ("Lrclib-Client", "Lyra (https://github.com/htpc-player)")).ConfigureAwait(false) is JsonElement hit && hit.ValueKind == JsonValueKind.Object)
            AddLrcLib(list, hit, 1);
        if (list.Count == 0)
        {
            JsonElement? search = await GetJson("https://lrclib.net/api/search?track_name=" + Q(q.Title) + "&artist_name=" + Q(q.Artist), token).ConfigureAwait(false);
            if (search is JsonElement arr && arr.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in arr.EnumerateArray().Take(10))
                {
                    double fit = Fit(q, item.Str("trackName") ?? "", item.Str("artistName") ?? "", item.Num("duration"));
                    if (fit > 0) AddLrcLib(list, item, fit);
                }
        }
        return list.OrderByDescending(f => f.Score).Take(3).ToList();
    }

    private static void AddLrcLib(List<Found> list, JsonElement item, double score)
    {
        if (item.Bool("instrumental")) { list.Add(new Found("lrclib", "", false, true, score)); return; }
        string synced = item.Str("syncedLyrics") ?? "", plain = item.Str("plainLyrics") ?? "";
        if (synced.Length > 0) list.Add(new Found("lrclib", synced, true, false, score));
        else if (plain.Length > 0) list.Add(new Found("lrclib", plain, false, false, score));
    }

    private static async Task<List<Found>> NetEase(Query q, CancellationToken token)
    {
        (string, string) referer = ("Referer", "https://music.163.com/");
        JsonElement? search = await GetJson("https://music.163.com/api/search/get/web?type=1&offset=0&limit=10&s=" + Q(Search(q)), token, referer).ConfigureAwait(false);
        List<Found> list = new();
        if (search?.Obj("result") is not JsonElement result) return list;
        var songs = result.Arr("songs").Select(s => (Id: (long)s.Num("id"), Fit: Fit(q, s.Str("name") ?? "",
                               string.Join(" ", s.Arr("artists").Select(a => a.Str("name") ?? "")), s.Num("duration") / 1000)))
                          .Where(s => s.Fit > 0).OrderByDescending(s => s.Fit).Take(2).ToList();
        foreach ((long id, double fit) in songs)
        {
            JsonElement? lyric = await GetJson($"https://music.163.com/api/song/lyric?id={id}&lv=1&kv=1&tv=-1", token, referer).ConfigureAwait(false);
            if (lyric is not JsonElement l) continue;
            if (l.Bool("pureMusic") || l.Bool("nolyric")) { list.Add(new Found("netease", "", false, true, fit)); continue; }
            string text = l.Obj("lrc")?.Str("lyric") ?? "";
            if (text.Trim().Length > 0) list.Add(new Found("netease", text, IsSynced(text), false, fit));
        }
        return list;
    }

    private static string? musixmatchToken;
    private static DateTime musixmatchPause = DateTime.MinValue;
    private static readonly SemaphoreSlim MusixmatchGate = new(1, 1);

    private static async Task<List<Found>> Musixmatch(Query q, CancellationToken token)
    {
        List<Found> list = new();
        if (DateTime.UtcNow < musixmatchPause) return list;
        (string, string) cookie = ("Cookie", "AWSELB=0; AWSELBCORS=0");
        (string, string) authority = ("authority", "apic-desktop.musixmatch.com");
        await MusixmatchGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (musixmatchToken == null)
            {
                JsonElement? t = await GetJson("https://apic-desktop.musixmatch.com/ws/1.1/token.get?app_id=web-desktop-app-v1.0&user_language=en&t="
                                               + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture), token, cookie, authority).ConfigureAwait(false);
                string? value = t?.Obj("message")?.Obj("body")?.Str("user_token");
                if (string.IsNullOrEmpty(value) || value.StartsWith("UpgradeOnly", StringComparison.Ordinal))
                {
                    musixmatchPause = DateTime.UtcNow.AddMinutes(30);   // it asked for a captcha: rest a while
                    return list;
                }
                musixmatchToken = value;
            }
        }
        finally
        {
            MusixmatchGate.Release();
        }
        string seconds = q.Seconds > 0 ? Math.Round(q.Seconds).ToString(CultureInfo.InvariantCulture) : "";
        string url = "https://apic-desktop.musixmatch.com/ws/1.1/macro.subtitles.get?format=json&namespace=lyrics_richsynched&subtitle_format=lrc&app_id=web-desktop-app-v1.0"
                   + "&q_album=" + Q(q.Album) + "&q_artist=" + Q(q.Artist) + "&q_artists=" + Q(q.Artist) + "&q_track=" + Q(q.Title)
                   + "&q_duration=" + seconds + "&f_subtitle_length=" + seconds + "&usertoken=" + Q(musixmatchToken);
        JsonElement? macro = (await GetJson(url, token, cookie, authority).ConfigureAwait(false))?.Obj("message")?.Obj("body")?.Obj("macro_calls");
        if (macro is not JsonElement calls)
        {
            musixmatchToken = null;   // an old token: a new one next time
            return list;
        }
        JsonElement? track = calls.Obj("matcher.track.get")?.Obj("message")?.Obj("body")?.Obj("track");
        if (track is not JsonElement tr) return list;
        double fit = Fit(q, tr.Str("track_name") ?? "", tr.Str("artist_name") ?? "", tr.Num("track_length"));
        if (fit <= 0) return list;
        if ((int)tr.Num("instrumental") == 1) { list.Add(new Found("musixmatch", "", false, true, fit)); return list; }
        string synced = calls.Obj("track.subtitles.get")?.Obj("message")?.Obj("body")?.Arr("subtitle_list").FirstOrDefault().Obj("subtitle")?.Str("subtitle_body") ?? "";
        if (synced.Length > 0) list.Add(new Found("musixmatch", synced, true, false, fit));
        string plain = calls.Obj("track.lyrics.get")?.Obj("message")?.Obj("body")?.Obj("lyrics")?.Str("lyrics_body") ?? "";
        plain = Regex.Replace(plain, @"\n\*{5,}.*$", "", RegexOptions.Singleline);   // the free API's "not for commercial use" footer
        if (synced.Length == 0 && plain.Trim().Length > 0) list.Add(new Found("musixmatch", plain, false, false, fit));
        return list;
    }

    private static async Task<List<Found>> QqMusic(Query q, CancellationToken token)
    {
        (string, string) referer = ("Referer", "https://y.qq.com/");
        JsonElement? search = await GetJson("https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&p=1&n=10&cr=1&w=" + Q(Search(q)), token, referer).ConfigureAwait(false);
        List<Found> list = new();
        if (search?.Obj("data")?.Obj("song") is not JsonElement song) return list;
        var songs = song.Arr("list").Select(s => (Mid: s.Str("songmid") ?? s.Str("mid") ?? "", Fit: Fit(q, s.Str("songname") ?? s.Str("name") ?? "",
                              string.Join(" ", s.Arr("singer").Select(a => a.Str("name") ?? "")), s.Num("interval"))))
                        .Where(s => s.Mid.Length > 0 && s.Fit > 0).OrderByDescending(s => s.Fit).Take(2).ToList();
        foreach ((string mid, double fit) in songs)
        {
            JsonElement? lyric = await GetJson("https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?format=json&nobase64=1&g_tk=5381&songmid=" + Q(mid), token, referer).ConfigureAwait(false);
            string text = lyric?.Str("lyric") ?? "";
            if (text.Length > 0 && !text.Contains('[') && Regex.IsMatch(text, "^[A-Za-z0-9+/=]+$"))
            {
                try { text = Encoding.UTF8.GetString(Convert.FromBase64String(text)); }
                catch { text = ""; }
            }
            text = WebUtility.HtmlDecode(text);
            if (text.Trim().Length > 0 && !text.Contains("此歌曲为没有填词的纯音乐", StringComparison.Ordinal))
                list.Add(new Found("qqmusic", text, IsSynced(text), false, fit));
        }
        return list;
    }

    private static async Task<List<Found>> Kugou(Query q, CancellationToken token)
    {
        string ms = q.Seconds > 0 ? Math.Round(q.Seconds * 1000).ToString(CultureInfo.InvariantCulture) : "";
        JsonElement? search = await GetJson("https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&hash=&duration=" + ms + "&keyword=" + Q(Search(q)), token).ConfigureAwait(false);
        List<Found> list = new();
        if (search is not JsonElement s) return list;
        foreach (JsonElement c in s.Arr("candidates").Take(2))
        {
            double fit = Fit(q, c.Str("song") ?? "", c.Str("singer") ?? "", c.Num("duration") / 1000);
            if (fit <= 0) continue;
            JsonElement? download = await GetJson("https://lyrics.kugou.com/download?ver=1&client=pc&fmt=lrc&charset=utf8&id=" + Q(c.Str("id") ?? "")
                                                  + "&accesskey=" + Q(c.Str("accesskey") ?? ""), token).ConfigureAwait(false);
            string content = download?.Str("content") ?? "";
            if (content.Length == 0) continue;
            string text;
            try { text = Encoding.UTF8.GetString(Convert.FromBase64String(content)); }
            catch { continue; }
            if (text.Trim().Length > 0) list.Add(new Found("kugou", text, IsSynced(text), false, fit));
        }
        return list;
    }

    private static async Task<List<Found>> Megalobiz(Query q, CancellationToken token)
    {
        List<Found> list = new();
        string? page = await GetText("https://www.megalobiz.com/search/all?display=more&qry=" + Q(Search(q)), token).ConfigureAwait(false);
        if (page == null) return list;
        var links = Regex.Matches(page, @"<a[^>]+href=""(/lrc/maker/[^""]+)""[^>]*>([\s\S]*?)</a>")
            .Select(m => (Href: m.Groups[1].Value, Text: WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", " ")).Trim()))
            .Where(l => l.Text.Length > 0).DistinctBy(l => l.Href)
            .Select(l => (l.Href, Fit: Math.Max(Fit(q, l.Text, "", 0), MusicBrainzLookup.Likeness(Search(q), l.Text) >= 0.6 ? 0.6 : 0)))
            .Where(l => l.Fit > 0).OrderByDescending(l => l.Fit).Take(1).ToList();
        foreach ((string href, double fit) in links)
        {
            string? lrcPage = await GetText("https://www.megalobiz.com" + href, token).ConfigureAwait(false);
            if (lrcPage == null) continue;
            Match body = Regex.Match(lrcPage, @"<span[^>]+id=""lrc_\d+_lyrics""[^>]*>([\s\S]*?)</span>");
            if (!body.Success) continue;
            string text = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(body.Groups[1].Value, @"<br\s*/?>", "\n"), "<[^>]+>", ""));
            if (IsSynced(text)) list.Add(new Found("megalobiz", text, true, false, fit));
        }
        return list;
    }

    private static async Task<List<Found>> Genius(Query q, CancellationToken token)
    {
        List<Found> list = new();
        JsonElement? search = await GetJson("https://genius.com/api/search/multi?per_page=5&q=" + Q(Search(q)), token).ConfigureAwait(false);
        if (search?.Obj("response") is not JsonElement response) return list;
        JsonElement? best = null;
        double bestFit = 0;
        foreach (JsonElement section in response.Arr("sections"))
        {
            if (section.Str("type") != "song") continue;
            foreach (JsonElement hit in section.Arr("hits"))
            {
                if (hit.Obj("result") is not JsonElement r) continue;
                double fit = Fit(q, r.Str("title") ?? "", r.Obj("primary_artist")?.Str("name") ?? "", 0);
                if (fit > bestFit) { bestFit = fit; best = r; }
            }
        }
        if (best?.Str("url") is not string url || !url.StartsWith("https://genius.com/", StringComparison.Ordinal)) return list;
        string? page = await GetText(url, token).ConfigureAwait(false);
        if (page == null) return list;
        StringBuilder sb = new();
        int at = 0;
        while ((at = page.IndexOf("data-lyrics-container=\"true\"", at, StringComparison.Ordinal)) >= 0)
        {
            int open = page.IndexOf('>', at);
            if (open < 0) break;
            int depth = 1, i = open + 1, start = i;
            while (i < page.Length && depth > 0)
            {
                int nextOpen = page.IndexOf("<div", i, StringComparison.Ordinal), nextClose = page.IndexOf("</div>", i, StringComparison.Ordinal);
                if (nextClose < 0) { i = page.Length; break; }
                if (nextOpen >= 0 && nextOpen < nextClose) { depth++; i = nextOpen + 4; }
                else { depth--; i = nextClose + 6; }
            }
            string inner = page[start..Math.Max(start, i - 6)];
            inner = Regex.Replace(inner, @"<div[^>]+data-exclude-from-selection=""true""[\s\S]*?</div>", "");
            inner = Regex.Replace(inner, @"<br\s*/?>", "\n");
            sb.Append(WebUtility.HtmlDecode(Regex.Replace(inner, "<[^>]+>", ""))).Append('\n');
            at = i;
        }
        string text = sb.ToString().Trim();
        if (text.Length > 0) list.Add(new Found("genius", text, false, false, bestFit));
        return list;
    }

    private static async Task<List<Found>> LyricsOvh(Query q, CancellationToken token)
    {
        List<Found> list = new();
        if (q.Artist.Length == 0) return list;
        JsonElement? r = await GetJson("https://api.lyrics.ovh/v1/" + Q(MusicBrainzLookup.MainArtist(q.Artist)) + "/" + Q(q.Title), token).ConfigureAwait(false);
        string text = r?.Str("lyrics") ?? "";
        text = Regex.Replace(text, @"^Paroles de la chanson[^\n]*\n", "");
        if (text.Trim().Length > 0) list.Add(new Found("lyricsovh", text, false, false, 0.6));
        return list;
    }

    // ================================================================ sharing lyrics on LRCLIB

    /// <summary>The words of synced lyrics without their timestamps (LRCLIB wants both forms).</summary>
    public static string PlainFrom(string synced) => string.Join("\n", synced.Replace("\r\n", "\n").Split('\n')
        .Where(l => !Regex.IsMatch(l, @"^\s*\[[a-zA-Z]+:[^\]]*\]\s*$"))                 // [ar:...], [ti:...], [offset:...]
        .Select(l => Regex.Replace(l, @"\[\d{1,3}:\d{2}(?:[.:]\d{1,3})?\]|<\d{1,3}:\d{2}(?:[.:]\d{1,3})?>", "").Trim())).Trim();

    /// <summary>
    /// Sends lyrics to LRCLIB, for everyone: it asks for a challenge, solves its proof of work (a few seconds, on every
    /// core) and publishes with the token. Null = published; otherwise what LRCLIB or the network said.
    /// </summary>
    public static async Task<string?> PublishToLrcLib(string title, string artist, string album, double seconds, string? synced, string plain, CancellationToken token)
    {
        (string, string) client = ("Lrclib-Client", "Lyra (https://github.com/htpc-player)");
        try
        {
            using HttpRequestMessage ask = new(HttpMethod.Post, "https://lrclib.net/api/request-challenge");
            ask.Headers.TryAddWithoutValidation(client.Item1, client.Item2);
            using HttpResponseMessage challengeResponse = await Http.SendAsync(ask, token).ConfigureAwait(false);
            string challengeText = await challengeResponse.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (!challengeResponse.IsSuccessStatusCode) return "challenge: " + (int)challengeResponse.StatusCode;
            using JsonDocument challenge = JsonDocument.Parse(challengeText);
            string prefix = challenge.RootElement.Str("prefix") ?? "", target = challenge.RootElement.Str("target") ?? "";
            if (prefix.Length == 0 || target.Length == 0) return "challenge: ?";

            string nonce = await Task.Run(() => Solve(prefix, target, token), token).ConfigureAwait(false);

            Dictionary<string, object?> body = new()
            {
                ["trackName"] = title, ["artistName"] = artist, ["albumName"] = album, ["duration"] = Math.Round(seconds),
                ["plainLyrics"] = plain, ["syncedLyrics"] = synced ?? "",
            };
            using HttpRequestMessage publish = new(HttpMethod.Post, "https://lrclib.net/api/publish")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
            publish.Headers.TryAddWithoutValidation("X-Publish-Token", prefix + ":" + nonce);
            publish.Headers.TryAddWithoutValidation(client.Item1, client.Item2);
            using HttpResponseMessage response = await Http.SendAsync(publish, token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return null;
            string answer = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            try
            {
                using JsonDocument error = JsonDocument.Parse(answer);
                return error.RootElement.Str("message") ?? error.RootElement.Str("name") ?? ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            }
            catch
            {
                return ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>LRCLIB's proof of work: a number whose SHA-256 of prefix + number (in decimal) is below the target.</summary>
    private static string Solve(string prefix, string targetHex, CancellationToken token)
    {
        byte[] target = Convert.FromHexString(targetHex);
        byte[] head = Encoding.UTF8.GetBytes(prefix);
        int threads = Math.Max(1, Environment.ProcessorCount);
        long found = -1;
        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, (start, state) =>
        {
            byte[] buffer = new byte[head.Length + 20];
            Buffer.BlockCopy(head, 0, buffer, 0, head.Length);
            Span<byte> hash = stackalloc byte[32];
            for (long n = start; ; n += threads)
            {
                if ((n & 0xFFFF) < threads && (state.ShouldExitCurrentIteration || token.IsCancellationRequested)) return;
                string digits = n.ToString(CultureInfo.InvariantCulture);
                int length = head.Length + Encoding.ASCII.GetBytes(digits, 0, digits.Length, buffer, head.Length);
                SHA256.HashData(buffer.AsSpan(0, length), hash);
                if (Below(hash, target))
                {
                    Interlocked.CompareExchange(ref found, n, -1);
                    state.Stop();
                    return;
                }
            }
        });
        token.ThrowIfCancellationRequested();
        return Interlocked.Read(ref found).ToString(CultureInfo.InvariantCulture);
    }

    private static bool Below(ReadOnlySpan<byte> hash, byte[] target)
    {
        for (int i = 0; i < Math.Min(hash.Length, target.Length); i++)
        {
            if (hash[i] < target[i]) return true;
            if (hash[i] > target[i]) return false;
        }
        return false;
    }
}
