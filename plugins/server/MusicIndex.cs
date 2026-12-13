using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LyraServer;

public sealed class Song
{
    public string Id = "", Url = "", Title = "", Artist = "", Album = "", AlbumArtist = "", Genre = "", Category = "modern", Composer = "";
    public string AlbumId = "", ArtistId = "";
    // classical: its work, the part (act) it's in, its movement (number), and the kind of work (symphony, opera, passion…)
    public string Work = "", Section = "", MovementName = "", Form = "";
    public int Movement;
    public int Year, Track, Disc;
    public double Rating;       // 0–5
    public bool Favorite;
    public string Suffix => Path.GetExtension(Url).TrimStart('.').ToLowerInvariant();
}

public sealed class Album
{
    public string Id = "", Name = "", Artist = "", ArtistId = "", Genre = "", Category = "modern";
    public int Year;
    public List<Song> Songs = new();
    public string Cover = "";     // a picture beside the songs, or "" (the first song's own picture is used)
}

public sealed class Artist
{
    public string Id = "", Name = "", Image = "";
    public List<Album> Albums = new();
}

/// <summary>What a song's file says (read once, kept on disk): its length, bit rate, size and dates.</summary>
public sealed record Details(int Seconds, int BitRate, long Size, DateTime Created, DateTime Modified, int SampleRate, int BitDepth);

/// <summary>
/// The music library as Lyra sends it (a file it writes: songs with their tags, album keys, categories and marks), with
/// ids for the Subsonic API: "tr-" songs, "al-" albums, "ar-" artists (stable: made from the file, the album's key, the
/// name). Each song's length and bit rate are read from its file in the background, once, and kept.
/// </summary>
public sealed class MusicIndex
{
    private volatile Dictionary<string, Song> songs = new();
    private volatile Dictionary<string, Album> albums = new();
    private volatile Dictionary<string, Artist> artists = new();
    private volatile List<Song> songList = new();
    private volatile List<Album> albumList = new();
    private volatile List<Artist> artistList = new();
    private volatile List<(int Id, string Name, string Category)> folders = new() { (1, "Music", "") };
    private readonly ConcurrentDictionary<string, Details> details = new(StringComparer.OrdinalIgnoreCase);
    private int reading;

    public int SongCount => songList.Count;
    public int AlbumCount => albumList.Count;
    public int ArtistCount => artistList.Count;
    public IReadOnlyList<Song> Songs => songList;
    public IReadOnlyList<Album> Albums => albumList;
    public IReadOnlyList<Artist> Artists => artistList;
    public IReadOnlyList<(int Id, string Name, string Category)> Folders => folders;
    public bool Scanning => reading == 1;

