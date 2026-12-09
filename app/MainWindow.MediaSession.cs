using System.Globalization;
using System.Windows.Threading;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// What is playing, shared with Windows and other apps (the Windows media overlay, media keys, the lock screen, and apps
// that read the system's "now playing"), like MusicBee does. A song in the standalone mode, or a video in either mode.
// In the MusicBee mode MusicBee shares its own songs, so only videos are shared here.
public partial class MainWindow
{
    private MediaSession? mediaSession;
    private DispatcherTimer? mediaSessionTimer;
    private byte[]? sessionArt;
    private int sessionArtStamp;
    private string mediaSessionKey = "";

    private void InitMediaSession()
    {
        if (!config.ShareNowPlaying || mediaSession != null) return;
        MediaSession session = new();
        if (!session.Start()) return;
        mediaSession = session;
        session.Command += c => Dispatcher.InvokeAsync(() => OnMediaSessionCommand(c));
        session.SeekRequested += ms => Dispatcher.InvokeAsync(() => OnMediaSessionSeek(ms));
        mediaSessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        mediaSessionTimer.Tick += (_, _) => UpdateMediaSession();
        mediaSessionTimer.Start();
        mediaSessionKey = "";
        UpdateMediaSession();
    }

    private void StopMediaSession()
    {
        mediaSessionTimer?.Stop();
        mediaSessionTimer = null;
        mediaSession?.Dispose();
        mediaSession = null;
        mediaSessionKey = "";
    }

    private void SetShareNowPlaying(bool on)
    {
        config.ShareNowPlaying = on;
        if (on) InitMediaSession();
        else StopMediaSession();
    }

    /// <summary>The playing song's cover (the "artwork" message), kept for the overlay.</summary>
    private void OnArtworkForSession(string? base64)
    {
        if (mediaSession == null) return;
        try { sessionArt = string.IsNullOrEmpty(base64) ? null : Convert.FromBase64String(base64); }
        catch { sessionArt = null; }
        sessionArtStamp++;
        UpdateMediaSession();
    }

    private bool VideoInSession => moviePlayer.IsOpen && moviePlayer.CurrentItem != null;

    private void UpdateMediaSession()
    {
        if (mediaSession == null) return;

        if (VideoInSession && moviePlayer.CurrentItem is { } item)
        {
            string key = "video|" + item.Id;
            if (key != mediaSessionKey)
            {
                mediaSessionKey = key;
                string subtitle = !string.IsNullOrWhiteSpace(item.Artist) ? item.Artist!
                    : !string.IsNullOrWhiteSpace(item.Show) ? item.Show + (item.Season is int s && item.Episode is int e ? $" · S{s:00}E{e:00}" : "")
                    : item.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
                mediaSession.ShowVideo(item.Title, subtitle, item.Poster);
            }
            mediaSession.SetStatus(moviePlayer.IsPlaying ? "playing" : "paused");
            mediaSession.SetTimeline(moviePlayer.TimeMs, moviePlayer.LengthMs);
            return;
        }

        bool shareMusic = !AppMode.Movies && client.IsLocal && state.Track != null;
        if (!shareMusic)
        {
            if (mediaSessionKey.Length > 0)
            {
                mediaSessionKey = "";
                mediaSession.Clear();
            }
            return;
        }

        TrackInfo t = state.Track!;
        string musicKey = "music|" + t.Url + "|" + t.Title + "|" + t.Artist + "|" + sessionArtStamp;
        if (musicKey != mediaSessionKey)
        {
            mediaSessionKey = musicKey;
            uint.TryParse(new string(t.TrackNo.TakeWhile(char.IsAsciiDigit).ToArray()), NumberStyles.None, CultureInfo.InvariantCulture, out uint trackNo);
            mediaSession.ShowMusic(t.Title, t.Artist, t.Album, t.AlbumArtist, trackNo, sessionArt);
        }
        mediaSession.SetStatus(state.PlayStateName);
        mediaSession.SetTimeline(state.PositionMs, state.DurationMs);
    }

    private void OnMediaSessionCommand(string cmd)
    {
        if (VideoInSession)
        {
            switch (cmd)
            {
                case "play":
                    if (!moviePlayer.IsPlaying) moviePlayer.PlayPause();
                    break;
                case "pause":
                    if (moviePlayer.IsPlaying) moviePlayer.PlayPause();
                    break;
                case "stop":
                    moviePlayer.Close();
                    break;
            }
            UpdateMediaSession();
            return;
        }
        if (AppMode.Movies || !connected) return;
        switch (cmd)
        {
            case "play":
                if (!state.IsPlaying) client.Send(new { cmd = "play" });
                break;
            case "pause":
                if (state.IsPlaying) client.Send(new { cmd = "pause" });
                break;
            case "next":
            case "prev":
            case "stop":
                client.Send(new { cmd });
                break;
        }
    }

    private void OnMediaSessionSeek(long ms)
    {
        if (VideoInSession)
        {
            moviePlayer.SeekTo(ms);
            return;
        }
        if (!AppMode.Movies && connected) client.Send(new { cmd = "seek", position = ms });
    }
}
