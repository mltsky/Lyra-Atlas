using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;

namespace HtpcPlayer;

// A streaming service's tab (YouTube Music, Spotify) plays through its own web page. What it says it plays is turned into the same
// messages the app's engine sends, so the bar, Now playing, the mini player and the TV mode, the Windows media controls, the
// control API, Discord and Last.fm all follow it; the app's own controls go to the page. A song of the library started meanwhile
// takes over, and the page is paused.
public partial class MainWindow
{
    private bool streamActive;
    private string streamService = "";
    private string streamUrl = "";
    private StreamNow? streamLast;
    private Dictionary<string, object?>? streamTrack;
    private string? streamArtwork;
    private long streamStartedAt;
    private bool streamCounted;
    private double streamVolume = 1;
    private static readonly HttpClient StreamHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private void StartStreaming()
    {
        client.Intercept = StreamCommand;
    }

    void IDesktopHost.StreamReport(StreamNow now)
    {
        if (now.Title.Length == 0)
        {
            if (streamActive && now.Service == streamService) EndStream();
            return;
        }
        // another service, or the library, is the one playing: this page is not heard from until it plays
        if (!streamActive)
        {
            if (!now.Playing) return;
            if (state.IsPlaying) client.Send(new { cmd = "pause" });   // (the library's song stops: sent before the page takes the controls)
            streamActive = true;
            CrashLog.Mark("stream: " + now.Service + " plays");
        }
        else if (now.Service != streamService)
        {
            if (!now.Playing) return;
            desktopWindow?.StreamDo(streamService, "pause");   // (the other service stops)
        }
        streamService = now.Service;
        streamLast = now;
        if (now.Volume >= 0) streamVolume = now.Volume;

        string url = "stream:" + now.Service + ":" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(
            System.Text.Encoding.UTF8.GetBytes(now.Title + "|" + now.Artist + "|" + now.Album)))[..12];
        if (url != streamUrl)
        {
            streamUrl = url;
            streamStartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            streamCounted = false;
            streamArtwork = null;
            streamTrack = new()
            {
                ["url"] = url, ["title"] = now.Title, ["artist"] = now.Artist, ["album"] = now.Album,
                ["album_artist"] = now.Artist, ["year"] = "", ["genre"] = "", ["rating"] = "", ["track_no"] = "", ["disc_no"] = "",
                ["favorite"] = false, ["banned"] = false,
            };
            _ = StreamCoverAsync(url, now.Cover);
        }
        // (counted as a listen at its half, or after four minutes, as Last.fm counts; not a very short one)
        if (!streamCounted && now.DurationMs >= 30000 && now.PositionMs >= Math.Min(now.DurationMs / 2, 240000))
        {
            streamCounted = true;
            ListenLog.Add(new Listen
            {
                At = streamStartedAt, Title = now.Title, Artist = now.Artist, Album = now.Album, AlbumArtist = now.Artist,
                Url = url, Seconds = (int)(now.DurationMs / 1000),
            });
        }
        EmitStreamState();
    }

    private Dictionary<string, object?> StreamState() => new()
    {
        ["type"] = "state", ["stream"] = true,
        ["play_state"] = streamLast?.Playing == true ? "playing" : "paused",
        ["position"] = streamLast?.PositionMs ?? 0, ["duration"] = streamLast?.DurationMs ?? 0,
        ["volume"] = streamVolume, ["mute"] = streamLast?.Muted ?? false,
        ["shuffle"] = false, ["repeat"] = "none", ["scrobble"] = false,
        ["track"] = streamTrack,
    };

    private void EmitStreamState() => OnMessage(JsonSerializer.SerializeToElement(StreamState()));

    private void EndStream()
    {
        streamActive = false;
        streamUrl = "";
        streamTrack = null;
        streamLast = null;
        OnMessage(JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["type"] = "state", ["stream"] = true, ["play_state"] = "stopped", ["track"] = null }));
    }

    /// <summary>The cover from the page's address (a bigger size for YouTube's), sent as the engine sends the song's own.</summary>
    private async Task StreamCoverAsync(string url, string address)
    {
        if (address.Length == 0) return;
        address = Regex.Replace(address, @"=w\d+-h\d+[^&]*$", "=w800-h800");
        try
        {
            byte[] bytes = await StreamHttp.GetByteArrayAsync(address);
            if (url != streamUrl) return;   // (another song meanwhile)
            streamArtwork = Convert.ToBase64String(bytes);
            await Dispatcher.InvokeAsync(() => OnMessage(JsonSerializer.SerializeToElement(
                new Dictionary<string, object?> { ["type"] = "artwork", ["stream"] = true, ["track_url"] = url, ["data"] = streamArtwork })));
        }
        catch (Exception ex)
        {
            CrashLog.Mark("stream: cover: " + ex.Message);
        }
    }

    /// <summary>The engine's messages while a page plays: the library's silence is not heard; its song starting stops the page.</summary>
    private bool StreamHoldsMessage(JsonElement m)
    {
        if (!streamActive || m.Bool("stream")) return false;
        string? type = m.Str("type");
        if (type == "state" && m.Str("play_state") == "playing")
        {
            streamActive = false;   // (the library's song starts: the page lets go)
            desktopWindow?.StreamDo(streamService, "pause");
            CrashLog.Mark("stream: " + streamService + " paused, the library plays");
            return false;
        }
        return type is "state" or "position" or "artwork";
    }

    /// <summary>The app's own controls, done in the page while it is the one playing.</summary>
    private bool StreamCommand(JsonElement m)
    {
        if (!streamActive) return false;
        string service = streamService;
        void Do(string command, double value = 0) => Dispatcher.InvokeAsync(() => desktopWindow?.StreamDo(service, command, value));
        switch (m.Str("cmd"))
        {
            case "play_pause": Do("toggle"); return true;
            case "play": Do("play"); return true;
            case "pause": Do("pause"); return true;
            case "stop": Do("pause"); return true;
            case "next": Do("next"); return true;
            case "prev": Do("prev"); return true;
            case "seek": Do("seek", m.Num("position") / 1000.0); return true;
            case "set_volume":
                streamVolume = Math.Clamp(m.Num("value", streamVolume), 0, 1);
                Do("volume", streamVolume);
                return true;
            case "set_mute":
                {
                    bool on = m.Bool("value");
                    Dispatcher.InvokeAsync(() => desktopWindow?.StreamMute(service, on));
                    return true;
                }
            case "get_state":
                Dispatcher.InvokeAsync(EmitStreamState);
                return true;
            case "get_artwork":
                if (streamArtwork != null) Dispatcher.InvokeAsync(() => OnMessage(JsonSerializer.SerializeToElement(
                    new Dictionary<string, object?> { ["type"] = "artwork", ["stream"] = true, ["track_url"] = streamUrl, ["data"] = streamArtwork })));
                return true;
            case "get_lyrics":     // (no lyrics lookup for a page's song)
            case "set_favorite":
            case "set_rating":
            case "set_ban":
                return true;
        }
        return false;
    }
}
