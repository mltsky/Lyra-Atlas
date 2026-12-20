using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;

namespace HtpcPlayer;

// What the song playing is told to: Last.fm (now playing, loved) and Discord (the presence). The listens themselves are
// counted by the player (LocalBridge.CountPlayed → ListenLog) and sent by LastFm.
public partial class MainWindow
{
    private string? lastArtworkBase64;   // the song playing's picture, as the engine sent it (for the Discord cover)
    private LastFm? lastFmService;
    private ListenBrainz? listenBrainzService;
    private DiscordPresence? discordService;

    /// <summary>The Last.fm client (made when first needed).</summary>
    public LastFm LastFmClient => lastFmService ??= new LastFm(config) { Lookup = url => library.Find(url) };

    /// <summary>The ListenBrainz client (made when first needed).</summary>
    public ListenBrainz ListenBrainzClient => listenBrainzService ??= new ListenBrainz(config) { Lookup = url => library.Find(url) };

    void IDesktopHost.OpenListenBrainzLogin() => desktopWindow?.OpenListenBrainzLogin();

    void IDesktopHost.ShowArtistInfo(string artist) => desktopWindow?.OpenArtistInfo(artist);

    void IDesktopHost.ShowReleasePicker(System.Text.Json.JsonElement found, bool review, string id) => desktopWindow?.ShowReleasePicker(found, review, id);

    void IDesktopHost.ShowReleaseSearching(string text) => desktopWindow?.ReleasePicker.OpenSearching(desktopWindow.Look, text);

    void IDesktopHost.ShowListeningStats() => desktopWindow?.OpenStats();

    void IDesktopHost.OpenLastFmLogin() => desktopWindow?.OpenLastFmLogin();

    public DiscordPresence DiscordClient => discordService ??= new DiscordPresence(config);

    /// <summary>A state message arrived: the song, its play/pause or its love may have changed.</summary>
    private void ListeningState(TrackInfo? previous, bool wasPlaying)
    {
        TrackInfo? now = state.Track;
        bool sameSong = previous != null && now != null && previous.Url == now.Url;
        bool started = now != null && state.IsPlaying && (!wasPlaying || !sameSong);

        if (config.LastFmScrobble && started && now != null)
            _ = LastFmClient.FlushAsync();   // (what waited while offline)
        if (config.LastFmScrobble && started && now != null)
            _ = LastFmClient.NowPlayingAsync(now.Artist, now.Title, now.Album, (int)(state.DurationMs / 1000), now.Url, now.AlbumArtist);

        if (config.ListenBrainzScrobble && started && now != null)
        {
            _ = ListenBrainzClient.FlushAsync();
            _ = ListenBrainzClient.NowPlayingAsync(now.Artist, now.Title, now.Album, (int)(state.DurationMs / 1000), now.Url, now.AlbumArtist);
        }

        // a song loved or not loved any more (the same song, its heart changed)
        if (config.LastFmLove && sameSong && now != null && previous!.Favorite != now.Favorite)
            _ = LastFmClient.LoveAsync(now.Artist, now.Title, now.Favorite, now.Url, now.AlbumArtist);

        if (config.DiscordPresence || discordService != null)
        {
            if (sameSong && wasPlaying == state.IsPlaying) return;   // nothing changed for it
            _ = SendDiscordAsync(sameSong ? 0 : 1500);   // (a new song: its picture comes just after the state message)
        }
    }

    /// <summary>The line under the user's name: the pattern of Settings › Listening ({albumartist} - {title} by default), an empty part
    /// (no album artist: the artist is used) leaving no stray dashes.</summary>
    private string DiscordLine(TrackInfo? now)
    {
        if (now == null) return "";
        string pattern = string.IsNullOrWhiteSpace(config.DiscordFormat) ? "{albumartist} - {title}" : config.DiscordFormat;
        string albumArtist = now.AlbumArtist.Length > 0 ? now.AlbumArtist : now.Artist;
        string text = pattern
            .Replace("{albumartist}", albumArtist, StringComparison.OrdinalIgnoreCase)
            .Replace("{artist}", now.Artist, StringComparison.OrdinalIgnoreCase)
            .Replace("{title}", now.Title, StringComparison.OrdinalIgnoreCase)
            .Replace("{track}", now.Title, StringComparison.OrdinalIgnoreCase)
            .Replace("{album}", now.Album, StringComparison.OrdinalIgnoreCase)
            .Replace("{year}", now.Year.Length >= 4 ? now.Year[..4] : now.Year, StringComparison.OrdinalIgnoreCase)
            .Replace("{genre}", now.Genre, StringComparison.OrdinalIgnoreCase);
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim(' ', '-', '·', '–');
    }

    private async Task SendDiscordAsync(int delayMs)
    {
        if (delayMs > 0) await Task.Delay(delayMs);
        TrackInfo? now = state.Track;
        byte[]? art = null;
        try { if (!string.IsNullOrEmpty(lastArtworkBase64)) art = Convert.FromBase64String(lastArtworkBase64); }
        catch { /* no picture */ }
        await DiscordClient.UpdateAsync(now?.Title ?? "", now?.Artist ?? "", now?.Album ?? "", state.IsPlaying, state.PositionMs, art, DiscordLine(now));
    }
}
