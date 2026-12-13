using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcVideo;
using HtpcVideo.Ui;

namespace HtpcPlayer;

// The control API for other apps (a Game Bar widget, a Stream Deck, a script): what is playing — with volume, favorite and
// rating — and every control, at http://127.0.0.1:<port>/api (see docs/control-api.md). Commands run here, on the UI thread,
// through the same code as the buttons and the controller.
public partial class MainWindow
{
    private ControlServer? controlServer;
    private DispatcherTimer? remoteTimer;
    private byte[]? remoteArt;
    private int remoteArtVersion;
    private string lastRemoteJson = "";

    private void InitRemoteApi()
    {
        if (!config.RemoteApi || controlServer != null) return;
        int port = config.RemoteApiPort is > 0 and < 65536 ? config.RemoteApiPort : 8975;
        ControlServer server = new(port, config.RemoteApiToken, HandleRemoteAsync);
        if (!server.Start())
        {
            ShowToast(loc.Format("remote.port_busy", port));
            return;
        }
        controlServer = server;
        EnsureRemoteTimer();
    }

    private void StopRemoteApi()
    {
        controlServer?.Dispose();
        controlServer = null;
        if (phoneServer == null)
        {
            remoteTimer?.Stop();
            remoteTimer = null;
        }
    }

    private void SetRemoteApi(bool on)
    {
        config.RemoteApi = on;
        StopRemoteApi();
        if (on) InitRemoteApi();
    }

    /// <summary>The playing song's cover (from the "artwork" message), for /api/cover.</summary>
    private void OnArtworkForRemote(string? base64)
    {
        try { remoteArt = string.IsNullOrEmpty(base64) ? null : Convert.FromBase64String(base64); }
        catch { remoteArt = null; }
        remoteArtVersion++;
        PushRemoteState(force: false);
    }

    /// <summary>Sends the state to the apps and phones listening to /api/events (every second, and when something changes).</summary>
    private void PushRemoteState(bool force)
    {
        bool apps = controlServer is { HasListeners: true }, phones = phoneServer is { HasListeners: true };
        if (!apps && !phones) return;
        string json = RemoteStateJson();
        if (!force && json == lastRemoteJson) return;
        lastRemoteJson = json;
        if (apps) controlServer!.Broadcast("state", json);
        if (phones) phoneServer!.Broadcast("state", json);
    }

    private Task<ApiReply> HandleRemoteAsync(string method, string path, Dictionary<string, string> p) =>
        Dispatcher.InvokeAsync(() => HandleRemote(path, p)).Task;

    // ================================================================ state

