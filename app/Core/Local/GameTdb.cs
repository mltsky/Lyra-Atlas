namespace HtpcPlayer.Core.Local;

/// <summary>
/// GameTDB (gametdb.com), the open database of Nintendo (Wii, GameCube, Wii U, DS, 3DS, Switch) and PS3 covers. Its covers are
/// found by a game's ID, so its title lists (a small text file per system, "ID = Title") are downloaded the first time it is
/// used, and again after a month. The covers are at art.gametdb.com/{system}/{kind}/{region}/{ID}.{png|jpg}.
/// </summary>
public static class GameTdb
{
    private static readonly (string Platform, string List, string Name)[] Platforms =
    {
        ("wii", "wiitdb", "Wii / GameCube"), ("wiiu", "wiiutdb", "Wii U"), ("switch", "switchtdb", "Switch"),
        ("3ds", "3dstdb", "3DS"), ("ds", "dstdb", "DS"), ("ps3", "ps3tdb", "PS3"),
    };

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, List<(string Id, string Title)>> Lists = new();

    public static string PlatformName(string platform) => Platforms.FirstOrDefault(p => p.Platform == platform).Name ?? platform;

    private static string Dir(string dataDir) => Path.Combine(dataDir, "gametdb");

    /// <summary>The title lists, downloaded when missing or a month old (one request per system).</summary>
    private static async Task Ensure(string dataDir, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Dir(dataDir));
            foreach ((string platform, string list, _) in Platforms)
            {
                string file = Path.Combine(Dir(dataDir), list + ".txt");
                bool old = !File.Exists(file) || File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-30);
                if (old && await HtpcVideo.MetadataService.GetBytesAsync($"https://www.gametdb.com/{list}.txt?LANG=EN", token).ConfigureAwait(false) is { Length: > 100 } data)
                {
                    await File.WriteAllBytesAsync(file, data, token).ConfigureAwait(false);
                    Lists.Remove(platform);
                }
                if (Lists.ContainsKey(platform) || !File.Exists(file)) continue;
                List<(string, string)> titles = new();
                foreach (string line in File.ReadLines(file))
                {
                    int eq = line.IndexOf(" = ", StringComparison.Ordinal);
                    if (eq <= 0 || line.StartsWith("TITLES", StringComparison.OrdinalIgnoreCase)) continue;
                    titles.Add((line[..eq].Trim(), line[(eq + 3)..].Trim()));
                }
                Lists[platform] = titles;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { CrashLog.Mark("gametdb: " + ex.Message); }
        finally { Gate.Release(); }
    }

    /// <summary>The games closest to a name, on every system.</summary>
    public static async Task<List<(string Platform, string Id, string Title)>> Search(string dataDir, string title, double need, int max, CancellationToken token)
    {
        if (dataDir.Length == 0) return new();
        await Ensure(dataDir, token).ConfigureAwait(false);
        return Lists.SelectMany(kv => kv.Value.Select(t => (Platform: kv.Key, t.Id, t.Title)))
            .Select(x => (x.Platform, x.Id, x.Title, Score: MusicBrainzLookup.Likeness(x.Title, title)))
            .Where(x => x.Score >= need)
            .OrderByDescending(x => x.Score)
            .Select(x => (x.Platform, x.Id, x.Title)).Take(max).ToList();
    }

    /// <summary>The region folder of a game's ID (US, EN for Europe, JA, KO, DE, FR, ES, IT).</summary>
    private static string Region(string platform, string id)
    {
        if (platform == "ps3")
            return id.Length >= 4 && id[2..4] is "US" or "UA" ? "US" : id.Length >= 4 && id[2] == 'J' ? "JA" : "EN";
        char c = platform is "ds" or "3ds" or "switch" ? id[^1] : id.Length > 3 ? id[3] : 'P';
        return char.ToUpperInvariant(c) switch { 'E' => "US", 'J' => "JA", 'K' => "KO", 'D' => "DE", 'F' => "FR", 'S' => "ES", 'I' => "IT", _ => "EN" };
    }

    /// <summary>The addresses its cover may have, the best (high quality, full) first; the ones that don't exist are skipped by the gallery.</summary>
    public static IEnumerable<string> CoverUrls(string platform, string id)
    {
        string region = Region(platform, id);
        string Art(string kind, string ext) => $"https://art.gametdb.com/{platform}/{kind}/{region}/{id}.{ext}";
        return platform switch
        {
            "wii" or "wiiu" => new[] { Art("coverHQ", "png"), Art("cover", "png") },
            "ps3" => new[] { Art("coverHQ", "jpg"), Art("cover", "jpg") },
            _ => new[] { Art("coverHQ", "jpg"), Art("cover", "jpg"), Art("cover", "png") },
        };
    }
}
