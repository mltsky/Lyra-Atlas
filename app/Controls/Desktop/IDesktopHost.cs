using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>What the desktop mode needs of the app besides the screens' host.</summary>
/// <summary>A row of the app's settings for the desktop: a value to change (<paramref name="Change"/>: +1 / −1) or a thing to open.</summary>
public sealed record DesktopSettingItem(string Label, string Help, Func<string> Value, Action<int>? Change, Action? Open, bool Header = false);

public sealed record DesktopSettingGroup(string Title, List<DesktopSettingItem> Items);

public interface IDesktopHost : IScreenHost
{
    /// <summary>A song's lyrics shared on LRCLIB (asked first: it's public).</summary>
    void ShareLyrics(string url);

    /// <summary>A franchise's soundtrack menus (find, details, pictures, not a franchise), the TV mode's, shown here.</summary>
    void SoundtrackAction(string name, List<LibTrack> songs, string what);

    /// <summary>Playing stops (a video closes).</summary>
    void StopPlayback();

    /// <summary>The last tag change put back (redo: the last undo done again).</summary>
    void UndoLastTagChange(bool redo);

    /// <summary>The releases a lookup found, in the picker (a tag lookup's group, or a review release's id).</summary>
    void ShowReleasePicker(System.Text.Json.JsonElement found, bool review, string id);

    /// <summary>The picker opens at once, saying a lookup is under way.</summary>
    void ShowReleaseSearching(string text);

    /// <summary>The artist's panel (heart, biography, credits, top songs, covers) opens.</summary>
    void ShowArtistInfo(string artist);

    /// <summary>The listening stats open.</summary>
    void ShowListeningStats();

    /// <summary>Last.fm (the settings sign in with it) and Discord's presence.</summary>
    LastFm LastFmClient { get; }
    ListenBrainz ListenBrainzClient { get; }
    DiscordPresence DiscordClient { get; }

    /// <summary>An artist's biography (as Now Playing shows it; null: none found).</summary>
    Task<string?> ArtistBioAsync(string artist);

    /// <summary>The volume, 0 to 1 (and out of mute).</summary>
    void SetVolume(double value);
    void ToggleMute();

    /// <summary>The rating of the song playing, in half stars (0 to 10).</summary>
    int CurrentRatingHalves { get; }

    /// <summary>The TV mode (the full-screen player) in place of the desktop window.</summary>
    void SwitchToTv();

    /// <summary>The mini player in place of the desktop window.</summary>
    void SwitchToMini();

    /// <summary>The desktop window's settings changed (look, sorting, filter, size): saved.</summary>
    void SaveConfig();

    /// <summary>What a streaming service's tab is playing (once a second): the rest of the app follows it.</summary>
    void StreamReport(StreamNow now);

    /// <summary>The small card to sign in to Last.fm.</summary>
    void OpenLastFmLogin();
    void OpenListenBrainzLogin();
    /// <summary>The interface color is worked out again (a setting about it changed).</summary>
    void RefreshAccent();
    /// <summary>A name's romanization now (typed by the person, or found), and setting it ("" = automatic again).</summary>
    string? RomanizationOf(string name);

    /// <summary>Every tag name the files have (asked for with AskTagNames; empty until the answer arrives).</summary>
    IReadOnlyList<string> TagNames { get; }

    /// <summary>Asks for that list (a sample of the files is read, in the background).</summary>
    void AskTagNames();

    /// <summary>How much space the media server's converted videos take (0: none, or no server).</summary>
    long ConvertedVideosSize();

    /// <summary>Deletes them; how many went.</summary>
    int DeleteConvertedVideos();

    /// <summary>A tag found in the files, read from now on; its key (x_mood).</summary>
    string UseCustomTag(string name);

    void SetRomanization(string name, string value);
    /// <summary>The playlists, as last asked for (for "Add to playlist").</summary>
    IReadOnlyList<PlaylistInfo> Playlists { get; }
    /// <summary>The video playing's volume (0–1), or null when no video plays (the bar's volume is then the music's).</summary>
    double? VideoVolume { get; }
    bool VideoMuted { get; }

    /// <summary>Asks the player for the queue (the answer comes to the desktop window's OnQueue).</summary>
    void RequestDesktopQueue();

    /// <summary>Opens the desktop window (the mini player's menu).</summary>
    void OpenDesktop();

    /// <summary>The desktop window's close button: to the tray (with "minimize to the tray") or the app ends.</summary>
    void CloseFromDesktop();

