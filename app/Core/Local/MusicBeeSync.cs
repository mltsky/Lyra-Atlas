using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using System.Xml;

namespace HtpcPlayer.Core.Local;

public sealed class ImportedTrack
{
    public string Path { get; init; } = "";

    /// <summary>The tags (the library's names: title, artist...) and rating, love, play_count, skip_count, last_played, date_added.</summary>
    public Dictionary<string, string> Values { get; } = new();
}

public sealed class ImportedPlaylist
{
    public string Name { get; init; } = "";
    public List<string> Files { get; } = new();
}

public sealed class ImportData
{
    public string Source { get; init; } = "";   // live | xml
    public List<ImportedTrack> Tracks { get; } = new();
    public List<ImportedPlaylist> Playlists { get; } = new();
}

/// <summary>Why an import could not run (the key of a message: local.sync_err_KEY).</summary>
public sealed class MusicBeeSyncException : Exception
{
    public MusicBeeSyncException(string key) : base(key) => Key = key;
    public string Key { get; }
}

/// <summary>
/// Brings MusicBee's library into the player's own: every song with all its tags, rating, love, play and skip counts, dates,
/// and the playlists. Two ways to read it:
/// <list type="bullet">
/// <item>from MusicBee itself, through the HTPC Bridge plugin (when MusicBee is open, or opened hidden just for this);</item>
/// <item>from the iTunes-style XML file MusicBee can keep up to date (Preferences → Library → "export library as iTunes XML").</item>
/// </list>
/// </summary>
public static class MusicBeeSync
{
    private static readonly Version ExportVersion = new(1, 1, 0);

    /// <summary>
    /// method: "export" (the default: MusicBee itself when it is open, otherwise its XML file), "launch" (opens MusicBee hidden,
    /// reads it and closes it), "live" (only from an open MusicBee) or "xml".
    /// </summary>
    public static async Task<ImportData> GatherAsync(AppConfig config, string method, Action<int, int> progress, CancellationToken token)
    {
        switch (method)
        {
            case "launch":
                return await LaunchAndReadAsync(config, progress, token).ConfigureAwait(false);
            case "live":
                return await FromPluginAsync(config, false, TimeSpan.FromSeconds(15), progress, token).ConfigureAwait(false)
                       ?? throw new MusicBeeSyncException("plugin_unreachable");
            case "xml":
                return FromXml(FindXml(config) ?? throw new MusicBeeSyncException("xml_missing"));
            default:
                if (MusicBeeLauncher.IsRunning())
                {
                    ImportData? live = await FromPluginAsync(config, false, TimeSpan.FromSeconds(12), progress, token).ConfigureAwait(false);
                    if (live != null) return live;
                }
                string? xml = FindXml(config);
                if (xml == null) throw new MusicBeeSyncException(MusicBeeLauncher.IsRunning() ? "plugin_unreachable" : "xml_missing");
                return FromXml(xml);
        }
    }

    // ================================================================ MusicBee opened just for this

    private static async Task<ImportData> LaunchAndReadAsync(AppConfig config, Action<int, int> progress, CancellationToken token)
    {
        bool wasRunning = MusicBeeLauncher.IsRunning();
        if (!wasRunning)
        {
            string exe = MusicBeeLauncher.FindExecutable(config.MusicBeePath) ?? throw new MusicBeeSyncException("no_musicbee");
            _ = MusicBeeLauncher.LaunchAsync(exe, "hidden");
        }
        ImportData? data = await FromPluginAsync(config, !wasRunning, TimeSpan.FromSeconds(120), progress, token).ConfigureAwait(false);
        if (data == null)
        {
            if (!wasRunning) CloseMusicBee();
            throw new MusicBeeSyncException("plugin_unreachable");
        }
        return data;
    }

    /// <summary>Asks a MusicBee this app opened (and could not talk to) to close normally.</summary>
    private static void CloseMusicBee()
    {
        try
        {
            foreach (Process p in Process.GetProcessesByName("MusicBee"))
            {
                try { p.CloseMainWindow(); }
                catch { /* ignore */ }
                p.Dispose();
            }
        }
        catch { /* ignore */ }
    }

    // ================================================================ from MusicBee, through the plugin

