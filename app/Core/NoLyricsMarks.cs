using System.IO;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// The songs marked "no lyrics" (an instrumental, a skit, an interlude): no lyrics are ever looked up or downloaded for
/// them, however often the album is asked for. Kept in one file beside the library.
/// </summary>
public static class NoLyricsMarks
{
    private static readonly object Lock = new();
    private static HashSet<string>? marks;

    private static string File_ => Path.Combine(Local.MusicStore.Dir, "no-lyrics.json");

    private static HashSet<string> All()
    {
        lock (Lock)
        {
            if (marks != null) return marks;
            marks = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(File_) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(File_)) is { } saved)
                    foreach (string p in saved) marks.Add(p);
            }
            catch { /* none yet */ }
            return marks;
        }
    }

    public static bool Has(string url) => url.Length > 0 && All().Contains(url);

    public static void Set(string url, bool value)
    {
        lock (Lock)
        {
            HashSet<string> set = All();
            if (value ? !set.Add(url) : !set.Remove(url)) return;
            try { File.WriteAllText(File_, JsonSerializer.Serialize(set.Where(File.Exists).ToList())); }
            catch { /* next time */ }
        }
    }
}
