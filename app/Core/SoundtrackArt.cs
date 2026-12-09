using System.Collections.Concurrent;

namespace HtpcPlayer.Core;

/// <summary>
/// The pictures kept beside a soundtrack's songs (soundtrack-*, franchise-*: the game's, show's or film's and its
/// franchise's), in the song's folder or the one above (disc folders). Read once per folder for a minute.
/// </summary>
public static class SoundtrackArt
{
    private static readonly ConcurrentDictionary<string, (List<string> Files, long Until)> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static bool IsWide(string file)
    {
        string name = Path.GetFileName(file);
        return name.Contains("background", StringComparison.OrdinalIgnoreCase) || name.Contains("-bg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>All of them, the wide ones (backgrounds) first, then the rest; at most 8.</summary>
    public static List<string> For(string url)
    {
        try
        {
            string? folder = Path.GetDirectoryName(url);
            if (folder == null) return new();
            long now = Environment.TickCount64;
            if (Cache.TryGetValue(folder, out var hit) && hit.Until > now) return hit.Files;

            List<string> found = new();
            foreach (string? dir in new[] { folder, Path.GetDirectoryName(folder) })
            {
                if (dir == null || !Directory.Exists(dir)) continue;
                found.AddRange(Directory.EnumerateFiles(dir).Where(f =>
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    string ext = Path.GetExtension(n);
                    return ext is ".jpg" or ".jpeg" or ".png" or ".webp" && (n.StartsWith("soundtrack-") || n.StartsWith("franchise-"));
                }));
                if (found.Count > 0) break;
            }
            List<string> files = found.OrderBy(f => IsWide(f) ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).Take(8).ToList();
            if (Cache.Count > 2000) Cache.Clear();
            Cache[folder] = (files, now + 60_000);
            return files;
        }
        catch
        {
            return new();
        }
    }

    /// <summary>The one for a small square picture (a franchise's icon in the lists): a franchise's own first, then any
    /// that isn't a wide background, else the first. Null when there are none.</summary>
    public static string? IconFor(string url)
    {
        List<string> files = For(url);
        if (files.Count == 0) return null;
        return files.FirstOrDefault(f => !IsWide(f) && Path.GetFileName(f).StartsWith("franchise-", StringComparison.OrdinalIgnoreCase))
            ?? files.FirstOrDefault(f => !IsWide(f))
            ?? files[0];
    }
}