    /// <summary>A video's id on the media server (its music videos' library): as the server makes it.</summary>
    private static string StreamIdOf(string id) =>
        "vi-" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(("music:" + id).ToLowerInvariant()))).AsSpan(0, 16).ToString().ToLowerInvariant();

    private string RemoteStateJson()
    {
        bool video = VideoInSession;
        Dictionary<string, object?> s = new()
        {
            ["app"] = AppMode.Name,
            ["version"] = BuildId,
            ["engine"] = AppMode.Movies ? "none" : client.IsLocal ? "standalone" : "musicbee",
            ["connected"] = connected,
        };

        if (video && moviePlayer.CurrentItem is { } item)
        {
            s["source"] = "video";
            s["state"] = moviePlayer.IsPlaying ? "playing" : "paused";
            s["position"] = moviePlayer.TimeMs;
            s["duration"] = moviePlayer.LengthMs;
            s["volume"] = moviePlayer.VolumePercent;
            s["muted"] = moviePlayer.IsMuted;
            s["shuffle"] = state.Shuffle;
            s["repeat"] = state.Repeat;
            s["track"] = null;
            s["video"] = new Dictionary<string, object?>
            {
                ["id"] = item.Id,   // (the phone asks for its poster with it: /api/phone/video-art?id=)
                // the same video as the media server knows it (its music videos' library): the phone plays it too, in step
                ["streamId"] = StreamIdOf(item.Id),
                ["title"] = item.Title,
                ["artist"] = item.Artist,
                ["show"] = item.Show,
                ["season"] = item.Season,
                ["episode"] = item.Episode,
                ["year"] = item.Year,
                ["kind"] = item.EffectiveKind.ToString(),
                ["favorite"] = item.Favorite,
                ["watched"] = item.Watched,
                ["rating"] = item.Rating,
                ["plot"] = item.Plot,
            };
            s["cover"] = string.IsNullOrEmpty(item.Poster) ? null : "/api/cover?v=video-" + item.Id;
        }
        else
        {
            TrackInfo? t = state.Track;
            s["source"] = t == null ? "none" : "music";
            s["state"] = state.PlayStateName;
            s["position"] = (long)state.PositionMs;
            s["duration"] = (long)state.DurationMs;
            s["volume"] = (int)Math.Round(state.Volume * 100);
            s["muted"] = state.Mute;
            s["shuffle"] = state.Shuffle;
            s["repeat"] = state.Repeat;
            s["track"] = t == null ? null : new Dictionary<string, object?>
            {
                ["title"] = t.Title,
                ["artist"] = t.Artist,
                ["album"] = t.Album,
                ["albumArtist"] = t.AlbumArtist,
                ["year"] = t.Year,
                ["genre"] = t.Genre,
                ["trackNo"] = t.TrackNo,
                ["rating"] = double.TryParse(t.Rating, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : 0,
                ["favorite"] = t.Favorite,
                ["banned"] = t.Banned,
                ["url"] = t.Url,
            };
            // classical: the work, its part (act) and the movement (number), and the kind of work
            if (t != null && library.Find(t.Url) is LibTrack known && known.Category == "classical" && s["track"] is Dictionary<string, object?> track)
            {
                library.WorkLineOf(t.Url);   // (the work read from the title, when untagged)
                if (known.Composer.Length > 0) track["composer"] = known.Composer;
                if (known.Work.Length > 0)
                {
                    string form = WorkStructure.FormOf(known.Genre, known.Work);
                    track["work"] = known.Work;
                    track["form"] = form;
                    if (known.Section.Length > 0) track["section"] = known.Section;
                    if (known.MovementName.Length > 0) track["movementName"] = known.MovementName;
                    if (known.Movement > 0) track["movement"] = known.Movement;
                    track["itemNoun"] = WorkStructure.ItemNoun(form);
                    track["sectionNoun"] = WorkStructure.SectionNoun(form);
                }
            }
            s["video"] = null;
            s["cover"] = t == null || remoteArt == null ? null : "/api/cover?v=" + remoteArtVersion;
        }
        return JsonSerializer.Serialize(s);
    }

    // ================================================================ commands

    private ApiReply HandleRemote(string path, Dictionary<string, string> p)
    {
        string Param(string name, string fallback = "") => p.TryGetValue(name, out string? v) ? v.Trim() : fallback;
        bool video = VideoInSession;
        bool music = !AppMode.Movies && connected;

        ApiReply Done()
        {
            string json = RemoteStateJson();
            PushRemoteState(force: false);
            return ApiReply.Json(json);
        }

        ApiReply NoMusic() => ApiReply.Error(409, AppMode.Movies ? "no_music_in_media_center" : "player_not_connected");

        switch (path)
        {
            case "":
            case "/api":
                return ApiReply.Json(JsonSerializer.Serialize(new
                {
                    app = AppMode.Name + " control API",
                    endpoints = new[]
                    {
                        "GET /api/state", "GET /api/events (Server-Sent Events: 'state')", "GET /api/cover",
                        "/api/play", "/api/pause", "/api/playpause", "/api/next", "/api/prev", "/api/stop",
                        "/api/seek?position=ms (or seconds=)", "/api/volume?value=0-100 (or delta=±n)", "/api/volume/up?step=5",
                        "/api/volume/down?step=5", "/api/mute?value=true|false|toggle", "/api/favorite?value=true|false|toggle",
                        "/api/ban?value=true|false|toggle", "/api/rating?value=0-5", "/api/shuffle?value=true|false|toggle",
                        "/api/repeat?value=none|all|one|cycle", "/api/watched?value=true|false|toggle (videos)",
                        "GET /api/app", "/api/window?action=show|hide|tray|toggle|fullscreen|windowed|mini|mini-nofocus|mini-toggle|mini-hide|main-here|mini-here|exit (&focus=false: the mini player without the keyboard)",
                        "GET /api/library?list=continue|recent|unwatched|favorites|movies|shows|anime|other|all&limit=20&q=text",
                        "GET /api/poster?id=", "GET /api/backdrop?id=", "/api/play-item?id=&where=full|mini",
                    },
                }));

            case "/api/state":
                return ApiReply.Json(RemoteStateJson());

            case "/api/cover":
                {
                    byte[]? bytes = null;
                    if (video && moviePlayer.CurrentItem?.Poster is string poster && File.Exists(poster))
                    {
                        try { bytes = File.ReadAllBytes(poster); } catch { bytes = null; }
                    }
                    else if (!video) bytes = remoteArt;
                    if (bytes == null) return ApiReply.Error(404, "no_cover");
                    bool png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                    return new ApiReply(200, png ? "image/png" : "image/jpeg", bytes);
                }

            // ---- playback
            case "/api/play":
            case "/api/pause":
            case "/api/playpause":
            case "/api/toggle":
                {
                    if (video)
                    {
                        bool want = path == "/api/play" || (path != "/api/pause" && !moviePlayer.IsPlaying);
                        if (want != moviePlayer.IsPlaying) moviePlayer.PlayPause();
                        return Done();
                    }
                    if (!music) return NoMusic();
                    bool play = path == "/api/play" || (path != "/api/pause" && !state.IsPlaying);
                    if (play != state.IsPlaying) TogglePlayPause();
                    return Done();
                }
            case "/api/next":
            case "/api/prev":
            case "/api/previous":
                if (video)
                {
                    moviePlayer.Handle(path == "/api/next" ? VCmd.Next : VCmd.Prev);
                    return Done();
                }
                if (!music) return NoMusic();
                // direct=true: the song before even past its first seconds (the phone's swipe)
                bool direct = p.TryGetValue("direct", out string? directText) && directText.Trim().ToLowerInvariant() is "true" or "1";
                client.Send(new { cmd = path == "/api/next" ? "next" : "prev", direct });
                return Done();
            case "/api/stop":
                if (video)
                {
                    moviePlayer.Close();
                    return Done();
                }
                if (!music) return NoMusic();
                client.Send(new { cmd = "stop" });
                return Done();
            case "/api/seek":
                {
                    double ms = double.TryParse(Param("position"), NumberStyles.Float, CultureInfo.InvariantCulture, out double pos) ? pos
                              : double.TryParse(Param("seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) ? sec * 1000
                              : double.NaN;
                    if (double.IsNaN(ms)) return ApiReply.Error(400, "position_or_seconds_required");
                    if (video) moviePlayer.SeekTo((long)ms);
                    else if (music) SeekTo(ms);
                    else return NoMusic();
                    return Done();
                }

            // ---- volume
            case "/api/volume":
            case "/api/volume/up":
            case "/api/volume/down":
                {
                    int current = video ? moviePlayer.VolumePercent : (int)Math.Round(state.Volume * 100);
                    int step = int.TryParse(Param("step", "5"), out int st) ? Math.Clamp(st, 1, 100) : 5;
                    int? wanted = path switch
                    {
                        "/api/volume/up" => current + step,
                        "/api/volume/down" => current - step,
                        _ when int.TryParse(Param("value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) => v,
                        _ when int.TryParse(Param("delta"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) => current + d,
                        _ => null,
                    };
                    if (wanted == null) return Done();   // no value: just the state
                    if (video)
                    {
                        moviePlayer.SetVolumePercent(wanted.Value);
                        return Done();
                    }
                    if (!music) return NoMusic();
                    volumeTimer.Stop();
                    state.Volume = Math.Clamp(wanted.Value, 0, 100) / 100.0;
                    if (state.Mute && wanted.Value > current)
                    {
                        state.Mute = false;
                        client.Send(new { cmd = "set_mute", value = false });
                    }
                    client.Send(new { cmd = "set_volume", value = Math.Round(state.Volume, 3) });
                    RefreshVolume();
                    return Done();
                }
            case "/api/mute":
                {
                    bool now = video ? moviePlayer.IsMuted : state.Mute;
                    bool? want = Flag(Param("value", "toggle"), now);
                    if (want == null) return ApiReply.Error(400, "value_true_false_or_toggle");
                    if (video)
                    {
                        moviePlayer.SetMuted(want.Value);
                        return Done();
                    }
                    if (!music) return NoMusic();
                    state.Mute = want.Value;
                    client.Send(new { cmd = "set_mute", value = state.Mute });
                    RefreshVolume();
                    return Done();
                }

            // ---- the playing song: favorite, ban, rating
            case "/api/favorite":
            case "/api/love":
            case "/api/ban":
            case "/api/rating":
                {
                    // a video playing: its favorite (♥) in the video library
                    if (video && moviePlayer.CurrentItem is { } playing && path is "/api/favorite" or "/api/love")
                    {
                        bool? on = Flag(Param("value", "toggle"), playing.Favorite);
                        if (on == null) return ApiReply.Error(400, "value_true_false_or_toggle");
                        if (on.Value != playing.Favorite) videosScreen.Library.SetFavorite(new List<VideoItem> { playing }, on.Value);
                        return Done();
                    }
                    if (video) return ApiReply.Error(409, "not_for_videos");
                    if (!music) return NoMusic();
                    if (state.Track is not TrackInfo t) return ApiReply.Error(409, "nothing_playing");
                    if (path == "/api/rating")
                    {
                        if (!double.TryParse(Param("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out double stars) || stars < 0 || stars > 5)
                            return ApiReply.Error(400, "value_0_to_5");
                        SetRatingValue((int)Math.Round(stars * 2));
                        return Done();
                    }
                    bool ban = path == "/api/ban";
                    bool currentFlag = ban ? t.Banned : t.Favorite;
                    bool? want = Flag(Param("value", "toggle"), currentFlag);
                    if (want == null) return ApiReply.Error(400, "value_true_false_or_toggle");
                    if (want.Value != currentFlag)
                    {
                        if (ban) SetBanCore(t.Url, want.Value);
                        else ToggleFavorite();
                    }
                    return Done();
                }

            // ---- shuffle and repeat
            case "/api/watched":
                {
                    if (!video || moviePlayer.CurrentItem is not { } current) return ApiReply.Error(409, "no_video_playing");
                    bool? on = Flag(Param("value", "toggle"), current.Watched);
                    if (on == null) return ApiReply.Error(400, "value_true_false_or_toggle");
                    videoLibrary.MarkWatched(current, on.Value);
                    return Done();
                }

            case "/api/shuffle":
                {
                    if (!music) return NoMusic();
                    bool? want = Flag(Param("value", "toggle"), state.Shuffle);
                    if (want == null) return ApiReply.Error(400, "value_true_false_or_toggle");
                    state.Shuffle = want.Value;
                    client.Send(new { cmd = "set_shuffle", value = state.Shuffle });
                    RefreshControls();
                    return Done();
                }
            case "/api/repeat":
                {
                    if (!music) return NoMusic();
                    string value = Param("value", "cycle").ToLowerInvariant();
                    if (value == "cycle")
                    {
                        CycleRepeat();
                        return Done();
                    }
                    if (value is not ("none" or "all" or "one")) return ApiReply.Error(400, "value_none_all_one_or_cycle");
                    state.Repeat = value;
                    client.Send(new { cmd = "set_repeat", value });
                    RefreshControls();
                    return Done();
                }

            // ---- the app and its window (a Game Bar widget can show, hide or close it)
            case "/api/app":
                return ApiReply.Json(JsonSerializer.Serialize(AppInfo()));

            case "/api/window":
                {
                    string action = Param("action", Param("value", "show")).ToLowerInvariant();
                    switch (action)
                    {
                        case "show": ShowMain(); break;
                        case "hide": case "tray": Hide(); EnsureTray(); break;
                        case "toggle":
                            if (IsVisible && WindowState != System.Windows.WindowState.Minimized) { Hide(); EnsureTray(); }
                            else ShowMain();
                            break;
                        case "minimize": WindowState = System.Windows.WindowState.Minimized; break;
                        case "fullscreen": ShowMain(); SetFullscreen(true); break;
                        case "windowed": SetFullscreen(false); break;
                        case "mini": ShowMini(focus: Param("focus", config.MiniOpenNoFocus ? "false" : "true").ToLowerInvariant() is not ("false" or "0" or "no")); break;
                        case "mini-nofocus": ShowMini(focus: false); break;
                        case "mini-toggle": ToggleMini(Param("focus", config.MiniOpenNoFocus ? "false" : "true").ToLowerInvariant() is not ("false" or "0" or "no")); break;
                        case "mini-hide": HideMini(); break;
                        case "main-here": ApplyCommandLine(new[] { "--main-here" }, false); break;
                        case "mini-here": ApplyCommandLine(new[] { "--mini-here" }, false); break;
                        case "exit": case "quit":
                            Dispatcher.BeginInvoke(new Action(() => ((IScreenHost)this).ExitApp()), DispatcherPriority.Background);
                            return ApiReply.Json(JsonSerializer.Serialize(new { ok = true, exiting = true }));
                        default: return ApiReply.Error(400, "action_show_hide_tray_toggle_minimize_fullscreen_windowed_mini_mini-nofocus_mini-toggle_mini-hide_main-here_mini-here_exit");
                    }
                    return ApiReply.Json(JsonSerializer.Serialize(AppInfo()));
                }

            // ---- the video library (Media Center's films, shows and anime; Music Player's music videos and DVDs)
            case "/api/library":
                {
                    if (videoLibrary == null) return ApiReply.Error(409, "no_video_library");
                    string list = Param("list", "continue").ToLowerInvariant();
                    int limit = int.TryParse(Param("limit", "20"), out int l) ? Math.Clamp(l, 1, 500) : 20;
                    string q = Param("q").ToLowerInvariant();
                    IEnumerable<VideoItem> all = videoLibrary.Items.Where(i => !i.Missing && i.Extra == null);
                    if (q.Length > 0)
                        all = all.Where(i => string.Join(" ", i.Title, i.OriginalTitle, i.Show, i.EpisodeTitle, i.Artist).ToLowerInvariant().Contains(q));
                    IEnumerable<VideoItem> chosen = list switch
                    {
                        "continue" => all.Where(i => i.InProgress).OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue),
                        "recent" => all.OrderByDescending(i => i.Added),
                        "unwatched" => all.Where(i => !i.Watched && !i.InProgress).OrderByDescending(i => i.Added),
                        "favorites" => all.Where(i => i.Favorite).OrderBy(i => i.Title),
                        "movies" => all.Where(i => i.EffectiveKind is VideoKind.Movie or VideoKind.Disc).OrderBy(i => i.Title),
                        "shows" => all.Where(i => i.IsSeries && i.EffectiveKind == VideoKind.Episode).OrderBy(i => i.Show).ThenBy(i => i.Season).ThenBy(i => i.Episode),
                        "anime" => all.Where(i => i.EffectiveKind == VideoKind.Anime).OrderBy(i => i.Show ?? i.Title).ThenBy(i => i.Season).ThenBy(i => i.Episode),
                        "other" => all.Where(i => i.EffectiveKind is VideoKind.Other or VideoKind.MusicVideo or VideoKind.Live or VideoKind.MusicDvd).OrderBy(i => i.Title),
                        "all" => all.OrderBy(i => i.Show ?? i.Title).ThenBy(i => i.Season).ThenBy(i => i.Episode),
                        _ => Enumerable.Empty<VideoItem>(),
                    };
                    if (list is not ("continue" or "recent" or "unwatched" or "favorites" or "movies" or "shows" or "anime" or "other" or "all"))
                        return ApiReply.Error(400, "list_continue_recent_unwatched_favorites_movies_shows_anime_other_all");
                    List<VideoItem> items = chosen.Take(limit).ToList();
                    return ApiReply.Json(JsonSerializer.Serialize(new { list, count = items.Count, items = items.Select(RemoteVideo) }));
                }

            case "/api/poster":
            case "/api/backdrop":
                {
                    VideoItem? item = videoLibrary?.Items.FirstOrDefault(i => i.Id == Param("id"));
                    if (item == null) return ApiReply.Error(404, "no_such_video");
                    VideoShow? show = item.IsSeries ? videoLibrary!.ShowOf(item) : null;
                    string? file = path == "/api/poster" ? item.Poster ?? show?.Poster : item.Fanart ?? show?.Fanart;
                    if (string.IsNullOrEmpty(file) || !File.Exists(file)) return ApiReply.Error(404, "no_picture");
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(file);
                        bool png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                        return new ApiReply(200, png ? "image/png" : "image/jpeg", bytes);
                    }
                    catch
                    {
                        return ApiReply.Error(404, "no_picture");
                    }
                }

            case "/api/play-item":
                {
                    VideoItem? item = videoLibrary?.Items.FirstOrDefault(i => i.Id == Param("id"));
                    if (item == null) return ApiReply.Error(404, "no_such_video");
                    if (Param("where", "full").ToLowerInvariant() == "mini" && AppMode.Movies)
                    {
                        ShowMini();
                        ((IScreenHost)this).PlayVideoInMini(item);
                    }
                    else ((IScreenHost)this).PlayVideoFromMini(item);   // the main window, full screen video
                    return Done();
                }
        }
        return ApiReply.Error(404, "unknown_endpoint");
    }

    /// <summary>What a widget needs to know about the app itself: its name, process, where it is, its window.</summary>
    private Dictionary<string, object?> AppInfo() => new()
    {
        ["app"] = AppMode.Name,
        ["id"] = AppMode.Movies ? "media-center" : "music-player",
        ["version"] = BuildId,
        ["process"] = System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? (AppMode.Movies ? "Atlas" : "Lyra")),
        ["pid"] = Environment.ProcessId,
        ["exe"] = Environment.ProcessPath,
        ["port"] = controlServer != null ? (config.RemoteApiPort is > 0 and < 65536 ? config.RemoteApiPort : 8975) : null,
        ["dataFolder"] = AppConfig.DataDir,
        ["window"] = !IsVisible ? "hidden" : WindowState == System.Windows.WindowState.Minimized ? "minimized" : isFullscreen ? "fullscreen" : "normal",
        ["mini"] = MiniVisible,
        ["tray"] = tray != null,
    };

    /// <summary>A video for /api/library: what a widget shows (titles, progress, pictures by address).</summary>
    private Dictionary<string, object?> RemoteVideo(VideoItem i)
    {
        VideoShow? show = i.IsSeries ? videoLibrary.ShowOf(i) : null;
        return new Dictionary<string, object?>
        {
            ["id"] = i.Id,
            ["title"] = i.Title,
            ["originalTitle"] = i.OriginalTitle,
            ["displayTitle"] = ((IScreenHost)this).VideoTitle(i),
            ["kind"] = i.EffectiveKind.ToString(),
            ["year"] = i.Year,
            ["show"] = i.IsSeries ? (!string.IsNullOrWhiteSpace(show?.DisplayName) ? show!.DisplayName : i.Show) : null,
            ["season"] = i.Season,
            ["episode"] = i.Episode,
            ["episodeTitle"] = i.EpisodeTitle,
            ["runtimeMin"] = i.RuntimeMin,
            ["rating"] = i.Rating,
            ["genres"] = i.Genres,
            ["inProgress"] = i.InProgress,
            ["resumeMs"] = i.ResumeMs,
            ["watched"] = i.Watched,
            ["favorite"] = i.Favorite,
            ["added"] = i.Added,
            ["lastPlayed"] = i.LastPlayed,
            ["plot"] = i.Plot,
            ["poster"] = !string.IsNullOrEmpty(i.Poster ?? show?.Poster) ? "/api/poster?id=" + Uri.EscapeDataString(i.Id) : null,
            ["backdrop"] = !string.IsNullOrEmpty(i.Fanart ?? show?.Fanart) ? "/api/backdrop?id=" + Uri.EscapeDataString(i.Id) : null,
        };
    }

    /// <summary>"true"/"1"/"on", "false"/"0"/"off", or "toggle" (the opposite of now). Null: none of those.</summary>
    private static bool? Flag(string text, bool now) => text.ToLowerInvariant() switch
    {
        "true" or "1" or "on" or "yes" => true,
        "false" or "0" or "off" or "no" => false,
        "toggle" or "" => !now,
        _ => null,
    };
}
