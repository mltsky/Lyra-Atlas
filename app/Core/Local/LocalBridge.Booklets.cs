using System.IO;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// Booklets from MusicBrainz (the Cover Art Archive): for albums with a MusicBrainz release id, their scanned booklet pages
// (and inlay, tray, liner, back) are saved in a "Booklet" folder beside the songs, where the booklet viewer finds them.
// New music gets them by itself (Settings › Library › New music); the album menu and the library tools look for them for
// music already there.
public sealed partial class LocalBridge
{
    private bool bookletsRunning;

    private bool RunBooklets(string cmd, JsonElement m, ref string? error, out bool ok)
    {
        ok = true;
        if (cmd != "booklets_find") return false;
        List<string> urls = m.Bool("all") ? store.Tracks.Select(t => t.Path).ToList() : Strings(m, "urls").ToList();
        if (urls.Count == 0) { ok = false; error = "missing_urls"; return true; }
        if (bookletsRunning) { ok = false; error = "busy"; return true; }
        FindBooklets(urls, quiet: false, then: null, artistAs: m.Str("artist"), albumAs: m.Str("album"));
        return true;
    }

    /// <summary>The albums' booklets fetched (those with a release id and no booklet folder yet); then <paramref name="then"/>.</summary>
    private void FindBooklets(List<string> urls, bool quiet, Action? then, string? artistAs = null, string? albumAs = null)
    {
        // (other names given: the album is looked up by them, its own release id left aside)
        bool renamed = !string.IsNullOrWhiteSpace(artistAs) && !string.IsNullOrWhiteSpace(albumAs);
        // one per album folder: its release id (from any of its songs)
        // (an album with no release id: looked up on MusicBrainz by its artist and title, see below)
        var albums = Snapshot(urls)
            .GroupBy(t => Path.GetDirectoryName(t.Path) ?? "", StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && Directory.Exists(g.Key))
            .Select(g => (Folder: g.Key,
                          Release: g.Select(t => t.Tag("mb_release_id")).FirstOrDefault(r => r.Length > 0) ?? "",
                          Name: g.First().Tag("album"),
                          Artist: g.Select(t => t.Tag("album_artist")).FirstOrDefault(a => a.Length > 0) ?? g.First().Tag("artist"),
                          Count: g.Count()))
            .Select(a => renamed ? (a.Folder, Release: "", Name: albumAs!.Trim(), Artist: artistAs!.Trim(), a.Count) : a)
            .Where(a => a.Release.Length > 0 || a.Name.Length > 0)
            .Where(a => !HasBooklet(a.Folder))
            .ToList();
        if (albums.Count == 0)
        {
            if (!quiet) Notice("local.booklets_none");
            then?.Invoke();
            return;
        }
        bookletsRunning = true;
        if (!quiet) Notice("local.booklets_looking", albums.Count);
        _ = Task.Run(async () =>
        {
            int found = 0, pagesSaved = 0;
            foreach (var (folder, release, name, artist, count) in albums)
            {
                try
                {
                    List<(string Kind, byte[] Data)> pages = new();
                    if (release.Length > 0)
                        pages = await MusicBrainzLookup.Booklet(release, CancellationToken.None).ConfigureAwait(false);
                    else
                    {
                        // no release id: the releases that surely are this album (a close match), the first with a booklet
                        List<MusicBrainzLookup.Candidate> found0 = await MusicBrainzLookup.Search(artist, name, count, CancellationToken.None).ConfigureAwait(false);
                        foreach (MusicBrainzLookup.Candidate c in found0.Where(c => c.Score >= 95 && MusicBrainzLookup.Likeness(c.Title, name) >= 0.85).Take(3))
                        {
                            pages = await MusicBrainzLookup.Booklet(c.Id, CancellationToken.None).ConfigureAwait(false);
                            if (pages.Count > 0)
                            {
                                CrashLog.Mark($"booklet: {name}: found as release {c.Id}");
                                break;
                            }
                        }
                    }
                    if (pages.Count == 0) continue;
                    string dir = Path.Combine(folder, "Booklet");
                    Directory.CreateDirectory(dir);
                    int n = 0;
                    foreach ((string kind, byte[] data) in pages)
                    {
                        string ext = data.Length > 3 && data[0] == 0x89 && data[1] == 0x50 ? ".png" : ".jpg";
                        File.WriteAllBytes(Path.Combine(dir, $"{++n:00} - {kind}{ext}"), data);
                        pagesSaved++;
                    }
                    found++;
                    Booklets.Forget(folder);   // (shown at once, not after the minute the answer is kept)
                    CrashLog.Mark($"booklet: {name}: {pages.Count} pages");
                }
                catch (Exception ex)
                {
                    CrashLog.Mark("booklet: " + name + ": " + ex.Message);
                }
                await Task.Delay(1100).ConfigureAwait(false);   // (MusicBrainz's servers: about one request a second)
            }
            Post(() =>
            {
                bookletsRunning = false;
                if (!quiet || found > 0) Notice("local.booklets_done", found, pagesSaved);
                if (found > 0)
                {
                    EmitEvent("library_changed");
                    Emit(new Dictionary<string, object?> { ["type"] = "booklets_found", ["count"] = found });
                }
                then?.Invoke();
            });
        });
    }

    /// <summary>A booklet folder (or a PDF) already beside the songs.</summary>
    private static bool HasBooklet(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).Any(Booklets.IsBookletFolder)
                || Directory.EnumerateFiles(folder, "*.pdf").Any();
        }
        catch
        {
            return true;
        }
    }
}