    /// <summary>An album's videos: those in its folder, linked to its songs, or the video library's for it (its artist, its title).</summary>
    IReadOnlyList<AlbumVideo> AlbumVideos(AlbumInfo album);

    /// <summary>Plays one of an album's videos (full screen, in the main window).</summary>
    /// <summary>A sound setting changed (Settings › Sound): reinit makes the output again.</summary>
    void AudioChanged(bool reinit);

    /// <summary>The output's own settings window (ASIO's driver, or Windows' sound settings).</summary>
    void OpenAudioPanel();
    void FindAsioSettings();

    /// <summary>Joins genre names into others in the songs' tags (old name → new name); how many songs change.</summary>
    int ApplyGenreRenames(IReadOnlyDictionary<string, string> renames);

    /// <summary>The lyrics can go into the song's tag (the app's own player); with MusicBee only a .lrc beside it.</summary>
    bool LyricsCanEmbed { get; }

    /// <summary>Saves edited or synced lyrics (LRC text) for a song: saveAs lrc, embed or both.</summary>
    void SaveLyricsText(string url, string text, string saveAs, Action saved);

    void PlayAlbumVideo(HtpcVideo.VideoItem item);

    /// <summary>The albums' videos kept elsewhere, moved into their albums' folders (with a backup to undo). How many.</summary>
    Task<int> MoveAlbumVideosHome(IReadOnlyCollection<string>? onlyIds = null);

    /// <summary>The albums' videos kept outside their folders: each one's id, title and where it goes.</summary>
    IReadOnlyList<(string Id, string Title, string To)> AlbumVideosAwayList();

    /// <summary>The last move of the albums' videos can be undone (its backup is there).</summary>
    /// <summary>Moving (or copying) songs into place by the folder patterns: the whole library (null) or these songs.
    /// A question with the first new places comes back first (in the desktop window when it is open).</summary>
    void OrganizeAsk(IReadOnlyList<string>? urls);
    /// <summary>Music moved into place, moved back where it was (the runs to undo are offered first).</summary>
    void MoveBackAsk();

    /// <summary>The ways an album can leave the library (hide, move, delete): its key, its name, what it does.</summary>
    IReadOnlyList<(string How, string Label, string Detail)> RemoveWays { get; }

    /// <summary>Songs taken out of the library (undoable: the activity card offers it, and the list of removed albums).</summary>
    void RemoveAlbums(IReadOnlyList<string> urls, string title, string how);

    /// <summary>The albums taken out, newest first: each one put back by picking it.</summary>
    void RemovedListAsk();

    /// <summary>Albums of the library, their tags looked up again in the review (as new music is).</summary>
    void RetagAlbums(IReadOnlyList<string> urls);

    /// <summary>"Download Lyrics" for these songs: how to save them, only the ones without or all, then go.</summary>
    void DownloadLyrics(IReadOnlyList<string> urls);

    /// <summary>The app's own library (organizing needs it).</summary>
    bool CanOrganize { get; }
    bool CanUndoAlbumVideos { get; }
    Task<int> UndoAlbumVideos();

    /// <summary>How many of the albums' videos are kept outside their albums' folders.</summary>
    int AlbumVideosAway();

    // ---- the Videos tab (MainWindow.DesktopVideo.cs)
    IReadOnlyList<HtpcVideo.VideoItem> DesktopVideos { get; }
    void PlayVideoHere(HtpcVideo.VideoItem item, bool resume);
    System.Windows.FrameworkElement? BorrowVideoPicture();
    void ReturnVideoPicture();
    bool VideoIsPlaying { get; }
    long VideoTimeMs { get; }
    long VideoLengthMs { get; }
    double VideoAspect { get; }
    void VideoPlayPause();
    void VideoSeek(long ms);
    /// <summary>A disc's menu is on screen: the arrows and Enter go to it (VideoNavigate: 0 enter, 1 up, 2 down, 3 left, 4 right, 5 title menu).</summary>
    bool VideoInDiscMenu { get; }
    /// <summary>The picture is VLC's own window (a disc's menu, clickable with the mouse).</summary>
    bool VideoPictureIsNative { get; }
    /// <summary>A still of the video now (for a video without a poster).</summary>
    System.Windows.Media.Imaging.BitmapSource? VideoFrame();
    /// <summary>The chapters' starts (shares of the length): marks on the position bar.</summary>
    IReadOnlyList<double> VideoChapterMarks();
    /// <summary>The video player's own menu (chapters, renaming them, parts, audio, subtitles, picture...), opened and
    /// lent to be shown in the desktop window; ReturnVideoOptions gives it back.</summary>
    HtpcVideo.Ui.OverlayMenu? OpenVideoOptions();
    void ReturnVideoOptions();
    /// <summary>The app's settings that aren't about the TV or mini screens, by group (the desktop settings' "More" tab).</summary>
    IReadOnlyList<DesktopSettingGroup> AllSettings();
    /// <summary>Files dropped on the window: music to the new-music folder, add-ons installed.</summary>
    void DropFiles(string[] paths);
    /// <summary>The video's chapters (name, start, renamed) and the one playing; jump to one; rename one (library only).</summary>
    (IReadOnlyList<(string Name, string Time, bool Renamed)> List, int Current) VideoChapters();
    void VideoGoToChapter(int chapter);
    void VideoRenameChapter(int chapter, string name);
    bool VideoMenuOpen { get; }
    bool VideoMenuCommand(HtpcVideo.Ui.VCmd command);
    /// <summary>The video has chapters (or parts): VideoChapter(+1 / -1) jumps.</summary>
    bool VideoHasChapters { get; }
    void VideoChapter(int direction);
    void VideoNavigate(uint direction);
    void VideoStop();
    void VideoFullScreen();

