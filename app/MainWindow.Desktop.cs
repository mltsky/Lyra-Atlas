using System.Windows;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

// The desktop mode: a normal window for the mouse (as foobar2000's Eole theme), the third way to use the app besides the
// TV mode (this window, full screen) and the mini player. F12, the tray's menu, the mini player's menu, "--desktop", and
// it opens by itself next time when the app was closed in it.
public partial class MainWindow : IDesktopHost
{
    private DesktopWindow? desktopWindow;
    private bool miniFromDesktop;        // the mini player was opened from the desktop window: closing it brings it back
    private bool preferDesktop;          // the tray's click opens the desktop window (the last mode used)

    private bool DesktopVisible => desktopWindow is { IsVisible: true } && !desktopLeaving;
    private bool desktopLeaving;
    private bool showingDesktopForVideo;   // (the desktop mode takes the TV mode's video: not "left")   // fading away (it counts as gone already)

    // ================================================================ host

    double? IDesktopHost.VideoVolume => moviePlayer?.IsOpen == true ? Math.Clamp(moviePlayer.VolumePercent / 100.0, 0, 1) : null;
    bool IDesktopHost.VideoMuted => moviePlayer?.IsMuted ?? false;

    void IDesktopHost.SetVolume(double value)
    {
        value = Math.Round(Math.Clamp(value, 0, 1), 2);
        // a video playing: the bar's volume is the video's (the music's stays as it was)
        if (moviePlayer?.IsOpen == true)
        {
            moviePlayer.SetVolumePercent((int)Math.Round(value * 100));
            return;
        }
        if (state.Mute && value > 0)
        {
            state.Mute = false;
            client.Send(new { cmd = "set_mute", value = false });
        }
        state.Volume = value;
        client.Send(new { cmd = "set_volume", value });
        RefreshVolume();
    }

    void IDesktopHost.ToggleMute()
    {
        if (moviePlayer?.IsOpen == true) moviePlayer.SetMuted(!moviePlayer.IsMuted);
        else ((IScreenHost)this).PlayerAction(InputAction.ToggleMute);
    }
    int IDesktopHost.CurrentRatingHalves => CurrentRating();
    void IDesktopHost.SaveConfig() => config.Save();
    void IDesktopHost.RefreshAccent() => UpdateAccent();

    void IDesktopHost.SwitchToTv()
    {
        preferDesktop = false;
        // watching a video in the Videos tab: the TV mode shows that video (full screen), not its Now Playing
        bool video = desktopWindow?.WatchingVideo == true && moviePlayer.IsOpen && moviePlayer.InBackground;
        HideDesktop();
        // (black before it is shown: the first frame isn't the old screen at full strength)
        if (!IsVisible)
        {
            FadeCover.BeginAnimation(OpacityProperty, null);
            FadeCover.Opacity = 1;
        }
        ShowMain();
        if (video)
        {
            desktopHoldsVideo = false;
            moviePlayer.BringBack();
            RefreshHints();
        }
        RevealMain();
        CompactSoon();
    }

    /// <summary>The TV window comes in from black (its cover fading away), instead of appearing at once.</summary>
    private void RevealMain()
    {
        FadeCover.BeginAnimation(OpacityProperty, null);
        FadeCover.Opacity = 1;
        FadeCover.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, Motion.TvMs(650)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
    }

    void IDesktopHost.SwitchToMini()
    {
        HideDesktop();
        miniFromDesktop = true;
        ShowMini();
    }

    void IDesktopHost.OpenDesktop() => ShowDesktop();

    void IDesktopHost.RequestDesktopQueue()
    {
        queueRequests.Enqueue("desktop");
        client.Send(new { cmd = "get_queue", offset = 0, limit = 1000 });
    }

    void IDesktopHost.CloseFromDesktop()
    {
        bool toTray = config.DesktopClose switch { "tray" => true, "exit" => false, _ => config.MinimizeToTray };
        if (toTray)
        {
            HideDesktop();
            EnsureTray();
            return;
        }
        ((IScreenHost)this).ExitApp();
    }

