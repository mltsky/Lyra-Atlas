using System.IO;
using System.Text.Json;

namespace HtpcPlayer.Core.Listening;

/// <summary>One listen: a song played past its half (or to its end), as the history keeps it.</summary>
public sealed class Listen
{
    public long At { get; set; }            // when it started (Unix seconds, UTC)
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Url { get; set; } = "";   // the file ("" for a listen imported from Last.fm)
    public int Seconds { get; set; }        // the song's length
    public string From { get; set; } = "";  // "" = played here, "lastfm" = imported
}

/// <summary>
/// The listening history: one JSON line for each listen, kept in the data folder (listens.jsonl), read once and kept in
/// memory. The stats page, the artist panel's "top songs" and the Last.fm scrobbles all come from it.
/// </summary>
public static class ListenLog
{
    private static readonly object Gate = new();
    private static List<Listen>? all;
    private static string FilePath => Path.Combine(AppConfig.DataDir, "listens.jsonl");

    /// <summary>A listen was added (here or imported).</summary>
    public static event Action<Listen>? Added;

    private static List<Listen> Load()
    {
        if (all != null) return all;
        all = new List<Listen>();
        try
        {
            if (File.Exists(FilePath))
                foreach (string line in File.ReadLines(FilePath))
                {
                    if (line.Length < 8) continue;
                    try
                    {
                        Listen? one = JsonSerializer.Deserialize<Listen>(line);
                        if (one != null) all.Add(one);
                    }
                    catch
                    {
                        // a damaged line: skipped
                    }
                }
        }
        catch (Exception ex)
        {
            CrashLog.Write("listening history: read", ex);
        }
        return all;
    }

    /// <summary>Every listen, oldest first (a copy).</summary>
    public static List<Listen> All()
    {
        lock (Gate) return new List<Listen>(Load());
    }

    public static int Count
    {
        get { lock (Gate) return Load().Count; }
    }

    /// <summary>Keeps a listen (and tells the ones waiting for it, unless it was imported).</summary>
    public static void Add(Listen one, bool announce = true)
    {
        lock (Gate)
        {
            Load().Add(one);
            try
            {
                Directory.CreateDirectory(AppConfig.DataDir);
                File.AppendAllText(FilePath, JsonSerializer.Serialize(one) + "\n");
            }
            catch (Exception ex)
            {
                CrashLog.Write("listening history: write", ex);
            }
        }
        if (announce) Added?.Invoke(one);
    }

    /// <summary>Several imported listens at once, those not already there (the same song at the same second); how many were new.</summary>
    public static int AddMany(IEnumerable<Listen> many)
    {
        int added = 0;
        lock (Gate)
        {
            List<Listen> now = Load();
            HashSet<(long, string)> have = new(now.Select(l => (l.At, l.Title.ToLowerInvariant())));
            System.Text.StringBuilder text = new();
            foreach (Listen one in many)
            {
                if (!have.Add((one.At, one.Title.ToLowerInvariant()))) continue;
                now.Add(one);
                text.Append(JsonSerializer.Serialize(one)).Append('\n');
                added++;
            }
            if (added > 0)
            {
                now.Sort((a, b) => a.At.CompareTo(b.At));
                try
                {
                    Directory.CreateDirectory(AppConfig.DataDir);
                    File.AppendAllText(FilePath, text.ToString());   // (the file stays in the order it was written; the list is sorted)
                }
                catch (Exception ex)
                {
                    CrashLog.Write("listening history: write", ex);
                }
            }
        }
        return added;
    }

    /// <summary>The whole history is erased.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            all = new List<Listen>();
            try { File.Delete(FilePath); } catch { /* in use: the next start finds it */ }
        }
    }

    public static string Day(long at) => DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("yyyy-MM-dd");
}
