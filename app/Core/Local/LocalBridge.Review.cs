using System.Runtime.InteropServices;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// The review of new music: what the new-music folder finds waits here, grouped by release, until the user chooses each
// release's MusicBrainz match, its cover, edits its tags, and adds it (or leaves it for later, or refuses it). Adding
// writes the tags and the cover (a tag job, undoable), then the usual steps: cleaning, names, lyrics, putting in place.
public sealed partial class LocalBridge
{
    public sealed class PendingTrack
    {
        public string Path { get; set; } = "";
        public long DurationMs { get; set; }
        public Dictionary<string, string> Tags { get; set; } = new();     // as the file has them
        public Dictionary<string, string> Mb { get; set; } = new();       // what the chosen MusicBrainz release changes
        public Dictionary<string, string> Edits { get; set; } = new();    // the user's own changes to this song
        [System.Text.Json.Serialization.JsonIgnore]
        public MusicBrainzLookup.MbTrack? Match { get; set; }             // the track of the chosen release it was matched to (kept while the app runs)
    }

    public sealed class PendingRelease
    {
        public string Id { get; set; } = "";
        public string Folder { get; set; } = "";
        public DateTime Found { get; set; }
        public string State { get; set; } = "new";                        // new | ready | later
        public List<PendingTrack> Tracks { get; set; } = new();
        public string MbId { get; set; } = "";
        public string MbSummary { get; set; } = "";
        public bool MbSuggested { get; set; }                             // chosen by the automatic lookup (not yet by the user)
        public bool MbHasFront { get; set; }
        public Dictionary<string, string> AlbumEdits { get; set; } = new();
        public string Cover { get; set; } = "keep";                       // keep | mb | file:<path> | candidate:<id>
        public string CoverLabel { get; set; } = "";
        public bool HasCover { get; set; }
        public string Category { get; set; } = "modern";                 // from its new-music folder; the user can change it
        public bool CategoryChosen { get; set; }                          // the user chose it (else its folder's, as it is now)
        public bool FromLibrary { get; set; }                             // songs already in the library, their tags looked up again
        [System.Text.Json.Serialization.JsonIgnore]
        public MusicBrainzLookup.Release? MbRel { get; set; }             // the chosen release's tracks (to move a song to another by hand)
    }

    /// <summary>The category shown, and the one it goes into: the one chosen, else the one the import would decide by
    /// itself (its folder, or the automatic soundtracks / classical guess from the tags as they'll be written).</summary>
    private string ReleaseCategory(PendingRelease r)
    {
        if (r.CategoryChosen || r.Tracks.Count == 0) return r.Category;
        Dictionary<string, string> tags = Effective(r, r.Tracks[0]);
        return CategoryFrom(r.Tracks[0].Path, k => tags.GetValueOrDefault(k, ""));
    }

    public const string RefusedFolderName = "_Refused";

    private static readonly string[] AlbumFields = { "album", "album_artist", "year", "genre", "release_type", "label", "composer", "conductor", "work", "franchise", "st_type", "st_title", "score_kind" };
    private static readonly string[] TrackFields = { "title", "artist", "track_no", "disc_no" };

    private List<PendingRelease>? pending;
    private int reviewCounter;
    private bool reviewApplying;
    private DateTime reviewApplyingSince;
    private readonly HashSet<string> reviewInFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> reviewSuggest = new();
    private bool reviewSuggesting;

    private static string PendingFile => Path.Combine(MusicStore.Dir, "new-music-review.json");

    private List<PendingRelease> Pending()
    {
        if (pending != null) return pending;
        pending = new();
        try
        {
            if (File.Exists(PendingFile) && JsonSerializer.Deserialize<List<PendingRelease>>(File.ReadAllText(PendingFile)) is { } saved)
                pending.AddRange(saved.Where(r => r.Tracks.Count > 0));
        }
        catch { /* start over */ }
        reviewCounter = pending.Count;
        return pending;
    }

    private void SavePending()
    {
        try
        {
            Directory.CreateDirectory(MusicStore.Dir);
            File.WriteAllText(PendingFile, JsonSerializer.Serialize(Pending()));
        }
        catch { /* ignore */ }
    }

    private IEnumerable<string> PendingPaths() => Pending().SelectMany(r => r.Tracks).Select(t => t.Path);

    // ---- releases taken off the review ("Remove from the review"): their files stay, and aren't found as new again

    private static string DismissedFile => Path.Combine(MusicStore.Dir, "new-music-dismissed.json");
    private HashSet<string>? dismissed;