    private static async Task<ImportData?> FromPluginAsync(AppConfig config, bool quitAfter, TimeSpan connectTimeout,
        Action<int, int> progress, CancellationToken token)
    {
        using BridgeClient client = new(config, musicBeeOnly: true);
        Channel<JsonElement> inbox = Channel.CreateUnbounded<JsonElement>();
        client.MessageReceived += m =>
        {
            string? type = m.Str("type");
            if (type is "state" or "position" or "artwork" or "event") return;   // not needed here
            inbox.Writer.TryWrite(m);
        };
        client.Start();

        JsonElement? hello = await WaitFor(inbox, m => m.Str("type") == "hello", connectTimeout, token).ConfigureAwait(false);
        if (hello is not JsonElement h)
        {
            CrashLog.Mark("importar do MusicBee: o plugin não respondeu");
            return null;
        }
        bool export = Version.TryParse(h.Str("plugin_version"), out Version? v) && v >= ExportVersion;
        CrashLog.Mark($"importar do MusicBee: plugin {h.Str("plugin_version")} ({(export ? "tudo" : "campos básicos")})");

        ImportData data = new() { Source = "live" };
        int offset = 0;
        while (true)
        {
            string cmd = export ? "export_library" : "get_tracks";
            string reply = export ? "library_export" : "tracks";
            await client.SendAsync(new { cmd, offset, limit = 500, refresh = offset == 0 }).ConfigureAwait(false);
            int wanted = offset;
            JsonElement? page = await WaitFor(inbox, m => m.Str("type") == reply && (int)m.Num("offset", -1) == wanted
                                                          || (m.Str("type") == "ack" && m.Str("cmd") == cmd && !m.Bool("ok")),
                TimeSpan.FromSeconds(90), token).ConfigureAwait(false);
            if (page is not JsonElement p || p.Str("type") == "ack") throw new MusicBeeSyncException("plugin_unreachable");

            int total = (int)p.Num("total");
            int count = 0;
            foreach (JsonElement t in p.Arr("tracks"))
            {
                count++;
                ImportedTrack? track = export ? FromExport(t) : FromBasic(t);
                if (track != null) data.Tracks.Add(track);
            }
            offset += count;
            progress(offset, total);
            if (count == 0 || offset >= total) break;
        }

        // playlists
        await client.SendAsync(new { cmd = "get_playlists" }).ConfigureAwait(false);
        JsonElement? lists = await WaitFor(inbox, m => m.Str("type") == "playlists", TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        if (lists is JsonElement all)
        {
            foreach (JsonElement pl in all.Arr("playlists"))
            {
                string? url = pl.Str("url");
                if (string.IsNullOrEmpty(url)) continue;
                ImportedPlaylist list = new() { Name = pl.Str("name") ?? Path.GetFileNameWithoutExtension(url) };
                int at = 0;
                while (true)
                {
                    await client.SendAsync(new { cmd = "get_playlist_tracks", url, offset = at, limit = 2000 }).ConfigureAwait(false);
                    int wanted = at;
                    JsonElement? page = await WaitFor(inbox, m => m.Str("type") == "playlist_tracks" && m.Str("url") == url && (int)m.Num("offset", -1) == wanted,
                        TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                    if (page is not JsonElement pt) break;
                    int count = 0;
                    foreach (JsonElement t in pt.Arr("tracks"))
                    {
                        count++;
                        if (t.Str("url") is { Length: > 0 } file) list.Files.Add(file);
                    }
                    at += count;
                    if (count == 0 || at >= (int)pt.Num("total")) break;
                }
                data.Playlists.Add(list);
            }
        }

        if (quitAfter)
        {
            await client.SendAsync(new { cmd = "quit_musicbee" }).ConfigureAwait(false);
            await Task.Delay(400, CancellationToken.None).ConfigureAwait(false);
        }
        CrashLog.Mark($"importar do MusicBee: {data.Tracks.Count} músicas, {data.Playlists.Count} playlists");
        return data;
    }

    private static async Task<JsonElement?> WaitFor(Channel<JsonElement> inbox, Func<JsonElement, bool> match, TimeSpan timeout, CancellationToken token)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            while (true)
            {
                JsonElement m = await inbox.Reader.ReadAsync(limit.Token).ConfigureAwait(false);
                if (match(m)) return m;
            }
        }
        catch (OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static readonly HashSet<string> KnownFields = new(TagIO.TagKeys.Concat(new[] { "rating", "love" }), StringComparer.Ordinal);

    private static ImportedTrack? FromExport(JsonElement t)
    {
        string? url = t.Str("url");
        if (string.IsNullOrEmpty(url)) return null;
        ImportedTrack track = new() { Path = url };
        if (t.Obj("tags") is JsonElement tags)
        {
            foreach (JsonProperty p in tags.EnumerateObject())
                if (KnownFields.Contains(p.Name)) track.Values[p.Name] = (p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString())?.Trim() ?? "";
        }
        foreach (string key in new[] { "play_count", "skip_count", "last_played", "date_added" })
            track.Values[key] = t.Str(key) ?? "";
        return track;
    }

    private static ImportedTrack? FromBasic(JsonElement t)
    {
        string? url = t.Str("url");
        if (string.IsNullOrEmpty(url)) return null;
        ImportedTrack track = new() { Path = url };
        foreach (string key in new[] { "title", "artist", "album", "album_artist", "year", "genre", "track_no", "rating" })
            track.Values[key] = (t.Str(key) ?? "").Trim();
        string disc = t.Str("disc_no") ?? "";
        int slash = disc.IndexOf('/');
        track.Values["disc_no"] = (slash >= 0 ? disc[..slash] : disc).Trim();
        if (slash >= 0) track.Values["disc_count"] = disc[(slash + 1)..].Trim();
        track.Values["love"] = t.Bool("favorite") ? "L" : t.Bool("banned") ? "B" : "";
        foreach (string key in new[] { "disc_name", "release_type", "media_type" })
            if (t.Str(key) is { Length: > 0 } v) track.Values[key] = v.Trim();
        return track;
    }

    // ================================================================ from the XML file

    /// <summary>MusicBee's iTunes-style XML: the path in the settings, or the usual places (its library folder).</summary>
    public static string? FindXml(AppConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.MusicBeeXmlPath) && File.Exists(config.MusicBeeXmlPath)) return config.MusicBeeXmlPath;

        List<string> dirs = new();
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        dirs.Add(Path.Combine(music, "MusicBee"));
        dirs.Add(Path.Combine(home, "Music", "MusicBee"));

        string? exe = MusicBeeLauncher.FindExecutable(config.MusicBeePath);
        string? exeDir = exe == null ? null : Path.GetDirectoryName(exe);
        if (exeDir != null) dirs.Add(Path.Combine(exeDir, "Library"));

        // the library folder written in MusicBee's settings (the folder of its .mbl file)
        List<string> settingsFiles = new() { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MusicBee", "MusicBee3Settings.ini") };
        if (exeDir != null) settingsFiles.Add(Path.Combine(exeDir, "AppData", "MusicBee3Settings.ini"));
        foreach (string ini in settingsFiles)
        {
            try
            {
                if (!File.Exists(ini)) continue;
                string text = File.ReadAllText(ini);
                foreach (Match m in Regex.Matches(text, @"([A-Za-z]:\\[^<>""\r\n|?*]*?)\\[^\\<>""\r\n|?*]+\.mbl", RegexOptions.IgnoreCase))
                    dirs.Add(m.Groups[1].Value);
            }
            catch { /* unreadable */ }
        }

        string[] names = { "iTunes Music Library.xml", "iTunes Library.xml" };
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(d => names.Select(n => Path.Combine(d, n)))
            .Where(File.Exists)
            .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
            .FirstOrDefault();
    }

    public static ImportData FromXml(string path)
    {
        CrashLog.Mark("importar do MusicBee: lendo " + path);
        ImportData data = new() { Source = "xml" };
        Dictionary<string, string> idToPath = new();
        List<object?>? playlists = null;

        XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true };
        using (XmlReader r = XmlReader.Create(path, settings))
        {
            r.MoveToContent();                       // <plist>
            if (!r.ReadToDescendant("dict")) throw new MusicBeeSyncException("xml_invalid");
            r.Read();
            while (!r.EOF)
            {
                r.MoveToContent();
                if (r.NodeType == XmlNodeType.EndElement) break;
                if (r.Name != "key") { r.Skip(); continue; }
                string key = r.ReadElementContentAsString();
                r.MoveToContent();
                if (key == "Tracks" && r.Name == "dict" && !r.IsEmptyElement)
                {
                    r.Read();
                    while (!r.EOF)
                    {
                        r.MoveToContent();
                        if (r.NodeType == XmlNodeType.EndElement) { r.Read(); break; }
                        if (r.Name != "key") { r.Skip(); continue; }
                        string id = r.ReadElementContentAsString();
                        r.MoveToContent();
                        if (ReadValue(r) is Dictionary<string, object?> t && FromItunes(t) is ImportedTrack track)
                        {
                            data.Tracks.Add(track);
                            idToPath[id] = track.Path;
                        }
                    }
                }
                else if (key == "Playlists" && r.Name == "array")
                {
                    playlists = ReadValue(r) as List<object?>;
                }
                else
                {
                    r.Skip();
                }
            }
        }

        foreach (Dictionary<string, object?> pl in (playlists ?? new()).OfType<Dictionary<string, object?>>())
        {
            string name = pl.TryGetValue("Name", out object? n) ? n as string ?? "" : "";
            if (name.Length == 0 || pl.ContainsKey("Master") || pl.ContainsKey("Distinguished Kind") || pl.ContainsKey("Folder")) continue;
            if (pl.TryGetValue("Visible", out object? vis) && vis is false) continue;
            ImportedPlaylist list = new() { Name = name };
            if (pl.TryGetValue("Playlist Items", out object? items) && items is List<object?> entries)
            {
                foreach (Dictionary<string, object?> e in entries.OfType<Dictionary<string, object?>>())
                {
                    if (e.TryGetValue("Track ID", out object? tid) && idToPath.TryGetValue(Convert.ToString(tid, CultureInfo.InvariantCulture) ?? "", out string? file))
                        list.Files.Add(file);
                }
            }
            data.Playlists.Add(list);
        }
        CrashLog.Mark($"importar do MusicBee (XML): {data.Tracks.Count} músicas, {data.Playlists.Count} playlists");
        return data;
    }

