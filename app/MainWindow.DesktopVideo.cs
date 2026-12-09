using System.Windows;
using HtpcPlayer.Controls.Desktop;
using HtpcVideo;

namespace HtpcPlayer;

// The desktop mode's Videos tab: the video library to browse, and the video watched right in the tab. The video plays in
// the app's video player (VLC) kept out of sight, its picture lent to the tab (as the mini player's floating video);
// "Full screen" brings the player back in the main window.
public partial class MainWindow
{
    private bool desktopHoldsVideo;   // the desktop window's Videos tab shows the picture

    IReadOnlyList<VideoItem> IDesktopHost.DesktopVideos =>
        videoLibrary?.Items.Where(i => !i.Missing && i.Extra == null && i.Parts.Count > 0).ToList() ?? new List<VideoItem>();

    void IDesktopHost.PlayVideoHere(VideoItem item, bool resume)
    {
        if (resume && item.InProgress) PlayMovie(item, item.ResumePart, item.ResumeTitle, true);
        else PlayMovie(item, 0, -1, false);
        moviePlayer.SendToBackground();
    }

    FrameworkElement? IDesktopHost.BorrowVideoPicture()
    {
        if (!moviePlayer.IsOpen) return null;
        FrameworkElement? picture = moviePlayer.LendPicture();
        desktopHoldsVideo = picture != null;
        return picture;
    }

    void IDesktopHost.ReturnVideoPicture()
    {
        if (!desktopHoldsVideo) return;
        desktopHoldsVideo = false;
        moviePlayer.ReturnPicture();
        // (the mini player, opening now, shows it; the TV window has it again)
        Dispatcher.BeginInvoke(new Action(PlaceVideoPicture), System.Windows.Threading.DispatcherPriority.Background);
    }

    bool IDesktopHost.VideoIsPlaying => moviePlayer.IsOpen && moviePlayer.IsPlaying;
    long IDesktopHost.VideoTimeMs => moviePlayer.IsOpen ? moviePlayer.TimeMs : 0;
    long IDesktopHost.VideoLengthMs => moviePlayer.IsOpen ? moviePlayer.LengthMs : 0;
    double IDesktopHost.VideoAspect => moviePlayer.IsOpen ? moviePlayer.VideoAspect : 16.0 / 9;
    void IDesktopHost.VideoPlayPause() { if (moviePlayer.IsOpen) moviePlayer.PlayPause(); }
    void IDesktopHost.VideoSeek(long ms) { if (moviePlayer.IsOpen) moviePlayer.SeekTo(ms); }
    bool IDesktopHost.VideoHasChapters => moviePlayer.HasChapters;
    void IDesktopHost.VideoChapter(int direction) { if (moviePlayer.IsOpen) moviePlayer.Chapter(direction); }
    System.Windows.Media.Imaging.BitmapSource? IDesktopHost.VideoFrame() => moviePlayer.IsOpen ? moviePlayer.FrameSnapshot() : null;
    IReadOnlyList<double> IDesktopHost.VideoChapterMarks() => moviePlayer.IsOpen ? moviePlayer.ChapterMarks() : Array.Empty<double>();

    HtpcVideo.Ui.OverlayMenu? IDesktopHost.OpenVideoOptions()
    {
        if (!moviePlayer.IsOpen) return null;
        HtpcVideo.Ui.OverlayMenu menu = moviePlayer.LendMenu();
        moviePlayer.OpenOptions();
        return menu;
    }

    void IDesktopHost.ReturnVideoOptions() => moviePlayer.ReturnMenu();
    (IReadOnlyList<(string Name, string Time, bool Renamed)> List, int Current) IDesktopHost.VideoChapters() => moviePlayer.ChapterList();
    void IDesktopHost.VideoGoToChapter(int chapter) => moviePlayer.GoToChapter(chapter);
    void IDesktopHost.VideoRenameChapter(int chapter, string name) => moviePlayer.RenameChapter(chapter, name);
    bool IDesktopHost.VideoMenuOpen => moviePlayer.IsOpen && moviePlayer.MenuOpen;
    bool IDesktopHost.VideoMenuCommand(HtpcVideo.Ui.VCmd command) => moviePlayer.IsOpen && moviePlayer.MenuCommand(command);
    bool IDesktopHost.VideoPictureIsNative => moviePlayer.IsOpen && moviePlayer.PictureIsNative;
    bool IDesktopHost.VideoInDiscMenu => moviePlayer.IsOpen && moviePlayer.InDiscMenuNow;
    void IDesktopHost.VideoNavigate(uint direction) { if (moviePlayer.IsOpen) moviePlayer.DiscNavigate(direction); }

    void IDesktopHost.VideoStop()
    {
        desktopHoldsVideo = false;
        if (moviePlayer.IsOpen) moviePlayer.Close();
    }

    /// <summary>The video full screen in the main window (the desktop window steps aside).</summary>
    void IDesktopHost.VideoFullScreen()
    {
        if (!moviePlayer.IsOpen) return;
        desktopHoldsVideo = false;
        HideDesktop();
        ShowMain();
        moviePlayer.BringBack();
        RefreshHints();
    }
}