    private HashSet<string> Dismissed()
    {
        if (dismissed != null) return dismissed;
        dismissed = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(DismissedFile) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(DismissedFile)) is { } saved)
                foreach (string p in saved) dismissed.Add(p);
        }
        catch { /* none */ }
        return dismissed;
    }

    private void Dismiss(IEnumerable<string> paths)
    {
        HashSet<string> set = Dismissed();
        foreach (string p in paths) set.Add(p);
        try { File.WriteAllText(DismissedFile, JsonSerializer.Serialize(set.Where(File.Exists).ToList())); }
        catch { /* not kept */ }
    }

    private static readonly string[] KeptTags = { "title", "artist", "album", "album_artist", "year", "genre", "track_no", "disc_no", "release_type", "label", "media_type", "disc_name",
                                                  "composer", "conductor", "work", "section", "movement_name", "movement", "franchise", "st_type", "st_title", "score_kind" };

    /// <summary>New songs join the review, one release per album (by folder, album artist and album).</summary>
    private void ReviewAdd(List<StoredTrack> fresh, bool fromLibrary = false)
    {
        HashSet<string> already = new(PendingPaths(), StringComparer.OrdinalIgnoreCase);
        if (!fromLibrary) already.UnionWith(Dismissed());
        int added = 0;
        foreach (var group in fresh.Where(t => !already.Contains(t.Path)).GroupBy(t =>
                     (Path.GetDirectoryName(t.Path) ?? "") + "\u0001" + (t.Tag("album_artist").Length > 0 ? t.Tag("album_artist") : t.Tag("artist")) + "\u0001" + t.Tag("album"),
                     StringComparer.OrdinalIgnoreCase))
        {
            List<StoredTrack> songs = group.OrderBy(t => int.TryParse(t.Tag("disc_no"), out int d) ? d : 1)
                                           .ThenBy(t => int.TryParse(t.Tag("track_no"), out int n) ? n : 999).ThenBy(t => t.Path).ToList();
            PendingRelease release = new()
            {
                Id = "r" + (++reviewCounter) + "-" + DateTime.UtcNow.Ticks % 100000,
                Folder = Path.GetDirectoryName(songs[0].Path) ?? "",
                Found = DateTime.Now,
                Category = CategoryOfPath(songs[0].Path),
                FromLibrary = fromLibrary,
                Tracks = songs.Select(t => new PendingTrack
                {
                    Path = t.Path,
                    DurationMs = t.DurationMs,
                    Tags = KeptTags.Where(k => t.Tag(k).Length > 0).ToDictionary(k => k, k => t.Tag(k)),
                }).ToList(),
            };
            try { release.HasCover = CoverFinder.Find(songs[0].Path) != null || TagIO.ReadPicture(songs[0].Path) != null; }
            catch { /* no cover */ }
            Pending().Add(release);
            reviewSuggest.Enqueue(release.Id);
            added++;
        }
        if (added == 0) return;
        SavePending();
        CrashLog.Mark($"revisão: {added} lançamentos novos");
        Notice("local.review_ready", Pending().Count);
        Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = Pending().Count });
        ReviewSuggestNext();
    }

    /// <summary>In the background, the likely MusicBrainz release of each new album is chosen (only when sure; the user still sees it).</summary>
    private void ReviewSuggestNext()
    {
        if (reviewSuggesting || reviewSuggest.Count == 0) return;
        string id = reviewSuggest.Dequeue();
        if (Pending().FirstOrDefault(r => r.Id == id) is not PendingRelease release || release.MbId.Length > 0) { ReviewSuggestNext(); return; }
        reviewSuggesting = true;
        (string artist, string album) = ReviewQuery(release);
        List<StoredTrack> songs = ReviewSongs(release);
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                List<MusicBrainzLookup.Candidate> found = await MusicBrainzLookup.Search(artist, album, songs.Count, token).ConfigureAwait(false);
                foreach (MusicBrainzLookup.Candidate c in found.Where(c => c.Score >= 75).Take(3))
                {
                    MusicBrainzLookup.Release? rel = await MusicBrainzLookup.Get(c.Id, token).ConfigureAwait(false);
                    if (rel == null) continue;
                    (Dictionary<string, MusicBrainzLookup.MbTrack> matches, double sureness) = MusicBrainzLookup.MatchSongs(rel, songs);
                    if (matches.Count == songs.Count && sureness >= 0.8)
                    {
                        Post(() => ReviewUseRelease(release, rel, matches, suggested: true));
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CrashLog.Mark("revisão (sugestão): " + ex.Message);
            }
            catch (OperationCanceledException) { /* closing */ }
            Post(() =>
            {
                reviewSuggesting = false;
                ReviewSuggestNext();
            });
        });
    }

    private static (string Artist, string Album) ReviewQuery(PendingRelease r)
    {
        Dictionary<string, string> first = r.Tracks[0].Tags;
        string album = first.GetValueOrDefault("album", "");
        if (album.Length == 0) album = Path.GetFileName(r.Folder);
        string artist = first.GetValueOrDefault("album_artist", "");
        if (artist.Length == 0) artist = MusicBrainzLookup.MainArtist(first.GetValueOrDefault("artist", ""));
        return (artist, album);
    }

    /// <summary>The release's songs as the file has them (for matching).</summary>
    private static List<StoredTrack> ReviewSongs(PendingRelease r) =>
        r.Tracks.Select(t => new StoredTrack { Path = t.Path, DurationMs = t.DurationMs, Tags = new Dictionary<string, string>(t.Tags) }).ToList();

    private void ReviewUseRelease(PendingRelease release, MusicBrainzLookup.Release rel, Dictionary<string, MusicBrainzLookup.MbTrack> matches, bool suggested)
    {
        if (!Pending().Contains(release)) return;
        MusicBrainzLookup.Options options = MusicBrainzLookup.OptionsFrom(config);
        foreach (PendingTrack t in release.Tracks)
        {
            StoredTrack song = new() { Path = t.Path, DurationMs = t.DurationMs, Tags = new Dictionary<string, string>(t.Tags) };
            t.Mb = matches.TryGetValue(t.Path, out MusicBrainzLookup.MbTrack? track) ? MusicBrainzLookup.Changes(rel, track, song, options) : new();
            t.Match = track;
        }
        release.MbRel = rel;
        release.MbId = rel.Id;
        release.MbSuggested = suggested;
        release.MbHasFront = rel.HasFront;
        string year = (config.MbOriginalYear && rel.OriginalDate.Length > 0 ? rel.OriginalDate : rel.Date) is { Length: >= 4 } d ? d[..4] : "";
        release.MbSummary = string.Join(" · ", new[] { rel.Artist + " – " + rel.Title, year, rel.Type, rel.Label, matches.Count + "/" + release.Tracks.Count }
                                                .Where(x => x.Length > 0));
        if (rel.HasFront && config.MbCover && (!release.HasCover || config.MbCoverReplace) && release.Cover == "keep")
        {
            release.Cover = "mb";
            release.CoverLabel = "MusicBrainz";
        }
        SavePending();
        EmitRelease(release);
    }

    /// <summary>One song's match changed by hand: its tags from the release's track (or none).</summary>
    private void ReviewMatchTo(PendingRelease release, MusicBrainzLookup.Release rel, PendingTrack t, MusicBrainzLookup.MbTrack? track)
    {
        StoredTrack song = new() { Path = t.Path, DurationMs = t.DurationMs, Tags = new Dictionary<string, string>(t.Tags) };
        t.Match = track;
        t.Mb = track != null ? MusicBrainzLookup.Changes(rel, track, song, MusicBrainzLookup.OptionsFrom(config)) : new();
        t.Edits.Remove("title"); t.Edits.Remove("track_no"); t.Edits.Remove("disc_no"); t.Edits.Remove("artist");   // (the old by-hand values were for the old match)
    }

    // ================================================================ what the app sees

    private Dictionary<string, string> Effective(PendingRelease r, PendingTrack t)
    {
        Dictionary<string, string> tags = new(t.Tags);
        foreach ((string k, string v) in t.Mb) tags[k] = v;
        foreach ((string k, string v) in r.AlbumEdits) tags[k] = v;
        foreach ((string k, string v) in t.Edits) tags[k] = v;
        return tags;
    }

    /// <summary>What will be written to one song: only what differs from what the file has.</summary>
    private Dictionary<string, string> FinalChanges(PendingRelease r, PendingTrack t)
    {
        Dictionary<string, string> result = new();
        foreach ((string k, string v) in Effective(r, t))
            if (!string.Equals(t.Tags.GetValueOrDefault(k, ""), v, StringComparison.Ordinal)) result[k] = v;
        // a category chosen other than its folder's is written in the CATEGORY tag (so it is put in the right place); one not
        // chosen is never written: the folder keeps deciding (a release found before the folder got its category stays right)
        // (compared with what the import would decide by itself — the folder, or the automatic soundtracks / classical
        // guess — not just the folder: "modern" chosen for a release that looks like a soundtrack was ignored before)
        if (r.CategoryChosen)
        {
            Dictionary<string, string> tags = Effective(r, t);
            tags.Remove("category");
            if (r.Category != CategoryFrom(t.Path, k => tags.GetValueOrDefault(k, "")) || NormalizeCategory(t.Tags.GetValueOrDefault("category", "")) is string old && old != r.Category)
                result["category"] = r.Category;
        }
        return result;
    }

    private Dictionary<string, object?> Summary(PendingRelease r)
    {
        Dictionary<string, string> first = Effective(r, r.Tracks[0]);
        int changing = r.Tracks.Count(t => FinalChanges(r, t).Count > 0);
        return new()
        {
            ["id"] = r.Id, ["artist"] = first.GetValueOrDefault("album_artist", "") is { Length: > 0 } aa ? aa : first.GetValueOrDefault("artist", ""),
            ["album"] = first.GetValueOrDefault("album", "") is { Length: > 0 } al ? al : Path.GetFileName(r.Folder),
            ["year"] = first.GetValueOrDefault("year", ""), ["count"] = r.Tracks.Count, ["state"] = r.State, ["folder"] = r.Folder,
            ["mb"] = r.MbSummary, ["mb_suggested"] = r.MbSuggested, ["changing"] = changing, ["category"] = ReleaseCategory(r), ["from_library"] = r.FromLibrary, ["dest"] = RootFor(ReleaseCategory(r)),
        };
    }

    private void EmitList()
    {
        Emit(new Dictionary<string, object?>
        {
            ["type"] = "review_list", ["releases"] = Pending().OrderBy(r => r.Found).Select(Summary).ToList(), ["applying"] = reviewApplying,
        });
    }

    /// <summary>A MusicBrainz release id from its id or its link (musicbrainz.org/release/…).</summary>
    private static string MbIdFrom(string text) =>
        System.Text.RegularExpressions.Regex.Match(text, @"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } id ? id.Value : text.Trim();

    private void EmitRelease(PendingRelease r)
    {
        Dictionary<string, object?> m = Summary(r);
        m["type"] = "review_release";
        m["mb_id"] = r.MbId;
        m["mb_source"] = r.MbId.StartsWith("vgmdb:", StringComparison.Ordinal) ? "VGMdb" : r.MbId.StartsWith("discogs:", StringComparison.Ordinal) ? "Discogs" : "MusicBrainz";
        m["cover"] = r.Cover;
        m["cover_label"] = r.CoverLabel;
        m["has_cover"] = r.HasCover;
        m["mb_has_front"] = r.MbHasFront;
        m["album_fields"] = AlbumFields.ToDictionary(k => k, k => Effective(r, r.Tracks[0]).GetValueOrDefault(k, ""));
        // the chosen release's tracks, and which one each song is matched to (to move a song by hand)
        List<MusicBrainzLookup.MbTrack> mbTracks = r.MbRel?.Tracks ?? new();
        m["mb_tracks"] = mbTracks.Select((t, i) => new Dictionary<string, object?>
        {
            ["i"] = i, ["disc"] = t.Disc, ["number"] = t.Number.Length > 0 ? t.Number : t.Position.ToString(), ["title"] = t.Title,
        }).ToList();
        m["tracks"] = r.Tracks.Select(t => new Dictionary<string, object?>
        {
            ["path"] = t.Path, ["file"] = Path.GetFileName(t.Path), ["tags"] = Effective(r, t), ["old"] = t.Tags, ["changed"] = FinalChanges(r, t).Keys.ToList(),
            ["seconds"] = t.DurationMs / 1000, ["match"] = t.Match == null ? -1 : mbTracks.IndexOf(t.Match),
        }).ToList();
        Emit(m);
    }

    /// <summary>A song's cover now (embedded, else its folder's), small, with its real size: to compare with new ones.</summary>
    private static Dictionary<string, object?>? CoverPreview(string path)
    {
        try
        {
            byte[]? raw = TagIO.ReadPicture(path) ?? CoverFinder.Find(path);
            if (raw == null) return null;
            (int Width, int Height)? size = CoverFinder.Measure(raw);
            if (size == null) return null;
            return new() { ["preview"] = Convert.ToBase64String(CoverFinder.ResizeToJpeg(raw, 300)), ["width"] = size.Value.Width, ["height"] = size.Value.Height };
        }
        catch
        {
            return null;
        }
    }

    // ================================================================ commands

    private bool RunReview(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        if (!cmd.StartsWith("review_", StringComparison.Ordinal)) return false;
        if (cmd == "review_list") { EmitList(); return true; }
        // the whole list refused at once (each one as "refuse" does it: left alone, and not offered again)
        if (cmd == "review_refuse_all")
        {
            foreach (PendingRelease waiting in Pending().ToList()) ReviewRefuse(waiting);
            EmitList();
            return true;
        }
        // two releases the tagger split from one album: the songs of "from" join "into" (its MusicBrainz match is made again)
        if (cmd == "review_join")
        {
            PendingRelease? into = Pending().FirstOrDefault(r => r.Id == m.Str("into"));
            PendingRelease? from = Pending().FirstOrDefault(r => r.Id == m.Str("from"));
            if (into != null && from != null && !ReferenceEquals(into, from))
            {
                into.Tracks.AddRange(from.Tracks);
                foreach (PendingTrack t in into.Tracks) t.Mb.Clear();
                Pending().Remove(from);
                SavePending();
                EmitList();
                Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = Pending().Count });
            }
            return true;
        }
        // the whole list cleared (not refused: the files stay where they are, and the next look finds them again)
        if (cmd == "review_clear_all")
        {
            Pending().Clear();
            SavePending();
            EmitList();
            Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = 0 });
            return true;
        }
        // what was refused ("_Refused" of the new-music folders) goes back to where it was, and is looked at again
        if (cmd == "review_unrefuse")
        {
            int back = 0;
            foreach ((string inbox, _) in InboxFolders())
            {
                string refused = Path.Combine(inbox, RefusedFolderName);
                if (!Directory.Exists(refused)) continue;
                foreach (string file in Directory.EnumerateFiles(refused, "*", SearchOption.AllDirectories).ToList())
                {
                    try
                    {
                        string relative = Path.GetRelativePath(refused, file);
                        string to = TagTools.FreePath(Path.Combine(inbox, relative));
                        TagTools.MoveFile(file, to, copy: false);
                        if (TagIO.IsAudio(file)) back++;
                        FileInfo moved = new(to);
                        EnsureSeen().Remove(SeenKey(moved));
                    }
                    catch (Exception ex) { CrashLog.Mark("revisão (trazer de volta " + file + "): " + ex.Message); }
                }
                try { TagTools.CarryPicturesAndClean(refused, inbox, copy: false, deleteEmpty: true, new[] { inbox }); }
                catch { /* the folder stays */ }
                try { if (Directory.Exists(refused) && !Directory.EnumerateFileSystemEntries(refused).Any()) Directory.Delete(refused); }
                catch { /* ignore */ }
            }
            try { File.WriteAllLines(InboxSeenFile, EnsureSeen()); } catch { /* ignore */ }
            Notice("local.review_unrefused", back);
            if (back > 0 && !inboxRunning) InboxRun(announce: false);
            return true;
        }
        if (cmd == "review_retag")
        {
            // albums already in the library, their tags looked up again: they join the review (the same screen as new music —
            // the release found, the changes shown, the cover; "Add" writes them, "Refuse" leaves them as they are)
            List<StoredTrack> songs = Strings(m, "urls").Select(u => store.Get(u)).OfType<StoredTrack>().ToList();
            if (songs.Count == 0) { ok = false; error = "missing_urls"; return true; }
            HashSet<string> waiting = new(PendingPaths(), StringComparer.OrdinalIgnoreCase);
            int before = Pending().Count;
            ReviewAdd(songs, fromLibrary: true);
            CrashLog.Mark($"revisão: {songs.Count} música(s) da biblioteca para buscar as tags de novo ({Pending().Count - before} lançamento(s))");
            EmitList();
            Emit(new Dictionary<string, object?> { ["type"] = "review_opened", ["count"] = Pending().Count - before, ["already"] = songs.Count(t => waiting.Contains(t.Path)) });
            return true;
        }
        if (cmd == "review_apply")
        {
            string[] ids = Strings(m, "ids");
            List<PendingRelease> chosen = ids.Length > 0 ? Pending().Where(r => ids.Contains(r.Id)).ToList() : Pending().Where(r => r.State == "ready").ToList();
            ok = ReviewApply(chosen, m.TryGetProperty("organize", out JsonElement org) && org.ValueKind is JsonValueKind.True or JsonValueKind.False ? org.GetBoolean() : null, ref error);
            return true;
        }
        if (Pending().FirstOrDefault(r => r.Id == m.Str("id")) is not PendingRelease release) { ok = false; error = "unknown_release"; return true; }
        switch (cmd)
        {
            case "review_get":
                EmitRelease(release);
                // a release chosen before the app was last opened: its tracks are fetched again (for moving songs by hand)
                if (release.MbRel == null && release.MbId.Length > 0 && !release.MbId.StartsWith("vgmdb:", StringComparison.Ordinal) && !release.MbId.StartsWith("discogs:", StringComparison.Ordinal))
                {
                    PendingRelease wanted = release;
                    string mbid = release.MbId;
                    List<StoredTrack> songs = ReviewSongs(release);
                    CancellationToken token = mbCancel.Token;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            MusicBrainzLookup.Release? rel = await MusicBrainzLookup.Get(MbIdFrom(mbid), token).ConfigureAwait(false);
                            if (rel == null) return;
                            (Dictionary<string, MusicBrainzLookup.MbTrack> matches, _) = MusicBrainzLookup.MatchSongs(rel, songs);
                            Post(() =>
                            {
                                if (!Pending().Contains(wanted) || wanted.MbRel != null) return;
                                wanted.MbRel = rel;
                                foreach (PendingTrack t in wanted.Tracks) t.Match = matches.TryGetValue(t.Path, out MusicBrainzLookup.MbTrack? found) ? found : null;
                                EmitRelease(wanted);
                            });
                        }
                        catch { /* offline: the songs can't be moved by hand until it is */ }
                    });
                }
                return true;
            case "review_search":
                {
                    (string artist, string album) = ReviewQuery(release);
                    artist = m.Str("artist") ?? artist;
                    album = m.Str("album") ?? album;
                    int count = release.Tracks.Count;
                    string source = m.Str("source") ?? "musicbrainz";   // musicbrainz | vgmdb | discogs
                    string method = m.Str("method") == "fingerprint" ? "fingerprint" : "tags";
                    List<StoredTrack> songs = ReviewSongs(release);
                    string discogsToken = config.DiscogsToken ?? "";
                    CancellationToken token = mbCancel.Token;
                    _ = Task.Run(async () =>
                    {
                        List<MusicBrainzLookup.Candidate> found = new();
                        string? failure = null;
                        try
                        {
                            if (method == "fingerprint")
                            {
                                (found, failure) = await FingerprintCandidates(songs, token).ConfigureAwait(false);
                                source = "musicbrainz";
                            }
                            else found = source == "musicbrainz" ? await MusicBrainzLookup.Search(artist, album, count, token).ConfigureAwait(false)
                                  : await SoundtrackLookup.Search(source, artist, album, discogsToken, token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) { return; }
                        catch (Exception ex) { failure = ex.Message; }
                        Emit(new Dictionary<string, object?>
                        {
                            ["type"] = "review_candidates", ["id"] = release.Id, ["artist"] = artist, ["album"] = album, ["count"] = count, ["error"] = failure, ["source"] = source, ["method"] = method,
                            ["candidates"] = found.Take(12).Select(c => new Dictionary<string, object?>
                            {
                                ["id"] = c.Id, ["title"] = c.Title, ["artist"] = c.Artist, ["date"] = c.Date, ["country"] = c.Country, ["format"] = c.Format,
                                ["tracks"] = c.Tracks, ["label"] = c.Label, ["type"] = c.Type,
                            }).ToList(),
                        });
                    });
                    return true;
                }
            case "review_choose":
                {
                    string mbid = m.Str("mbid") ?? "";
                    // "vgmdb:123" and "discogs:123" (and their links) come from the other sources
                    string? other = SoundtrackLookup.IdFromLink(mbid);
                    List<StoredTrack> songs = ReviewSongs(release);
                    CancellationToken token = mbCancel.Token;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            MusicBrainzLookup.Release? rel = other != null ? await SoundtrackLookup.Get(other, token).ConfigureAwait(false)
                                                                         : await MusicBrainzLookup.Get(MbIdFrom(mbid), token).ConfigureAwait(false);
                            if (rel == null) { Notice("local.review_mb_failed"); return; }
                            (Dictionary<string, MusicBrainzLookup.MbTrack> matches, _) = MusicBrainzLookup.MatchSongs(rel, songs);
                            string? coverFile = null;
                            if (rel.CoverUrl.Length > 0 && await SoundtrackLookup.Cover(rel.CoverUrl, token).ConfigureAwait(false) is byte[] bytes)
                            {
                                try
                                {
                                    string folder = Path.Combine(MusicStore.Dir, "covers");
                                    Directory.CreateDirectory(folder);
                                    coverFile = Path.Combine(folder, rel.Id.Replace(':', '_') + ".jpg");
                                    File.WriteAllBytes(coverFile, bytes);
                                }
                                catch { coverFile = null; }
                            }
                            Post(() =>
                            {
                                ReviewUseRelease(release, rel, matches, suggested: false);
                                if (coverFile != null && config.MbCover && (!release.HasCover || config.MbCoverReplace) && release.Cover == "keep")
                                {
                                    release.Cover = "file:" + coverFile;
                                    release.CoverLabel = rel.Id.StartsWith("vgmdb:", StringComparison.Ordinal) ? "VGMdb" : "Discogs";
                                    SavePending();
                                    EmitRelease(release);
                                }
                            });
                        }
                        catch (OperationCanceledException) { /* closing */ }
                        catch (Exception ex) { Notice("local.review_mb_failed_why", ex.Message); }
                    });
                    return true;
                }
            case "review_clear_mb":
                foreach (PendingTrack t in release.Tracks) t.Mb.Clear();
                release.MbId = release.MbSummary = "";
                release.MbSuggested = false;
                if (release.Cover == "mb") { release.Cover = "keep"; release.CoverLabel = ""; }
                SavePending();
                EmitRelease(release);
                return true;
            // a song moved by hand to another track of the chosen release (-1: none), or two songs swapped
            case "review_assign":
            case "review_swap":
                {
                    if (release.MbRel == null) { Notice("local.review_rematch"); return true; }
                    MusicBrainzLookup.Release rel = release.MbRel;
                    PendingTrack? Find(string? path) => release.Tracks.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
                    PendingTrack? one = Find(m.Str(cmd == "review_swap" ? "a" : "path"));
                    if (one == null) { ok = false; error = "bad_song"; return true; }
                    MusicBrainzLookup.MbTrack? target;
                    PendingTrack? other = null;
                    if (cmd == "review_swap")
                    {
                        other = Find(m.Str("b"));
                        if (other == null) { ok = false; error = "bad_song"; return true; }
                        target = other.Match;
                        MusicBrainzLookup.MbTrack? mine = one.Match;
                        ReviewMatchTo(release, rel, other, mine);
                        ReviewMatchTo(release, rel, one, target);
                    }
                    else
                    {
                        int index = (int)m.Num("index");
                        target = index >= 0 && index < rel.Tracks.Count ? rel.Tracks[index] : null;
                        // (a track of the release belongs to one song: whoever had it has none now)
                        if (target != null && release.Tracks.FirstOrDefault(t => ReferenceEquals(t.Match, target) && !ReferenceEquals(t, one)) is PendingTrack had)
                            ReviewMatchTo(release, rel, had, null);
                        ReviewMatchTo(release, rel, one, target);
                    }
                    release.MbSummary = System.Text.RegularExpressions.Regex.Replace(release.MbSummary, @"\d+/\d+$", release.Tracks.Count(t => t.Match != null) + "/" + release.Tracks.Count);
                    SavePending();
                    EmitRelease(release);
                    return true;
                }
            case "review_edit":
                {
                    string key = m.Str("key") ?? "";
                    string value = (m.Str("value") ?? "").Trim();
                    if (!TagIO.IsEditable(key)) { ok = false; error = "bad_field"; return true; }
                    string? path = m.Str("path");
                    if (string.IsNullOrEmpty(path))
                    {
                        release.AlbumEdits[key] = value;
                        foreach (PendingTrack t in release.Tracks) t.Edits.Remove(key);   // an album value wins over older per-song edits
                    }
                    else if (release.Tracks.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase)) is PendingTrack track)
                        track.Edits[key] = value;
                    SavePending();
                    EmitRelease(release);
                    return true;
                }
            case "review_cover":
                {
                    string choice = m.Str("choice") ?? "keep";
                    if (!(choice is "keep" or "mb" || choice.StartsWith("file:", StringComparison.Ordinal) || (choice.StartsWith("candidate:", StringComparison.Ordinal) && coverSearch.Has(choice[10..]))))
                    { ok = false; error = "bad_cover"; return true; }
                    release.Cover = choice;
                    release.CoverLabel = m.Str("label") ?? "";
                    SavePending();
                    EmitRelease(release);
                    return true;
                }
            case "review_cover_search":
                {
                    (string artist, string album) = ReviewQuery(release);
                    Dictionary<string, string> first = Effective(release, release.Tracks[0]);
                    artist = first.GetValueOrDefault("album_artist", "") is { Length: > 0 } a ? a : artist;
                    album = first.GetValueOrDefault("album", "") is { Length: > 0 } b ? b : album;
                    string id = release.Id;
                    string firstPath = release.Tracks[0].Path;
                    string mbid = release.MbHasFront ? release.MbId : "";
                    _ = Task.Run(async () =>
                    {
                        // first what there is to compare with: the cover now, and MusicBrainz's
                        if (CoverPreview(firstPath) is Dictionary<string, object?> current)
                        {
                            current["type"] = "review_cover_extra";
                            current["choice"] = "keep";
                            current["release_id"] = id;
                            Emit(current);
                        }
                        if (mbid.Length > 0 && await MusicBrainzLookup.CoverPreview(mbid, CancellationToken.None).ConfigureAwait(false) is byte[] small
                            && CoverFinder.Measure(small) != null)
                        {
                            Emit(new Dictionary<string, object?>
                            {
                                ["type"] = "review_cover_extra", ["choice"] = "mb", ["release_id"] = id, ["preview"] = Convert.ToBase64String(CoverFinder.ResizeToJpeg(small, 300)),
                                ["width"] = 0, ["height"] = 0,
                            });
                        }
                        coverSearch.Start(artist, album, Array.Empty<string>(), o =>
                        {
                            // the same search as the tag editor's, told apart for the review
                            if (o is Dictionary<string, object?> d && d.TryGetValue("type", out object? type) && type is string t)
                            {
                                d["type"] = "review_" + t;
                                d["release_id"] = id;
                            }
                            Emit(o);
                        });
                    });
                    return true;
                }
            case "review_state":
                release.State = m.Str("state") is "ready" or "later" or "new" ? m.Str("state")! : "new";
                SavePending();
                EmitList();
                return true;
            case "review_previews":
                {
                    // the cover now and the one chosen, small, for the review screen to show side by side
                    string id = release.Id, first = release.Tracks[0].Path, cover = release.Cover, mbid = release.MbId;
                    _ = Task.Run(async () =>
                    {
                        Dictionary<string, object?>? nowInfo = CoverPreview(first);
                        string? now = nowInfo?["preview"] as string;
                        string? chosen = null;
                        int chosenW = 0, chosenH = 0;
                        bool chosenFull = false;
                        try
                        {
                            byte[]? raw = null;
                            if (cover == "mb" && mbid.Length > 0) raw = await MusicBrainzLookup.CoverPreview(mbid, CancellationToken.None).ConfigureAwait(false);
                            else if (cover.StartsWith("file:", StringComparison.Ordinal) && File.Exists(cover[5..])) raw = await File.ReadAllBytesAsync(cover[5..]).ConfigureAwait(false);
                            if (raw != null && CoverFinder.Measure(raw) is (int Width, int Height) size)
                            {
                                chosen = Convert.ToBase64String(CoverFinder.ResizeToJpeg(raw, 300));
                                (chosenW, chosenH) = size;
                                chosenFull = cover.StartsWith("file:", StringComparison.Ordinal);   // (MusicBrainz's: its preview's size)
                            }
                        }
                        catch { /* no preview */ }
                        Emit(new Dictionary<string, object?>
                        {
                            ["type"] = "review_previews", ["id"] = id, ["now"] = now, ["chosen"] = chosen,
                            ["now_w"] = nowInfo?["width"], ["now_h"] = nowInfo?["height"], ["chosen_w"] = chosenW, ["chosen_h"] = chosenH, ["chosen_full"] = chosenFull,
                        });
                    });
                    return true;
                }
            case "review_category":
                release.Category = NormalizeCategory(m.Str("category")) ?? "modern";
                release.CategoryChosen = true;
                SavePending();
                EmitRelease(release);
                return true;
            case "review_refuse":
                ReviewRefuse(release);
                return true;
            case "review_dismiss":
                // off the list, the files left where they are (and not brought back by the next look)
                Pending().Remove(release);
                SavePending();
                if (!release.FromLibrary) Dismiss(release.Tracks.Select(t => t.Path));
                EmitList();
                return true;
        }
        ok = false;
        error = "unknown_command";
        return true;
    }

    // ================================================================ refusing

    private void ReviewRefuse(PendingRelease release)
    {
        Pending().Remove(release);
        SavePending();
        EmitList();
        if (release.FromLibrary) return;   // (songs of the library, their tags looked up again: they stay as they are)
        string mode = config.InboxRefused ?? "move";
        string inbox = InboxFolders().Select(i => i.Folder).FirstOrDefault(f => IsUnder(release.Tracks[0].Path, f)) ?? (config.InboxFolder ?? "").Trim();
        List<string> paths = release.Tracks.Select(t => t.Path).ToList();
        _ = Task.Run(() =>
        {
            int done = 0;
            foreach (string path in paths)
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    if (mode == "recycle") { if (Recycle(path)) done++; }
                    else if (mode == "move" && inbox.Length > 0)
                    {
                        string relative = Path.GetRelativePath(inbox, path);
                        if (relative.StartsWith("..", StringComparison.Ordinal)) relative = Path.GetFileName(path);
                        string to = TagTools.FreePath(Path.Combine(inbox, RefusedFolderName, relative));
                        TagTools.MoveFile(path, to, copy: false);
                        done++;
                    }
                    else
                    {
                        FileInfo f = new(path);
                        Post(() => EnsureSeen().Add(SeenKey(f)));   // left where it is, not offered again
                        done++;
                    }
                }
                catch (Exception ex)
                {
                    CrashLog.Mark("revisão (recusar " + path + "): " + ex.Message);
                }
            }
            if (mode is "move" or "recycle")
            {
                // the album's pictures go along to "_Refused" (or are left behind with the folder)
                string relativeFolder = inbox.Length > 0 ? Path.GetRelativePath(inbox, release.Folder) : "";
                string target = mode == "move" && inbox.Length > 0 && !relativeFolder.StartsWith("..", StringComparison.Ordinal)
                    ? Path.Combine(inbox, RefusedFolderName, relativeFolder) : release.Folder;
                TagTools.CarryPicturesAndClean(release.Folder, target, copy: false, deleteEmpty: true, new[] { inbox });
            }
            Post(() =>
            {
                try { File.WriteAllLines(InboxSeenFile, EnsureSeen()); } catch { /* ignore */ }
                Notice("local.review_refused", done);
                Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = Pending().Count });
            });
        });
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        public int Aborted;
        public IntPtr Mappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOp op);

    /// <summary>To the Recycle Bin (silently, no questions).</summary>
    private static bool Recycle(string path)
    {
        ShFileOp op = new()
        {
            Func = 3,                                   // FO_DELETE
            From = path + "\0\0",
            Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400,  // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI
        };
        return SHFileOperation(ref op) == 0 && op.Aborted == 0;
    }

    // ================================================================ adding to the library

    /// <summary>
    /// The chosen releases: their covers fetched, their tags and covers written (one undoable tag job), then the songs join
    /// the library and go through the usual steps (cleaning, names, lyrics, putting in place), without another lookup.
    /// </summary>
    private bool ReviewApply(List<PendingRelease> releases, bool? organize, ref string? error)
    {
        if (releases.Count == 0) { error = "nothing_to_do"; return false; }
        // (an earlier one that never finished doesn't block the review forever)
        if (reviewApplying && DateTime.UtcNow - reviewApplyingSince > TimeSpan.FromMinutes(5)) reviewApplying = false;
        bool fresh = releases.Any(r => Pending().Contains(r));
        if (fresh)
        {
            foreach (PendingRelease r in releases) Pending().Remove(r);
            foreach (PendingRelease r in releases) foreach (var t in r.Tracks) reviewInFlight.Add(t.Path);   // (not found again meanwhile)
            SavePending();
            EmitList();
            Notice("local.review_adding", releases.Count, releases.Sum(r => r.Tracks.Count));
        }
        if (reviewApplying || FilesBusy)
        {
            // busy with other files (the last import still being put in place, a tag job…): these wait their turn —
            // before, they were refused, and had to be added again
            CrashLog.Mark("revisão: esperando os arquivos ficarem livres");
            _ = Task.Delay(1500).ContinueWith(_ => Post(() =>
            {
                string? later = null;
                ReviewApply(releases, organize, ref later);
            }));
            return true;
        }
        reviewApplying = true;
        reviewApplyingSince = DateTime.UtcNow;
        CrashLog.Mark("revisão: adicionando " + releases.Count + " lançamento(s), pôr no lugar: " + (organize?.ToString() ?? "padrão"));
        var plan = releases.Select(r => (Release: r, Changes: r.Tracks.Where(t => File.Exists(t.Path)).ToDictionary(t => t.Path, t => FinalChanges(r, t)))).ToList();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            Dictionary<string, byte[]> covers = new();
            foreach (var (r, _) in plan)
            {
                try
                {
                    byte[]? bytes = null;
                    if (r.Cover == "mb" && r.MbId.Length > 0) bytes = await MusicBrainzLookup.Cover(r.MbId, token).ConfigureAwait(false);
                    else if (r.Cover.StartsWith("file:", StringComparison.Ordinal) && File.Exists(r.Cover[5..])) bytes = await File.ReadAllBytesAsync(r.Cover[5..], token).ConfigureAwait(false);
                    else if (r.Cover.StartsWith("candidate:", StringComparison.Ordinal)) bytes = await coverSearch.DownloadAsync(r.Cover[10..], Emit).ConfigureAwait(false);
                    if (bytes != null && CoverFinder.Measure(bytes) != null) covers[r.Id] = bytes;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    CrashLog.Mark("revisão (capa " + r.Id + "): " + ex.Message);
                }
            }
            Post(() => ReviewWrite(plan, covers, organize));
        });
        return true;
    }

    private void ReviewWrite(List<(PendingRelease Release, Dictionary<string, Dictionary<string, string>> Changes)> plan, Dictionary<string, byte[]> covers, bool? organize)
    {
        if (FilesBusy)
        {
            _ = Task.Delay(1000).ContinueWith(_ => Post(() => ReviewWrite(plan, covers, organize)));
            return;
        }
        // (songs already in the library — their tags looked up again — aren't new music: no import steps, and put in place
        // by moving, never copied)
        HashSet<string> retagged = new(plan.Where(p => p.Release.FromLibrary).SelectMany(p => p.Release.Tracks.Select(t => t.Path)), StringComparer.OrdinalIgnoreCase);
        List<string> urls = plan.SelectMany(p => p.Changes.Keys).Where(u => !retagged.Contains(u)).ToList();
        TagJob job = NewJob("review", true);
        foreach ((PendingRelease r, Dictionary<string, Dictionary<string, string>> changes) in plan)
        {
            byte[]? cover = covers.GetValueOrDefault(r.Id);
            foreach ((string url, Dictionary<string, string> c) in changes)
                if (c.Count > 0 || cover != null) job.Items.Add((url, c, cover));
        }
        void Continue()
        {
            // the songs, as they are now, join the library
            _ = Task.Run(() =>
            {
                List<StoredTrack> read = new();
                foreach (string url in urls)
                {
                    try { read.Add(TagIO.Read(url)); }
                    catch (Exception ex) { CrashLog.Mark("revisão (ler " + url + "): " + ex.Message); }
                }
                Post(() =>
                {
                    foreach (StoredTrack t in read) if (!store.Contains(t.Path)) store.Add(t);
                    pages = null;
                    EmitEvent("library_changed");
                    if (retagged.Count > 0 && (organize ?? config.InboxOrganize))
                    {
                        string? notNow = null;
                        if (!StartOrganize(retagged.ToList(), dryRun: false, quiet: true, forceMove: true, then: null, ref notNow))
                            CrashLog.Mark("revisão (biblioteca): não postas no lugar agora (" + notNow + ")");
                    }
                    if (urls.Count == 0)
                    {
                        reviewApplying = false;
                        reviewInFlight.Clear();
                        Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = Pending().Count });
                        return;
                    }
                    NewMusicPipeline(read.Select(t => t.Path).ToList(), lookUp: false, () =>
                    {
                        reviewApplying = false;
                        reviewInFlight.Clear();
                        Emit(new Dictionary<string, object?> { ["type"] = "review_count", ["count"] = Pending().Count });
                    }, organize);
                });
            });
        }
        if (job.Items.Count == 0) { Continue(); return; }
        job.Then = Continue;
        string? error = null;
        if (!StartJob(job, ref error))
        {
            CrashLog.Mark("revisão: " + error);
            Continue();
        }
    }
}