    // ---- the equalizer (MainWindow.Equalizer.cs)
    /// <summary>The bands work (the app's own player); with MusicBee only on/off.</summary>
    bool EqBandsWork { get; }
    IReadOnlyList<string> EqPresetKeys { get; }
    string EqPresetName(string key);
    void ApplyEq();
    void LoadEqPreset(string key);
    void SaveEqPreset(string name);
    void DeleteEqPreset(string name);
    (string Key, string Name)? EqAlbumPlaying { get; }
    void SetAlbumEqPreset(string albumKey, string? preset);

    /// <summary>The desktop window made again (a setting that shapes everything, as the corners), its settings open on that tab.</summary>
    void RebuildDesktop(string? settingsTab);

    /// <summary>The theme's particles as the main window shows them (null: the theme has none, or they're off).</summary>
    SparkleSpec? DesktopSparkles { get; }

    /// <summary>The sound's spectrum for the desktop window's visualizer (null: it can't be read); released when it stops.</summary>
    Core.AudioSpectrum? DesktopSpectrum();
    void ReleaseDesktopSpectrum();

    // ---- YouTube (in the TV window; back to the desktop mode when it closes)

    /// <summary>A song's music video: the best match on YouTube (or the top 3 to choose from).</summary>
    void WatchMusicVideo(PluginContext song);
    /// <summary>The in-app browser (WebView2) is there: videos can play inside the app.</summary>
    bool CanWatchVideos { get; }
    /// <summary>The song playing, as a plugin context (null: nothing playing).</summary>
    PluginContext? PlayingSong();

    // ---- music source plugins (Soulseek...): Find music

    /// <summary>It may run its program (asked once).</summary>
    bool SourceAllowed(PluginInfo plugin);

    void AllowSource(PluginInfo plugin);

    /// <summary>Starts its program and signs in (false: not allowed, or its settings aren't filled in).</summary>
    bool ConnectSource(MusicSource source);

    /// <summary>Keeps a setting (a running program signs in again with it).</summary>
    void SetSourceSetting(PluginInfo plugin, string id, string value);

    /// <summary>"42% · 3 of 12", "waiting (12th)"...</summary>
    string DownloadState(SourceDownload download);

    // ---- server plugins (the media server)

    /// <summary>Started again with its settings, or stopped (off, not allowed, not set up).</summary>
    void ApplyServer(PluginInfo plugin);

    /// <summary>"http://192.168.0.10:4040" for each of the computer's addresses.</summary>
    IReadOnlyList<string> ServerAddresses(MediaServerLink server);

    /// <summary>"Running", "2 playing · Symfonium", "Port 4040 is in use"...</summary>
    string ServerStateText(MediaServerLink server);
}

/// <summary>A video of an album: the video, its number (from its file's name), its title, and whether it is in the album's folder.</summary>
public sealed record AlbumVideo(HtpcVideo.VideoItem Item, int? Number, string Title, bool InAlbumFolder, string AlbumFolder)
{
    /// <summary>Found by its folders (artist\album): the only ones moved into the album's folder.</summary>
    public bool ByFolders { get; init; }
}

/// <summary>The theme's particles for the desktop window: how many, their color, size, speed, opacity and style.</summary>
public sealed record SparkleSpec(int Count, System.Windows.Media.Color Color, double Size, double Speed, double Opacity, string Style);
