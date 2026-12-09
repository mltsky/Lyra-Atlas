using WinMedia = global::Windows.Media;
using WinStreams = global::Windows.Storage.Streams;

namespace HtpcPlayer.Core;

/// <summary>
/// Shares what is playing with Windows and other apps, the way MusicBee does: the media overlay of Windows (volume keys,
/// lock screen, Quick Settings), keyboard media keys, and every app that reads the system's "now playing" (Xbox Game Bar,
/// Rainmeter skins, Wallpaper Engine, Discord/Last.fm helpers, PowerToys...). Title, artist, album, cover, playing or
/// paused, position; play, pause, next, previous, stop and seeking come back from there.
///
/// It uses Windows' System Media Transport Controls through a silent Windows media player that never plays anything
/// (its own commands are off), the usual way for a desktop app.
/// </summary>
public sealed class MediaSession : IDisposable
{
    private WinMedia.Playback.MediaPlayer? holder;
    private WinMedia.SystemMediaTransportControls? smtc;
    private int artVersion;

    /// <summary>play, pause, next, prev, stop (on a background thread).</summary>
    public event Action<string>? Command;

    /// <summary>A new position (milliseconds), asked from the overlay's bar (on a background thread).</summary>
    public event Action<long>? SeekRequested;

    public bool Start()
    {
        try
        {
            holder = new WinMedia.Playback.MediaPlayer();
            holder.CommandManager.IsEnabled = false;   // the controls belong to this app, not to that empty player
            smtc = holder.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.IsNextEnabled = true;
            smtc.IsPreviousEnabled = true;
            smtc.IsStopEnabled = true;
            smtc.PlaybackStatus = WinMedia.MediaPlaybackStatus.Closed;
            smtc.ButtonPressed += OnButton;
            smtc.PlaybackPositionChangeRequested += (_, e) => SeekRequested?.Invoke((long)e.RequestedPlaybackPosition.TotalMilliseconds);
            CrashLog.Mark("controles de mídia do Windows: ligados");
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("controles de mídia do Windows", ex);
            Dispose();
            return false;
        }
    }

    private void OnButton(WinMedia.SystemMediaTransportControls sender, WinMedia.SystemMediaTransportControlsButtonPressedEventArgs e)
    {
        string? cmd = e.Button switch
        {
            WinMedia.SystemMediaTransportControlsButton.Play => "play",
            WinMedia.SystemMediaTransportControlsButton.Pause => "pause",
            WinMedia.SystemMediaTransportControlsButton.Next => "next",
            WinMedia.SystemMediaTransportControlsButton.Previous => "prev",
            WinMedia.SystemMediaTransportControlsButton.Stop => "stop",
            _ => null,
        };
        if (cmd != null) Command?.Invoke(cmd);
    }

    /// <summary>playing | paused | stopped | anything else (nothing is playing).</summary>
    public void SetStatus(string playState)
    {
        if (smtc == null) return;
        try
        {
            smtc.PlaybackStatus = playState switch
            {
                "playing" => WinMedia.MediaPlaybackStatus.Playing,
                "paused" => WinMedia.MediaPlaybackStatus.Paused,
                "stopped" => WinMedia.MediaPlaybackStatus.Stopped,
                _ => WinMedia.MediaPlaybackStatus.Closed,
            };
        }
        catch { /* the overlay went away */ }
    }

    public void SetTimeline(double positionMs, double durationMs)
    {
        if (smtc == null) return;
        try
        {
            TimeSpan end = TimeSpan.FromMilliseconds(Math.Max(0, durationMs));
            WinMedia.SystemMediaTransportControlsTimelineProperties timeline = new()
            {
                StartTime = TimeSpan.Zero,
                MinSeekTime = TimeSpan.Zero,
                EndTime = end,
                MaxSeekTime = end,
                Position = TimeSpan.FromMilliseconds(Math.Clamp(positionMs, 0, Math.Max(0, durationMs))),
            };
            smtc.UpdateTimelineProperties(timeline);
        }
        catch { /* ignore */ }
    }

    /// <summary>A song: its tags and its cover (JPEG/PNG bytes, or null).</summary>
    public void ShowMusic(string title, string artist, string album, string albumArtist, uint trackNo, byte[]? cover)
    {
        if (smtc == null) return;
        int version = ++artVersion;
        try
        {
            WinMedia.SystemMediaTransportControlsDisplayUpdater u = smtc.DisplayUpdater;
            u.ClearAll();
            u.Type = WinMedia.MediaPlaybackType.Music;
            u.MusicProperties.Title = title ?? "";
            u.MusicProperties.Artist = artist ?? "";
            u.MusicProperties.AlbumTitle = album ?? "";
            u.MusicProperties.AlbumArtist = albumArtist ?? "";
            u.MusicProperties.TrackNumber = trackNo;
            u.Update();
        }
        catch (Exception ex)
        {
            CrashLog.Mark("controles de mídia do Windows: " + ex.Message);
        }
        if (cover != null) _ = SetThumbnailAsync(cover, version);
    }

    /// <summary>A video: its title, a second line (artist or show) and its poster file.</summary>
    public void ShowVideo(string title, string subtitle, string? posterFile)
    {
        if (smtc == null) return;
        int version = ++artVersion;
        try
        {
            WinMedia.SystemMediaTransportControlsDisplayUpdater u = smtc.DisplayUpdater;
            u.ClearAll();
            u.Type = WinMedia.MediaPlaybackType.Video;
            u.VideoProperties.Title = title ?? "";
            u.VideoProperties.Subtitle = subtitle ?? "";
            u.Update();
        }
        catch (Exception ex)
        {
            CrashLog.Mark("controles de mídia do Windows: " + ex.Message);
        }
        if (!string.IsNullOrEmpty(posterFile))
        {
            _ = Task.Run(() =>
            {
                try
                {
                    if (File.Exists(posterFile)) return File.ReadAllBytes(posterFile);
                }
                catch { /* unreadable */ }
                return null;
            }).ContinueWith(t => { if (t.Result != null) _ = SetThumbnailAsync(t.Result, version); }, TaskScheduler.Default);
        }
    }

    /// <summary>Nothing is playing: the overlay goes away.</summary>
    public void Clear()
    {
        if (smtc == null) return;
        ++artVersion;
        try
        {
            smtc.DisplayUpdater.ClearAll();
            smtc.DisplayUpdater.Update();
            smtc.PlaybackStatus = WinMedia.MediaPlaybackStatus.Closed;
        }
        catch { /* ignore */ }
    }

    private async Task SetThumbnailAsync(byte[] picture, int version)
    {
        try
        {
            WinStreams.InMemoryRandomAccessStream stream = new();
            using (WinStreams.DataWriter writer = new(stream))
            {
                writer.WriteBytes(picture);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            if (smtc == null || version != artVersion) return;   // another song came meanwhile
            WinMedia.SystemMediaTransportControlsDisplayUpdater u = smtc.DisplayUpdater;
            u.Thumbnail = WinStreams.RandomAccessStreamReference.CreateFromStream(stream);
            u.Update();
        }
        catch (Exception ex)
        {
            CrashLog.Mark("controles de mídia do Windows (capa): " + ex.Message);
        }
    }

    public void Dispose()
    {
        try
        {
            if (smtc != null)
            {
                smtc.ButtonPressed -= OnButton;
                smtc.DisplayUpdater.ClearAll();
                smtc.DisplayUpdater.Update();
                smtc.IsEnabled = false;
            }
        }
        catch { /* ignore */ }
        try { holder?.Dispose(); } catch { /* ignore */ }
        smtc = null;
        holder = null;
    }
}
