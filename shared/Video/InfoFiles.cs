using System.Reflection;
using System.Text.Json;

namespace HtpcVideo;

/// <summary>
/// Each video's information in a hidden file next to it, named after it: ".Movie (2001).htpc.json" beside
/// "Movie (2001).mkv", or inside a DVD/Blu-ray folder named after the folder. When the files are moved, renamed by
/// "Organize the files", or the library is lost or started again, the scan reads it back: title, artist, category,
/// information, pictures, watched marks, favorites and resume points come back with the video.
/// </summary>
public static class InfoFiles
{
    private const string Suffix = ".htpc.json";

    /// <summary>Where a video's file goes (null: a disc in a drive, nowhere to write).</summary>
    public static string? PathFor(VideoItem item)
    {
        if (item.Parts.Count == 0) return null;
        VideoPart first = item.Parts[0];
        switch (first.Source)
        {
            case SourceKind.Drive:
                return null;
            case SourceKind.DvdFolder:
            case SourceKind.BluRayFolder:
                string dir = first.Path.TrimEnd('\\', '/');
                return Path.Combine(dir, "." + Path.GetFileName(dir) + Suffix);
            default:
                string? folder = Path.GetDirectoryName(first.Path);
                return folder == null ? null : Path.Combine(folder, "." + Path.GetFileNameWithoutExtension(first.Path) + Suffix);
        }
    }

    /// <summary>The text written for a video (its own fields; where its files are is left out: that's where the file is).</summary>
    public static string Text(VideoItem item)
    {
        VideoItem copy = Copy(item, new VideoItem());
        copy.Id = "";
        copy.Folder = "";
        copy.Root = "";
        copy.Parts = new List<VideoPart>();
        return JsonSerializer.Serialize(copy, VideoLibrary.Json);
    }

    /// <summary>Writes (or rewrites) the hidden file. Returns false where it can't be written (read-only share...).</summary>
    public static bool Write(VideoItem item, string text)
    {
        string? path = PathFor(item);
        if (path == null) return false;
        try
        {
            if (File.Exists(path))
            {
                if (File.ReadAllText(path) == text) return true;
                File.SetAttributes(path, FileAttributes.Normal);   // a hidden file can't be overwritten as it is
            }
            File.WriteAllText(path, text);
            File.SetAttributes(path, FileAttributes.Hidden);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>A video found by a scan: its information from its hidden file, when there is one. true = found.</summary>
    public static bool TryRead(VideoItem fresh)
    {
        string? path = PathFor(fresh);
        if (path == null || !File.Exists(path)) return false;
        try
        {
            VideoItem? saved = JsonSerializer.Deserialize<VideoItem>(File.ReadAllText(path), VideoLibrary.Json);
            if (saved == null) return false;
            // keep what the scan knows about the files; everything else comes from the file
            string id = fresh.Id, folder = fresh.Folder, root = fresh.Root;
            List<VideoPart> parts = fresh.Parts;
            DateTime added = fresh.Added;
            Copy(saved, fresh);
            fresh.Id = id;
            fresh.Folder = folder;
            fresh.Root = root;
            fresh.Parts = parts;
            if (saved.Added == default) fresh.Added = added;
            if (fresh.Poster != null && !File.Exists(fresh.Poster)) { fresh.Poster = null; fresh.PosterIsFrame = false; }
            if (fresh.Fanart != null && !File.Exists(fresh.Fanart)) fresh.Fanart = null;
            if (fresh.Poster == null) fresh.Scraped = false;   // the pictures are gone: look for them again
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static readonly PropertyInfo[] Fields = typeof(VideoItem).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() == null).ToArray();

    private static VideoItem Copy(VideoItem from, VideoItem to)
    {
        foreach (PropertyInfo p in Fields)
        {
            object? value = p.GetValue(from);
            // lists are copied, not shared
            if (value is List<string> strings) value = strings.ToList();
            else if (value is List<SongLink> songs) value = songs.Select(s => new SongLink { Url = s.Url, Artist = s.Artist, Title = s.Title }).ToList();
            else if (value is List<VideoPart> parts) value = parts.Select(x => new VideoPart { Path = x.Path, Source = x.Source, Label = x.Label }).ToList();
            p.SetValue(to, value);
        }
        return to;
    }
}
