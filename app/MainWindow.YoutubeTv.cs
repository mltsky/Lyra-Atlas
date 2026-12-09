using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace HtpcPlayer;

// YouTube's TV app ("Leanback", youtube.com/tv): the console and smart TV YouTube, made for a remote or a controller.
// YouTube only opens it for TV and console apps, so this view says it's one (the same identity VacuumTube, MIT, uses:
// a Cobalt build, the browser the TV apps run on). It plays every video, also the ones that refuse the embedded player.
//  - the controller's buttons go to it as the console's own key codes (32768 + the button's number)
//  - a video opens in it by a "deep link", the way the TV apps open one (window.h5vcc)
//  - its "exit YouTube" closes it here; Start (Menu) closes it too
public partial class MainWindow
{
    private WebView2CompositionControl? tvView;
    private bool tvReady;
    private bool tvActive;         // the TV app's view is the one on screen
    private bool tvLoaded;         // youtube.com/tv is open in it (a video opens with a deep link, without loading it again)
    private string? tvScriptId;
    private bool videoFromDesktop; // opened from the desktop mode: back to it when the video closes
    private DispatcherTimer? tvBarTimer;

    private const string TvAddress = "https://www.youtube.com/tv";

    private static string CobaltUserAgent()
    {
        string version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
        return "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Cobalt/27.lts.3.1040976-gold (unlike Gecko) v8/13.8.258.54-jit gles Starboard/18, "
             + $"HtpcPlayer_DESKTOP_x8664_{DateTime.Now.Year}/{version} (HtpcPlayer, Windows) com.htpcplayer.app/{version}";
    }

    // what Cobalt says in its client hints (navigator.userAgentData and the Sec-CH-UA headers)
    private static object CobaltMetadata() => new
    {
        brands = new[] { new { brand = "HtpcPlayer", version = "27" } },
        fullVersionList = new[] { new { brand = "HtpcPlayer", version = "27.lts.3" } },
        fullVersion = "27.lts.3",
        platform = "Starboard",
        platformVersion = "",
        architecture = "x86",
        model = "",
        mobile = false,
        bitness = "64",
        wow64 = false,
    };

    // runs in the TV app's page before YouTube's own code
    private static string TvPageScript(bool blockAds) => @"(() => {
  if (window.top !== window || !location.hostname.endsWith('youtube.com') || !location.pathname.startsWith('/tv')) return;
  const post = m => { try { window.chrome.webview.postMessage(m); } catch (e) {} };

