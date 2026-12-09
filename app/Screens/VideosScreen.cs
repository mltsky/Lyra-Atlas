using System.Windows;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcVideo;
using HtpcVideo.Ui;

namespace HtpcPlayer.Screens;

/// <summary>
/// The "Videos" screen: movies, TV shows, DVDs and Blu-rays (folders, disc images and discs in the drive), with information
/// from .nfo files, TMDB, OMDb, TVmaze, Wikipedia and Fanart.tv. It is the shared video library (the same one Media Center
/// shows) wrapped as a screen of the player; the folder browser (from Game Bar) opens inside it.
/// Videos play inside the player (VLC); MusicBee is not involved.
/// </summary>
public sealed class VideosScreen : ScreenPage
{
    private readonly VideoLibraryView libraryView;
    private readonly FolderBrowserView browser = new();
    private readonly IVideoUiHost videoHost;

    public bool BrowserOpen => browser.Visibility == Visibility.Visible;

    public VideosScreen(IScreenHost host, IVideoUiHost videoHost) : base(host)
    {
        this.videoHost = videoHost;
        HtpcVideo.Ui.PosterGrid.AttachFade ??= s => HtpcPlayer.Controls.EdgeFade.Attach(s);   // the music library's top and bottom fade
        // the poster under the cursor framed as the music library's covers: moving with the selection's motion (Appearance ›
        // Lists › Selection motion: pulse, wave, sweep)
        HtpcVideo.Ui.PosterGrid.CursorFrame ??= () => SelectionMark.Motion == "off" ? null : Host.Style.Mark.Frame;
        libraryView = new VideoLibraryView(videoHost);
        browser.Visibility = Visibility.Collapsed;
        browser.Finished += () =>
        {
            browser.Visibility = Visibility.Collapsed;
            libraryView.Visibility = Visibility.Visible;
            Host.RefreshHints();
            Action? after = AfterBrowse;
            AfterBrowse = null;
            after?.Invoke();   // opened from another page (Settings): back there
        };
        Children.Add(libraryView);
        Children.Add(browser);
    }

    public VideoLibraryView Library => libraryView;

    /// <summary>Runs once when the file browser closes (chosen or cancelled).</summary>
    public Action? AfterBrowse { get; set; }

    public void Browse(string title, bool files, Action<string> chosen, string[]? extensions = null, string? startFolder = null, string? selectName = null)
    {
        string[] ext = !files ? Array.Empty<string>()
            : extensions ?? VideoLibrary.VideoExtensions.Concat(VideoLibrary.ImageExtensions).Concat(VideoLibrary.DvdFileExtensions).Distinct().ToArray();
        browser.Start(title, files, ext, chosen, startFolder, selectName);
        browser.Visibility = Visibility.Visible;
        libraryView.Visibility = Visibility.Collapsed;
        Host.RefreshHints();
    }

    public override void OnShow()
    {
        Restyle();
        libraryView.OnShow();
    }

    public override void OnHide() => libraryView.OnHide();

    public override void Restyle()
    {
        VideoStyle style = videoHost.Style;
        Thickness margin = PageMargin;
        libraryView.Content.Margin = new Thickness(margin.Left, margin.Top, margin.Right, margin.Bottom - 20);
        browser.Margin = margin;
        libraryView.SetStyle(style);
        browser.SetStyle(style);
    }

    public override void DataChanged() { }

    public override bool HandleAction(InputAction action)
    {
        if (BrowserOpen)
        {
            if (Map(action) is VCmd c) browser.Handle(c);
            return true;
        }
        // Y / triângulo: o "Tocando agora", como na biblioteca de músicas
        if (action is InputAction.ToggleLyrics or InputAction.RemoveItem && !AppMode.Movies && !libraryView.Selecting)
        {
            Host.Navigate(ScreenId.NowPlaying);
            return true;
        }
        // the favorite button (as in the music library): the video under the cursor, or the picked ones
        if (action == InputAction.ToggleFavorite)
        {
            libraryView.ToggleFavoriteHere();
            return true;
        }
        // Y / triangle (Media Center): the full information of what is under the cursor (again: closes it)
        if (AppMode.Movies && action == InputAction.ToggleLyrics && !libraryView.Selecting && !libraryView.Reordering)
        {
            libraryView.Handle(VCmd.Details);
            Host.RefreshHints();
            return true;
        }
        VCmd? cmd = Map(action);
        if (cmd == null) return true;   // other buttons do nothing here
        bool used = libraryView.Handle(cmd.Value);
        Host.RefreshHints();
        return used;
    }

    /// <summary>
    /// The player's buttons, with the same meaning as in the music library: X (track options) = the video's options,
    /// the view-options button = view options, search, LB/RB = tabs, LT/RT and the right stick = pages.
    /// </summary>
    public static VCmd? Map(InputAction action) => action switch
    {
        InputAction.Up => VCmd.Up,
        InputAction.Down => VCmd.Down,
        InputAction.Left => VCmd.Left,
        InputAction.Right => VCmd.Right,
        InputAction.Accept => VCmd.Accept,
        InputAction.Back => VCmd.Back,
        InputAction.TrackOptions => VCmd.Options,
        InputAction.Options => VCmd.Info,
        InputAction.Search => VCmd.Search,
        InputAction.PrevTrack => VCmd.Prev,
        InputAction.NextTrack => VCmd.Next,
        InputAction.SeekBack or InputAction.LyricsScrollUp => VCmd.PageUp,
        InputAction.SeekForward or InputAction.LyricsScrollDown => VCmd.PageDown,
        InputAction.PlayPause => VCmd.PlayPause,
        _ => null,
    };

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            if (BrowserOpen)
                return new List<(InputAction, string)> { (InputAction.Accept, "hint.open"), (InputAction.PrevTrack, VideoText.T("vid.h_page", "Page")), (InputAction.Back, "hint.back") };
            if (libraryView.Selecting)
                return libraryView.Hints.Select(h => (ToAction(h.Cmd), h.Label)).ToList();
            if (libraryView.Reordering)
                return new List<(InputAction, string)> { (InputAction.Up, "hint.move"), (InputAction.Accept, "hint.drop") };
            if (libraryView.FullInfoOpen)
                return new List<(InputAction, string)> { (InputAction.Up, "hint.scroll"), (InputAction.Back, "hint.close") };

            // the same words as the music library's hints
            List<(InputAction, string)> hints = new()
            {
                (InputAction.Accept, libraryView.CurrentIsVideo ? "hint.play" : "hint.open"),
                (InputAction.TrackOptions, "hint.video_options"),
                (InputAction.Options, "hint.view_options"),
            };
            if (libraryView.AtTop)
            {
                hints.Add((InputAction.Search, "hint.search"));
                hints.Add((InputAction.PrevTrack, "hint.prev_tab"));
                hints.Add((InputAction.NextTrack, "hint.next_tab"));
            }
            if (!AppMode.Movies) hints.Add((InputAction.ToggleLyrics, "hint.now_playing"));
            else if (libraryView.HasCurrent) hints.Add((InputAction.ToggleLyrics, "hint.full_info"));
            hints.Add((InputAction.Back, "hint.back"));
            return hints;
        }
    }

    private static InputAction ToAction(VCmd cmd) => cmd switch
    {
        VCmd.Accept => InputAction.Accept,
        VCmd.Options => InputAction.TrackOptions,
        VCmd.Info => InputAction.Options,
        VCmd.Search => InputAction.Search,
        VCmd.Next => InputAction.NextTrack,
        VCmd.Prev => InputAction.PrevTrack,
        _ => InputAction.Back,
    };
}
