using System.Windows;
using System.Windows.Controls;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// A YouTube music video in the mini player: the browser showing it (drawn by WPF itself, so it can move between windows)
// is lent to the mini player's Video page, and the mini window takes the video's shape — as a background video does.
// It happens when the mini player opens while a music video plays, and when one is asked for from the mini player
// (a song's menu, Now Playing's options). Going back to the big window gives the browser back to it.
public partial class MainWindow
{
    // whether the music video is playing (its page tells: see PlayStateScript), so a move between windows — which can
    // pause it — is followed by play again
    private volatile bool ytPlaying;
    private DateTime ytPausedAt = DateTime.MinValue;

    /// <summary>Playing — or paused just now, by the very key that's moving it (Esc reaches the page too, and YouTube's
    /// TV app pauses on it): it plays on where it goes.</summary>
    private bool YtWasPlaying => ytPlaying || DateTime.UtcNow - ytPausedAt < TimeSpan.FromSeconds(1.5);

    private const string PlayStateScript = @"(() => {
        const tell = m => { try { window.chrome.webview.postMessage(m); } catch (e) { } };
        document.addEventListener('play', e => { if (e.target && e.target.tagName === 'VIDEO') tell('state:play'); }, true);
        document.addEventListener('pause', e => { if (e.target && e.target.tagName === 'VIDEO') tell('state:pause'); }, true);
    })();";

    /// <summary>After the browser moved: if the video was playing, it plays on (a move may have paused it).</summary>
    private async void ResumeAfterMove(FrameworkElement view, bool wasPlaying)
    {
        if (!wasPlaying) return;
        try
        {
            await System.Threading.Tasks.Task.Delay(350);
            if (!videoOpen) return;
            Microsoft.Web.WebView2.Core.CoreWebView2? core = (view as Microsoft.Web.WebView2.Wpf.WebView2CompositionControl)?.CoreWebView2;
            if (core != null) await core.ExecuteScriptAsync("(() => { const v = document.querySelector('video'); if (v && v.paused) v.play(); })()");
        }
        catch (Exception ex)
        {
            CrashLog.Mark("music video resume: " + ex.Message);
        }
    }

    private FrameworkElement? ytLent;
    private Panel? ytLentFrom;
    private int ytLentIndex;

    /// <summary>The browser that shows the music video now (the chooser and the embedded player: the same one).</summary>
    private FrameworkElement? ActiveYoutubeView => tvActive && !videoChoosing && tvView != null ? tvView : videoView;

    /// <summary>A music video is being lent to the mini player.</summary>
    private bool YoutubeInMini => ytLent != null;

    /// <summary>The music video's browser to the mini player's Video page (true), or back where it was (false).</summary>
    private bool PlaceYoutubeInMini()
    {
        MiniVideoPage? page = miniWindow?.Panel.Page(MiniPageId.Video) as MiniVideoPage;
        bool want = videoOpen && page != null && MiniVisible && !miniClosing && ActiveYoutubeView != null;
        if (!want)
        {
            if (ytLent != null)
            {
                page?.SetVideo(null);
                ReturnYoutube();
            }
            return false;
        }
        FrameworkElement view = ActiveYoutubeView!;
        if (ytLent != view)
        {
            bool playing = YtWasPlaying;
            ReturnYoutube();
            ResumeAfterMove(view, playing);
            if (view.Parent is Panel from)
            {
                ytLentFrom = from;
                ytLentIndex = from.Children.IndexOf(view);
                from.Children.Remove(view);
            }
            ytLent = view;
            view.Visibility = Visibility.Visible;
        }
        if (miniWindow!.Panel.CurrentId == MiniPageId.Video) page!.SetVideo(view);
        return true;
    }

    /// <summary>The browser back in the big window's video layer.</summary>
    private void ReturnYoutube()
    {
        if (ytLent is not FrameworkElement view) return;
        ytLent = null;
        ResumeAfterMove(view, YtWasPlaying);
        if (view.Parent is Border box) box.Child = null;
        else if (view.Parent is Panel holder) holder.Children.Remove(view);
        Panel back = ytLentFrom ?? VideoHost;
        if (!back.Children.Contains(view)) back.Children.Insert(Math.Clamp(ytLentIndex, 0, back.Children.Count), view);
        ytLentFrom = null;
    }

    /// <summary>A music video starts (or changes) while the mini player is up: the mini player shows it.</summary>
    private void MiniTakesMusicVideo()
    {
        if (!MiniVisible || miniWindow == null || !videoOpen) return;
        if (miniWindow.Panel.CurrentId != MiniPageId.Video) miniWindow.Panel.Navigate(MiniPageId.Video);
        PlaceVideoPicture();
    }

    /// <summary>The music video's buttons from the mini player (play/pause, seek, volume, the next result).</summary>
    private bool MusicVideoAction(InputAction action)
    {
        if (!videoOpen) return false;
        HandleVideoAction(action == InputAction.Back ? InputAction.PlayPause : action);
        return true;
    }
}
