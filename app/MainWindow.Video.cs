using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace HtpcPlayer;

// Vídeo dentro do player (plugins do tipo "video" e "webview"): um navegador embutido (WebView2) por cima de tudo.
// The music video: YouTube is searched without a page (YoutubeSearch), the results are scored (VideoMatch) and the best one
// plays in the embedded player; when none is clearly the one, the top 3 are offered. L1/R1 switch results.
// A video that can't be embedded plays in YouTube's TV app (MainWindow.YoutubeTv.cs).
public partial class MainWindow
{
    private const string ResultsScript = @"(() => {
        const out = [];
        document.querySelectorAll('ytd-video-renderer').forEach(v => {
            const a = v.querySelector('a#video-title');
            if (!a || out.length >= 8) return;
            const m = (a.href || '').match(/[?&]v=([\w-]{11})/);
            if (m) out.push({ id: m[1], title: (a.title || a.textContent || '').trim() });
        });
        return JSON.stringify(out);
    })()";

    // The page always thinks it's on screen: sent behind the app (its window hidden, or the desktop mode in front), YouTube
    // saw the page hidden and paused the video — the Esc that sent it there looked like it paused it.
    private const string AlwaysVisibleScript = @"(() => {
        try {
            Object.defineProperty(document, 'hidden', { configurable: true, get: () => false });
            Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
            Object.defineProperty(document, 'webkitHidden', { configurable: true, get: () => false });
            document.hasFocus = () => true;
        } catch (x) {}
        for (const t of ['visibilitychange', 'webkitvisibilitychange', 'blur', 'pagehide', 'freeze'])
            window.addEventListener(t, e => e.stopImmediatePropagation(), true);
        document.addEventListener('visibilitychange', e => e.stopImmediatePropagation(), true);
    })();";

    // Esc / Backspace dentro da página fecham o vídeo (o WebView2 fica com o foco do teclado)
    private const string KeyScript = @"window.addEventListener('keydown', e => {
        if (e.key === 'Escape' || e.key === 'Backspace') { window.chrome.webview.postMessage('back'); e.preventDefault(); e.stopImmediatePropagation(); }
    }, true);
    (() => { let last = 0; document.addEventListener('mousemove', e => {
        if (e.clientY < 60 && Date.now() - last > 500) { last = Date.now(); try { window.chrome.webview.postMessage('bar'); } catch (x) {} }
    }, true); })();";

    // Página que hospeda o player do YouTube. O erro 153 acontece quando o player embutido é aberto direto, sem uma página
    // "de verdade" (sem origem/referência): servimos esta página por um endereço https virtual e usamos a API do player.
    private const string VideoHostName = "htpc-player.local";
    private const string PlayerPage = @"<!doctype html><html><head><meta charset='utf-8'>
