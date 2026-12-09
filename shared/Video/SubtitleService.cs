using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HtpcVideo;

/// <summary>A subtitle that can be downloaded.</summary>
public sealed record SubtitleResult(string FileId, string Language, string Release, int Downloads, bool HashMatch)
{
    public string Label => $"[{Language}] {Release}" + (HashMatch ? "  ✓" : "") + $"  ({Downloads:N0})";
}

/// <summary>Subtitle files next to the video, and searching / downloading from OpenSubtitles.com.</summary>
public sealed class SubtitleService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private const string Api = "https://api.opensubtitles.com/api/v1/";
    private readonly VideoLibrary library;
    private string? token;

    public SubtitleService(VideoLibrary library) => this.library = library;

    public bool CanSearch => library.Settings.OpenSubtitlesKey.Trim().Length > 0;

    /// <summary>Subtitle files in the video's folder and in Subs / Subtitles folders under it (and ones downloaded before).</summary>
    public static List<string> LocalFiles(VideoItem item, VideoPart part)
    {
        List<string> found = new();
        void Look(string dir, bool any)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                string stem = part.Source == SourceKind.File ? Path.GetFileNameWithoutExtension(part.Path) : "";
                foreach (string f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false }))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (!VideoLibrary.SubtitleExtensions.Contains(ext) || ext == ".txt" || ext == ".idx") continue;
                    if (any || stem.Length == 0 || Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)) found.Add(f);
                }
            }
            catch
            {
                // unreadable folder
            }
        }

        string folder = part.Source is SourceKind.File or SourceKind.Iso ? Path.GetDirectoryName(part.Path) ?? item.Folder : part.Path;
        bool alone = part.Source != SourceKind.File;
        Look(folder, alone);
        foreach (string sub in new[] { "Subs", "Subtitles", "Sub", "Legendas" })
            Look(Path.Combine(folder, sub), true);
        Look(Path.Combine(VideoLibrary.SubtitleDir, item.Id), true);
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ================================================================ OpenSubtitles

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        HttpRequestMessage r = new(method, Api + path);
        r.Headers.Add("Api-Key", library.Settings.OpenSubtitlesKey.Trim());
        r.Headers.UserAgent.ParseAdd("HTPCPlayer v1.1");
        r.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (token != null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return r;
    }

    private async Task LoginAsync(CancellationToken cancel)
    {
        VideoSettings s = library.Settings;
        if (token != null || s.OpenSubtitlesUser.Length == 0 || s.OpenSubtitlesPassword.Length == 0) return;
        using HttpRequestMessage r = Request(HttpMethod.Post, "login");
        r.Content = new StringContent(JsonSerializer.Serialize(new { username = s.OpenSubtitlesUser, password = s.OpenSubtitlesPassword }), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Http.SendAsync(r, cancel);
        if (!response.IsSuccessStatusCode) return;
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        token = MetadataService.Str(doc.RootElement, "token");
    }

    public async Task<List<SubtitleResult>> SearchAsync(VideoItem item, VideoPart part, string? languageList = null, CancellationToken cancel = default)
    {
        List<SubtitleResult> list = new();
        if (!CanSearch) return list;
        string languages = string.Join(",", (languageList ?? library.Settings.SubtitleLanguages).Split(',', ';', ' ').Select(l => l.Trim().ToLowerInvariant()).Where(l => l.Length > 0));
        if (languages.Length == 0) languages = "en";

        List<string> query = new() { "languages=" + Uri.EscapeDataString(languages) };
        if (part.Source == SourceKind.File && File.Exists(part.Path))
        {
            string? hash = MovieHash(part.Path);
            if (hash != null) query.Add("moviehash=" + hash);
        }
        if (item.ImdbId is string imdb && imdb.StartsWith("tt") && int.TryParse(imdb[2..], out int imdbNumber))
            query.Add((item.Kind == VideoKind.Episode ? "parent_imdb_id=" : "imdb_id=") + imdbNumber);
        else if (item.TmdbId != null && item.Kind != VideoKind.Episode)
            query.Add("tmdb_id=" + item.TmdbId);
        else
            query.Add("query=" + Uri.EscapeDataString(item.Kind == VideoKind.Episode ? item.Show ?? item.Title : item.Title));
        if (item.Kind == VideoKind.Episode && item.Season != null) { query.Add("season_number=" + item.Season); query.Add("episode_number=" + item.Episode); }
        else if (item.Year != null) query.Add("year=" + item.Year);
        query.Sort(StringComparer.Ordinal);   // the API wants the parameters in alphabetical order

        using HttpRequestMessage r = Request(HttpMethod.Get, "subtitles?" + string.Join("&", query));
        using HttpResponseMessage response = await Http.SendAsync(r, cancel);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("OpenSubtitles: " + (int)response.StatusCode + " " + response.ReasonPhrase);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        if (!doc.RootElement.TryGetProperty("data", out JsonElement data)) return list;
        foreach (JsonElement d in data.EnumerateArray())
        {
            if (!d.TryGetProperty("attributes", out JsonElement a) || !a.TryGetProperty("files", out JsonElement files) || files.GetArrayLength() == 0) continue;
            string fileId = MetadataService.Str(files[0], "file_id") ?? "";
            int downloads = a.TryGetProperty("download_count", out JsonElement dc) && dc.TryGetInt32(out int n) ? n : 0;
            bool hashMatch = a.TryGetProperty("moviehash_match", out JsonElement hm) && hm.ValueKind == JsonValueKind.True;
            list.Add(new SubtitleResult(fileId, MetadataService.Str(a, "language") ?? "?", MetadataService.Str(a, "release") ?? MetadataService.Str(files[0], "file_name") ?? "", downloads, hashMatch));
        }
        return list.OrderByDescending(s => s.HashMatch).ThenBy(s => languages.Split(',').ToList().IndexOf(s.Language.ToLowerInvariant()) is int i && i >= 0 ? i : 99).ThenByDescending(s => s.Downloads).Take(40).ToList();
    }

    /// <summary>Downloads the subtitle next to the library's data (not into the movie folder, which may be read-only) and returns the file.</summary>
    public async Task<string> DownloadAsync(VideoItem item, SubtitleResult result, CancellationToken cancel = default)
    {
        await LoginAsync(cancel);
        using HttpRequestMessage r = Request(HttpMethod.Post, "download");
        r.Content = new StringContent(JsonSerializer.Serialize(new { file_id = long.Parse(result.FileId) }), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Http.SendAsync(r, cancel);
        string body = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            string message = body;
            try
            {
                using JsonDocument e = JsonDocument.Parse(body);
                message = MetadataService.Str(e.RootElement, "message") ?? body;
            }
            catch
            {
                // not json
            }
            throw new InvalidOperationException(message.Length > 160 ? message[..160] : message);
        }
        using JsonDocument doc = JsonDocument.Parse(body);
        string link = MetadataService.Str(doc.RootElement, "link") ?? throw new InvalidOperationException("No download link");
        string name = MetadataService.Str(doc.RootElement, "file_name") ?? (result.FileId + ".srt");
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');

        string dir = Path.Combine(VideoLibrary.SubtitleDir, item.Id);
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, result.Language + "." + name);
        byte[] data = await Http.GetByteArrayAsync(link, cancel);
        await File.WriteAllBytesAsync(file, data, cancel);
        return file;
    }

    /// <summary>The OpenSubtitles hash: file size plus the 64-bit sums of the first and last 64 KB.</summary>
    public static string? MovieHash(string file)
    {
        try
        {
            using FileStream s = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long size = s.Length;
            if (size < 131072) return null;
            ulong hash = (ulong)size;
            byte[] buffer = new byte[65536];
            void Sum()
            {
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = s.Read(buffer, read, buffer.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                for (int i = 0; i + 8 <= read; i += 8) hash = unchecked(hash + BitConverter.ToUInt64(buffer, i));
            }
            Sum();
            s.Seek(-65536, SeekOrigin.End);
            Sum();
            return hash.ToString("x16");
        }
        catch
        {
            return null;
        }
    }
}
