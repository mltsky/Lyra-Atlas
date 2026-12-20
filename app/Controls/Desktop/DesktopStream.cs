using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HtpcPlayer.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>What a streaming service's web player says it is playing (read from the page once a second).</summary>
public sealed record StreamNow(string Service, string Title, string Artist, string Album, string Cover, double PositionMs, double DurationMs,
    bool Playing, double Volume, bool Muted, string Link);

/// <summary>
/// A streaming plugin's web player (YouTube Music, Spotify...) as a tab of the desktop window: the real site, signed in as you,
/// in the app's browser (WebView2, which plays the protected audio itself). A small script of the plugin, run in the page, reads what plays (the
/// page's media session, its audio element and its time labels) and presses its buttons for the app's own controls, so the rest
/// of the app — the bar, Now playing, Discord, Last.fm, the control API — follows what plays here.
/// </summary>
public sealed class DesktopStream : Grid
{
    public string Service { get; }
    private readonly IDesktopHost host;
    private readonly WebView2CompositionControl view = new() { DefaultBackgroundColor = System.Drawing.Color.Black };
    private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMilliseconds(1000) };
    private static Task<CoreWebView2Environment>? environment;
    private bool started, ready, reading;

    /// <summary>What plays now (once a second while the page is open).</summary>
    public event Action<StreamNow>? Reported;

    private readonly string home;
    private readonly string script;

    public DesktopStream(IDesktopHost host, DesktopLook look, PluginInfo plugin)
    {
        this.host = host;
        Service = plugin.Manifest.Id;
        home = plugin.Manifest.Stream!.Home;
        script = ReadScript(plugin);
        Background = look.BackgroundBrush;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // a thin bar: back, forward, the service's home
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 4) };
        DeskButton back = new("back", 15, look.SecondaryBrush, tooltip: host.Loc["stream.back"]);
        back.Click += () => { if (ready && view.CoreWebView2.CanGoBack) view.CoreWebView2.GoBack(); };
        DeskButton forward = new("right", 15, look.SecondaryBrush, tooltip: host.Loc["stream.forward"]);
        forward.Click += () => { if (ready && view.CoreWebView2.CanGoForward) view.CoreWebView2.GoForward(); };
        DeskButton homeButton = new("up", 15, look.SecondaryBrush, tooltip: host.Loc["stream.home"]);
        homeButton.Click += () => { if (ready) view.CoreWebView2.Navigate(home); };
        bar.Children.Add(back);
        bar.Children.Add(forward);
        bar.Children.Add(homeButton);
        SetRow(bar, 0);
        Children.Add(bar);
        SetRow(view, 1);
        Children.Add(view);
        poll.Tick += async (_, _) => await ReadAsync();
    }

    /// <summary>The plugin's script, run only on the plugin's own site (a script file outside its folder is not read).</summary>
    private static string ReadScript(PluginInfo plugin)
    {
        try
        {
            string folder = System.IO.Path.GetFullPath(plugin.Folder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            string file = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, plugin.Manifest.Stream!.Script));
            if (!file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(file)) return "";
            string[] labels = new Uri(plugin.Manifest.Stream.Home).Host.Split('.');
            string site = string.Join(".", labels.Skip(Math.Max(0, labels.Length - 2)));
            return "(() => { const h = location.hostname; if (h !== " + JsonSerializer.Serialize(site) + " && !h.endsWith(" + JsonSerializer.Serialize("." + site)
                + ")) return;\n" + System.IO.File.ReadAllText(file) + "\n})();";
        }
        catch (Exception ex)
        {
            CrashLog.Mark("stream script " + plugin.Manifest.Id + ": " + ex.Message);
            return "";
        }
    }

    /// <summary>The first time it is shown: the browser starts and opens the service.</summary>
    public async void Start()
    {
        if (started) return;
        started = true;
        try
        {
            environment ??= CoreWebView2Environment.CreateAsync(null, System.IO.Path.Combine(AppConfig.DataDir, "WebView2-stream"));
            await view.EnsureCoreWebView2Async(await environment);
            CoreWebView2 core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = true;   // (the sign-in is kept: the profile is in the app's data folder)
            core.Settings.IsGeneralAutofillEnabled = true;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            // (a link that wants a window of its own opens in this one; a sign-in pop-up too)
            // (a link of the service itself opens here; a sign-in window — "Continue with Google", Facebook, Apple — is left to open as
            //  the pop-up it is, as it hands the result back to the page that opened it)
            string[] labels = new Uri(home).Host.Split('.');
            string site = string.Join(".", labels.Skip(Math.Max(0, labels.Length - 2)));
            core.NewWindowRequested += (_, e) =>
            {
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https"
                    && (uri.Host == site || uri.Host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase)))
                {
                    e.Handled = true;
                    core.Navigate(uri.AbsoluteUri);
                }
            };
            core.NavigationCompleted += (_, e) =>
                CrashLog.Mark("stream " + Service + ": " + (e.IsSuccess ? "page " : "page failed (" + e.WebErrorStatus + ") ") + (Uri.TryCreate(core.Source, UriKind.Absolute, out Uri? now) ? now.Host : ""));
            if (script.Length > 0) await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            ready = true;
            core.Navigate(home);
            poll.Start();
            CrashLog.Mark("stream: " + Service + " opened");
        }
        catch (Exception ex)
        {
            started = false;
            CrashLog.Write("stream " + Service, ex);
            host.ShowToast(host.Loc["stream.failed"]);
        }
    }

    /// <summary>The sign-in of this service is forgotten: its cookies are deleted and the page reloads at its home.</summary>
    public async Task SignOutAsync()
    {
        Start();
        for (int i = 0; i < 100 && !ready; i++) await Task.Delay(100);
        if (!ready) return;
        try
        {
            string[] labels = new Uri(home).Host.Split('.');
            string site = string.Join(".", labels.Skip(Math.Max(0, labels.Length - 2)));
            CoreWebView2CookieManager cookies = view.CoreWebView2.CookieManager;
            foreach (CoreWebView2Cookie cookie in await cookies.GetCookiesAsync(null))
                if (cookie.Domain.TrimStart('.').EndsWith(site, StringComparison.OrdinalIgnoreCase)) cookies.DeleteCookie(cookie);
            view.CoreWebView2.Navigate(home);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("stream sign out: " + ex.Message);
        }
    }

    /// <summary>The tab is closed for good (its plugin was removed or switched off): the page stops and the app is told nothing plays.</summary>
    public void Stop()
    {
        poll.Stop();
        ready = false;
        try { view.Dispose(); } catch { }
        Reported?.Invoke(new StreamNow(Service, "", "", "", "", 0, 0, false, -1, false, ""));
    }

    private async Task ReadAsync()
    {
        if (!ready || reading) return;
        reading = true;
        try
        {
            string raw = await view.CoreWebView2.ExecuteScriptAsync("window.__lyra ? window.__lyra.poll() : ''");
            string? json = JsonSerializer.Deserialize<string>(raw);
            if (string.IsNullOrEmpty(json)) return;
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement m = doc.RootElement;
            Reported?.Invoke(new StreamNow(Service, m.Str("title") ?? "", m.Str("artist") ?? "", m.Str("album") ?? "", m.Str("cover") ?? "",
                m.Num("pos") * 1000, m.Num("dur") * 1000, m.Bool("playing"), m.Num("vol", -1), m.Bool("muted"), m.Str("href") ?? ""));
        }
        catch
        {
            // (the page is changing: the next read gets it)
        }
        finally
        {
            reading = false;
        }
    }

    /// <summary>A control of the app done in the page: toggle, play, pause, next, prev, seek (seconds), volume (0..1).</summary>
    public async void Do(string command, double value = 0)
    {
        if (!ready) return;
        try
        {
            await view.CoreWebView2.ExecuteScriptAsync("window.__lyra && window.__lyra.cmd(" + JsonSerializer.Serialize(command) + ", "
                + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
        }
        catch (Exception ex)
        {
            CrashLog.Mark("stream command " + command + ": " + ex.Message);
        }
    }

    public void Mute(bool on)
    {
        if (ready) view.CoreWebView2.IsMuted = on;
    }
}