    /// <summary>One plist value (the reader is on its start tag; it ends after it).</summary>
    private static object? ReadValue(XmlReader r)
    {
        switch (r.Name)
        {
            case "dict":
                {
                    Dictionary<string, object?> d = new();
                    if (r.IsEmptyElement) { r.Read(); return d; }
                    r.Read();
                    while (!r.EOF)
                    {
                        r.MoveToContent();
                        if (r.NodeType == XmlNodeType.EndElement) { r.Read(); break; }
                        if (r.Name != "key") { r.Skip(); continue; }
                        string k = r.ReadElementContentAsString();
                        r.MoveToContent();
                        d[k] = ReadValue(r);
                    }
                    return d;
                }
            case "array":
                {
                    List<object?> list = new();
                    if (r.IsEmptyElement) { r.Read(); return list; }
                    r.Read();
                    while (!r.EOF)
                    {
                        r.MoveToContent();
                        if (r.NodeType == XmlNodeType.EndElement) { r.Read(); break; }
                        list.Add(ReadValue(r));
                    }
                    return list;
                }
            case "true":
                r.Skip();
                return true;
            case "false":
                r.Skip();
                return false;
            case "integer":
                return long.TryParse(r.ReadElementContentAsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : 0L;
            case "string":
            case "date":
            case "real":
            case "data":
                return r.ReadElementContentAsString();
            default:
                r.Skip();
                return null;
        }
    }