    public static string IdOf(string prefix, string text) =>
        prefix + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text.ToLowerInvariant()))).AsSpan(0, 16).ToString().ToLowerInvariant();

    public Song? GetSong(string id) => songs.TryGetValue(id, out Song? s) ? s : null;
    public Album? GetAlbum(string id) => albums.TryGetValue(id, out Album? a) ? a : null;
    public Artist? GetArtist(string id) => artists.TryGetValue(id, out Artist? a) ? a : null;
    public Details? DetailsOf(Song s) => details.TryGetValue(s.Url, out Details? d) ? d : null;

    public string CategoryOfFolder(string? folderId)
    {
        if (!int.TryParse(folderId, out int id)) return "";
        return folders.FirstOrDefault(f => f.Id == id).Category ?? "";
    }

    public void Load(string file)
    {
        using FileStream stream = File.OpenRead(file);
        using JsonDocument doc = JsonDocument.Parse(stream);
        JsonElement root = doc.RootElement;
        Dictionary<string, string> images = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement a in Json.Arr(root, "artists"))
            if (Json.Str(a, "image") is { Length: > 0 } image) images[Json.Str(a, "name")] = image;

        Dictionary<string, Song> newSongs = new();
        Dictionary<string, Album> newAlbums = new();
        Dictionary<string, Artist> newArtists = new();
        foreach (JsonElement t in Json.Arr(root, "tracks"))
        {
            string url = Json.Str(t, "url");
            if (url.Length == 0) continue;
            string albumArtist = Json.Str(t, "album_artist");
            string artistName = albumArtist.Length > 0 ? albumArtist : Json.Str(t, "artist");
            if (artistName.Length == 0) artistName = "Unknown artist";
            string albumName = Json.Str(t, "album");
            string albumKey = Json.Str(t, "album_key");
            if (albumKey.Length == 0) albumKey = artistName + "\u0001" + albumName;
            Song s = new()
            {
                Id = IdOf("tr-", url), Url = url, Title = Json.Str(t, "title"), Artist = Json.Str(t, "artist"), Album = albumName,
                AlbumArtist = artistName, Genre = Json.Str(t, "genre"), Category = Json.Str(t, "category"), Composer = Json.Str(t, "composer"),
                Year = YearOf(Json.Str(t, "year")), Track = (int)Json.Long(t, "track"), Disc = (int)Json.Long(t, "disc"),
                Rating = Json.Num(t, "rating"), Favorite = Json.Bool(t, "favorite"),
                Work = Json.Str(t, "work"), Section = Json.Str(t, "section"), MovementName = Json.Str(t, "movement_name"),
                Movement = (int)Json.Long(t, "movement"), Form = Json.Str(t, "form"),
            };
            if (s.Title.Length == 0) s.Title = Path.GetFileNameWithoutExtension(url);
            if (s.Artist.Length == 0) s.Artist = artistName;
            if (s.Category.Length == 0) s.Category = "modern";

            string artistId = IdOf("ar-", artistName);
            if (!newArtists.TryGetValue(artistId, out Artist? artist))
                newArtists[artistId] = artist = new Artist { Id = artistId, Name = artistName, Image = images.TryGetValue(artistName, out string? img) ? img : "" };
            string albumId = IdOf("al-", albumKey);
            if (!newAlbums.TryGetValue(albumId, out Album? album))
            {
                newAlbums[albumId] = album = new Album { Id = albumId, Name = albumName.Length > 0 ? albumName : "Unknown album", Artist = artistName, ArtistId = artistId, Category = s.Category };
                artist.Albums.Add(album);
            }
            s.AlbumId = albumId;
            s.ArtistId = artistId;
            album.Songs.Add(s);
            newSongs[s.Id] = s;
        }
        foreach (Album a in newAlbums.Values)
        {
            a.Songs.Sort((x, y) => x.Disc != y.Disc ? x.Disc.CompareTo(y.Disc) : x.Track != y.Track ? x.Track.CompareTo(y.Track) : string.Compare(x.Title, y.Title, StringComparison.CurrentCultureIgnoreCase));
            a.Year = a.Songs.Where(s => s.Year > 0).Select(s => s.Year).DefaultIfEmpty(0).Min();
            a.Genre = a.Songs.Select(s => s.Genre).Where(g => g.Length > 0).GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
            a.Cover = FolderPicture(a.Songs[0].Url);
        }
        foreach (Artist a in newArtists.Values) a.Albums.Sort((x, y) => x.Year != y.Year ? x.Year.CompareTo(y.Year) : string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));

        List<(int, string, string)> newFolders = new();
        int n = 1;
        foreach (JsonElement f in Json.Arr(root, "folders")) newFolders.Add((n++, Json.Str(f, "name"), Json.Str(f, "category")));
        if (newFolders.Count == 0) newFolders.Add((1, "Music", ""));

        songs = newSongs;
        albums = newAlbums;
        artists = newArtists;
        songList = newSongs.Values.ToList();
        albumList = newAlbums.Values.OrderBy(a => a.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Year).ToList();
        artistList = newArtists.Values.OrderBy(a => SortName(a.Name), StringComparer.CurrentCultureIgnoreCase).ToList();
        folders = newFolders;
        Log.Write($"library: {songList.Count} songs, {albumList.Count} albums, {artistList.Count} artists");
    }

    private static int YearOf(string text) => text.Length >= 4 && int.TryParse(text[..4], out int y) ? y : 0;

    /// <summary>"The Beatles" sorts under B.</summary>
    public static string SortName(string name) => name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;

    private static readonly string[] PictureNames = { "cover", "folder", "front", "albumart", "album", "art" };

    /// <summary>The album's picture beside its songs (cover.jpg, folder.png...), or "".</summary>
    public static string FolderPicture(string songPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(songPath);
            if (dir == null || !Directory.Exists(dir)) return "";
            List<string> pictures = Directory.EnumerateFiles(dir)
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp").ToList();
            foreach (string name in PictureNames)
                if (pictures.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).StartsWith(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
            return pictures.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? "";
        }
        catch
        {
            return "";
        }
    }

    // ---------------------------------------------------------------- the files' details (length, bit rate...)

    public void ReadDetailsInBackground(string cacheFile)
    {
        if (Interlocked.Exchange(ref reading, 1) == 1) return;
        Thread thread = new(() =>
        {
            try
            {
                if (details.IsEmpty && File.Exists(cacheFile))
                {
                    try
                    {
                        Dictionary<string, Details>? kept = JsonSerializer.Deserialize<Dictionary<string, Details>>(File.ReadAllText(cacheFile));
                        if (kept != null) foreach ((string url, Details d) in kept) details[url] = d;
                    }
                    catch { /* read again */ }
                }
                int read = 0;
                foreach (Song s in songList.ToList())
                {
                    try
                    {
                        FileInfo info = new(s.Url);
                        if (!info.Exists) continue;
                        if (details.TryGetValue(s.Url, out Details? had) && had.Modified == info.LastWriteTimeUtc && had.Size == info.Length) continue;
                        int seconds = 0, bitrate = 0, rate = 0, depth = 0;
                        try
                        {
                            using TagLib.File tags = TagLib.File.Create(s.Url, TagLib.ReadStyle.Average);
                            seconds = (int)Math.Round(tags.Properties.Duration.TotalSeconds);
                            bitrate = tags.Properties.AudioBitrate;
                            rate = tags.Properties.AudioSampleRate;
                            depth = tags.Properties.BitsPerSample;
                        }
                        catch { /* not readable: its size only */ }
                        if (bitrate <= 0 && seconds > 0) bitrate = (int)(info.Length * 8 / 1000 / seconds);
                        details[s.Url] = new Details(seconds, bitrate, info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc, rate, depth);
                        if (++read % 500 == 0) Save(cacheFile);
                    }
                    catch { /* next */ }
                }
                if (read > 0) Save(cacheFile);
                Log.Write($"details: {read} songs read, {details.Count} known");
            }
            finally
            {
                Interlocked.Exchange(ref reading, 0);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "song details" };
        thread.Start();
    }

    private void Save(string cacheFile)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            File.WriteAllText(cacheFile, JsonSerializer.Serialize(details.ToDictionary(kv => kv.Key, kv => kv.Value)));
        }
        catch (Exception ex)
        {
            Log.Write("details cache: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- searching

    /// <summary>Every word in the text (case and accents ignored).</summary>
    public static bool Matches(string query, params string[] fields)
    {
        if (query.Length == 0) return true;
        string hay = Fold(string.Join(' ', fields));
        return Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(hay.Contains);
    }

    public static string Fold(string text)
    {
        string d = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        StringBuilder b = new(d.Length);
        foreach (char c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString();
    }
}