<meta name='referrer' content='strict-origin-when-cross-origin'>
<style>html,body,#p{margin:0;width:100%;height:100%;background:#000;overflow:hidden}body{animation:in .6s ease}@keyframes in{from{opacity:0}to{opacity:1}}</style></head><body><div id='p'></div>
<script src='https://www.youtube.com/iframe_api'></script>
<script>
var pl, id = new URLSearchParams(location.search).get('v');
function onYouTubeIframeAPIReady() {
  pl = new YT.Player('p', { width: '100%', height: '100%', videoId: id,
    playerVars: { autoplay: 1, rel: 0, modestbranding: 1, fs: 0, playsinline: 1, origin: location.origin },
    events: { onReady: function (e) { e.target.playVideo(); },
              onError: function (e) { window.chrome.webview.postMessage('error:' + e.data); } } });
}
window.htpc = {
  toggle: function () { if (pl) pl.getPlayerState() == 1 ? pl.pauseVideo() : pl.playVideo(); },
  seek: function (d) { if (pl) pl.seekTo(Math.max(0, pl.getCurrentTime() + d), true); },
  vol: function (d) { if (pl) { pl.unMute(); pl.setVolume(Math.max(0, Math.min(100, pl.getVolume() + d))); } },
  mute: function () { if (pl) pl.isMuted() ? pl.unMute() : pl.mute(); }
};
</script></body></html>";

    private sealed record VideoResult(string Id, string Title, string Channel = "", double Seconds = 0);

    private WebView2CompositionControl? videoView;   // (drawn by WPF itself: the bar can be over it, and it fades)
    private bool videoReady;
    private bool videoOpen;
    private bool videoWatchPage;
    private bool resumeAfterVideo;
    private int videoSession;
    private List<VideoResult> videoResults = new();
    private int videoIndex;
    private string videoCurrentUrl = "";
    private CoreWebView2Environment? videoEnv;
    private string videoSongKey = "";          // the song whose video is open ("artist|title"), for remembering the choice
    private bool videoChoosing;                // the top 3 are on screen
    private bool videoSwitched;                // the user changed to another result (remembered after 30 s)
    private DateTime ytShownAt;

    private void InitVideo()
    {
        PluginService.InAppHandler = OpenInApp;
        ApplyPluginOptions();

        VideoCloseButton.MouseLeftButtonUp += (_, _) => CloseVideo();
        VideoPrevButton.MouseLeftButtonUp += (_, _) => StepVideo(-1);
        VideoNextButton.MouseLeftButtonUp += (_, _) => StepVideo(1);
        VideoPageButton.MouseLeftButtonUp += (_, _) => ToggleVideoPage();
        VideoLayer.IsVisibleChanged += (_, _) => UpdateNavButton();
    }

    private void ApplyPluginOptions()
    {
        PluginService.UseShortTitles = config.PluginShortTitles;
        PluginService.VideoQueryOverride = config.VideoSearchQuery;
    }

    /// <summary>A ação de vídeo que o botão do Tocando agora usa (a primeira ativa que vale para a faixa), ou null.</summary>
    private (PluginInfo Plugin, PluginAction Action, PluginContext Context)? QuickVideoAction()
    {
        if (state.Track is not TrackInfo t) return null;
        PluginContext context = new()
        {
            Place = "nowplaying", Title = t.Title, Artist = t.Artist, AlbumArtist = t.AlbumArtist,
            Album = t.Album, Year = t.Year, Genre = t.Genre, Path = t.Url, Seconds = state.DurationMs / 1000,
        };
        foreach ((PluginInfo plugin, PluginAction action) in PluginService.ActionsFor(context))
            if (action.Type.Equals("video", StringComparison.OrdinalIgnoreCase)) return (plugin, action, context);
        return null;
    }

    // the music video is built in (YoutubeSearch / VideoMatch): only the in-app browser is needed
    private bool AnyVideoAction() => YoutubeReady() || PluginService.All.Any(p => p.Enabled
        && p.Manifest.Actions.Any(a => a.Type.Equals("video", StringComparison.OrdinalIgnoreCase) && AddonManager.IsActionEnabled(p.Manifest.Id, a.Id)));

    private void RunQuickVideo()
    {
        if (QuickVideoAction() is { } quick)
        {
            RunPlugin(quick.Plugin, quick.Action, quick.Context);
            return;
        }
        if (state.Track is TrackInfo t && YoutubeReady())
        {
            _ = StartYoutubeAsync(new PluginContext
            {
                Place = "nowplaying", Title = t.Title, Artist = t.Artist, AlbumArtist = t.AlbumArtist,
                Album = t.Album, Year = t.Year, Genre = t.Genre, Path = t.Url, Seconds = state.DurationMs / 1000,
            });
            return;
        }
        ShowToast(loc["video.no_action"]);
    }

    /// <summary>Chamado pelos plugins. Falso = não dá para abrir aqui (o plugin abre no navegador).</summary>
    private bool OpenInApp(PluginInfo plugin, PluginAction action, PluginContext context)
    {
        // (the mini player shows a music video too: it's lent the browser)
        if (splashActive || !MiniVisible && (!IsVisible || WindowState == WindowState.Minimized)) return false;
        if (!WebView2Available()) return false;

        if (action.Type.Equals("webview", StringComparison.OrdinalIgnoreCase))
        {
            string url = PluginService.Expand(action.Url, context, encode: true);
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https")) return false;
            _ = StartWebAsync(uri.AbsoluteUri, PluginService.TitleOf(action, loc.Language));
            return true;
        }

        if (!action.Source.Equals("youtube", StringComparison.OrdinalIgnoreCase)) return false;
        _ = StartYoutubeAsync(context);
        return true;
    }

    /// <summary>The YouTube music videos can be watched: their plugin is on (it comes with Lyra) and WebView2 is there.</summary>
    private static bool YoutubeReady() => !AppMode.Movies && PluginService.FeatureOn("youtube") && WebView2Available();

    private static bool WebView2Available()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch { return false; }
    }

    // ================================================================ abrir e fechar

    private async Task<bool> PrepareVideoAsync(bool tv = false)
    {
        videoSession++;
        resumeAfterVideo = false;
        videoChoosing = false;
        videoSwitched = false;
        videoSongKey = "";
        StopMusicForVideo();   // the video replaces the music as what is playing
        if (moviePlayer.IsOpen) moviePlayer.Close();   // (one video at a time)

        videoOpen = true;
        VideoBar.BeginAnimation(OpacityProperty, null);
        VideoBar.Opacity = 1;
        VideoBar.Visibility = Visibility.Visible;
        VideoCloseText.Text = "‹  " + loc["mouse.back"];
        VideoPageText.Text = loc["video.page"];
        VideoPrevButton.Visibility = VideoNextButton.Visibility = VideoPageButton.Visibility = Visibility.Collapsed;
        VideoTitle.Text = loc["video.searching"];
        VideoLayer.Opacity = 0;
        VideoLayer.Visibility = Visibility.Visible;
        VideoLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        RefreshVideoHints();
        UpdateNavButton();
        ShowTvBar();   // (it fades away by itself once the video plays)

        if (tv ? await EnsureTvViewAsync() : await EnsureVideoViewAsync())
        {
            ShowVideoSurface(tv);
            if (MiniVisible) MiniTakesMusicVideo();
            return true;
        }

        CloseVideo();
        return false;
    }

    /// <summary>The embedded player's view or YouTube's TV app view on screen (the other one hidden).</summary>
    private void ShowVideoSurface(bool tv)
    {
        tvActive = tv;
        if (videoView != null) videoView.Visibility = tv ? Visibility.Collapsed : Visibility.Visible;
        if (tvView != null) tvView.Visibility = tv ? Visibility.Visible : Visibility.Collapsed;
        if (!tv) StopTv();
    }

    private async Task<CoreWebView2Environment> VideoEnvironmentAsync()
    {
        if (videoEnv != null) return videoEnv;
        string data = Path.Combine(AppConfig.DataDir, "WebView2");
        Directory.CreateDirectory(data);
        videoEnv = await CoreWebView2Environment.CreateAsync(null, data);
        return videoEnv;
    }

    private async Task<bool> EnsureVideoViewAsync()
    {
        if (videoView != null && videoReady) return true;
        try
        {
            if (videoView == null)
            {
                videoView = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Black };
                VideoHost.Children.Add(videoView);
            }
            // (with the big window hidden behind the mini player, the browser starts where it's seen: in the mini player)
            if (MiniVisible) MiniTakesMusicVideo();
            CoreWebView2Environment env = await VideoEnvironmentAsync();
            await videoView.EnsureCoreWebView2Async(env);

            string web = Path.Combine(AppConfig.DataDir, "WebView2", "web");
            Directory.CreateDirectory(web);
            File.WriteAllText(Path.Combine(web, "player.html"), PlayerPage);
            File.WriteAllText(Path.Combine(web, "choose.html"), ChooserPage);

            CoreWebView2 core = videoView.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(VideoHostName, web, CoreWebView2HostResourceAccessKind.Allow);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;   // sem janelas novas
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https") core.Navigate(uri.AbsoluteUri);
            };
            core.WebMessageReceived += (_, e) =>
            {
                string? message = e.TryGetWebMessageAsString();
                if (message == "back") Dispatcher.InvokeAsync(SendVideoBehind);
                else if (message == "state:play") ytPlaying = true;
                else if (message == "state:pause") { if (ytPlaying) ytPausedAt = DateTime.UtcNow; ytPlaying = false; }
                else if (message == "bar") Dispatcher.InvokeAsync(ShowTvBar);
                else if (message != null && message.StartsWith("error:", StringComparison.Ordinal)) Dispatcher.InvokeAsync(OnEmbedError);
                else if (message != null && message.StartsWith("pick:", StringComparison.Ordinal)) Dispatcher.InvokeAsync(() => OnVideoChosen(message[5..], remember: true));
                else if (message != null && message.StartsWith("auto:", StringComparison.Ordinal)) Dispatcher.InvokeAsync(() => OnVideoChosen(message[5..], remember: false));
            };
            await core.AddScriptToExecuteOnDocumentCreatedAsync(KeyScript);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PlayStateScript);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(AlwaysVisibleScript);
            videoReady = true;
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("WebView2", ex);
            CrashLog.Mark("YouTube: the browser didn't start: " + ex.Message);
            if (videoView != null)
            {
                VideoHost.Children.Remove(videoView);
                videoView = null;
            }
            videoReady = false;
            return false;
        }
    }

    private async Task StartWebAsync(string url, string title)
    {
        if (!await PrepareVideoAsync()) { FallbackToBrowser(url); return; }
        VideoTitle.Text = title;
        videoCurrentUrl = url;
        videoView!.CoreWebView2.Navigate(url);
        videoView.Focus();
    }

    private async Task StartYoutubeAsync(PluginContext song)
    {
        string query = PluginService.SearchText(song);
        embedSkipped = false;
        string searchUrl = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query);
        if (!await PrepareVideoAsync()) { FallbackToBrowser(searchUrl); return; }

        int session = videoSession;
        videoResults = new List<VideoResult>();
        videoIndex = 0;
        videoWatchPage = config.YoutubeUseTvApp && WebView2Available() && !MiniVisible;   // YouTube's TV app plays it (Settings › Add-ons › Video), or the embedded player (always in the mini player)
        videoSongKey = VideoMatch.KeyOf(song);

        // the video chosen for this song before: plays at once (the other results come behind it)
        VideoPicks.Pick? pick = config.YoutubeRememberPicks ? VideoPicks.Get(videoSongKey) : null;
        if (pick != null)
        {
            videoResults = new List<VideoResult> { new(pick.Id, pick.Title) };
            PlayVideoResult(0);
        }

        List<YtCandidate> found = await YoutubeSearch.SearchAsync(query, loc.Language);
        if (session != videoSession || !videoOpen) return;
        if (found.Count == 0 && pick == null) found = await ReadResultsPageAsync(searchUrl, session);   // (the page itself, in the browser)
        if (session != videoSession || !videoOpen) return;
        if (found.Count == 0)
        {
            if (pick != null) return;
            // não achou (página de consentimento, internet...): deixa a própria página de busca na tela
            VideoTitle.Text = loc["video.none"];
            VideoPageButton.Visibility = Visibility.Collapsed;
            return;
        }

        List<ScoredVideo> ranked = config.YoutubeSmartMatch
            ? VideoMatch.Rank(song, found)
            : found.Select(v => new ScoredVideo(v, 0)).ToList();
        CrashLog.Mark("music video: " + string.Join(" | ", ranked.Take(4).Select(r => r.Score + " " + r.Video.Title + " (" + r.Video.Channel + ")")));
        List<VideoResult> results = ranked.Select(r => new VideoResult(r.Video.Id, r.Video.Title, r.Video.Channel, r.Video.Seconds)).ToList();

        if (pick != null)
        {
            // keeps playing the chosen one: it stays first, the rest after it
            results.RemoveAll(r => r.Id == pick.Id);
            results.Insert(0, videoResults[0]);
            videoResults = results;
            videoIndex = 0;
            UpdateVideoBar();
            return;
        }

        videoResults = results;
        if (!config.YoutubeSmartMatch || VideoMatch.IsSure(ranked)) PlayVideoResult(0);
        else ShowVideoChooser(ranked.Take(3).ToList());
    }

    /// <summary>The old way: the results page loaded in the browser and read from it (when the quick search fails).</summary>
    private async Task<List<YtCandidate>> ReadResultsPageAsync(string searchUrl, int session)
    {
        List<YtCandidate> found = new();
        if (videoView?.CoreWebView2 == null) return found;
        videoView.CoreWebView2.Navigate(searchUrl + "&sp=EgIQAQ%253D%253D");   // só vídeos

        // a página de resultados monta a lista depois de carregar: espera até uns 10 segundos
        for (int i = 0; i < 34 && session == videoSession && videoOpen; i++)
        {
            await Task.Delay(300);
            if (session != videoSession || !videoOpen || videoView?.CoreWebView2 == null) return found;
            try
            {
                string raw = await videoView.CoreWebView2.ExecuteScriptAsync(ResultsScript);
                string? json = JsonSerializer.Deserialize<string>(raw);
                List<VideoResult>? page = string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<List<VideoResult>>(json, ThemeJson);
                if (page is { Count: > 0 })
                    return page.Select((r, n) => new YtCandidate(r.Id, r.Title, Rank: n)).ToList();
            }
            catch
            {
                // a página ainda está carregando
            }
        }
        return found;
    }

    // ================================================================ the top 3, when none is clearly the one

    // a page of the app (served like the player's): three cards; arrows / click choose, Enter plays; after 12 s the first one plays
    private const string ChooserPage = @"<!doctype html><html><head><meta charset='utf-8'><style>
