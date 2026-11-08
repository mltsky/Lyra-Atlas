using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace HtpcPlayer;

// Vídeo dentro do player (plugins do tipo "video" e "webview"): um navegador embutido (WebView2) por cima de tudo.
// O YouTube é procurado pela página de resultados e o primeiro vídeo toca no player embutido; L1/R1 trocam de resultado.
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

    // Esc / Backspace dentro da página fecham o vídeo (o WebView2 fica com o foco do teclado)
    private const string KeyScript = @"document.addEventListener('keydown', e => {
        if (e.key === 'Escape' || e.key === 'Backspace') { window.chrome.webview.postMessage('back'); e.preventDefault(); }
    }, true);";

    // Página que hospeda o player do YouTube. O erro 153 acontece quando o player embutido é aberto direto, sem uma página
    // "de verdade" (sem origem/referência): servimos esta página por um endereço https virtual e usamos a API do player.
    private const string VideoHostName = "htpc-player.local";
    private const string PlayerPage = @"<!doctype html><html><head><meta charset='utf-8'>
<meta name='referrer' content='strict-origin-when-cross-origin'>
<style>html,body,#p{margin:0;width:100%;height:100%;background:#000;overflow:hidden}</style></head><body><div id='p'></div>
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

    private sealed record VideoResult(string Id, string Title);

    private WebView2? videoView;
    private bool videoReady;
    private bool videoOpen;
    private bool videoWatchPage;
    private bool resumeAfterVideo;
    private int videoSession;
    private List<VideoResult> videoResults = new();
    private int videoIndex;
    private string videoCurrentUrl = "";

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
            Album = t.Album, Year = t.Year, Genre = t.Genre, Path = t.Url,
        };
        foreach ((PluginInfo plugin, PluginAction action) in PluginService.ActionsFor(context))
            if (action.Type.Equals("video", StringComparison.OrdinalIgnoreCase)) return (plugin, action, context);
        return null;
    }

    private bool AnyVideoAction() => PluginService.All.Any(p => p.Enabled
        && p.Manifest.Actions.Any(a => a.Type.Equals("video", StringComparison.OrdinalIgnoreCase) && AddonManager.IsActionEnabled(p.Manifest.Id, a.Id)));

    private void RunQuickVideo()
    {
        if (QuickVideoAction() is not { } quick)
        {
            ShowToast(loc["video.no_action"]);
            return;
        }
        RunPlugin(quick.Plugin, quick.Action, quick.Context);
    }

    /// <summary>Chamado pelos plugins. Falso = não dá para abrir aqui (o plugin abre no navegador).</summary>
    private bool OpenInApp(PluginInfo plugin, PluginAction action, PluginContext context)
    {
        if (MiniVisible || !IsVisible || WindowState == WindowState.Minimized || splashActive) return false;
        if (!WebView2Available()) return false;

        if (action.Type.Equals("webview", StringComparison.OrdinalIgnoreCase))
        {
            string url = PluginService.Expand(action.Url, context, encode: true);
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https")) return false;
            _ = StartWebAsync(uri.AbsoluteUri, PluginService.TitleOf(action, loc.Language));
            return true;
        }

        if (!action.Source.Equals("youtube", StringComparison.OrdinalIgnoreCase)) return false;
        _ = StartYoutubeAsync(PluginService.SearchText(context));
        return true;
    }

    private static bool WebView2Available()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch { return false; }
    }

    // ================================================================ abrir e fechar

    private async Task<bool> PrepareVideoAsync()
    {
        videoSession++;
        resumeAfterVideo = false;
        if (config.VideoPausesMusic && state.IsPlaying)
        {
            resumeAfterVideo = true;
            TogglePlayPause();
        }

        videoOpen = true;
        VideoCloseText.Text = "‹  " + loc["mouse.back"];
        VideoPageText.Text = loc["video.page"];
        VideoPrevButton.Visibility = VideoNextButton.Visibility = VideoPageButton.Visibility = Visibility.Collapsed;
        VideoTitle.Text = loc["video.searching"];
        VideoLayer.Opacity = 0;
        VideoLayer.Visibility = Visibility.Visible;
        VideoLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        RefreshVideoHints();
        UpdateNavButton();

        if (await EnsureVideoViewAsync()) return true;

        CloseVideo();
        return false;
    }

    private async Task<bool> EnsureVideoViewAsync()
    {
        if (videoView != null && videoReady) return true;
        try
        {
            if (videoView == null)
            {
                videoView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
                VideoHost.Children.Add(videoView);
            }
            string data = Path.Combine(AppConfig.DataDir, "WebView2");
            Directory.CreateDirectory(data);
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, data);
            await videoView.EnsureCoreWebView2Async(env);

            string web = Path.Combine(data, "web");
            Directory.CreateDirectory(web);
            File.WriteAllText(Path.Combine(web, "player.html"), PlayerPage);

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
                if (message == "back") Dispatcher.InvokeAsync(CloseVideo);
                else if (message != null && message.StartsWith("error:", StringComparison.Ordinal)) Dispatcher.InvokeAsync(OnEmbedError);
            };
            await core.AddScriptToExecuteOnDocumentCreatedAsync(KeyScript);
            videoReady = true;
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("WebView2", ex);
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

    private async Task StartYoutubeAsync(string query)
    {
        string searchUrl = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query);
        if (!await PrepareVideoAsync()) { FallbackToBrowser(searchUrl); return; }

        int session = videoSession;
        videoResults = new List<VideoResult>();
        videoIndex = 0;
        videoWatchPage = false;
        videoView!.CoreWebView2.Navigate(searchUrl + "&sp=EgIQAQ%253D%253D");   // só vídeos

        // a página de resultados monta a lista depois de carregar: espera até uns 10 segundos
        for (int i = 0; i < 34 && session == videoSession && videoOpen; i++)
        {
            await Task.Delay(300);
            if (session != videoSession || !videoOpen || videoView?.CoreWebView2 == null) return;
            try
            {
                string raw = await videoView.CoreWebView2.ExecuteScriptAsync(ResultsScript);
                string? json = JsonSerializer.Deserialize<string>(raw);
                List<VideoResult>? found = string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<List<VideoResult>>(json, ThemeJson);
                if (found is { Count: > 0 })
                {
                    videoResults = found;
                    break;
                }
            }
            catch
            {
                // a página ainda está carregando
            }
        }

        if (session != videoSession || !videoOpen) return;
        if (videoResults.Count == 0)
        {
            // não achou (página de consentimento, internet...): deixa a própria página de busca na tela
            VideoTitle.Text = loc["video.none"];
            VideoPageButton.Visibility = Visibility.Collapsed;
            return;
        }
        PlayVideoResult(0);
    }

    private static readonly JsonSerializerOptions ThemeJson = new() { PropertyNameCaseInsensitive = true };

    private void PlayVideoResult(int index)
    {
        if (videoResults.Count == 0 || videoView?.CoreWebView2 == null) return;
        videoIndex = ((index % videoResults.Count) + videoResults.Count) % videoResults.Count;
        VideoResult result = videoResults[videoIndex];

        videoCurrentUrl = videoWatchPage
            ? "https://www.youtube.com/watch?v=" + result.Id
            : "https://" + VideoHostName + "/player.html?v=" + result.Id;
        videoView.CoreWebView2.Navigate(videoCurrentUrl);
        videoView.Focus();

        VideoTitle.Text = $"{result.Title}  ({videoIndex + 1}/{videoResults.Count})";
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
        ShowToast(loc["video.embed_blocked"]);
        videoWatchPage = true;
        PlayVideoResult(videoIndex);
    }

    private void StepVideo(int delta)
    {
        if (videoResults.Count > 1) PlayVideoResult(videoIndex + delta);
    }

    /// <summary>Alguns vídeos de gravadoras não aceitam o player embutido: a página completa do YouTube costuma tocar.</summary>
    private void ToggleVideoPage()
    {
        if (videoResults.Count == 0) return;
        videoWatchPage = !videoWatchPage;
        PlayVideoResult(videoIndex);
    }

    private void CloseVideo()
    {
        if (!videoOpen) return;
        videoOpen = false;
        videoSession++;

        try { videoView?.CoreWebView2?.Navigate("about:blank"); }   // para o som
        catch { /* já fechado */ }

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { if (!videoOpen) VideoLayer.Visibility = Visibility.Collapsed; };
        VideoLayer.BeginAnimation(OpacityProperty, fade);
        Keyboard.Focus(this);

        if (resumeAfterVideo && !state.IsPlaying) TogglePlayPause();
        resumeAfterVideo = false;
        RefreshHints();
        UpdateNavButton();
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
        const string element = "const v = document.querySelector('video'); if (!v) return;";
        switch (action)
        {
            case InputAction.Back:
                CloseVideo();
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
            case InputAction.Options:
                ToggleVideoPage();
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
        Add(InputAction.Accept, "hint.play_pause");
        Add(InputAction.Left, "hint.video_seek");
        if (videoResults.Count > 1) Add(InputAction.NextTrack, "hint.video_other");
        if (videoResults.Count > 0) Add(InputAction.Options, "hint.video_page");
        Add(InputAction.Back, "hint.close");
    }
}
