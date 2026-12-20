using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Albums from MusicBrainz (musicbrainz.org's web service): a search for the release, then the release itself with its
/// tracks, artists, label, type and genres, and its cover from the Cover Art Archive. MusicBrainz asks for at most one
/// request a second and a name in the User-Agent; both are kept here.
/// </summary>
public static class MusicBrainzLookup
{
    public sealed record Candidate(string Id, string Title, string Artist, string Date, string Country, string Format, int Tracks, string Label, string Type, int Score);

    public sealed record MbTrack(int Disc, int Position, string Number, string Title, string Artist, string ArtistId, long LengthMs, string RecordingId)
    {
        // classical: the work this recording performs (a movement's parent work), its composer and conductor
        public string Work { get; init; } = "";
        public string MovementName { get; init; } = "";
        public int Movement { get; init; }
        /// <summary>A big work's part or act (the parent work's parent is the work: Passion › Part One › No. 1).</summary>
        public string Section { get; init; } = "";
        /// <summary>The parent work's id (to look one level up).</summary>
        public string ParentWorkId { get; init; } = "";
        public string Composer { get; init; } = "";
        public string Conductor { get; init; } = "";
    }

    public sealed class Release
    {
        public string Id = "";
        public string Title = "";
        public string Artist = "";             // as credited ("Kanye West & Jay-Z")
        public string ArtistId = "";
        public string Date = "";               // this edition's date (2016-02-14)
        public string OriginalDate = "";       // the first release of the album (the release group's)
        public string Label = "";
        public string Type = "";               // Album, Single, EP, Compilation, Live, Soundtrack...
        public string Country = "";
        public string ReleaseGroupId = "";
        public int DiscCount;
        public List<MbTrack> Tracks = new();
        public Dictionary<int, (string Format, string Title)> Media = new();
        public List<string> Genres = new();
        public bool HasFront;
        public Dictionary<string, string> Extra = new();   // other fields it fills (VGMdb: the soundtrack's title and type)
        public string CoverUrl = "";                       // the cover, when it is not the Cover Art Archive's (VGMdb, Discogs)
    }

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime lastRequest = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        HttpClient c = new() { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Lyra/" + LocalBridge.EngineVersion + " ( https://github.com/htpc-player )");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    // ---- what MusicBrainz said is kept on disk (mb-cache): picking between a release's versions again, or asking for the same
    // search, doesn't go back to the site. A search is kept a week, a release two months.

    private static string CacheFolder => Path.Combine(AppConfig.DataDir, "mb-cache");

    private static string CacheFile(string url)
    {
        byte[] hash = System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(url));
        return Path.Combine(CacheFolder, Convert.ToHexString(hash) + ".json");
    }

    private static JsonElement? FromCache(string url)
    {
        try
        {
            string file = CacheFile(url);
            if (!File.Exists(file)) return null;
            TimeSpan keep = url.Contains("/release/?", StringComparison.Ordinal) || url.Contains("release?recording=", StringComparison.Ordinal) ? TimeSpan.FromDays(7) : TimeSpan.FromDays(60);
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > keep) return null;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;   // damaged: asked again
        }
    }

    private static void ToCache(string url, string text)
    {
        try
        {
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllText(CacheFile(url), text);
        }
        catch
        {
            // not kept: asked again next time
        }
    }

    /// <summary>True when this release (or search) is already kept on disk.</summary>
    public static bool IsCached(string id) => Regex.IsMatch(id, "^[0-9a-f-]{36}$") && File.Exists(CacheFile(ReleaseUrl(id)));

    private static string ReleaseUrl(string id) => $"https://musicbrainz.org/ws/2/release/{id}?fmt=json&inc=recordings+artist-credits+labels+release-groups+genres+recording-level-rels+work-rels+work-level-rels+artist-rels";

    /// <summary>One request at a time, at most one a second (MusicBrainz's rule); a 503 (too fast) is tried again. What was asked before comes from disk.</summary>
    private static async Task<JsonElement?> Fetch(string url, CancellationToken token)
    {
        if (FromCache(url) is JsonElement cached) return cached;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await Gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                TimeSpan wait = lastRequest.AddMilliseconds(1100) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, token).ConfigureAwait(false);
                lastRequest = DateTime.UtcNow;
                using HttpResponseMessage response = await Http.GetAsync(url, token).ConfigureAwait(false);
                if ((int)response.StatusCode == 503) { await Task.Delay(2000, token).ConfigureAwait(false); continue; }
                if (!response.IsSuccessStatusCode) return null;
                string text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(text);
                ToCache(url, text);
                return doc.RootElement.Clone();
            }
            finally
            {
                Gate.Release();
            }
        }
        return null;
    }

    private static string Lucene(string text) => Regex.Replace(text, @"([+\-&|!(){}\[\]^""~*?:\\/])", @"\$1");

    /// <summary>Releases that may be this album (the best first). <paramref name="trackCount"/>: how many songs there are here (0 = unknown).</summary>
    public static async Task<List<Candidate>> Search(string artist, string album, int trackCount, CancellationToken token)
    {
        StringBuilder q = new();
        if (album.Length > 0) q.Append("release:\"").Append(Lucene(album)).Append('"');
        if (artist.Length > 0)
        {
            if (q.Length > 0) q.Append(" AND ");
            q.Append("artist:\"").Append(Lucene(artist)).Append('"');
        }
        if (q.Length == 0) return new();
        JsonElement? root = await Fetch("https://musicbrainz.org/ws/2/release/?fmt=json&limit=15&query=" + Uri.EscapeDataString(q.ToString()), token).ConfigureAwait(false);
        List<Candidate> list = new();
        if (root is not JsonElement r) return list;
        foreach (JsonElement rel in r.Arr("releases"))
        {
            int tracks = (int)rel.Num("track-count");
            string formats = string.Join(" + ", rel.Arr("media").Select(m => m.Str("format") ?? "").Where(f => f.Length > 0).GroupBy(f => f)
                                                .Select(g => g.Count() > 1 ? g.Count() + "×" + g.Key : g.Key));
            string label = rel.Arr("label-info").Select(l => l.Obj("label")?.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
            string type = TypeOf(rel.Obj("release-group"));
            int score = (int)rel.Num("score");
            // a release with as many songs as here (a digital edition rather than a 2-CD deluxe one) comes first
            int rank = score + (trackCount > 0 && tracks == trackCount ? 15 : 0) - (rel.Str("status") is string s && s != "Official" ? 10 : 0);
            list.Add(new Candidate(rel.Str("id") ?? "", rel.Str("title") ?? "", Credit(rel), rel.Str("date") ?? "", rel.Str("country") ?? "", formats, tracks, label, type, rank));
        }
        return list.Where(c => c.Id.Length > 0).OrderByDescending(c => c.Score).ToList();
    }

    /// <summary>The releases a recording (found by its sound) is on: the same kind of list a search gives (a release with as many songs as here first).</summary>
    public static async Task<List<Candidate>> SearchByRecordings(IEnumerable<string> recordingIds, int trackCount, CancellationToken token)
    {
        Dictionary<string, Candidate> found = new();
        int order = 0;
        foreach (string recording in recordingIds.Where(i => Regex.IsMatch(i, "^[0-9a-f-]{36}$")).Distinct().Take(3))
        {
            JsonElement? root = await Fetch($"https://musicbrainz.org/ws/2/release?recording={recording}&inc=artist-credits+labels+release-groups+media&fmt=json&limit=40", token).ConfigureAwait(false);
            if (root is not JsonElement r) continue;
            foreach (JsonElement rel in r.Arr("releases"))
            {
                string id = rel.Str("id") ?? "";
                if (id.Length == 0 || found.ContainsKey(id)) continue;
                List<JsonElement> media = rel.Arr("media").ToList();
                int tracks = media.Sum(m => (int)m.Num("track-count"));
                string formats = string.Join(" + ", media.Select(m => m.Str("format") ?? "").Where(f => f.Length > 0).GroupBy(f => f)
                                                  .Select(g => g.Count() > 1 ? g.Count() + "×" + g.Key : g.Key));
                string label = rel.Arr("label-info").Select(l => l.Obj("label")?.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
                int rank = 90 - order++ + (trackCount > 0 && tracks == trackCount ? 15 : 0) - (rel.Str("status") is string s && s != "Official" ? 10 : 0);
                found[id] = new Candidate(id, rel.Str("title") ?? "", Credit(rel), rel.Str("date") ?? "", rel.Str("country") ?? "", formats, tracks, label, TypeOf(rel.Obj("release-group")), rank);
            }
        }
        return found.Values.OrderByDescending(c => c.Score).ToList();
    }

    /// <summary>The whole release (its tracks, artists, label, type, genres).</summary>
    public static async Task<Release?> Get(string id, CancellationToken token)
    {
        if (!Regex.IsMatch(id, "^[0-9a-f-]{36}$")) return null;
        JsonElement? root = await Fetch(ReleaseUrl(id), token).ConfigureAwait(false);
        if (root is not JsonElement r) return null;
        Release rel = new()
        {
            Id = id,
            Title = r.Str("title") ?? "",
            Artist = Credit(r),
            ArtistId = FirstArtistId(r),
            Date = r.Str("date") ?? "",
            Country = r.Str("country") ?? "",
            Label = r.Arr("label-info").Select(l => l.Obj("label")?.Str("name") ?? "").FirstOrDefault(n => n.Length > 0 && n != "[no label]") ?? "",
            HasFront = r.Obj("cover-art-archive") is JsonElement caa && caa.Bool("front"),
        };
        if (r.Obj("release-group") is JsonElement group)
        {
            rel.Type = TypeOf(group);
            rel.OriginalDate = group.Str("first-release-date") ?? "";
            rel.ReleaseGroupId = group.Str("id") ?? "";
            if (rel.Genres.Count == 0) rel.Genres.AddRange(Genres(group));
        }
        List<string> own = Genres(r);
        if (own.Count > 0) rel.Genres = own;

        List<JsonElement> media = r.Arr("media").ToList();
        rel.DiscCount = media.Count;
        foreach (JsonElement medium in media)
        {
            int disc = (int)medium.Num("position", 1);
            rel.Media[disc] = (medium.Str("format") ?? "", medium.Str("title") ?? "");
            foreach (JsonElement track in medium.Arr("tracks"))
            {
                JsonElement? recording = track.Obj("recording");
                string title = track.Str("title") ?? recording?.Str("title") ?? "";
                string artist = track.Arr("artist-credit").Any() ? Credit(track) : rel.Artist;
                (string work, string movementName, int movement, string composer, string parentId) = WorkOf(recording);
                string conductor = recording?.Arr("relations").Where(x => x.Str("type") == "conductor").Select(x => x.Obj("artist")?.Str("name") ?? "")
                                             .FirstOrDefault(n => n.Length > 0) ?? "";
                rel.Tracks.Add(new MbTrack(disc, (int)track.Num("position"), track.Str("number") ?? "", title, artist,
                                           track.Arr("artist-credit").Any() ? FirstArtistId(track) : rel.ArtistId,
                                           (long)track.Num("length"), recording?.Str("id") ?? "")
                {
                    Work = work, MovementName = movementName, Movement = movement, Composer = composer, Conductor = conductor, ParentWorkId = parentId,
                });
            }
        }
        await AddSectionsAsync(rel, token).ConfigureAwait(false);
        return rel;
    }

    /// <summary>
    /// A release's booklet on the Cover Art Archive: its pages (the "Booklet" pictures, then the inlay, tray, liner and
    /// back), each about 1200 pixels (else the original). Empty: none there.
    /// </summary>
    public static async Task<List<(string Kind, byte[] Data)>> Booklet(string releaseId, CancellationToken token)
    {
        List<(string, byte[])> pages = new();
        try
        {
            using HttpResponseMessage response = await Http.GetAsync($"https://coverartarchive.org/release/{releaseId}", token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return pages;
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            if (!doc.RootElement.TryGetProperty("images", out System.Text.Json.JsonElement images)) return pages;
            string[] wanted = { "Booklet", "Liner", "Tray", "Back", "Spine", "Medium" };
            var chosen = new List<(int Rank, string Kind, string Url)>();
            foreach (System.Text.Json.JsonElement img in images.EnumerateArray())
            {
                string[] types = img.TryGetProperty("types", out var t) ? t.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : Array.Empty<string>();
                if (types.Contains("Front")) continue;   // (the cover is the cover)
                string? kind = wanted.FirstOrDefault(types.Contains);
                if (kind == null) continue;
                string? url = img.TryGetProperty("thumbnails", out var th) && th.TryGetProperty("1200", out var big) ? big.GetString() : null;
                url ??= img.TryGetProperty("image", out var full) ? full.GetString() : null;
                if (!string.IsNullOrEmpty(url)) chosen.Add((Array.IndexOf(wanted, kind), kind, url!.Replace("http://", "https://")));
            }
            foreach (var (_, kind, url) in chosen.OrderBy(c => c.Rank))
            {
                try
                {
                    byte[] data = await Http.GetByteArrayAsync(url, token).ConfigureAwait(false);
                    if (data.Length > 0 && CoverFinder.Measure(data) != null) pages.Add((kind, data));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* a page that won't come */ }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // nothing there, or the site didn't answer
        }
        return pages;
    }

    /// <summary>The front cover (about 1200 pixels), or null.</summary>
    public static async Task<byte[]?> Cover(string releaseId, CancellationToken token)
    {
        try
        {
            using HttpResponseMessage response = await Http.GetAsync($"https://coverartarchive.org/release/{releaseId}/front-1200", token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            byte[] data = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            return data.Length > 0 && CoverFinder.Measure(data) != null ? data : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>A person's years (a composer's): born and died, 0 when not known. Null when the request failed.</summary>
    public static async Task<(int Born, int Died)?> LifeSpan(string name, CancellationToken token)
    {
        JsonElement? root = await Fetch("https://musicbrainz.org/ws/2/artist/?fmt=json&limit=3&query=" + Uri.EscapeDataString("artist:\"" + Lucene(name) + "\""), token).ConfigureAwait(false);
        if (root is not JsonElement r) return null;
        foreach (JsonElement a in r.Arr("artists"))
        {
            if (a.Num("score") < 85) continue;
            JsonElement? span = a.Obj("life-span");
            int Year(string? date) => date != null && date.Length >= 4 && int.TryParse(date[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ? y : 0;
            return (Year(span?.Str("begin")), Year(span?.Str("end")));
        }
        return (0, 0);
    }

    /// <summary>What MusicBrainz knows of a work: when it was composed (the composer relation's dates), its key, and its Wikidata item.</summary>
    public sealed record WorkFacts(string Id, string Title, string Begin, string End, string Key, string Wikidata, string Language);

    /// <summary>A composer's work by its title: the best match (score 80 or more) and its details, or null.</summary>
    public static async Task<WorkFacts?> Work(string composer, string title, CancellationToken token)
    {
        // "Symphony No. 5 in C minor, Op. 67" is searched as it is; a nickname in quotes is left out (it is often not in MusicBrainz's title)
        string plain = Regex.Replace(title, "[\"“”«»].*?[\"“”«»]", "").Trim().TrimEnd(',', ' ');
        string q = "work:\"" + Lucene(plain) + "\"" + (composer.Length > 0 ? " AND artist:\"" + Lucene(composer) + "\"" : "");
        JsonElement? found = await Fetch("https://musicbrainz.org/ws/2/work/?fmt=json&limit=5&query=" + Uri.EscapeDataString(q), token).ConfigureAwait(false);
        if (found is not JsonElement f) return null;
        JsonElement best = f.Arr("works").FirstOrDefault(w => w.Num("score") >= 80);
        if (best.ValueKind != JsonValueKind.Object || best.Str("id") is not string id) return null;
        JsonElement? work = await Fetch($"https://musicbrainz.org/ws/2/work/{id}?fmt=json&inc=artist-rels+url-rels", token).ConfigureAwait(false);
        if (work is not JsonElement w) return null;
        JsonElement composerRel = w.Arr("relations").FirstOrDefault(r => r.Str("type") is "composer" or "writer");
        string begin = composerRel.ValueKind == JsonValueKind.Object ? composerRel.Str("begin") ?? "" : "";
        string end = composerRel.ValueKind == JsonValueKind.Object ? composerRel.Str("end") ?? "" : "";
        string key = w.Arr("attributes").Where(x => string.Equals(x.Str("type"), "Key", StringComparison.OrdinalIgnoreCase)).Select(x => x.Str("value") ?? "").FirstOrDefault() ?? "";
        string wikidata = w.Arr("relations").Where(r => r.Str("type") == "wikidata").Select(r => r.Obj("url")?.Str("resource") ?? "")
                            .Select(u => u.Length > 0 ? u[(u.LastIndexOf('/') + 1)..] : "").FirstOrDefault(x => x.StartsWith('Q')) ?? "";
        return new WorkFacts(id, w.Str("title") ?? title, begin, end, key, wikidata, w.Str("language") ?? "");
    }

    /// <summary>The front cover, small (250 pixels), to show beside others.</summary>
    public static async Task<byte[]?> CoverPreview(string releaseId, CancellationToken token)
    {
        try
        {
            // (kept on disk with the rest of what MusicBrainz said: seen once, never downloaded again)
            string file = Path.Combine(CacheFolder, "cover-" + Regex.Replace(releaseId, "[^0-9a-f-]", "") + ".jpg");
            if (File.Exists(file)) return await File.ReadAllBytesAsync(file, token).ConfigureAwait(false);
            using HttpResponseMessage response = await Http.GetAsync($"https://coverartarchive.org/release/{releaseId}/front-250", token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            try { Directory.CreateDirectory(CacheFolder); File.WriteAllBytes(file, bytes); } catch { /* not kept */ }
            return bytes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// The work a recording performs: a movement's parent work ("Symphony No. 5 in C minor, Op. 67") with the movement
    /// ("Allegro con brio", its number), or the work itself; and its composer (the work's or the parent's).
    /// </summary>
    /// <summary>
    /// Big works have one more level: a Passion's number is part of "Part One", which is part of the Passion. The parent
    /// works are looked up once each (at most 12, a second apart as MusicBrainz asks); one with a parent of its own is a
    /// part: its songs get it as their section, and the grandparent as their work.
    /// </summary>
    private static async Task AddSectionsAsync(Release rel, CancellationToken token)
    {
        List<string> parents = rel.Tracks.Select(t => t.ParentWorkId).Where(id => id.Length > 0).Distinct().Take(12).ToList();
        foreach (string parentId in parents)
        {
            if (token.IsCancellationRequested) return;
            JsonElement? root;
            try { root = await Fetch($"https://musicbrainz.org/ws/2/work/{parentId}?fmt=json&inc=work-rels", token).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { continue; }
            if (root is not JsonElement w) continue;
            JsonElement up = w.Arr("relations").FirstOrDefault(x => x.Str("type") == "parts" && x.Str("direction") == "backward" && x.Obj("work") != null);
            if (up.ValueKind != JsonValueKind.Object || up.Obj("work") is not JsonElement grand) continue;
            string grandTitle = grand.Str("title") ?? "";
            string partTitle = w.Str("title") ?? "";
            if (grandTitle.Length == 0) continue;
            string section = partTitle.StartsWith(grandTitle, StringComparison.OrdinalIgnoreCase) ? partTitle[grandTitle.Length..].TrimStart(':', ' ', ',', '-', '–') : partTitle;
            for (int i = 0; i < rel.Tracks.Count; i++)
                if (rel.Tracks[i].ParentWorkId == parentId)
                {
                    MbTrack t = rel.Tracks[i];
                    // the number's name without the part in front ("Erster Teil: Nr. 1 Chor" → "Nr. 1 Chor"), its number from it
                    string name = t.MovementName.StartsWith(section, StringComparison.OrdinalIgnoreCase) ? t.MovementName[section.Length..].TrimStart(':', ' ', ',', '-', '–') : t.MovementName;
                    WorkStructure.Parsed p = WorkStructure.Parse("Work: " + name);
                    rel.Tracks[i] = t with
                    {
                        Work = grandTitle, Section = section,
                        MovementName = p.Name.Length > 0 ? p.Name : name,
                        Movement = p.Number > 0 ? p.Number : t.Movement,
                    };
                }
        }
    }

    private static (string Work, string MovementName, int Movement, string Composer, string ParentId) WorkOf(JsonElement? recording)
    {
        if (recording is not JsonElement r) return ("", "", 0, "", "");
        JsonElement? work = r.Arr("relations").Where(x => x.Str("type") == "performance" && x.Str("target-type") == "work").Select(x => x.Obj("work")).FirstOrDefault(found => found != null);
        if (work is not JsonElement w) return ("", "", 0, "", "");
        string title = w.Str("title") ?? "";
        string Composer(JsonElement e) => e.Arr("relations").Where(x => x.Str("type") is "composer" or "writer").Select(x => x.Obj("artist")?.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
        string composer = Composer(w);
        // the parent work: a "parts" relation pointing back
        JsonElement parentRel = w.Arr("relations").FirstOrDefault(x => x.Str("type") == "parts" && x.Str("direction") == "backward" && x.Obj("work") != null);
        if (parentRel.ValueKind == JsonValueKind.Object && parentRel.Obj("work") is JsonElement parent)
        {
            string parentTitle = parent.Str("title") ?? "";
            if (composer.Length == 0) composer = Composer(parent);
            string movementName = title.StartsWith(parentTitle, StringComparison.OrdinalIgnoreCase) ? title[parentTitle.Length..].TrimStart(':', ' ', ',', '-', '–') : title;
            // "I. Allegro con brio" → 1, "Allegro con brio"
            int number = (int)parentRel.Num("ordering-key");
            Match roman = Regex.Match(movementName, @"^([IVXLC]+)\.\s+(.*)$");
            if (roman.Success)
            {
                if (number == 0) number = RomanNumber(roman.Groups[1].Value);
                movementName = roman.Groups[2].Value;
            }
            return (parentTitle, movementName, number, composer, parent.Str("id") ?? "");
        }
        return (title, "", 0, composer, "");
    }

    private static int RomanNumber(string roman)
    {
        Dictionary<char, int> v = new() { ['I'] = 1, ['V'] = 5, ['X'] = 10, ['L'] = 50, ['C'] = 100 };
        int total = 0;
        for (int i = 0; i < roman.Length; i++)
        {
            int value = v[roman[i]];
            total += i + 1 < roman.Length && v[roman[i + 1]] > value ? -value : value;
        }
        return total;
    }

    private static string Credit(JsonElement e)
    {
        StringBuilder sb = new();
        foreach (JsonElement c in e.Arr("artist-credit"))
            sb.Append(c.Str("name") ?? c.Obj("artist")?.Str("name") ?? "").Append(c.Str("joinphrase") ?? "");
        return sb.ToString().Trim();
    }

    private static string FirstArtistId(JsonElement e) =>
        e.Arr("artist-credit").Select(c => c.Obj("artist")?.Str("id") ?? "").FirstOrDefault(id => id.Length > 0) ?? "";

    /// <summary>The main credited artist alone ("Kanye West" of "Kanye West feat. Rihanna").</summary>
    public static string MainArtist(string credit)
    {
        Match m = Regex.Match(credit, @"^(.*?)(\s+(feat\.?|ft\.?|featuring|with|&|and|x|vs\.?)\s+|,\s)", RegexOptions.IgnoreCase);
        return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value.Trim() : credit;
    }

    private static string TypeOf(JsonElement? group)
    {
        if (group is not JsonElement g) return "";
        string[] secondary = g.Arr("secondary-types").Select(t => t.GetString() ?? "").Where(t => t.Length > 0).ToArray();
        if (secondary.Length > 0) return secondary[0] == "Mixtape/Street" ? "Mixtape" : secondary[0];
        return g.Str("primary-type") ?? "";
    }

    private static List<string> Genres(JsonElement e) =>
        e.Arr("genres").OrderByDescending(g => g.Num("count")).Select(g => g.Str("name") ?? "").Where(n => n.Length > 0)
         .Take(3).Select(n => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n)).ToList();

    // ================================================================ matching songs to the release

    /// <summary>
    /// Which of the release's tracks each song is: by disc and track number when they agree with the title, else by the
    /// closest title. Returns the matches and how sure they are (0 to 1, the average likeness of the titles).
    /// </summary>
    public static (Dictionary<string, MbTrack> Matches, double Sureness) MatchSongs(Release rel, IReadOnlyList<StoredTrack> songs)
    {
        Dictionary<string, MbTrack> matches = new(StringComparer.OrdinalIgnoreCase);
        HashSet<MbTrack> taken = new();
        double total = 0;

        // first the songs whose numbers point at a track with a similar title (or a similar length)
        List<StoredTrack> rest = new();
        foreach (StoredTrack song in songs)
        {
            int no = Num(song.Tag("track_no"));
            int disc = Math.Max(1, Num(song.Tag("disc_no")));
            MbTrack? byNumber = rel.Tracks.FirstOrDefault(t => t.Position == no && t.Disc == disc && !taken.Contains(t));
            if (byNumber != null)
            {
                double like = Likeness(song.Tag("title"), byNumber.Title);
                bool lengthOk = song.DurationMs > 0 && byNumber.LengthMs > 0 && Math.Abs(song.DurationMs - byNumber.LengthMs) < 4000;
                if (like >= 0.6 || (lengthOk && like >= 0.3))
                {
                    matches[song.Path] = byNumber;
                    taken.Add(byNumber);
                    total += Math.Max(like, lengthOk ? 0.85 : 0);
                    continue;
                }
            }
            rest.Add(song);
        }
        // then by title
        foreach (StoredTrack song in rest)
        {
            (MbTrack? best, double like) = rel.Tracks.Where(t => !taken.Contains(t))
                .Select(t => ((MbTrack?)t, Likeness(song.Tag("title").Length > 0 ? song.Tag("title") : Path.GetFileNameWithoutExtension(song.Path), t.Title)))
                .OrderByDescending(x => x.Item2).FirstOrDefault();
            if (best != null && like >= 0.5)
            {
                matches[song.Path] = best;
                taken.Add(best);
                total += like;
            }
        }
        double sureness = songs.Count == 0 ? 0 : total / songs.Count;
        return (matches, sureness);
    }

    private static int Num(string text)
    {
        Match m = Regex.Match(text, @"\d+");
        return m.Success && int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    /// <summary>How alike two titles are (0 to 1), ignoring case, accents, punctuation and "(feat. ...)" parts.</summary>
    public static double Likeness(string a, string b)
    {
        string x = Plain(a), y = Plain(b);
        if (x.Length == 0 || y.Length == 0) return 0;
        if (x == y) return 1;
        if (x.Contains(y) || y.Contains(x)) return 0.9;
        int distance = Levenshtein(x, y);
        return Math.Max(0, 1 - (double)distance / Math.Max(x.Length, y.Length));
    }

    private static string Plain(string s)
    {
        s = Regex.Replace(s, @"[\(\[](feat|ft|with|prod)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"^\d{1,3}[\s.\-_]+", "");   // "03 - Title" from a file name
        string d = s.Normalize(NormalizationForm.FormD);
        StringBuilder sb = new(d.Length);
        foreach (char c in d)
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static int Levenshtein(string a, string b)
    {
        int[] prev = new int[b.Length + 1], cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    // ================================================================ what changes

    public sealed record Options(HashSet<string> Fields, bool FullDate, bool OriginalYear, bool Genres, bool ArtistCredits, bool Ids, bool Classical = true);

    public static Options OptionsFrom(AppConfig c) => new(new HashSet<string>(c.MbFields ?? new(), StringComparer.OrdinalIgnoreCase),
                                                          c.MbFullDate, c.MbOriginalYear, c.MbGenres, c.MbArtistCredits, c.MbIds, c.MbClassical);

    /// <summary>The new values for one song (only those that differ from what it has).</summary>
    public static Dictionary<string, string> Changes(Release rel, MbTrack track, StoredTrack song, Options o)
    {
        Dictionary<string, string> changes = new();
        void Set(string key, string value)
        {
            if (!o.Fields.Contains(key) || value.Length == 0) return;
            if (!string.Equals(value, song.Tag(key), StringComparison.Ordinal)) changes[key] = value;
        }

        Set("title", track.Title);
        Set("artist", o.ArtistCredits ? track.Artist : MainArtist(track.Artist));
        Set("album", rel.Title);
        Set("album_artist", rel.Artist);
        string date = o.OriginalYear && rel.OriginalDate.Length > 0 ? rel.OriginalDate : rel.Date;
        if (date.Length > 0) Set("year", o.FullDate ? date : date[..Math.Min(4, date.Length)]);
        Set("track_no", track.Position.ToString(CultureInfo.InvariantCulture));
        if (rel.DiscCount > 1 || song.Tag("disc_no").Length > 0) Set("disc_no", track.Disc.ToString(CultureInfo.InvariantCulture));
        Set("label", rel.Label);
        Set("release_type", rel.Type);
        if (rel.Media.TryGetValue(track.Disc, out var medium))
        {
            Set("media_type", medium.Format);
            Set("disc_name", medium.Title);
        }
        if (o.Genres && rel.Genres.Count > 0 && song.Tag("genre").Length == 0) Set("genre", string.Join("; ", rel.Genres));
        if (o.Classical)
        {
            // classical works: only what MusicBrainz knows, never emptying what the song has
            void Add(string key, string value)
            {
                if (value.Length > 0 && !string.Equals(value, song.Tag(key), StringComparison.Ordinal)) changes[key] = value;
            }
            Add("composer", track.Composer);
            Add("work", track.Work);
            Add("section", track.Section);
            Add("movement_name", track.MovementName);
            if (track.Movement > 0) Add("movement", track.Movement.ToString(CultureInfo.InvariantCulture));
            Add("conductor", track.Conductor);
        }
        foreach ((string key, string value) in rel.Extra)
            if (value.Length > 0 && !string.Equals(value, song.Tag(key), StringComparison.Ordinal)) changes[key] = value;
        if (o.Ids && rel.Id.Length > 0 && !rel.Id.Contains(':'))   // only MusicBrainz's own ids (not "vgmdb:123")
        {
            changes["mb_release_id"] = rel.Id;
            if (track.RecordingId.Length > 0) changes["mb_recording_id"] = track.RecordingId;
            if (track.ArtistId.Length > 0) changes["mb_artist_id"] = track.ArtistId;
            if (rel.ArtistId.Length > 0) changes["mb_album_artist_id"] = rel.ArtistId;
            if (rel.ReleaseGroupId.Length > 0) changes["mb_release_group_id"] = rel.ReleaseGroupId;
        }
        return changes;
    }
}