  // a video to open: given as #htpc=<link> on the first load (taken away before YouTube reads the address)
  let initial = null;
  const m = location.hash.match(/[#&]htpc=([^&]+)/);
  if (m) { initial = decodeURIComponent(m[1]); history.replaceState(null, '', location.pathname + location.search); }
  const w = location.hash.match(/^#\/watch\?v=([\w-]{11})/);
  if (!initial && w) initial = 'https://www.youtube.com/watch?v=' + w[1];
  const listeners = [], pending = [];
  const call = (f, u) => { try { f(u); } catch (e) {} };
  const maxSize = () => {
    const sizes = ['1280x720', '1920x1080', '2560x1440', '3840x2160', '7680x4320'];
    const w = Math.max(screen.width, screen.height) * devicePixelRatio, h = Math.min(screen.width, screen.height) * devicePixelRatio;
    for (const s of sizes) { const [a, b] = s.split('x').map(Number); if (w <= a && h <= b) return s; }
    return '7680x4320';
  };
  window.h5vcc = {
    runtime: { initialDeepLink: initial, onDeepLink: { addListener: f => { listeners.push(f); while (pending.length) call(f, pending.shift()); } } },
    system: { getVideoContainerSizeOverride: maxSize }
  };

  const video = () => document.querySelector('video');
  window.htpcTv = {
    link: u => { if (!listeners.length) pending.push(u); else listeners.forEach(f => call(f, u)); },
    key: c => { for (const t of ['keydown', 'keyup']) { const e = new Event(t, { bubbles: true }); e.keyCode = c; e.which = c; document.dispatchEvent(e); } },
    vol: d => { const v = video(); if (v) { v.muted = false; v.volume = Math.max(0, Math.min(1, v.volume + d)); } },
    mute: () => { const v = video(); if (v) v.muted = !v.muted; }
  };

  // YouTube's 'exit' (Back on the home screen → Exit): closes it here
  const isExit = c => !!c && (c.signalAction?.signal === 'EXIT_APP'
    || (c.commandExecutorCommand?.commands || []).some(x => x?.signalAction?.signal === 'EXIT_APP'));
  const hook = setInterval(() => {
    for (const k in (window._yttv || {})) {
      const app = window._yttv[k]?.instance;
      if (!app?.resolveCommand) continue;
      const original = app.resolveCommand;
      app.resolveCommand = function (command, ...rest) {
        if (isExit(command)) { post('exit'); return true; }
        return original.apply(this, [command, ...rest]);
      };
      clearInterval(hook);
      return;
    }
  }, 150);
  setTimeout(() => clearInterval(hook), 60000);
" + (blockAds ? @"
  // no ads: they come in the player's data, taken out as it's read
  const parse = JSON.parse;
  JSON.parse = function (...a) {
    const j = parse.apply(this, a);
    try {
      if (j && typeof j === 'object') {
        if (j.adPlacements) j.adPlacements = [];
        if (j.adSlots) j.adSlots = [];
        if (j.playerAds) j.playerAds = [];
      }
    } catch (e) {}
    return j;
  };
" : "") + @"
  // it fades in (instead of appearing at once)
  const fadeIn = () => { const st = document.createElement('style'); st.textContent = 'html{animation:htpcIn .6s ease}@keyframes htpcIn{from{opacity:0}to{opacity:1}}'; (document.head || document.documentElement).appendChild(st); };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', fadeIn); else fadeIn();

  // the mouse at the top shows the bar (with the close button); the wheel moves like the arrows
  let last = 0;
  document.addEventListener('mousemove', e => { if (e.clientY < 48 && Date.now() - last > 500) { last = Date.now(); post('bar'); } }, true);
  let wheel = 0;
  document.addEventListener('wheel', e => {
    if (Date.now() - wheel < 120) return; wheel = Date.now();
    window.htpcTv.key(Math.abs(e.deltaY) >= Math.abs(e.deltaX) ? (e.deltaY < 0 ? 38 : 40) : (e.deltaX < 0 ? 37 : 39));
  }, { passive: true });
})();";

    private async Task<bool> EnsureTvViewAsync()
    {
        if (tvView != null && tvReady) return true;
        try
        {
            if (tvView == null)
            {
                // (in the layout while the browser starts: a hidden view never got its browser, and waited forever.
                // It's see-through and takes no clicks until it's the one on screen.)
                tvView = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Black, IsHitTestVisible = false };
                tvView.SetValue(UIElement.OpacityProperty, 0.0);   // (its own Opacity is read-only: the element's is set)
                VideoHost.Children.Add(tvView);
            }
            tvView.Visibility = Visibility.Visible;
            CrashLog.Mark("YouTube TV: starting the browser");
            CoreWebView2Environment env = await VideoEnvironmentAsync();
            Task init = tvView.EnsureCoreWebView2Async(env);
            if (await Task.WhenAny(init, Task.Delay(TimeSpan.FromSeconds(20))) != init)
                throw new TimeoutException("the browser didn't start in 20 s");
            await init;
            CrashLog.Mark("YouTube TV: browser ready");

            CoreWebView2 core = tvView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.UserAgent = CobaltUserAgent();
            await ApplyCobaltAsync();

            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WindowCloseRequested += (_, _) => Dispatcher.InvokeAsync(CloseVideo);
            core.WebMessageReceived += (_, e) =>
            {
                string? message = e.TryGetWebMessageAsString();
                if (message == "exit") Dispatcher.InvokeAsync(CloseVideo);
                else if (message == "back") Dispatcher.InvokeAsync(SendVideoBehind);   // (it goes on behind the app)
                else if (message == "state:play") ytPlaying = true;
                else if (message == "state:pause") { if (ytPlaying) ytPausedAt = DateTime.UtcNow; ytPlaying = false; }
                else if (message == "bar") Dispatcher.InvokeAsync(ShowTvBar);
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && tvActive && videoOpen)
                    Dispatcher.InvokeAsync(() => ShowToast(loc["youtube.failed"]));
            };
            await RegisterTvScriptAsync();
            tvReady = true;
            tvView.SetValue(UIElement.OpacityProperty, 1.0);
            tvView.IsHitTestVisible = true;
            if (!tvActive) tvView.Visibility = Visibility.Collapsed;   // (ShowVideoSurface shows it)
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("YouTube TV", ex);
            CrashLog.Mark("YouTube TV: the view didn't start: " + ex.Message);
            if (tvView != null)
            {
                VideoHost.Children.Remove(tvView);
                tvView = null;
            }
            tvReady = false;
            return false;
        }
    }

    /// <summary>The TV identity, also in the client hints (navigator.userAgentData, Sec-CH-UA). Set again before each load.</summary>
    private async Task ApplyCobaltAsync()
    {
        try
        {
            if (tvView?.CoreWebView2 is CoreWebView2 core)
                await core.CallDevToolsProtocolMethodAsync("Emulation.setUserAgentOverride",
                    JsonSerializer.Serialize(new { userAgent = CobaltUserAgent(), userAgentMetadata = CobaltMetadata() }));
        }
        catch (Exception ex)
        {
            CrashLog.Write("YouTube TV identity", ex);
        }
    }

    /// <summary>The page's script again (the ad option changed).</summary>
    private async Task RegisterTvScriptAsync()
    {
        if (tvView?.CoreWebView2 is not CoreWebView2 core) return;
        if (tvScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(tvScriptId);
        tvScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(TvPageScript(config.YoutubeTvAdBlock));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(PlayStateScript);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(AlwaysVisibleScript);
        // (a song's video: Esc is the app's — it sends the video behind, still playing. Reaching the page, YouTube took it as
        // "back" and paused it.)
        await core.AddScriptToExecuteOnDocumentCreatedAsync(@"window.addEventListener('keydown', e => {
            if (e.isTrusted && e.key === 'Escape' && window.htpcMusic) { e.stopImmediatePropagation(); e.preventDefault(); try { window.chrome.webview.postMessage('back'); } catch (x) {} }
        }, true);");
        tvLoaded = false;   // (applies from the next load)
    }

    // ================================================================ opening

    /// <summary>YouTube's TV app on its home screen (the main menu's "YouTube", the desktop mode's tools).</summary>
    private async Task OpenYoutubeTvAsync()
    {
        if (!WebView2Available())
        {
            FallbackToBrowser("https://www.youtube.com");
            return;
        }
        if (!await PrepareVideoAsync(tv: true)) { FallbackToBrowser("https://www.youtube.com"); return; }
        videoResults = new List<VideoResult>();
        videoIndex = 0;
        VideoTitle.Text = "YouTube";
        VideoBar.BeginAnimation(OpacityProperty, null);
        VideoBar.Visibility = Visibility.Collapsed;   // the whole screen is YouTube's (the mouse at the top shows the bar)
        if (!tvLoaded)
        {
            tvLoaded = true;
            await ApplyCobaltAsync();
            tvView!.CoreWebView2.Navigate(TvAddress);
        }
        tvView!.Focus();
        RefreshVideoHints();
    }

    /// <summary>A video in the TV app (one the embedded player refused, or the "TV app" button).</summary>
    private async Task OpenTvVideoAsync(string id)
    {
        int session = videoSession;
        CrashLog.Mark("YouTube TV: opening " + id);
        if (!await EnsureTvViewAsync())
        {
            // the TV app can't run here: the embedded player plays it
            if (session != videoSession || !videoOpen) return;
            CrashLog.Mark("YouTube TV: not available, the embedded player plays it");
            tvFailed.Add(id);
            videoWatchPage = false;
            PlayVideoResult(Math.Max(0, videoResults.FindIndex(r => r.Id == id)));
            return;
        }
        if (session != videoSession || !videoOpen) return;
        try { videoView?.CoreWebView2?.Navigate("about:blank"); } catch { /* closed */ }
        ShowVideoSurface(true);
        string link = "https://www.youtube.com/watch?v=" + id;
        // two ways in, whichever the TV app takes: its own address for a video (#/watch?v=), and the TV apps' "deep link"
        string route = "#/watch?v=" + Uri.EscapeDataString(id);
        if (tvLoaded)
            await tvView!.CoreWebView2.ExecuteScriptAsync("window.htpcMusic = " + (videoResults.Count > 0 ? "true" : "false") + "; location.hash = " + JsonSerializer.Serialize(route) + "; window.htpcTv && htpcTv.link(" + JsonSerializer.Serialize(link) + ")");
        else
        {
            tvLoaded = true;
            await ApplyCobaltAsync();
            tvView!.CoreWebView2.Navigate(TvAddress + route);
            _ = MarkTvMusicAsync(videoResults.Count > 0);
        }
        tvView.Focus();
        _ = CheckTvPlaysAsync(session, id);
    }

    /// <summary>The page just loaded is told whether it plays a song's video (then Esc is the app's): a moment after it
    /// loads, and again a little later (the TV app reloads itself once).</summary>
    private async Task MarkTvMusicAsync(bool music)
    {
        foreach (int wait in new[] { 1500, 4000 })
        {
            await Task.Delay(wait);
            try { if (tvView?.CoreWebView2 != null) await tvView.CoreWebView2.ExecuteScriptAsync("window.htpcMusic = " + (music ? "true" : "false")); }
            catch { /* gone */ }
        }
    }

    /// <summary>The TV app didn't start the video (an address it doesn't take, a sign-in page...): after 15 seconds
    /// without a picture moving, the embedded player plays it instead.</summary>
    private async Task CheckTvPlaysAsync(int session, string id)
    {
        for (int i = 0; i < 15; i++)
        {
            await Task.Delay(1000);
            if (session != videoSession || !videoOpen || tvView?.CoreWebView2 == null) return;
            if (!tvActive) { CrashLog.Mark("YouTube TV: not on screen"); return; }
            try
            {
                string raw = await tvView.CoreWebView2.ExecuteScriptAsync("(() => { const v = document.querySelector('video'); return !!v && v.currentTime > 0.5; })()");
                if (raw == "true")
                {
                    CrashLog.Mark("YouTube TV: plays (" + (i + 1) + " s)");
                    return;   // it plays
                }
            }
            catch (Exception ex)
            {
                CrashLog.Mark("YouTube TV: can't read the page: " + ex.Message);
                break;
            }
        }
        if (session != videoSession || !videoOpen || videoResults.Count == 0) return;
        try { CrashLog.Mark("YouTube TV: page " + await tvView!.CoreWebView2.ExecuteScriptAsync("location.href + ' | ' + document.title")); } catch { /* closed */ }
        CrashLog.Mark("YouTube TV: the video didn't start; the embedded player plays it");
        ShowToast(loc["youtube.tv_fallback"]);
        tvFailed.Add(id);
        videoWatchPage = false;
        int index = Math.Max(0, videoResults.FindIndex(r => r.Id == id));
        PlayVideoResult(index);
        // (the TV app's browser goes: kept, it went on drawing behind the embedded one — made again for the next video)
        if (!tvActive) DisposeTvView();
    }

    /// <summary>The TV app closed: stops it (no sound, no work in the background). It loads again next time.</summary>
    private void StopTv()
    {
        if (tvView?.CoreWebView2 == null || !tvLoaded) return;
        tvLoaded = false;
        try { tvView.CoreWebView2.Navigate("about:blank"); }
        catch { /* closed */ }
    }

    // ================================================================ the bar, shown for a moment

    /// <summary>The bar over the video (title, close, other results): shown when the mouse is at the top or a button is
    /// pressed, and gone again after 3 seconds (the video takes the whole screen). Kept while choosing among the top 3.</summary>
    private bool videoBarMouseHooked;

    private void ShowTvBar()
    {
        if (!videoOpen) return;
        if (!videoBarMouseHooked)
        {
            // the mouse near the top (over the video) brings the bar back
            videoBarMouseHooked = true;
            VideoLayer.PreviewMouseMove += (_, e) => { if (videoOpen && e.GetPosition(VideoLayer).Y < 90) ShowTvBar(); };
        }
        if (VideoBar.Visibility != Visibility.Visible || VideoBar.Opacity < 1)
        {
            VideoBar.Visibility = Visibility.Visible;
            VideoBar.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        }
        tvBarTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        tvBarTimer.Tick -= HideTvBar;
        tvBarTimer.Tick += HideTvBar;
        tvBarTimer.Stop();
        tvBarTimer.Start();
    }

    private void HideTvBar(object? sender, EventArgs e)
    {
        tvBarTimer?.Stop();
        if (!videoOpen) return;
        bool keep = videoChoosing || VideoBar.IsMouseOver || VideoTitle.Text == loc["video.searching"];
        if (keep)
        {
            tvBarTimer?.Start();   // later
            return;
        }
        // (over the video: it fades away; the video was under it all along, at full screen)
        System.Windows.Media.Animation.DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(450));
        fade.Completed += (_, _) => { if (VideoBar.Opacity < 0.02) VideoBar.Visibility = Visibility.Collapsed; };
        VideoBar.BeginAnimation(OpacityProperty, fade);
    }

    private void StopTvBarTimer() => tvBarTimer?.Stop();

    // ================================================================ the controller

    // the console's key codes for the controller's buttons (standard layout)
    private const int PadA = 32768, PadB = 32769, PadX = 32770, PadY = 32771, PadLB = 32772, PadRB = 32773,
                      PadLT = 32774, PadRT = 32775, PadUp = 32780, PadDown = 32781, PadLeft = 32782, PadRight = 32783;

    /// <summary>In the TV app, the controller (and the app's keys) drive YouTube's own interface.</summary>
    private bool HandleTvAction(InputAction action)
    {
        bool musicVideo = videoResults.Count > 0;   // a song's video played in it: Back closes, L1/R1 switch results
        int code = action switch
        {
            InputAction.Up => PadUp,
            InputAction.Down => PadDown,
            InputAction.Left => PadLeft,
            InputAction.Right => PadRight,
            InputAction.Accept => PadA,
            InputAction.Back => musicVideo ? 0 : PadB,
            InputAction.PrevTrack => musicVideo && videoResults.Count > 1 ? 0 : PadLB,
            InputAction.NextTrack => musicVideo && videoResults.Count > 1 ? 0 : PadRB,
            InputAction.SeekBack => PadLT,
            InputAction.SeekForward => PadRT,
            InputAction.ToggleShuffle or InputAction.TrackOptions => PadX,
            InputAction.ToggleLyrics or InputAction.RemoveItem => musicVideo ? 0 : PadY,   // (a song's video: Delete / Y closes it)
            InputAction.PlayPause => 179,   // the media play/pause key
            _ => 0,
        };
        if (code != 0)
        {
            TvRun("htpcTv.key(" + code + ")");
            return true;
        }
        switch (action)
        {
            case InputAction.RemoveItem when musicVideo:   // (Delete, or Y on a controller — which also carries the lyrics, ignored here)
                CloseVideo();
                return true;
            case InputAction.ToggleLyrics when musicVideo:
                return true;
            case InputAction.Back when musicVideo:
                SendVideoBehind();   // (a song's video: it goes on behind the app; its options close it)
                return true;
            case InputAction.Menu:
            case InputAction.OpenMainMenu:
            case InputAction.Back:
                CloseVideo();
                return true;
            case InputAction.VolumeUp: TvRun("htpcTv.vol(0.1)"); return true;
            case InputAction.VolumeDown: TvRun("htpcTv.vol(-0.1)"); return true;
            case InputAction.ToggleMute: TvRun("htpcTv.mute()"); return true;
            case InputAction.Options:
                if (musicVideo) OpenVideoOptions();   // (behind, switch the page, close)
                return true;
        }
        return false;   // (L1/R1 with several results: other result)
    }

    private async void TvRun(string script)
    {
        try
        {
            if (tvView?.CoreWebView2 != null) await tvView.CoreWebView2.ExecuteScriptAsync("window.htpcTv && " + script);
        }
        catch (Exception ex)
        {
            CrashLog.Write("YouTube TV script", ex);
        }
    }

    // ================================================================ from the desktop mode and the menu

    /// <summary>The song's music video, in the TV window (back to the desktop mode when it closes).</summary>
    void IDesktopHost.WatchMusicVideo(PluginContext song)
    {
        ((IDesktopHost)this).SwitchToTv();
        videoFromDesktop = true;
        _ = StartYoutubeAsync(song);
    }


    bool IDesktopHost.CanWatchVideos => WebView2Available();

    /// <summary>YouTube's TV app (from the desktop mode: in the TV window, and back to the desktop when it closes).</summary>
    void IScreenHost.OpenYoutube()
    {
        if (DesktopVisible)
        {
            ((IDesktopHost)this).SwitchToTv();
            videoFromDesktop = true;
        }
        _ = OpenYoutubeTvAsync();
    }

    /// <summary>The song playing's music video (the desktop mode's tools).</summary>
    PluginContext? IDesktopHost.PlayingSong() => state.Track is TrackInfo t
        ? new PluginContext
        {
            Place = "nowplaying", Title = t.Title, Artist = t.Artist, AlbumArtist = t.AlbumArtist, Album = t.Album,
            Year = t.Year, Genre = t.Genre, Path = t.Url, Seconds = state.DurationMs / 1000,
        }
        : null;
}
