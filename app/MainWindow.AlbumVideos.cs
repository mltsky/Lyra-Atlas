using System.IO;
using System.Text.RegularExpressions;
using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcVideo;

namespace HtpcPlayer;

// An album's videos (a deluxe edition's music videos, a live DVD's...): shown in the desktop mode's opened album after its
// songs. They are found three ways: in the album's own folder (the folder its songs are in), linked to its songs in the
// video library, or in the video library under its artist and a folder named after the album (where "Organize the
// files" put them). The ones kept elsewhere can be moved into their album's folder (Tools), with a backup to undo; once
// there, "Organize the files" leaves them where they are (Organizer: a folder with music in it is an album's).
public partial class MainWindow
{
    private readonly Dictionary<string, List<AlbumVideo>> albumVideoCache = new();
    private bool albumVideoWatch;

    private static string VideoKey(string text) => SearchText.Normalize(text).Replace(" ", "");

    // "Kiss (2012)", "Kiss [Deluxe]" → "Kiss"
    private static readonly Regex YearSuffix = new(@"\s*[\(\[]\s*\d{4}\s*[\)\]]\s*$", RegexOptions.Compiled);
    // "パフューム (Perfume)" → "パフューム"
    private static readonly Regex Romanized = new(@"\s*\([^()]*\)\s*$", RegexOptions.Compiled);
    private static readonly Regex LeadingNumber = new(@"^\s*(?:\d{1,2}[-.]\s*)?(\d{1,3})(?=[\s._\-)])", RegexOptions.Compiled);

    IReadOnlyList<AlbumVideo> IDesktopHost.AlbumVideos(AlbumInfo album)
    {
        try
        {
            // (kept per album until the video library changes: opening an album doesn't go through every video each time)
            if (!albumVideoWatch && videoLibrary != null)
            {
                albumVideoWatch = true;
                videoLibrary.Changed += () => { lock (albumVideoCache) albumVideoCache.Clear(); };
            }
            string key = album.Artist + "\u001f" + album.Title + "\u001f" + album.Tracks.Count;
            lock (albumVideoCache)
                if (albumVideoCache.TryGetValue(key, out List<AlbumVideo>? known)) return known;
            List<AlbumVideo> found = FindAlbumVideos(album.Artist, album.Title, album.Tracks);
            lock (albumVideoCache)
            {
                if (albumVideoCache.Count > 400) albumVideoCache.Clear();
                albumVideoCache[key] = found;
            }
            return found;
        }
        catch (Exception ex)
        {
            CrashLog.Write("album videos", ex);
            return Array.Empty<AlbumVideo>();
        }
    }

