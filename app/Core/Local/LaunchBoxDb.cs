using System.IO.Compression;
using System.Net.Http;
using System.Xml;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// The LaunchBox Games Database, as LaunchBox itself uses it: it has no API, but its whole database is published as one file,
/// updated daily (gamesdb.launchbox-app.com/Metadata.zip). It is downloaded only when asked (Settings › Soundtrack sources ›
/// LaunchBox database), and kept small: each game's name, year, platform and developer (games.tsv), and the file names of its
/// box fronts, backgrounds and a few screenshots (images.tsv), which are at images.launchbox-app.com.
/// </summary>
public static class LaunchBoxDb
{
    public const string DownloadUrl = "https://gamesdb.launchbox-app.com/Metadata.zip";

    public sealed record Game(int Id, string Name, string Year, string Platform, string Developer);
    public sealed record Image(string Type, string File, string Region);

    private static readonly object Gate = new();
    private static string loadedFrom = "";
    private static List<(string Name, Game Game)>? names;
    private static Dictionary<int, List<Image>>? images;

    private static string Dir(string dataDir) => Path.Combine(dataDir, "launchbox");
    private static string GamesFile(string dataDir) => Path.Combine(Dir(dataDir), "games.tsv");
    private static string ImagesFile(string dataDir) => Path.Combine(Dir(dataDir), "images.tsv");

    public static bool Ready(string dataDir) => dataDir.Length > 0 && File.Exists(GamesFile(dataDir)) && File.Exists(ImagesFile(dataDir));

    /// <summary>When the database was last downloaded (null: never).</summary>
    public static DateTime? Updated(string dataDir) => Ready(dataDir) ? File.GetLastWriteTime(GamesFile(dataDir)) : null;

    public static string ImageUrl(string file) => "https://images.launchbox-app.com/" + Uri.EscapeDataString(file).Replace("%2F", "/");

    // the kinds of picture kept (the others: logos, discs, cart scans, the backs of boxes)
    private static bool Keep(string type) => type is "Box - Front" or "Box - Front - Reconstructed" or "Steam Poster" or "Fanart - Background"
        or "Screenshot - Gameplay" or "Screenshot - Game Title" or "Steam Banner";

