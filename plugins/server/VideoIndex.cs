using System.Text.Json;

namespace LyraServer;

/// <summary>A video from Lyra's library (music videos, concerts, DVDs) or Atlas' (films, shows, anime).</summary>
public sealed class Video
{
    public string Id = "", Library = "", Kind = "", Title = "", OriginalTitle = "", Artist = "", Show = "", EpisodeTitle = "";
    public string Plot = "", Collection = "", Poster = "", Fanart = "", Director = "";
    public int Year, Season, Episode, RuntimeMin;
    public double Rating;
    public bool Watched, Favorite;
    public long ResumeMs;
    public List<string> Genres = new();
    public List<string> Cast = new();
    public List<(string Path, string Source, string Label)> Parts = new();
    public List<string> SongUrls = new();
    public DateTime Added;

    /// <summary>Its parts a client can play as files (a DVD's folder or an ISO can't be streamed).</summary>
    public IEnumerable<int> PlayableParts => Enumerable.Range(0, Parts.Count).Where(i => Parts[i].Source == "File" && File.Exists(Parts[i].Path));

    public bool Playable => PlayableParts.Any();
    public bool IsMusic => Library == "music";
}

/// <summary>
/// The video libraries, read from the apps' own files (Lyra's and Atlas' library.json), read again when they change.
/// Lyra's: music videos, live performances, DVDs; Atlas': films, shows, anime. Ids: "vi-" from the library and the id.
/// </summary>
public sealed class VideoIndex
{
    private readonly object gate = new();
    private Settings settings = new();
    private Dictionary<string, Video> byId = new();
    private List<Video> list = new();
    private readonly Dictionary<string, DateTime> loadedAt = new();
    private DateTime checkedAt = DateTime.MinValue;

    public void Configure(Settings s)
    {
        settings = s;
        checkedAt = DateTime.MinValue;
        loadedAt.Clear();
    }

    public IReadOnlyList<Video> All
    {
        get
        {
            Refresh();
            lock (gate) return list;
        }
    }

    public Video? Get(string id)
    {
        Refresh();
        lock (gate) return byId.TryGetValue(id, out Video? v) ? v : null;
    }

    /// <summary>Reads a library file again when it changed (looked at every 30 seconds at most).</summary>
    private void Refresh()
    {
        if (DateTime.UtcNow - checkedAt < TimeSpan.FromSeconds(30)) return;
        checkedAt = DateTime.UtcNow;
        bool changed = false;
        List<(string Library, string File)> files = new();
        if (settings.MusicVideos && settings.MusicVideoLibrary.Length > 0) files.Add(("music", settings.MusicVideoLibrary));
        if (settings.Atlas && settings.AtlasLibrary.Length > 0) files.Add(("atlas", settings.AtlasLibrary));
        foreach ((string library, string file) in files)
        {
            DateTime stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
            if (loadedAt.TryGetValue(file, out DateTime had) && had == stamp) continue;
            loadedAt[file] = stamp;
            changed = true;
        }
        if (!changed && loadedAt.Count == files.Count) return;
        List<Video> all = new();
        foreach ((string library, string file) in files)
        {
            try
            {
                if (File.Exists(file)) all.AddRange(Read(library, file));
            }
            catch (Exception ex)
            {
                Log.Write($"videos ({library}): {ex.Message}");
            }
        }
        lock (gate)
        {
            list = all;
            byId = all.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
        }
        Log.Write($"videos: {all.Count} ({all.Count(v => v.IsMusic)} music, {all.Count(v => !v.IsMusic)} Atlas)");
    }

    private static IEnumerable<Video> Read(string library, string file)
    {
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using JsonDocument doc = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        string artDir = Path.Combine(Path.GetDirectoryName(file) ?? "", "art");
        List<Video> found = new();
        foreach (JsonElement e in Json.Arr(doc.RootElement, "items"))
        {
            string kind = Json.Str(e, "userKind") is { Length: > 0 } user ? user : Json.Str(e, "kind");
            Video v = new()
            {
                Id = MusicIndex.IdOf("vi-", library + ":" + Json.Str(e, "id")), Library = library, Kind = kind,
                Title = Json.Str(e, "title"), OriginalTitle = Json.Str(e, "originalTitle"), Artist = Json.Str(e, "artist"),
                Show = Json.Str(e, "show"), EpisodeTitle = Json.Str(e, "episodeTitle"), Plot = Json.Str(e, "plot"),
                Collection = Json.Str(e, "collection"), Director = Json.Str(e, "director"),
                Poster = Picture(Json.Str(e, "poster"), artDir), Fanart = Picture(Json.Str(e, "fanart"), artDir),
                Year = (int)Json.Long(e, "year"), Season = (int)Json.Long(e, "season"), Episode = (int)Json.Long(e, "episode"),
                RuntimeMin = (int)Json.Long(e, "runtimeMin"), Rating = Json.Num(e, "rating"),
                Watched = Json.Bool(e, "watched"), Favorite = Json.Bool(e, "favorite"), ResumeMs = Json.Long(e, "resumeMs"),
                Added = DateTime.TryParse(Json.Str(e, "added"), out DateTime added) ? added : DateTime.MinValue,
            };
            foreach (JsonElement g in Json.Arr(e, "genres")) if (g.ValueKind == JsonValueKind.String) v.Genres.Add(g.GetString() ?? "");
            foreach (JsonElement c in Json.Arr(e, "cast")) if (c.ValueKind == JsonValueKind.String) v.Cast.Add(c.GetString() ?? "");
            foreach (JsonElement p in Json.Arr(e, "parts")) v.Parts.Add((Json.Str(p, "path"), Json.Str(p, "source"), Json.Str(p, "label")));
            foreach (JsonElement s in Json.Arr(e, "songs")) if (Json.Str(s, "url") is { Length: > 0 } url) v.SongUrls.Add(url);
            found.Add(v);
        }
        return found;
    }

    /// <summary>A picture's path: as kept, or in the library's own pictures folder.</summary>
    private static string Picture(string path, string artDir)
    {
        if (path.Length == 0) return "";
        if (File.Exists(path)) return path;
        string inArt = Path.Combine(artDir, Path.GetFileName(path));
        return File.Exists(inArt) ? inArt : "";
    }
}