    private bool rebuildingDesktop;

    // ---- the small splash of a start in the desktop mode
    private DesktopSplash? desktopSplash;
    private DateTime desktopSplashSince;

    private void ShowDesktopSplash()
    {
        try
        {
            // (early in the start: the theme may not be read yet)
            System.Windows.Media.Color accent = System.Windows.Media.Color.FromRgb(0x3A, 0xA0, 0xFF);
            try { if (screenTheme != null) accent = screenTheme.Accent; } catch { /* the default */ }
            desktopSplash = new DesktopSplash(AppMode.Name, BuildId, accent, AppMode.Movies);
            desktopSplashSince = DateTime.UtcNow;
            desktopSplash.Show();
        }
        catch (Exception ex)
        {
            CrashLog.Write("desktop splash", ex);
            desktopSplash = null;
        }
    }

    /// <summary>10 times a second while it's up: how far the library is; gone once the desktop window and the library are in.</summary>
    private void TickDesktopSplash()
    {
        if (desktopSplash == null) return;
        bool ready = DesktopVisible && (library.Loaded || !connected && DateTime.UtcNow - desktopSplashSince > TimeSpan.FromSeconds(4));
        if (ready || DateTime.UtcNow - desktopSplashSince > TimeSpan.FromSeconds(20))
        {
            desktopSplash.Finish();
            desktopSplash = null;
            return;
        }
        if (!connected) desktopSplash.Progress(-1, loc["desktop.splash_starting"]);
        else if (library.TotalCount > 0) desktopSplash.Progress((double)library.LoadedCount / library.TotalCount, loc.Format("desktop.splash_loading", library.LoadedCount, library.TotalCount));
        else desktopSplash.Progress(0.05, loc["desktop.splash_starting"]);
    }
    private bool desktopSpectrumOn;

