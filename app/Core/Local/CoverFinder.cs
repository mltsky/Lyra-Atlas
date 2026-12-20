using System.Collections.Concurrent;

namespace HtpcPlayer.Core.Local;

/// <summary>Album covers for the standalone library: the picture inside the file, or a picture in the album's folder.</summary>
public static class CoverFinder
{
    private static readonly string[] FolderNames = { "cover", "folder", "front", "album", "albumart", "albumartlarge", "thumb" };

    /// <summary>A hidden file in an album's folder whose cover was removed (else its biggest picture became the cover).</summary>
    public const string NoCoverMark = ".lyra-no-cover";

    /// <summary>The album's cover removed: no folder picture stands in for it, and the library's own copy goes.</summary>
    public static void MarkNoCover(string songPath)
    {
        string? dir = Path.GetDirectoryName(songPath);
        if (dir == null || !Directory.Exists(dir)) return;
        try
        {
            string mark = Path.Combine(dir, NoCoverMark);
            if (!File.Exists(mark))
            {
                File.WriteAllText(mark, "");
                File.SetAttributes(mark, FileAttributes.Hidden);
            }
        }
        catch { /* read-only */ }
        Unkeep(songPath, always: true);   // (even if it was kept this session: the removal is what counts)
        Forget(songPath);
    }

    /// <summary>A cover given again: the folder's pictures count again.</summary>
    public static void ClearNoCover(string songPath)
    {
        string? dir = Path.GetDirectoryName(songPath);
        if (dir == null) return;
        try
        {
            string mark = Path.Combine(dir, NoCoverMark);
            if (File.Exists(mark))
            {
                File.SetAttributes(mark, FileAttributes.Normal);
                File.Delete(mark);
            }
        }
        catch { /* ignore */ }
        Forget(songPath);
    }

    /// <summary>The cover pictures beside a song (cover.jpg, folder.png…), to take them away.</summary>
    public static List<string> FolderPictures(string songPath)
    {
        List<string> found = new();
        string? dir = Path.GetDirectoryName(songPath);
        if (dir == null || !Directory.Exists(dir)) return found;
        foreach (string f in Directory.EnumerateFiles(dir))
        {
            string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" && (FolderNames.Contains(name) || name.StartsWith("albumart")))
                found.Add(f);
        }
        return found;
    }
    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" };

    // folder → its cover file ("" = none), so a grid of albums does not list the same folder again and again
    private static readonly ConcurrentDictionary<string, string> folderCovers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file changed (a new cover was written): look again.</summary>
    public static void Forget(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (dir != null) folderCovers.TryRemove(dir, out _);
    }

    /// <summary>A song with no artwork of its own: its disc's (the artwork of the disc's first song that has one).</summary>
    public static Func<string, byte[]?>? DiscFallback { get; set; }

    public static byte[]? Find(string path)
    {
        byte[]? found = null;
        try
        {
            found = TagIO.ReadPicture(path);
            if (found == null && DiscFallback?.Invoke(path) is { } discArt) found = discArt;
            if (found == null && FolderCover(path) is string file) found = File.ReadAllBytes(file);
        }
        catch
        {
            found = null;
        }
        if (found != null)
        {
            Keep(path, found);
            return found;
        }
        // the song is here and has no cover: an old copy (the soundtrack art taken for its cover before) is dropped
        if (File.Exists(path))
        {
            Unkeep(path);
            return null;
        }
        return Kept(path);   // the song or its folder is not reachable now (an unplugged drive): the library's own copy
    }

    // ---- the library's own copy of each album's cover (one per folder), so covers do not depend on the music's drive
    private static readonly ConcurrentDictionary<string, bool> keptFolders = new(StringComparer.OrdinalIgnoreCase);

    private static string KeptDir => Path.Combine(AppConfig.DataDir, "Library", "Covers");

    private static string? KeptPath(string songPath)
    {
        string? dir = Path.GetDirectoryName(songPath);
        if (string.IsNullOrEmpty(dir)) return null;
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(dir.ToLowerInvariant())))[..20];
        return Path.Combine(KeptDir, hash + ".jpg");
    }

    private static void Keep(string songPath, byte[] picture)
    {
        string? copy = KeptPath(songPath);
        if (copy == null || !keptFolders.TryAdd(copy, true) || File.Exists(copy)) return;
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(KeptDir);
                File.WriteAllBytes(copy, ResizeToJpeg(picture, 1000));
            }
            catch
            {
                keptFolders.TryRemove(copy, out _);
            }
        });
    }

    private static void Unkeep(string songPath, bool always = false)
    {
        if (KeptPath(songPath) is not string copy || (!always && keptFolders.ContainsKey(copy))) return;
        keptFolders.TryAdd(copy, true);   // once a session
        try { if (File.Exists(copy)) File.Delete(copy); }
        catch { /* in use: next time */ }
    }

    private static byte[]? Kept(string songPath)
    {
        try { return KeptPath(songPath) is string copy && File.Exists(copy) ? File.ReadAllBytes(copy) : null; }
        catch { return null; }
    }

    public static string? FolderCover(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir)) return null;
        string found = folderCovers.GetOrAdd(dir, d =>
        {
            try
            {
                if (!Directory.Exists(d)) return "";
                // its cover was removed: no other picture of the folder takes its place
                if (File.Exists(Path.Combine(d, NoCoverMark))) return "";
                // the soundtrack art kept beside the songs (soundtrack-cover, franchise-background...) is the game's or the
                // movie's, never the album's: "First album's cover" would show the game's art again
                List<string> images = Directory.EnumerateFiles(d)
                    .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && !IsSoundtrackArt(f))
                    .ToList();
                if (images.Count == 0) return "";
                foreach (string name in FolderNames)
                {
                    string? hit = images.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (hit != null) return hit;
                }
                // otherwise the biggest picture there (scans of the booklet are usually smaller than the front)
                return images.Where(f => !Path.GetFileName(f).StartsWith("artist", StringComparison.OrdinalIgnoreCase))
                             .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? "";
            }
            catch
            {
                return "";
            }
        });
        return found.Length > 0 ? found : null;
    }

    /// <summary>The pictures a soundtrack.json keeps beside the songs (see SoundtrackFile).</summary>
    private static bool IsSoundtrackArt(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        return name.StartsWith("soundtrack-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("franchise-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A JPEG no bigger than <paramref name="size"/> on its longest side.</summary>
    public static byte[] ResizeToJpeg(byte[] data, int size) => SafeDecoder.ResizeToJpeg(data, size);

    /// <summary>Width and height, or null when the bytes are not a picture.</summary>
    public static (int Width, int Height)? Measure(byte[] data) => SafeDecoder.Measure(data);
}