html,body{margin:0;height:100%;background:#050507;color:#fff;font-family:'Segoe UI Variable Display','Segoe UI',sans-serif;overflow:hidden}
body{animation:in .45s ease}@keyframes in{from{opacity:0;transform:scale(.98)}to{opacity:1;transform:none}}
#w{height:100%;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:34px}
h1{font-weight:600;font-size:30px;margin:0;opacity:.92}
#c{display:flex;gap:28px}
.k{width:380px;border-radius:14px;overflow:hidden;background:#ffffff10;cursor:pointer;transition:transform .18s,background .18s,box-shadow .18s;outline:3px solid transparent}
.k.on{transform:scale(1.05);background:#ffffff1c;outline-color:var(--a);box-shadow:0 10px 40px #0008}
.k img{width:100%;aspect-ratio:16/9;object-fit:cover;display:block;background:#111}
.t{padding:12px 16px 4px;font-size:17px;font-weight:600;line-height:1.3;height:44px;overflow:hidden;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical}
.s{padding:2px 16px 14px;font-size:14px;opacity:.6;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#n{font-size:15px;opacity:.55}
</style></head><body><div id='w'><h1 id='h'></h1><div id='c'></div><div id='n'></div></div><script>
var d = JSON.parse(decodeURIComponent(escape(atob(location.hash.slice(1).replace(/-/g,'+').replace(/_/g,'/')))));
document.documentElement.style.setProperty('--a', d.accent);
document.getElementById('h').textContent = d.heading;
var sel = 0, left = 12, done = false, cards = [];
d.items.forEach(function (it, i) {
  var k = document.createElement('div'); k.className = 'k';
  k.innerHTML = ""<img><div class='t'></div><div class='s'></div>"";
  k.querySelector('img').src = 'https://i.ytimg.com/vi/' + it.id + '/mqdefault.jpg';
  k.querySelector('.t').textContent = it.title;
  k.querySelector('.s').textContent = it.sub;
  k.onmouseenter = function () { set(i); };
  k.onclick = function () { set(i); go('pick'); };
  document.getElementById('c').appendChild(k); cards.push(k);
});
function set(i) { sel = (i + cards.length) % cards.length; cards.forEach(function (k, j) { k.classList.toggle('on', j == sel); }); stop(); }
function stop() { if (left >= 0) { left = -1; document.getElementById('n').textContent = d.hint; } }
function go(kind) { if (done) return; done = true; window.chrome.webview.postMessage(kind + ':' + d.items[sel].id); }
function tick() { if (left < 0 || done) return; if (left == 0) return go('auto'); document.getElementById('n').textContent = d.auto.replace('{0}', left); left--; setTimeout(tick, 1000); }
window.htpc = { move: function (x) { set(sel + x); }, pick: function () { go('pick'); } };
document.addEventListener('keydown', function (e) {
  if (e.key == 'ArrowLeft') { set(sel - 1); e.preventDefault(); }
  else if (e.key == 'ArrowRight') { set(sel + 1); e.preventDefault(); }
  else if (e.key == 'Enter' || e.key == ' ') { go('pick'); e.preventDefault(); }
});
cards[0].classList.add('on'); tick();
</script></body></html>";

    private void ShowVideoChooser(List<ScoredVideo> top)
    {
        if (videoView?.CoreWebView2 == null || top.Count == 0) return;
        videoChoosing = true;
        var data = new
        {
            heading = loc["video.choose"],
            auto = loc["video.choose_auto"],
            hint = loc["video.choose_hint"],
            accent = $"#{screenTheme.Accent.R:X2}{screenTheme.Accent.G:X2}{screenTheme.Accent.B:X2}",
            items = top.Select(t => new
            {
                id = t.Video.Id,
                title = t.Video.Title,
                sub = string.Join("  ·  ", new[] { t.Video.Channel, t.Video.Seconds > 0 ? TimeSpan.FromSeconds(t.Video.Seconds).ToString(t.Video.Seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : "" }.Where(x => x.Length > 0)),
            }),
        };
        string b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data))).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        videoCurrentUrl = "https://" + VideoHostName + "/choose.html#" + b64;
        videoView.CoreWebView2.Navigate(videoCurrentUrl);
        videoView.Focus();
        VideoTitle.Text = loc["video.choose_title"];
        VideoPrevButton.Visibility = VideoNextButton.Visibility = VideoPageButton.Visibility = Visibility.Collapsed;
        RefreshVideoHints();
    }

    /// <summary>One of the top 3 chosen (remembered for the song), or the first one played after the wait (not remembered).</summary>
    private void OnVideoChosen(string id, bool remember)
    {
        if (!videoOpen || !videoChoosing) return;
        videoChoosing = false;
        int index = Math.Max(0, videoResults.FindIndex(r => r.Id == id));
        if (remember && config.YoutubeRememberPicks && videoResults.Count > 0)
            VideoPicks.Set(videoSongKey, new VideoPicks.Pick(videoResults[index].Id, videoResults[index].Title));
        PlayVideoResult(index);
    }

    /// <summary>Closing a result the user switched to and watched for a while: it's the one for this song next time.</summary>
    private void RememberSwitchedVideo()
    {
        if (!videoSwitched || !config.YoutubeRememberPicks || videoChoosing || videoResults.Count == 0) return;
        if (DateTime.UtcNow - ytShownAt < TimeSpan.FromSeconds(30)) return;
        VideoResult r = videoResults[videoIndex];
        VideoPicks.Set(videoSongKey, new VideoPicks.Pick(r.Id, r.Title));
    }

    private static readonly JsonSerializerOptions ThemeJson = new() { PropertyNameCaseInsensitive = true };

    private void PlayVideoResult(int index)
    {
        if (videoResults.Count == 0) return;
        videoIndex = ((index % videoResults.Count) + videoResults.Count) % videoResults.Count;
        videoChoosing = false;
        ytShownAt = DateTime.UtcNow;
        VideoResult result = videoResults[videoIndex];

        if (videoWatchPage)
        {
            // YouTube's TV app: plays every video (also the ones that refuse the embedded player)
            _ = OpenTvVideoAsync(result.Id);
        }
        else if (videoView?.CoreWebView2 != null)
        {
            ShowVideoSurface(false);
            CrashLog.Mark("YouTube: embedded player " + result.Id);
            videoCurrentUrl = "https://" + VideoHostName + "/player.html?v=" + result.Id;
            videoView.CoreWebView2.Navigate(videoCurrentUrl);
            videoView.Focus();
        }
        UpdateVideoBar();
    }

    private void UpdateVideoBar()
    {
        if (MiniVisible && videoOpen) Dispatcher.BeginInvoke(new Action(MiniTakesMusicVideo));   // (the browser on screen may have changed)
        if (videoResults.Count == 0) return;
        VideoResult result = videoResults[videoIndex];
        string channel = result.Channel.Length > 0 && !result.Title.Contains(result.Channel, StringComparison.OrdinalIgnoreCase) ? "  ·  " + result.Channel : "";
        VideoTitle.Text = videoResults.Count > 1 ? $"{result.Title}{channel}  ({videoIndex + 1}/{videoResults.Count})" : result.Title + channel;
        bool several = videoResults.Count > 1;
        VideoPrevButton.Visibility = VideoNextButton.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
        VideoPageButton.Visibility = Visibility.Visible;
        VideoPageText.Text = loc[videoWatchPage ? "video.embedded" : "video.page"];
        RefreshVideoHints();
    }

    /// <summary>O vídeo não aceita o player embutido (erros 101/150/153...): tenta a página completa do YouTube.</summary>
    private void OnEmbedError()
    {
        if (!videoOpen || videoWatchPage || videoResults.Count == 0) return;
        string id = videoIndex >= 0 && videoIndex < videoResults.Count ? videoResults[videoIndex].Id : "";
        CrashLog.Mark("YouTube: the embedded player refused " + id);
        if (!tvFailed.Contains(id))
        {
            // (the YouTube page plays what the embedded player won't)
            ShowToast(loc["video.embed_blocked"]);
            videoWatchPage = true;
            PlayVideoResult(videoIndex);
            return;
        }
        // neither plays it: the next video found, once (no going round in circles)
        if (videoIndex + 1 < videoResults.Count && !embedSkipped)
        {
            embedSkipped = true;
            CrashLog.Mark("YouTube: neither player plays it, the next one");
            PlayVideoResult(videoIndex + 1);
            return;
        }
        ShowToast(loc["video.embed_blocked"]);
    }

    private readonly HashSet<string> tvFailed = new();   // videos the TV app didn't play (the embedded player had them)
    private bool embedSkipped;

    private void StepVideo(int delta)
    {
        if (videoResults.Count <= 1 || videoChoosing) return;
        videoSwitched = true;
        PlayVideoResult(videoIndex + delta);
    }

    /// <summary>Alguns vídeos de gravadoras não aceitam o player embutido: a página completa do YouTube costuma tocar.</summary>
    private void ToggleVideoPage()
    {
        if (videoResults.Count == 0 || videoChoosing) return;
        videoWatchPage = !videoWatchPage;
        PlayVideoResult(videoIndex);
    }

    private void CloseVideo()
    {
        if (!videoOpen) return;
        RememberSwitchedVideo();
        ForgetVideoBehind();
        videoOpen = false;
        ReleaseBrowsersSoon();
        videoSession++;
        videoChoosing = false;
        StopTvBarTimer();
        if (YoutubeInMini)
        {
            // (it played in the mini player: the browser goes back, the mini player is itself again)
            PlaceVideoPicture();
            if (MiniVisible && miniWindow?.Panel.CurrentId == MiniPageId.Video) miniWindow.Panel.Navigate(MiniPageId.NowPlaying);
        }

        // the page fades to black (the browser's picture can't be faded from outside), then it goes and the black fades away
        int closing = videoSession;
        FadePage(videoView);
        FadePage(tvView);
        DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(260) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            if (videoOpen || closing != videoSession) return;   // (opened again meanwhile)
            try { videoView?.CoreWebView2?.Navigate("about:blank"); }   // para o som
            catch { /* já fechado */ }
            StopTv();
            if (videoView != null) videoView.Visibility = Visibility.Collapsed;
            if (tvView != null) tvView.Visibility = Visibility.Collapsed;
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(200));
            fade.Completed += (_, _) => { if (!videoOpen) VideoLayer.Visibility = Visibility.Collapsed; };
            VideoLayer.BeginAnimation(OpacityProperty, fade);
        };
        later.Start();
        Keyboard.Focus(this);

        if (resumeAfterVideo && !state.IsPlaying) TogglePlayPause();
        resumeAfterVideo = false;
        RefreshHints();
        UpdateNavButton();
        if (videoFromDesktop)
        {
            videoFromDesktop = false;
            ShowDesktop();
        }
    }

    /// <summary>The page in that view fades to black (and its sound down) in a quarter of a second.</summary>
    private static void FadePage(WebView2CompositionControl? view)
    {
        try
        {
            if (view?.CoreWebView2 == null || view.Visibility != Visibility.Visible) return;
            _ = view.CoreWebView2.ExecuteScriptAsync(@"(() => { const d = document.documentElement; d.style.transition = 'opacity .24s ease'; d.style.opacity = '0';
                const v = document.querySelector('video'); if (v) { const s = v.volume; let n = 0; const t = setInterval(() => { n++; v.volume = Math.max(0, s * (1 - n / 6)); if (n >= 6) clearInterval(t); }, 40); } })()");
        }
        catch
        {
            // (closed)
        }
    }

    private void FallbackToBrowser(string url)
    {
        ShowToast(loc["video.no_runtime"]);
        try { PluginService.OpenInBrowser(url); }
        catch (Exception ex) { CrashLog.Write("abrir no navegador", ex); }
    }

    // ================================================================ controle

    private async void VideoScript(string script)
    {
        try
        {
            if (videoView?.CoreWebView2 != null) await videoView.CoreWebView2.ExecuteScriptAsync(script);
        }
        catch (Exception ex)
        {
            CrashLog.Write("script do vídeo", ex);
        }
    }

    private void HandleVideoAction(InputAction action)
    {
        if (videoChoosing)
        {
            switch (action)
            {
                case InputAction.Back: CloseVideo(); break;
                case InputAction.Left: case InputAction.PrevTrack: VideoScript("htpc.move(-1)"); break;
                case InputAction.Right: case InputAction.NextTrack: VideoScript("htpc.move(1)"); break;
                case InputAction.Accept: case InputAction.PlayPause: VideoScript("htpc.pick()"); break;
            }
            return;
        }
        if (tvActive && HandleTvAction(action)) return;

        const string element = "const v = document.querySelector('video'); if (!v) return;";
        switch (action)
        {
            case InputAction.RemoveItem:   // (Delete, or Y on a controller: the video closes)
                CloseVideo();
                break;
            case InputAction.Back:
                SendVideoBehind();   // (it goes on behind the app; its options close it)
                break;
            case InputAction.Options:
                OpenVideoOptions();
                break;
            case InputAction.Accept:
            case InputAction.PlayPause:
                VideoScript($"(() => {{ if (window.htpc) return htpc.toggle(); {element} v.paused ? v.play() : v.pause(); }})()");
                break;
            case InputAction.Left:
            case InputAction.SeekBack:
                VideoScript($"(() => {{ if (window.htpc) return htpc.seek(-10); {element} v.currentTime = Math.max(0, v.currentTime - 10); }})()");
                break;
            case InputAction.Right:
            case InputAction.SeekForward:
                VideoScript($"(() => {{ if (window.htpc) return htpc.seek(10); {element} v.currentTime = v.currentTime + 10; }})()");
                break;
            case InputAction.Up:
            case InputAction.VolumeUp:
                VideoScript($"(() => {{ if (window.htpc) return htpc.vol(10); {element} v.muted = false; v.volume = Math.min(1, v.volume + 0.1); }})()");
                break;
            case InputAction.Down:
            case InputAction.VolumeDown:
                VideoScript($"(() => {{ if (window.htpc) return htpc.vol(-10); {element} v.volume = Math.max(0, v.volume - 0.1); }})()");
                break;
            case InputAction.ToggleMute:
                VideoScript($"(() => {{ if (window.htpc) return htpc.mute(); {element} v.muted = !v.muted; }})()");
                break;
            case InputAction.PrevTrack:
                StepVideo(-1);
                break;
            case InputAction.NextTrack:
                StepVideo(1);
                break;
        }
    }

    private void RefreshVideoHints()
    {
        VideoHints.Children.Clear();
        if (!config.ShowHints) return;

        void Add(InputAction action, string labelKey)
        {
            string? binding = lastInputIsPad ? input.PrimaryPad(action) : input.PrimaryKey(action);
            if (binding == null) return;
            FrameworkElement glyph = lastInputIsPad ? ButtonGlyph.ForPad(binding, config.ButtonStyle, GlyphSize(22)) : ButtonGlyph.ForKey(binding, GlyphSize(22));
            VideoHints.Children.Add(glyph);
            VideoHints.Children.Add(new TextBlock
            {
                Text = loc[labelKey], FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 14, 0),
            });
        }
        if (videoChoosing)
        {
            Add(InputAction.Accept, "hint.video_choose");
            Add(InputAction.Back, "hint.close");
            return;
        }
        if (tvActive && videoResults.Count == 0)
        {
            Add(InputAction.Menu, "hint.close");
            return;
        }
        Add(InputAction.Accept, "hint.play_pause");
        Add(InputAction.Left, "hint.video_seek");
        if (videoResults.Count > 1) Add(InputAction.NextTrack, "hint.video_other");
        if (videoResults.Count > 0)
        {
            Add(InputAction.Options, "hint.video_page");
            Add(InputAction.Back, "video.behind");
            Add(InputAction.RemoveItem, "hint.close");   // (Delete, or Y on a controller: the video closes)
        }
        else Add(InputAction.Back, "hint.close");
    }
}
