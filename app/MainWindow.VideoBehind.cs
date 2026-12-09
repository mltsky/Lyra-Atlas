using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// A music video kept playing behind the app: Back (Esc, B) no longer closes it, it goes behind — the sound goes on, the
// app is usable — and a small "Music video" pill at the top right brings it back (a click, or the song's options ›
// Music video). Closing it for good: the video's own options (Select / O) › Close the video, or playing a song.
public partial class MainWindow
{
    private bool videoBehind;
    private Border? videoPill;

    /// <summary>A music video is on screen (open and not sent behind): it takes the keys.</summary>
    private bool VideoInFront => videoOpen && !videoBehind;

    /// <summary>The music video behind the app (still playing).</summary>
    private void SendVideoBehind()
    {
        if (!videoOpen || videoBehind) return;
        videoBehind = true;
        // (the browser stays "shown" — only see-through and out of the mouse's way — so the video isn't paused)
        VideoLayer.IsHitTestVisible = false;
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        VideoLayer.BeginAnimation(OpacityProperty, fade);
        StopTvBarTimer();
        ShowVideoPill(true);
        Keyboard.Focus(this);
        // opened from the desktop mode: back to it, the video going on in the hidden TV window (the desktop shows the pill)
        if (videoFromDesktop)
        {
            bool playing = YtWasPlaying;
            ShowDesktop();
            desktopWindow?.ShowVideoPill(true, loc["video.pill"], loc["video.pill_tip"], BringVideoFront, CloseVideo);
            if (ActiveYoutubeView is FrameworkElement view) ResumeAfterMove(view, playing);
        }
    }

    /// <summary>The music video in front again.</summary>
    private void BringVideoFront()
    {
        if (!videoOpen) return;
        if (MiniVisible)
        {
            MiniTakesMusicVideo();
            return;
        }
        desktopWindow?.ShowVideoPill(false, "", "", () => { });
        if (videoFromDesktop && DesktopVisible) ((Controls.Desktop.IDesktopHost)this).SwitchToTv();   // (it plays in the TV window)
        videoBehind = false;
        VideoLayer.Visibility = Visibility.Visible;
        VideoLayer.IsHitTestVisible = true;
        VideoLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        ShowVideoPill(false);
        if (!IsVisible) ShowMain();
        Activate();
    }

    /// <summary>Back to normal when the video closes (behind or not).</summary>
    private void ForgetVideoBehind()
    {
        videoBehind = false;
        VideoLayer.IsHitTestVisible = true;
        ShowVideoPill(false);
        desktopWindow?.ShowVideoPill(false, "", "", () => { });
    }

    private void ShowVideoPill(bool show)
    {
        if (show && videoPill == null)
        {
            TextBlock text = new() { Text = "▶  " + loc["video.pill"], FontSize = 14, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            videoPill = new Border
            {
                Child = text, Padding = new Thickness(14, 7, 16, 8), CornerRadius = new CornerRadius(18), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x10, 0x10, 0x14)), BorderBrush = new SolidColorBrush(accent), BorderThickness = new Thickness(1.2),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 24, 0),
                ToolTip = loc["video.pill_tip"],
            };
            videoPill.MouseLeftButtonUp += (_, e) => { e.Handled = true; BringVideoFront(); };
            Panel.SetZIndex(videoPill, 900);
            WindowRoot.Children.Add(videoPill);
        }
        if (videoPill == null) return;
        if (show)
        {
            videoPill.BorderBrush = new SolidColorBrush(accent);
            videoPill.Visibility = Visibility.Visible;
            videoPill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        else
        {
            DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(160));
            Border pill = videoPill;
            away.Completed += (_, _) => { if (!videoBehind) pill.Visibility = Visibility.Collapsed; };
            pill.BeginAnimation(OpacityProperty, away);
        }
    }

    /// <summary>The music video's own options (Select / O on it): send it behind, close it.</summary>
    private void OpenVideoOptions()
    {
        menuPopup.Show(loc["video.pill"], new List<PopupItem>
        {
            new() { Label = loc["video.behind"], Detail = loc["video.behind_help"], Activate = SendVideoBehind },
            new() { Label = loc["video.switch_page"], Activate = ToggleVideoPage },   // (what Select / O did before)
            new() { Label = loc["video.close"], Activate = CloseVideo },
        });
    }

    /// <summary>For the song's options: the music video playing behind, to bring back (null when there's none).</summary>
    private PopupItem? VideoBehindItem() => videoOpen && videoBehind
        ? new PopupItem { Label = loc["video.pill"], Value = () => "›", IsGroup = true, Activate = () => Dispatcher.BeginInvoke(new Action(BringVideoFront)) }
        : null;

    // ---- the browsers let go when unused: a closed music video's browser (and YouTube's TV app) kept drawing into the
    // app's memory; a minute after the last video closes they're disposed (made again, in a second, next time)

    private System.Windows.Threading.DispatcherTimer? browsersIdle;

    private void ReleaseBrowsersSoon()
    {
        browsersIdle ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        browsersIdle.Stop();
        browsersIdle.Tick -= OnBrowsersIdle;
        browsersIdle.Tick += OnBrowsersIdle;
        browsersIdle.Start();
    }

    /// <summary>YouTube's TV app let go (unused for a minute, or it couldn't play and the embedded player took over:
    /// two browsers drawing at full screen size cost hundreds of MB).</summary>
    private void DisposeTvView()
    {
        if (tvView == null) return;
        try
        {
            (tvView.Parent as Panel)?.Children.Remove(tvView);
            tvView.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Mark("YouTube TV: letting the browser go: " + ex.Message);
        }
        tvView = null;
        tvReady = false;
        tvLoaded = false;
        tvScriptId = null;
        tvActive = false;
    }

    private void OnBrowsersIdle(object? sender, EventArgs e)
    {
        browsersIdle?.Stop();
        if (videoOpen) return;
        try
        {
            ReturnYoutube();
            DisposeTvView();
            if (videoView != null)
            {
                (videoView.Parent as Panel)?.Children.Remove(videoView);
                videoView.Dispose();
                videoView = null;
                videoReady = false;
            }
            CrashLog.Mark("video: the browsers were let go (no video for a minute)");
        }
        catch (Exception ex)
        {
            CrashLog.Mark("video: letting the browsers go: " + ex.Message);
        }
    }
}