    /// <summary>
    /// Downloads the database and keeps what is used. progress: megabytes downloaded so far. Returns how many games it has.
    /// </summary>
    public static async Task<int> UpdateAsync(string dataDir, Action<int>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(Dir(dataDir));
        string zip = Path.Combine(Dir(dataDir), "Metadata.zip.part");
        using (HttpClient http = new() { Timeout = TimeSpan.FromMinutes(30) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("HtpcPlayer/2 (music player; soundtrack pictures)");
            using HttpResponseMessage r = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            await using Stream from = await r.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using FileStream to = File.Create(zip);
            byte[] buffer = new byte[1 << 16];
            long total = 0;
            int lastMb = -1, read;
            while ((read = await from.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                total += read;
                int mb = (int)(total >> 20);
                if (mb / 10 != lastMb / 10) { lastMb = mb; progress?.Invoke(mb); }
            }
        }

        int count = 0;
        string gamesTmp = GamesFile(dataDir) + ".part", imagesTmp = ImagesFile(dataDir) + ".part";
        await Task.Run(() =>
        {
            using ZipArchive archive = ZipFile.OpenRead(zip);
            ZipArchiveEntry entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("Metadata.xml", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("Metadata.xml is not in the download");
            using Stream xml = entry.Open();
            using XmlReader reader = XmlReader.Create(xml, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Ignore });
            using StreamWriter games = new(gamesTmp, false, System.Text.Encoding.UTF8);
            using StreamWriter pictures = new(imagesTmp, false, System.Text.Encoding.UTF8);
            Dictionary<string, int> perGame = new();
            static string Clean(string? v) => (v ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            reader.MoveToContent();   // the root
            reader.Read();
            while (!reader.EOF)
            {
                token.ThrowIfCancellationRequested();
                if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1) { reader.Read(); continue; }
                string kind = reader.Name;
                if (kind is not ("Game" or "GameImage" or "GameAlternateName")) { reader.Skip(); continue; }
                Dictionary<string, string> f = new();
                using (XmlReader sub = reader.ReadSubtree())
                {
                    sub.Read();   // the element itself
                    sub.Read();
                    while (!sub.EOF)
                    {
                        if (sub.NodeType == XmlNodeType.Element && sub.Depth == 1)
                        {
                            string name = sub.Name;
                            try { f[name] = sub.ReadElementContentAsString(); }
                            catch (XmlException) { sub.Skip(); }
                        }
                        else sub.Read();
                    }
                }
                reader.Read();   // past its end
                string id = f.GetValueOrDefault("DatabaseID", "");
                if (id.Length == 0) continue;
                switch (kind)
                {
                    case "Game":
                        string year = f.GetValueOrDefault("ReleaseYear", "") is { Length: 4 } y ? y : (f.GetValueOrDefault("ReleaseDate", "") is { Length: >= 4 } d ? d[..4] : "");
                        games.WriteLine(string.Join('\t', id, Clean(f.GetValueOrDefault("Name")), year, Clean(f.GetValueOrDefault("Platform")), Clean(f.GetValueOrDefault("Developer"))));
                        count++;
                        break;
                    case "GameAlternateName":
                        // another name of the same game: found by it too ("year" left empty marks it)
                        games.WriteLine(string.Join('\t', id, Clean(f.GetValueOrDefault("AlternateName")), "", "", "") + "\talt");
                        break;
                    case "GameImage":
                        string type = Clean(f.GetValueOrDefault("Type"));
                        if (!Keep(type)) break;
                        string key = id + type;
                        int had = perGame.GetValueOrDefault(key);
                        if (had >= (type.StartsWith("Screenshot") ? 3 : 6)) break;
                        perGame[key] = had + 1;
                        pictures.WriteLine(string.Join('\t', id, type, Clean(f.GetValueOrDefault("FileName")), Clean(f.GetValueOrDefault("Region"))));
                        break;
                }
            }
        }, token).ConfigureAwait(false);

        File.Move(gamesTmp, GamesFile(dataDir), overwrite: true);
        File.Move(imagesTmp, ImagesFile(dataDir), overwrite: true);
        try { File.Delete(zip); } catch { /* left for next time */ }
        lock (Gate) { names = null; images = null; loadedFrom = ""; }
        return count;
    }

    private static void Load(string dataDir)
    {
        lock (Gate)
        {
            if (names != null && loadedFrom == dataDir) return;
            List<(string, Game)> n = new();
            Dictionary<int, Game> byId = new();
            List<(int Id, string Name)> alternates = new();
            foreach (string line in File.ReadLines(GamesFile(dataDir)))
            {
                string[] p = line.Split('\t');
                if (p.Length < 5 || !int.TryParse(p[0], out int id) || p[1].Length == 0) continue;
                if (p.Length > 5 && p[5] == "alt") { alternates.Add((id, p[1])); continue; }
                Game g = new(id, p[1], p[2], p[3], p[4]);
                byId[id] = g;
                n.Add((p[1], g));
            }
            foreach ((int id, string name) in alternates)
                if (byId.TryGetValue(id, out Game? g)) n.Add((name, g));
            Dictionary<int, List<Image>> pics = new();
            foreach (string line in File.ReadLines(ImagesFile(dataDir)))
            {
                string[] p = line.Split('\t');
                if (p.Length < 4 || !int.TryParse(p[0], out int id)) continue;
                if (!pics.TryGetValue(id, out List<Image>? list)) pics[id] = list = new();
                list.Add(new Image(p[1], p[2], p[3]));
            }
            names = n;
            images = pics;
            loadedFrom = dataDir;
        }
    }

    /// <summary>The games closest to a name (by it, or by one of its other names), the ones with pictures first among equals.</summary>
    public static List<Game> Search(string dataDir, string title, double need, int max)
    {
        if (!Ready(dataDir)) return new();
        try { Load(dataDir); }
        catch (Exception ex) { CrashLog.Mark("launchbox: " + ex.Message); return new(); }
        string first = title.Trim().Length > 0 ? char.ToLowerInvariant(title.Trim()[0]).ToString() : "";
        return names!
            .Where(x => x.Name.Length > 0 && x.Name.StartsWith(first, StringComparison.OrdinalIgnoreCase))   // a quick first cut
            .Select(x => (x.Game, Score: MusicBrainzLookup.Likeness(x.Name, title)))
            .Where(x => x.Score >= need)
            .OrderByDescending(x => x.Score).ThenByDescending(x => images!.TryGetValue(x.Game.Id, out List<Image>? l) ? l.Count : 0)
            .Select(x => x.Game).DistinctBy(g => g.Id).Take(max).ToList();
    }

    public static List<Image> Images(string dataDir, int id)
    {
        if (!Ready(dataDir)) return new();
        Load(dataDir);
        return images!.TryGetValue(id, out List<Image>? list)
            ? list.OrderBy(i => i.Region is "" or "North America" or "World" or "United States" ? 0 : 1).ToList()
            : new();
    }
}