    void IDesktopHost.RebuildDesktop(string? settingsTab)
    {
        // (after the setting's own click is over)
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (desktopWindow is not DesktopWindow old) return;
            bool shown = old.IsVisible;
            config.Save();
            desktopWindow = CreateDesktop();
            if (shown)
            {
                desktopWindow.Show();
                desktopWindow.Activate();
                if (settingsTab != null) desktopWindow.OpenSettings(settingsTab);
            }
            rebuildingDesktop = true;
            try { old.Close(); }
            finally { rebuildingDesktop = false; }
        }));
    }

    SparkleSpec? IDesktopHost.DesktopSparkles
    {
        get
        {
            EffectsDef fx = T.Effects;
            if (!(config.Sparkles ?? fx.Sparkles)) return null;
            return new SparkleSpec(fx.SparkleCount, SparkleColor(fx), fx.SparkleSize, fx.SparkleSpeed, fx.SparkleOpacity, config.SparkleStyle ?? fx.SparkleStyle);
        }
    }

    AudioSpectrum? IDesktopHost.DesktopSpectrum()
    {
        try
        {
            spectrum ??= new AudioSpectrum();
            if (!spectrum.Running && !spectrum.Start(config.SpectrumBands)) return null;
            desktopSpectrumOn = true;
            return spectrum;
        }
        catch (Exception ex)
        {
            CrashLog.Write("desktop mode: spectrum", ex);
            return null;
        }
    }

    void IDesktopHost.ReleaseDesktopSpectrum()
    {
        if (!desktopSpectrumOn) return;
        desktopSpectrumOn = false;
        if (config.SpectrumPlacement == "off") spectrum?.Stop();   // (still read for the TV window's own visualizer)
    }

    // ================================================================ show / hide

    private void ToggleDesktop()
    {
        if (DesktopVisible && desktopWindow!.WindowState != WindowState.Minimized) ((IDesktopHost)this).SwitchToTv();
        else ShowDesktop();
    }

    /// <summary>Opens the desktop window in place of the TV window and the mini player.</summary>
    private void ShowDesktop()
    {
        if (exiting) return;   // (a video closing as the app quits: no window to show)
        preferDesktop = true;
        miniFromDesktop = false;
        desktopWindow ??= CreateDesktop();
        if (MiniVisible) HideMini(allowReturn: false);
        desktopLeaving = false;
        bool fromTv = IsVisible;
        // a video full screen in the TV mode: the desktop mode's Videos tab goes on with it (not its Now Playing)
        if (moviePlayer.IsOpen && !moviePlayer.InBackground && moviePlayer.CurrentItem != null)
        {
            movieBackToDesktop = false;
            showingDesktopForVideo = true;
            try { moviePlayer.SendToBackground(); }
            finally { showingDesktopForVideo = false; }
            desktopWindow.SetView("videos", animate: false);
            CrashLog.Mark("desktop mode: the video goes on in the Videos tab");
        }
        if (!desktopWindow.IsVisible) desktopWindow.PrepareReveal();   // (no flash of the whole window before its fade)
        desktopWindow.Show();
        if (desktopWindow.WindowState == WindowState.Minimized) desktopWindow.WindowState = config.DesktopMaximized ? WindowState.Maximized : WindowState.Normal;
        desktopWindow.Activate();
        desktopWindow.Reveal();
        // the TV window fades to black behind it, then goes (it keeps its full screen for when it comes back)
        if (fromTv) FadeMainAway();
        // a music video still going (behind, or left playing when the mode changed): its button among the tools
        // (before, it went missing after a trip to the TV mode or the mini player)
        desktopWindow.ShowVideoPill(videoOpen, loc["video.pill"], loc["video.pill_tip"], BringVideoFront, CloseVideo);
        CompactSoon();
        CrashLog.Mark("desktop mode: open");
    }

    /// <summary>The TV window fades to black and hides (the desktop mode came in front of it).</summary>
    private void FadeMainAway()
    {
        DoubleAnimation cover = new(1, TimeSpan.FromMilliseconds(600)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        void Gone()
        {
            if (DesktopVisible && IsVisible) Hide();
        }
        cover.Completed += (_, _) => Gone();
        FadeCover.BeginAnimation(OpacityProperty, cover);
        DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(800) };
        fallback.Tick += (_, _) => { fallback.Stop(); Gone(); };
        fallback.Start();
    }

    /// <summary>The desktop window goes: it fades out (like the TV window does for the mini player), then hides.</summary>
    private void HideDesktop()
    {
        if (desktopWindow is not { IsVisible: true } window || desktopLeaving) return;
        config.Save();
        desktopLeaving = true;
        window.ReleaseVideo();   // the video's picture back to the player at once (the TV window or the mini player shows it)
        window.FadeAway(() =>
        {
            if (!desktopLeaving) return;   // (shown again meanwhile)
            desktopLeaving = false;
            window.Hide();
        });
    }

    private DesktopWindow CreateDesktop()
    {
        DesktopWindow window = new(this);
        AddTaskbarButtons(window);
        window.Closing += (_, e) =>
        {
            // Alt+F4 does what the close button does (the app's own end closes it for real)
            if (appClosing || rebuildingDesktop) return;
            e.Cancel = true;
            ((IDesktopHost)this).CloseFromDesktop();
        };
        return window;
    }

    /// <summary>The app is ending: whether it ends in the desktop mode (it opens in it next time).</summary>
    private void SaveDesktopOnExit()
    {
        config.DesktopOnStart = DesktopVisible || (desktopWindow != null && preferDesktop && !IsVisible && !MiniVisible);
        desktopWindow?.Close();
    }

    async Task<string?> IDesktopHost.ArtistBioAsync(string artist)
    {
        ArtistData? data = await artists.GetAsync(artist, BioLanguage(), config.AudioDbKey);
        return data?.Bio;
    }
}