    private List<AlbumVideo> FindAlbumVideos(string albumArtist, string albumTitle, IReadOnlyList<LibTrack> tracks)
    {
        List<AlbumVideo> found = new();
        if (videoLibrary == null || tracks.Count == 0) return found;
        HashSet<string> dirs = tracks.Select(t => SafeDir(t.Url)).Where(d => d.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> urls = tracks.Select(t => t.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string home = dirs.FirstOrDefault() ?? "";
        string artist = VideoKey(albumArtist), title = VideoKey(albumTitle);
        string firstArtist = VideoKey(tracks[0].Artist);
        HashSet<string> excluded = (config.AlbumVideoExcluded ?? new()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (VideoItem item in videoLibrary.Items)
        {
            if (item.Missing || item.Extra != null || item.Parts.Count == 0) continue;
            if (excluded.Contains(artist + "|" + title + "|" + item.Id)) continue;   // "not part of this album"
            string dir = SafeDir(item.Parts[0].Path);
            bool inFolder = dir.Length > 0 && dirs.Contains(dir);
            bool linked = item.Songs.Any(s => urls.Contains(s.Url));
            // where "Organize the files" put an album's videos: ...\<artist>\<album> — both folder names must be the album's
            // (a disc — DVD, Blu-ray, image — is a release of its own: never taken for an album's video)
            bool disc = item.Parts.Any(p => p.Source != SourceKind.File);
            bool named = false;
            if (!inFolder && !linked && !disc && item.IsMusic && title.Length > 0)
            {
                string folder = VideoKey(YearSuffix.Replace(Path.GetFileName(dir), ""));
                string parent = VideoKey(Romanized.Replace(Path.GetFileName(SafeDir(dir)), ""));
                named = folder == title && (parent == artist || parent == firstArtist);
            }
            if (!inFolder && !linked && !named) continue;
            int? number = null;
            Match m = LeadingNumber.Match(Path.GetFileNameWithoutExtension(item.Parts[0].Path));
            if (m.Success && int.TryParse(m.Groups[1].Value, out int n)) number = n;
            found.Add(new AlbumVideo(item, number, item.Title.Length > 0 ? item.Title : Path.GetFileNameWithoutExtension(item.Parts[0].Path), inFolder, home) { ByFolders = named });
        }
        return found.OrderBy(v => v.Number ?? int.MaxValue).ThenBy(v => v.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string SafeDir(string path)
    {
        try { return Path.GetDirectoryName(path) ?? ""; }
        catch { return ""; }
    }

    IReadOnlyList<AlbumVideo> Screens.IScreenHost.AlbumVideosFor(AlbumInfo album) => ((IDesktopHost)this).AlbumVideos(album);

    void Screens.IScreenHost.ExcludeAlbumVideo(AlbumInfo album, VideoItem item)
    {
        config.AlbumVideoExcluded ??= new();
        string key = VideoKey(album.Artist) + "|" + VideoKey(album.Title) + "|" + item.Id;
        if (!config.AlbumVideoExcluded.Contains(key, StringComparer.OrdinalIgnoreCase)) config.AlbumVideoExcluded.Add(key);
        config.Save();
        lock (albumVideoCache) albumVideoCache.Clear();
        ShowToast(loc["video.not_this_album_done"]);
    }

    void IDesktopHost.PlayAlbumVideo(VideoItem item)
    {
        HideDesktop();
        movieBackToDesktop = true;
        ((Screens.IScreenHost)this).PlayVideoFromMini(item);
    }

    /// <summary>Every album's videos kept outside its folder.</summary>
    private List<AlbumVideo> AwayAlbumVideos()
    {
        if (videoLibrary == null) return new();
        // (every category's albums: the songs grouped by album artist and album)
        // (only those found by their folders: one linked to a song by hand may be a release of its own)
        return library.AllTracks.Where(t => t.Album.Length > 0)
            .GroupBy(t => (Artist: t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist, t.Album))
            .SelectMany(g => FindAlbumVideos(g.Key.Artist, g.Key.Album, g.ToList()))
            .Where(v => !v.InAlbumFolder && v.AlbumFolder.Length > 0 && v.ByFolders)
            .GroupBy(v => v.Item.Id).Select(g => g.First()).ToList();
    }

    int IDesktopHost.AlbumVideosAway()
    {
        try { return AwayAlbumVideos().Count; }
        catch { return 0; }
    }

    IReadOnlyList<(string Id, string Title, string To)> IDesktopHost.AlbumVideosAwayList()
    {
        try { return AwayAlbumVideos().Select(v => (v.Item.Id, v.Title, v.AlbumFolder)).ToList(); }
        catch { return Array.Empty<(string, string, string)>(); }
    }

    async Task<int> IDesktopHost.MoveAlbumVideosHome(IReadOnlyCollection<string>? onlyIds)
    {
        List<AlbumVideo> away = AwayAlbumVideos();
        if (onlyIds != null) away = away.Where(v => onlyIds.Contains(v.Item.Id)).ToList();   // (the ones ticked)
        if (away.Count == 0) return 0;
        // the albums' folders become the video library's too (a music-video folder), so the videos stay in it once moved
        foreach (string root in away.Select(v => MusicRootOf(v.AlbumFolder)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!videoLibrary.Settings.Folders.Any(f => IsUnder(root, f.Path))) videoLibrary.AddFolder(root, FolderKind.MusicVideos);
        List<OrganizeMove> moves = away.Select(v => new OrganizeMove(v.Item, v.AlbumFolder, Path.GetFileName(v.AlbumFolder))).ToList();
        OrganizeResult result = await Organizer.RunAsync(videoLibrary, moves, text => Dispatcher.BeginInvoke(new Action(() => ShowToast(text))), default, keepAlbumFolders: false);
        config.AlbumVideosBackup = result.Backup;
        config.Save();
        CrashLog.Mark($"album videos moved home: {result.Moved}, skipped {result.Skipped}; backup {result.Backup}");
        foreach (string problem in result.Problems.Take(5)) CrashLog.Mark("album videos: " + problem);
        return result.Moved;
    }

    bool IDesktopHost.CanUndoAlbumVideos => config.AlbumVideosBackup.Length > 0 && Organizer.CanUndo(config.AlbumVideosBackup);

    async Task<int> IDesktopHost.UndoAlbumVideos()
    {
        if (config.AlbumVideosBackup.Length == 0) return 0;
        (int back, int failed) = await Organizer.UndoAsync(videoLibrary, config.AlbumVideosBackup);
        CrashLog.Mark($"album videos moved back: {back}, failed {failed}");
        config.AlbumVideosBackup = "";
        config.Save();
        return back;
    }

    /// <summary>The music folder an album's folder is in (the library's folder), else the album folder's parent's parent.</summary>
    private string MusicRootOf(string albumFolder)
    {
        foreach (string folder in config.MusicFolders ?? new List<string>())
            if (IsUnder(albumFolder, folder)) return folder.TrimEnd('\\');
        return Path.GetDirectoryName(Path.GetDirectoryName(albumFolder) ?? albumFolder) ?? albumFolder;
    }

    private static bool IsUnder(string path, string folder)
    {
        string f = folder.TrimEnd('\\') + "\\";
        return (path.TrimEnd('\\') + "\\").StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }
}