    private static ImportedTrack? FromItunes(Dictionary<string, object?> t)
    {
        string? location = t.TryGetValue("Location", out object? l) ? l as string : null;
        string? path = location == null ? null : LocationToPath(location);
        if (string.IsNullOrEmpty(path)) return null;

        ImportedTrack track = new() { Path = path };
        void Put(string itunes, string key)
        {
            if (t.TryGetValue(itunes, out object? v) && v != null)
                track.Values[key] = (Convert.ToString(v, CultureInfo.InvariantCulture) ?? "").Trim();
        }
        Put("Name", "title");
        Put("Artist", "artist");
        Put("Album Artist", "album_artist");
        Put("Album", "album");
        Put("Genre", "genre");
        Put("Composer", "composer");
        Put("Grouping", "grouping");
        Put("Comments", "comment");
        Put("Year", "year");
        Put("Track Number", "track_no");
        Put("Track Count", "track_count");
        Put("Disc Number", "disc_no");
        Put("Disc Count", "disc_count");
        Put("BPM", "bpm");
        Put("Play Count", "play_count");
        Put("Skip Count", "skip_count");
        Put("Play Date UTC", "last_played");
        Put("Date Added", "date_added");

        bool computed = t.TryGetValue("Rating Computed", out object? rc) && rc is true;
        double rating = !computed && t.TryGetValue("Rating", out object? r) && r is long stars100 ? stars100 / 20.0 : 0;
        track.Values["rating"] = rating > 0 ? (Math.Round(rating * 2) / 2).ToString("0.#", CultureInfo.InvariantCulture) : "";
        track.Values["love"] = t.TryGetValue("Loved", out object? loved) && loved is true ? "L"
                             : t.TryGetValue("Disliked", out object? disliked) && disliked is true ? "B" : "";
        return track;
    }

    /// <summary>file://localhost/D:/Music/a%20b.mp3 → D:\Music\a b.mp3 (and file://server/share/... → \\server\share\...).</summary>
    public static string? LocationToPath(string location)
    {
        if (!location.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return null;
        string rest = location[7..];
        if (rest.StartsWith("localhost/", StringComparison.OrdinalIgnoreCase)) rest = rest[10..];
        else if (rest.StartsWith('/')) rest = rest[1..];
        else rest = "//" + rest;
        try
        {
            return Uri.UnescapeDataString(rest).Replace('/', '\\');
        }
        catch
        {
            return null;
        }
    }
}
