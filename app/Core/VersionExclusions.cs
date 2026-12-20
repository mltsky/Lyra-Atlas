using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>Songs the user said are not a cover or remix of an artist's song (artist info › "Remove from this list"):
/// kept as artist|file in %AppData%\HtpcPlayer\version_exclusions.json.</summary>
public static class VersionExclusions
{
    private static string FilePath => Path.Combine(AppConfig.DataDir, "version_exclusions.json");
    private static HashSet<string>? all;

    private static HashSet<string> Read()
    {
        if (all != null) return all;
        all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) is { } read)
                foreach (string s in read) all.Add(s);
        }
        catch { /* unreadable: nothing excluded */ }
        return all;
    }

    private static string Key(string artist, string url) => artist.Trim() + "|" + url;

    public static bool Has(string artist, string url) => Read().Contains(Key(artist, url));

    public static void Add(string artist, string url)
    {
        if (!Read().Add(Key(artist, url))) return;
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Read().OrderBy(x => x).ToList()));
        }
        catch (Exception ex) { CrashLog.Write("versões: gravação", ex); }
    }
}
