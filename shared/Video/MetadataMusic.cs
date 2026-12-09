using System.Text.Json;

namespace HtpcVideo;

/// <summary>
/// Music videos, live performances and music DVDs (Music Player): the .nfo and pictures next to the video, the cover of a
/// linked song from the music library, and TheAudioDB (the free public key works): the song's description and picture,
/// and the artist's photo and backdrop.
/// </summary>
public sealed partial class MetadataService
{
    /// <summary>The cover file of a song linked to the video (the app knows its music library). Null when there is none yet.</summary>
    public Func<VideoItem, string?>? SongCover { get; set; }

    private async Task ScrapeMusicAsync(VideoItem item, List<string> sources, CancellationToken cancel)
    {
        if (item.Poster == null && SongCover?.Invoke(item) is string cover && File.Exists(cover))
        {
            item.Poster = cover;
            sources.Add("music library");
        }

        string artist = item.Artist ?? item.Songs.FirstOrDefault()?.Artist ?? "";
        string key = S.AudioDbKey.Trim();
        if (key.Length == 0 || artist.Length == 0) return;
        string api = $"https://www.theaudiodb.com/api/v1/json/{Uri.EscapeDataString(key)}/";

        if (item.EffectiveKind == VideoKind.MusicVideo)
        {
            string title = item.Songs.FirstOrDefault()?.Title ?? item.Title;
            using JsonDocument? doc = await GetJsonAsync(api + $"searchtrack.php?s={Uri.EscapeDataString(artist)}&t={Uri.EscapeDataString(title)}", cancel);
            if (doc != null && doc.RootElement.TryGetProperty("track", out JsonElement tracks) && tracks.ValueKind == JsonValueKind.Array && tracks.GetArrayLength() > 0)
            {
                JsonElement t = tracks[0];
                item.Plot ??= Empty(Str(t, "strDescriptionEN"));
                if (Str(t, "strAlbum") is string album && album.Length > 0) item.Tagline ??= album;
                if (item.Genres.Count == 0 && Str(t, "strGenre") is string genre && genre.Length > 0) item.Genres = new List<string> { genre };
                if (item.Poster == null && Str(t, "strTrackThumb") is string thumb && thumb.StartsWith("http")) item.Poster = await DownloadAsync(thumb, item.Id + "-poster", cancel);
                sources.Add("TheAudioDB");
            }
        }

        // the artist (looked up once): photo for the Artists page, backdrop and fallback poster for the videos
        VideoArtist info = library.GetOrAddArtist(artist);
        if (!info.Scraped)
        {
            using JsonDocument? doc = await GetJsonAsync(api + $"search.php?s={Uri.EscapeDataString(artist)}", cancel);
            if (doc != null && doc.RootElement.TryGetProperty("artists", out JsonElement artists) && artists.ValueKind == JsonValueKind.Array && artists.GetArrayLength() > 0)
            {
                JsonElement a = artists[0];
                string artistKey = "artist-" + VideoLibrary.MakeId(artist);
                string? fanart = Str(a, "strArtistFanart") ?? Str(a, "strArtistFanart2") ?? Str(a, "strArtistWideThumb");
                if (fanart != null && fanart.StartsWith("http")) info.Fanart = await DownloadAsync(fanart, artistKey + "-fanart", cancel);
                if (Str(a, "strArtistThumb") is string thumb && thumb.StartsWith("http")) info.Thumb = await DownloadAsync(thumb, artistKey + "-thumb", cancel);
                info.Genre = Empty(Str(a, "strGenre"));
                info.Bio = Empty(Str(a, "strBiographyEN"));
            }
            info.Scraped = true;
        }
        item.Fanart ??= info.Fanart;
        item.Poster ??= info.Thumb;
        if (item.Genres.Count == 0 && info.Genre != null) item.Genres = new List<string> { info.Genre };
        if (info.Thumb != null || info.Fanart != null) sources.Add("TheAudioDB");
    }
}
