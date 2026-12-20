using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode: a normal window for the mouse (moved, resized, maximized), in the manner of foobar2000's Eole theme.
/// The top bar (the categories, the search, the look, the other modes, the window's buttons), the library (filter column
/// and wall of albums), and the playback bar at the foot.
/// </summary>
public sealed class DesktopWindow : Window
{
    private readonly IDesktopHost host;
    private DesktopLook look;
    private ScreenTheme? lookFrom;

    private readonly Grid root = new();

    // a music video playing behind (in the TV window): a film button among the tools brings it back
    private DeskButton? videoButton;
    private Action? videoOpen;

    private Action? videoClose;

    public void ShowVideoPill(bool show, string text, string tip, Action open, Action? close = null)
    {
        if (videoButton == null) return;
        if (show)
        {
            videoOpen = open;
            videoClose = close;
            videoButton.ToolTip = text + " · " + tip;
            videoButton.SetLook(look.AccentBrush, look.HoverBrush);
            if (videoButton.Visibility != Visibility.Visible)
            {
                videoButton.Visibility = Visibility.Visible;
                DeskAnim.SlideIn(videoButton, 0, -8);
            }
        }
        else videoButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>What's happening to the files (moving, cleaning): a card at the bottom right.</summary>
    public ActivityCard Activity { get; } = new();
    // what the window shows, under the settings and the messages (the frosted cards blur a picture of it)
    private readonly Grid scene = new();
    // the song's cover, blurred: two layers, the new cover fading in over the old one
    private readonly Border backdrop = new() { Opacity = 0 };
    private readonly Border backdropNext = new() { Opacity = 0 };
    private readonly Border backdropShade = new();
    // the cover's colors over the look: a gradient that blends into the next song's
    private readonly Border tintLayer = new() { Opacity = 0, IsHitTestVisible = false };
    private readonly GradientStop tintFrom = new(Colors.Transparent, 0), tintTo = new(Colors.Transparent, 1);
    private readonly SparkleView sparkles = new() { Visibility = Visibility.Collapsed };
    private SpectrumView? spectrumView;
    private Core.AudioSpectrum? spectrumSource;
    private readonly Grid topBar = new() { Height = 54 };
    private readonly StackPanel categoryTabs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
    // the search: a button among the others that opens into a field (no card behind it)
    private readonly Border searchBox = new() { Width = 0, Height = 32, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent, ClipToBounds = true };
    private readonly DeskButton searchButton;
    private readonly Grid layoutGrid = new();
    private readonly TextBox searchText = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 13.5 };
    private readonly TextBlock searchHint = new() { FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(2, 0, 0, 0) };
    private readonly DeskButton clearSearch;
    private readonly DeskButton lyricsSwitch;
    private readonly FrameworkElement searchIcon;
    private readonly DeskButton toolsButton;

    /// <summary>The tag editor (a frosted card over the window).</summary>
    public DesktopTagEditor TagEditor { get; }

    /// <summary>The equalizer (a frosted card over the window).</summary>
    public DesktopEqualizer Equalizer { get; }

    /// <summary>Syncing and editing the song playing's lyrics (a frosted card over the window).</summary>
    public DesktopLyricsEditor LyricsEditor { get; }

    /// <summary>Cleaning up the genres (Tools; a frosted card over the window).</summary>
    public DesktopGenreCleanup Genres { get; }

    /// <summary>The review of new music (a large frosted card).</summary>
    public DesktopReview Review { get; }

    /// <summary>Find music: a music source plugin's search and downloads (Soulseek...).</summary>
    public DesktopFindMusic FindMusic { get; }

    /// <summary>The media server's window (its addresses, state and settings).</summary>
    public DesktopMediaServer MediaServer { get; }
    public DesktopLastFmLogin LastFmLogin { get; }
    public DesktopListenBrainzLogin ListenBrainzLogin { get; }

    /// <summary>The releases a lookup found, to pick from (list and details).</summary>
    public DesktopReleasePicker ReleasePicker { get; }

    /// <summary>An artist's panel, and the listening stats (frosted cards that float).</summary>
    public DesktopInfoPanel ArtistInfo { get; }
    public DesktopInfoPanel Stats { get; }

    /// <summary>The TV mode's menus and text boxes, shown here (settings from More, tools...).</summary>
    public DesktopMenuCard Menu { get; }

    /// <summary>The booklet viewer (over everything).</summary>
    public BookletView Booklet { get; } = new();

    /// <summary>"What's new" (over everything).</summary>
    public ChangelogView WhatsNew { get; } = new();

    /// <summary>The equalizer's preset changed by itself (another album): its card follows, the bar's button too.</summary>
    public void OnEqChanged()
    {
        Equalizer.Changed();
        bar.Update();
    }

    private readonly DeskButton discordButton, lastFmButton, listenBrainzButton;
    private readonly System.Windows.Shapes.Rectangle discordMark = Mark("pack://application:,,,/Assets/discord.png", 15);
    private readonly System.Windows.Shapes.Rectangle lastFmMark = Mark("pack://application:,,,/Assets/lastfm.png", 15);
    private readonly System.Windows.Shapes.Rectangle listenBrainzMark = Mark("pack://application:,,,/Assets/listenbrainz.png", 15);
    private readonly StackPanel streamButtons = new() { Orientation = Orientation.Horizontal };
    private readonly DeskButton themeButton, miniButton, tvButton, minButton, maxButton, closeButton, queueButton, settingsButton;
    private readonly DesktopSettings settings;
    private readonly StackPanel viewTabs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly NowPlayingView nowPlaying;
    private readonly DesktopVideos videos;
    private readonly SidePanel queue;
    private readonly ColumnDefinition queueColumn = new() { Width = GridLength.Auto };
    private readonly Grid middleGrid = new();

    /// <summary>The middle's columns as made: the library takes the rest, the side panel its own width.</summary>
    private void ResetMiddleColumns()
    {
        if (middleGrid.ColumnDefinitions.Count < 3) return;
        middleGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        middleGrid.ColumnDefinitions[1].Width = GridLength.Auto;
        queueColumn.Width = GridLength.Auto;
    }
    private readonly GridSplitter queueSplitter = new() { Width = 5, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Cursor = Cursors.SizeWE };
    private readonly DispatcherTimer queueDelay = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly TextBlock appName = new() { FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
    private readonly DesktopLibrary library;
    private readonly PlaybackBar bar;
    private readonly Border toast = new() { CornerRadius = new CornerRadius(DesktopLook.R(6)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 58, 18, 0), MaxWidth = 380, BorderThickness = new Thickness(1), Opacity = 0, IsHitTestVisible = false };
    private DeskGlass? toastGlass;
    private readonly TextBlock toastText = new() { FontSize = 13 };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(2.2) };
    private string? playingUrl;
    private string? backdropUrl;
    private readonly Border theaterShade = new();
    private bool theaterOn;
    private string? tintUrl;
    // the faint lines between the panels
    private readonly Border topLine = new() { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
    private readonly Border barLine = new() { Height = 1, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly Border queueLine = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };

    /// <summary>What the window shows (for the frosted glass of menus and the settings).</summary>
    public Visual Scene => scene;

    /// <summary>The window's colors and fonts now (panels opened over it use them).</summary>
    public DesktopLook Look => look;

    public DesktopWindow(IDesktopHost host)
    {
        this.host = host;
        look = DesktopLook.From(host);
        lookFrom = host.Style;
        Title = AppMode.Name;
        // songs or folders dropped on the window: added through the new-music folder (add-ons: installed)
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
            e.Handled = true;
            host.DropFiles(paths);
        };
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 900;
        MinHeight = 560;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        // the window's own title bar is the top bar: it moves the window, a double click maximizes, the edges resize
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 54,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        PlaceFromConfig();

        // ---- the top bar
        searchIcon = DesktopIcons.Make("search", 14);
        searchIcon.Margin = new Thickness(2, 0, 8, 0);
        searchIcon.Visibility = Visibility.Collapsed;
        searchIcon.VerticalAlignment = VerticalAlignment.Center;
        clearSearch = new DeskButton("clear", 12, look.SecondaryBrush, padding: 6) { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 4, 0) };
        clearSearch.Click += () => { searchText.Text = ""; searchText.Focus(); };
        // search the music or the songs' lyrics (with the app's own library: MusicBee's isn't read here)
        lyricsSwitch = new DeskButton("lyrics", 14, look.SecondaryBrush, padding: 6, tooltip: host.Loc["desktop.search_lyrics_toggle"]) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
        lyricsSwitch.Click += () => ToggleLyricsSearch();
        Grid searchInner = new();
        searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(lyricsSwitch, 3);
        searchInner.Children.Add(lyricsSwitch);
        Grid.SetColumn(searchText, 1);
        Grid.SetColumn(searchHint, 1);
        Grid.SetColumn(clearSearch, 2);
        searchInner.Children.Add(searchIcon);
        searchInner.Children.Add(searchHint);
        searchInner.Children.Add(searchText);
        searchInner.Children.Add(clearSearch);
        searchBox.Child = searchInner;
        WindowChrome.SetIsHitTestVisibleInChrome(searchBox, true);
        searchText.TextChanged += (_, _) =>
        {
            searchHint.Visibility = searchText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clearSearch.Visibility = searchText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (host.Config.DesktopView == "videos") videos?.SetQuery(searchText.Text.Trim());
            else library?.SetQuery(searchText.Text.Trim());
        };
        searchText.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (searchText.Text.Length > 0) searchText.Text = "";
                else
                {
                    Keyboard.ClearFocus();
                    Focus();
                    OpenSearch(false);
                }
                e.Handled = true;
            }
        };
        // emptied and left: it closes back into its button
        searchText.LostKeyboardFocus += (_, _) => { if (searchText.Text.Length == 0) OpenSearch(false); };
        searchButton = new DeskButton("search", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.search_hint"] + (host.Input.PrimaryKey(InputAction.Search) is string k ? " (" + k + ")" : ""));
        searchButton.Click += () =>
        {
            if (searchOpen && searchText.Text.Length == 0) OpenSearch(false);
            else OpenSearch(true, focus: true);
        };

        queueButton = new DeskButton("queue", 18, look.SecondaryBrush, tooltip: host.Loc["desktop.queue_toggle"]);
        queueButton.Click += () => SetQueueOpen(!QueueOpenHere);
        videoButton = new DeskButton("film", 17, look.AccentBrush, tooltip: host.Loc["video.pill"]) { Visibility = Visibility.Collapsed };
        videoButton.Click += () => videoOpen?.Invoke();
        // (right click: watch it, or close it)
        videoButton.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            List<DeskMenu.Item> items = new() { new DeskMenu.Item(host.Loc["video.pill"], () => videoOpen?.Invoke(), "film") };
            if (videoClose != null) items.Add(new DeskMenu.Item(host.Loc["video.close"], () => videoClose?.Invoke(), "clear"));
            DeskMenu.Show(videoButton, look, items);
        };
        toolsButton = new DeskButton("tools", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.tools"]);
        toolsButton.Click += ToolsMenu;
        themeButton = new DeskButton("theme", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.look"]);
        themeButton.Click += ThemeMenu;
        // switches for the Discord line and Last.fm (lit when on), and the streaming services' pages (their plugins' buttons)
        discordButton = new DeskButton("group", 17, look.SecondaryBrush) { Child = discordMark };
        discordButton.Click += () =>
        {
            host.Config.DiscordPresence = !host.Config.DiscordPresence;
            if (!host.Config.DiscordPresence) _ = host.DiscordClient.UpdateAsync("", "", "", false, 0);
            host.SaveConfig();
            PaintToggles();
            ShowMessage(host.Loc[host.Config.DiscordPresence ? "desktop.discord_on" : "desktop.discord_off"]);
        };
        lastFmButton = new DeskButton("star", 17, look.SecondaryBrush) { Child = lastFmMark };
        lastFmButton.Click += () =>
        {
            host.Config.LastFmScrobble = !host.Config.LastFmScrobble;
            if (host.Config.LastFmScrobble && !host.LastFmClient.Connected) { host.Config.LastFmScrobble = false; OpenLastFmLogin(); }   // (no login yet: the card asks for it, and turns scrobbling on once signed in)
            else if (host.Config.LastFmScrobble) _ = host.LastFmClient.FlushAsync();
            host.SaveConfig();
            PaintToggles();
            ShowMessage(host.Loc[host.Config.LastFmScrobble ? "desktop.lastfm_on" : "desktop.lastfm_off"]);
        };
        listenBrainzButton = new DeskButton("star", 17, look.SecondaryBrush) { Child = listenBrainzMark };
        listenBrainzButton.Click += () =>
        {
            host.Config.ListenBrainzScrobble = !host.Config.ListenBrainzScrobble;
            if (host.Config.ListenBrainzScrobble && !host.ListenBrainzClient.Connected) { host.Config.ListenBrainzScrobble = false; OpenListenBrainzLogin(); }   // (no token yet: the card asks for it)
            else if (host.Config.ListenBrainzScrobble) _ = host.ListenBrainzClient.FlushAsync();
            host.SaveConfig();
            PaintToggles();
            ShowMessage(host.Loc[host.Config.ListenBrainzScrobble ? "desktop.listenbrainz_on" : "desktop.listenbrainz_off"]);
        };
        settingsButton = new DeskButton("settings", 18, look.SecondaryBrush, tooltip: host.Loc["desktop.settings"]);
        settingsButton.Click += () => settings!.Show(look, null);
        miniButton = new DeskButton("mini", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.to_mini"]);
        miniButton.Click += () => host.SwitchToMini();
        tvButton = new DeskButton("tv", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.to_tv"]);
        tvButton.Click += () => host.SwitchToTv();
        minButton = new DeskButton("minimize", 15, look.SecondaryBrush, padding: 11) { CornerRadius = new CornerRadius(0) };
        minButton.Click += () => WindowState = WindowState.Minimized;
        maxButton = new DeskButton("maximize", 15, look.SecondaryBrush, padding: 11) { CornerRadius = new CornerRadius(0) };
        maxButton.Click += () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        closeButton = new DeskButton("close", 15, look.SecondaryBrush, padding: 11) { CornerRadius = new CornerRadius(0) };
        closeButton.Click += () => host.CloseFromDesktop();

        StackPanel left = new() { Orientation = Orientation.Horizontal };
        left.Children.Add(appName);
        left.Children.Add(viewTabs);
        left.Children.Add(categoryTabs);
        StackPanel right = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        StackPanel tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 10, 0) };
        tools.Children.Add(searchBox);
        tools.Children.Add(searchButton);
        tools.Children.Add(queueButton);
        tools.Children.Add(videoButton);
        tools.Children.Add(toolsButton);
        tools.Children.Add(themeButton);
        tools.Children.Add(streamButtons);
        tools.Children.Add(discordButton);
        tools.Children.Add(lastFmButton);
        tools.Children.Add(listenBrainzButton);
        tools.Children.Add(settingsButton);
        tools.Children.Add(miniButton);
        tools.Children.Add(tvButton);
        right.Children.Add(tools);
        right.Children.Add(minButton);
        right.Children.Add(maxButton);
        right.Children.Add(closeButton);
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.Children.Add(left);
        Grid.SetColumn(right, 1);
        topBar.Children.Add(right);

        // ---- the library and the playback bar
        library = new DesktopLibrary(host, look);
        library.CategoryChanged += _ =>
        {
            PaintCategories();
            if (library.Query.Length == 0 && searchText.Text.Length > 0) searchText.Text = "";
        };
        bar = new PlaybackBar(host, look);
        bar.OpenSong += t =>
        {
            SetView("library");
            library.OpenSong(t.Url);
        };
        bar.OpenVideo += () =>
        {
            if (videos.Visibility == Visibility.Visible) videos.Shown();
            else SetView("videos");
        };
        nowPlaying = new NowPlayingView(host, look);
        nowPlaying.OpenArtist += name =>
        {
            string? url = host.CurrentTrack?.Url;
            SetView("library");
            if (url != null) library.ShowArtistOf(url, name);
        };
        nowPlaying.OpenAlbumOf += url =>
        {
            SetView("library");
            library.OpenSong(url);
        };
        videos = new DesktopVideos(host, look) { Visibility = Visibility.Collapsed };
        queue = new SidePanel(host, look);
        queueSplitter.DragCompleted += (_, _) =>
        {
            host.Config.DesktopQueueWidth = Math.Clamp(Math.Round(queueColumn.ActualWidth), 260, 560);
            host.SaveConfig();
            // (the splitter leaves the columns at fixed widths: back to "the rest" and "the panel's own", with the panel's width
            // kept on the panel, so closing it gives its room back to the library)
            queue.Width = host.Config.DesktopQueueWidth;
            ResetMiddleColumns();
        };
        queueDelay.Tick += (_, _) =>
        {
            queueDelay.Stop();
            if (IsVisible && QueueOpenHere && !queue.Dragging) host.RequestDesktopQueue();
        };

        // side panels shown on hover: they follow the mouse (and hide once it leaves the window)
        PreviewMouseMove += (_, e) => PanelsFollowMouse(e.GetPosition(middleGrid), true);
        MouseLeave += (_, _) => PanelsFollowMouse(new Point(-1, -1), false);
        Loaded += (_, _) => { if (PanelsOnHover) ApplyPanelsOnHover(); };

        // the middle: the library or Now playing, and the queue at the right
        Grid middle = middleGrid;
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        middle.ColumnDefinitions.Add(queueColumn);
        middle.Children.Add(library);
        middle.Children.Add(nowPlaying);
        middle.Children.Add(videos);
        Grid.SetColumn(queueLine, 1);
        middle.Children.Add(queueLine);
        Grid.SetColumn(queueSplitter, 1);
        middle.Children.Add(queueSplitter);
        Grid.SetColumn(queue, 2);
        middle.Children.Add(queue);

        Grid layout = layoutGrid;
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(topBar);
        Grid.SetRow(middle, 1);
        layout.Children.Add(middle);
        Grid.SetRow(bar, 2);
        layout.Children.Add(bar);
        Grid.SetRow(barLine, 2);
        layout.Children.Add(barLine);
        Grid.SetColumnSpan(topLine, 2);
        topBar.Children.Add(topLine);

        settings = new DesktopSettings(host, look, () =>
        {
            if (panelsOnHoverShown != host.Config.DesktopPanelsOnHover)
            {
                panelsOnHoverShown = host.Config.DesktopPanelsOnHover;
                ApplyPanelsOnHover();
            }
            RestyleSoon();
        }, scene);
        panelsOnHoverShown = host.Config.DesktopPanelsOnHover;
        TagEditor = new DesktopTagEditor(host, look, scene);
        Equalizer = new DesktopEqualizer(host, look, scene);
        LyricsEditor = new DesktopLyricsEditor(host, look, scene);
        Genres = new DesktopGenreCleanup(host, look, scene);
        nowPlaying.EditLyrics += how => LyricsEditor.Open(how, look);
        Review = new DesktopReview(host, look, scene);
        FindMusic = new DesktopFindMusic(host, look, scene);
        MediaServer = new DesktopMediaServer(host, look, scene);
        LastFmLogin = new DesktopLastFmLogin(host, look, scene);
        LastFmLogin.Closed += () => { PaintToggles(); Keyboard.Focus(this); };
        ListenBrainzLogin = new DesktopListenBrainzLogin(host, look, scene);
        ListenBrainzLogin.Closed += () => { PaintToggles(); Keyboard.Focus(this); };
        ReleasePicker = new DesktopReleasePicker(host, look, scene);
        ArtistInfo = new DesktopInfoPanel(host, look, scene, "artistinfo", 640);
        Stats = new DesktopInfoPanel(host, look, scene, "stats", 1240);
        Menu = new DesktopMenuCard(host, look, scene);
        Menu.Closed += () => settings.RefreshValues();
        bar.EqClicked += () => Equalizer.Open(look);
        videos.MenuAnchor = () => bar.VideoOptionsButton;
        bar.VideoOptions += () =>
        {
            if (host.Config.DesktopView != "videos") SetView("videos");
            Dispatcher.BeginInvoke(new Action(videos.OpenOptions), System.Windows.Threading.DispatcherPriority.Background);
        };
        bar.VideoFullScreen += () =>
        {
            if (host.Config.DesktopView != "videos") SetView("videos");
            Dispatcher.BeginInvoke(new Action(videos.ToggleFullScreen), System.Windows.Threading.DispatcherPriority.Background);
        };
        library.EditTags = (items, album, title) => TagEditor.Begin(items, album, title, look);
        // (a glass card like the menus: what is behind it blurred and darkened; at the top right)
        toastText.TextWrapping = TextWrapping.Wrap;
        toastText.Margin = new Thickness(16, 9, 16, 9);
        Grid toastBody = new();
        toastGlass = new DeskGlass(scene, toast, look, DesktopLook.R(6), 22);
        toastBody.Children.Add(toastGlass);
        toastBody.Children.Add(toastText);
        toast.Child = toastBody;
        LinearGradientBrush tint = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        tint.GradientStops.Add(tintFrom);
        tint.GradientStops.Add(tintTo);
        tintLayer.Background = tint;
        // (no live blur over the whole window, which redrew on every frame of anything moving above it: the cover is
        // blurred once, small, and stretched smoothly; see BlurredOnce)
        foreach (Border b in new[] { backdrop, backdropNext })
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
        scene.Children.Add(backdrop);
        scene.Children.Add(backdropNext);
        scene.Children.Add(backdropShade);
        scene.Children.Add(tintLayer);
        scene.Children.Add(sparkles);
        scene.Children.Add(layout);
        Panel.SetZIndex(backdrop, 0);
        Panel.SetZIndex(backdropNext, 1);
        Panel.SetZIndex(backdropShade, 2);
        Panel.SetZIndex(tintLayer, 3);
        Panel.SetZIndex(sparkles, 4);
        Panel.SetZIndex(layout, 6);
        // theater mode: black over the window's colors while a video plays (Settings › Window › Videos)
        theaterShade.Background = Brushes.Black;
        theaterShade.IsHitTestVisible = false;
        theaterShade.Opacity = 0;
        Panel.SetZIndex(theaterShade, 5);
        scene.Children.Add(theaterShade);
        root.Children.Add(scene);
        root.Children.Add(toast);
        root.Children.Add(Activity);   // (files being moved or cleaned)
        root.Children.Add(settings);
        root.Children.Add(TagEditor);
        root.Children.Add(Equalizer);
        root.Children.Add(LyricsEditor);
        root.Children.Add(Genres);
        root.Children.Add(Review);
        root.Children.Add(FindMusic);
        root.Children.Add(MediaServer);
        root.Children.Add(LastFmLogin);
        root.Children.Add(ListenBrainzLogin);
        root.Children.Add(ReleasePicker);
        root.Children.Add(ArtistInfo);
        root.Children.Add(Stats);
        root.Children.Add(Menu);   // (over everything: its menus open from the others)
        root.Children.Add(Booklet);
        root.Children.Add(WhatsNew);
        WhatsNew.Closed += () => Keyboard.Focus(this);
        library.OpenBooklet = album =>
        {
            List<string> files = Booklets.Files(album);
            if (files.Count == 0) ShowMessage(host.Loc["booklet.none"]);
            else Booklet.Open(album.Title, files, k => host.Loc[k], look.AccentBrush);
        };
        Content = root;

        timer.Tick += (_, _) => Tick();
        PreviewMouseWheel += (_, e) =>
        {
            if (!WhatsNew.IsOpen) return;
            WhatsNew.Wheel(e.Delta);
            e.Handled = true;
        };
        toastTimer.Tick += (_, _) =>
        {
            toastTimer.Stop();
            toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Motion.DeskMs(300)));
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                timer.Start();
                playingUrl = "\0";   // (the song playing marked again on the next tick: it may have changed while hidden)
                library.OnShown();
                if (videos.Visibility == Visibility.Visible) videos.Shown();   // (the video's picture, given back when the window went)
                if (QueueOpenHere) host.RequestDesktopQueue();
            }
            else timer.Stop();
            PauseEffects();
        };
        StateChanged += (_, _) =>
        {
            FitMaximized();
            PauseEffects();
        };
        SourceInitialized += (_, _) =>
        {
            // maximized: the window fills the screen's work area, so it doesn't go under the taskbar
            if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source) source.AddHook(WndProc);
        };
        LocationChanged += (_, _) => RememberPlace();
        SizeChanged += (_, _) => RememberPlace();
        PreviewKeyDown += OnKey;
        PreviewTextInput += OnTextTyped;
        // Ctrl + wheel: the covers and posters bigger or smaller (as Ctrl + / Ctrl −)
        PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || host.Config.DesktopView == "nowplaying") return;
            Zoom(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        };
        // a click outside the search: the typing leaves it (letters then jump to artists); emptied, it closes
        root.Focusable = true;
        root.FocusVisualStyle = null;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!searchText.IsKeyboardFocusWithin || searchBox.IsMouseOver || searchButton.IsMouseOver) return;
            root.Focus();
            Keyboard.Focus(root);
            if (searchText.Text.Length == 0) OpenSearch(false);
        };

        Restyle();
        FitMaximized();
        SetView(host.Config.DesktopView, save: false, animate: false);
    }

    // ================================================================ maximized inside the work area

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg != WM_GETMINMAXINFO) return IntPtr.Zero;
        IntPtr monitor = MonitorFromWindow(hwnd, 2 /* nearest */);
        if (monitor == IntPtr.Zero) return IntPtr.Zero;
        MonitorInfo info = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        MinMaxInfo mmi = System.Runtime.InteropServices.Marshal.PtrToStructure<MinMaxInfo>(lParam);
        mmi.MaxPosition.X = info.Work.Left - info.Monitor.Left;
        mmi.MaxPosition.Y = info.Work.Top - info.Monitor.Top;
        mmi.MaxSize.X = info.Work.Right - info.Work.Left;
        mmi.MaxSize.Y = info.Work.Bottom - info.Work.Top;
        System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    // ================================================================ search

    private bool searchOpen;

    /// <summary>The search field opens out of its button (and closes back into it).</summary>
    public void OpenSearch(bool open, bool focus = false)
    {
        if (open != searchOpen)
        {
            searchOpen = open;
            if (open) PaintSearchMode();
            searchBox.BeginAnimation(WidthProperty, new DoubleAnimation(open ? 270 : 0, Motion.DeskMs(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            searchBox.Margin = new Thickness(0, 0, open ? 4 : 0, 0);
        }
        if (open && focus)
        {
            searchText.Focus();
            searchText.SelectAll();
        }
    }

    /// <summary>The search's hint and switch: music, or the lyrics (the switch only when the lyrics can be read).</summary>
    private void PaintSearchMode()
    {
        bool inVideos = host.Config.DesktopView == "videos";
        bool lyrics = host.Lyrics.On && !inVideos;
        lyricsSwitch.Visibility = host.Lyrics.Available && !inVideos ? Visibility.Visible : Visibility.Collapsed;
        lyricsSwitch.SetLook(lyrics ? look.AccentBrush : look.DimBrush, look.HoverBrush);
        searchHint.Text = host.Loc[inVideos ? "desktop.search_videos_hint" : lyrics ? "desktop.search_lyrics_hint" : "desktop.search_hint"];
    }

    /// <summary>A search from outside (the command line): opened with the text.</summary>
    public void Search(string text)
    {
        SetView("library");
        OpenSearch(true);
        searchText.Text = text;
    }

    // ================================================================ views, queue

    public void SetView(string view, bool save = true, bool animate = true)
    {
        bool streamView = PluginService.StreamPlugin(view) != null;
        view = view is "nowplaying" or "videos" || streamView ? view : "library";
        if (streamView && !save && !animate) { view = "library"; streamView = false; }   // (the window starting: never straight into a service)
        if (streamView) EnsureStream(view);
        bool wasVideos = videos.Visibility == Visibility.Visible;
        bool changed = host.Config.DesktopView != view;
        // the search belongs to the view: going into or out of the Videos tab empties it
        if (changed && (view == "videos" || host.Config.DesktopView == "videos") && searchText.Text.Length > 0) searchText.Text = "";
        if (save && changed && !streamView)
        {
            host.Config.DesktopView = view;
            host.SaveConfig();
        }
        else if (!save) host.Config.DesktopView = view;
        if (streamView) host.Config.DesktopView = view;   // (kept in memory only: a service's tab is opened from its button)
        FrameworkElement shown = view == "library" ? library : view == "videos" ? videos : streamView ? streams[view] : nowPlaying;
        FrameworkElement? previous = library.Visibility == Visibility.Visible ? library : videos.Visibility == Visibility.Visible ? videos
            : nowPlaying.Visibility == Visibility.Visible ? nowPlaying : null;
        library.Visibility = view == "library" ? Visibility.Visible : Visibility.Collapsed;
        nowPlaying.Visibility = view == "nowplaying" ? Visibility.Visible : Visibility.Collapsed;
        videos.Visibility = view == "videos" ? Visibility.Visible : Visibility.Collapsed;
        foreach ((string name, DesktopStream one) in streams) one.Visibility = name == view ? Visibility.Visible : Visibility.Collapsed;
        if (streamView) streams[view].Start();
        // the Videos tab holds the video's picture only while it's shown (the video keeps playing, its sound on)
        if (view == "videos") videos.Shown();
        else if (wasVideos) videos.Hidden();
        categoryTabs.Visibility = library.Visibility;
        shown.IsHitTestVisible = true;   // (it may have been fading away a moment ago)
        Panel.SetZIndex(shown, 0);
        if (!(animate && changed)) { shown.BeginAnimation(OpacityProperty, null); shown.Opacity = 1; }
        if (animate && changed)
        {
            Appear(shown, 10);
            // (the old view just goes: the cross-fade was asked away — the new one rising in is the animation)
        }
        PaintViews();
        ApplyQueueVisibility(animate: false);   // (a view switch: the side panel is just there or not, it doesn't slide)
        if (view == "nowplaying") nowPlaying.Update();
        ApplyVideoBar();
        if (searchOpen) PaintSearchMode();
    }

    /// <summary>The playback bar hidden while the Videos tab is shown (Settings › Videos).</summary>
    private void ApplyVideoBar()
    {
        bool hide = host.Config.DesktopView == "videos" && host.Config.DesktopVideoHideBar;
        bar.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        videos.BarShown = !hide;   // (the bar has the video's buttons: the tab's own come only without it, or full screen)
        barLine.Visibility = hide || !host.Config.DesktopLines ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A name to type (a chapter's, from the video player's menu), over the Videos tab.</summary>
    public void AskText(string title, string initial, Action<string> accept) => videos.AskText(title, initial, accept);

    /// <summary>The window goes: the Videos tab gives the video's picture back (it comes again when the tab is shown).</summary>
    public void ReleaseVideo() => videos.Release();

    /// <summary>The videos page drawn again (new romanizations, a changed picture).</summary>
    public void RefreshVideoTiles()
    {
        if (videos.Visibility == Visibility.Visible) videos.RefreshTiles();
    }

    /// <summary>The Videos tab shows the video playing (not its list).</summary>
    public bool WatchingVideo => IsVisible && host.Config.DesktopView == "videos" && videos.Watching;

    /// <summary>The window goes (to another mode): it fades out (the whole window), then <paramref name="done"/>.</summary>
    public void FadeAway(Action done)
    {
        bool finished = false;
        void Finish()
        {
            if (finished) return;
            finished = true;
            done();
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Background = look.BackgroundBrush;
            if (!IsVisible)
            {
                root.BeginAnimation(OpacityProperty, null);
                root.Opacity = 1;
            }
        }
        if (!AllowsTransparency)
        {
            // (a window without transparency can't fade itself: its content fades to black instead — not to the light
            // look's white background)
            Background = Brushes.Black;
            DoubleAnimation content = new(0, TimeSpan.FromMilliseconds(500)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            content.Completed += (_, _) => Finish();
            root.BeginAnimation(OpacityProperty, content);
        }
        else
        {
            DoubleAnimation whole = new(0, TimeSpan.FromMilliseconds(500)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            whole.Completed += (_, _) => Finish();
            BeginAnimation(OpacityProperty, whole);
        }
        System.Windows.Threading.DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(700) };
        fallback.Tick += (_, _) => { fallback.Stop(); Finish(); };
        fallback.Start();
    }

    /// <summary>The window comes in (from another mode): its content fades in from the background and grows a little.</summary>
    /// <summary>Before Show(): the content starts hidden, so the first frame drawn isn't the whole window at once (it
    /// flashed before the fade began).</summary>
    public void PrepareReveal()
    {
        root.BeginAnimation(OpacityProperty, null);
        root.Opacity = 0;
        Background = Brushes.Black;
    }

    public void Reveal()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        // a slow fade, no zoom
        root.RenderTransform = null;
        // (from black, whatever the look: the light look faded in from white)
        Background = Brushes.Black;
        DoubleAnimation fadeIn = new(0, 1, TimeSpan.FromMilliseconds(650)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fadeIn.Completed += (_, _) => Background = look.BackgroundBrush;
        root.BeginAnimation(OpacityProperty, fadeIn);
    }

    /// <summary>Comes in: fades in and slides up a little.</summary>
    /// <summary>The view left behind fades out (over the one coming in), then goes.</summary>
    private void FadeAway(FrameworkElement e)
    {
        e.Visibility = Visibility.Visible;
        e.IsHitTestVisible = false;
        e.RenderTransform = Transform.Identity;
        Panel.SetZIndex(e, -1);
        DoubleAnimation fade = new(1, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            FrameworkElement now = host.Config.DesktopView == "library" ? library : host.Config.DesktopView == "videos" ? videos : nowPlaying;
            e.BeginAnimation(OpacityProperty, null);
            e.Opacity = 1;
            e.IsHitTestVisible = true;
            Panel.SetZIndex(e, 0);
            if (!ReferenceEquals(e, now)) e.Visibility = Visibility.Collapsed;
        };
        e.BeginAnimation(OpacityProperty, fade);
    }

    private static void Appear(FrameworkElement e, double rise)
    {
        TranslateTransform move = new(0, rise);
        e.RenderTransform = move;
        TimeSpan time = TimeSpan.FromMilliseconds(240);
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, time) { EasingFunction = ease });
    }

    /// <summary>The look changed from outside (the command line).</summary>
    public void RestyleFromOutside() => Restyle();

    /// <summary>The side panel is open in the view shown.</summary>
    public bool QueueShown => QueueOpenHere;

    /// <summary>The side panel is shown with the library and with Now playing separately.</summary>
    /// <summary>The side panel is asked for in this view (whether or not it's hidden for now, shown on hover).</summary>
    private bool QueueWanted => host.Config.DesktopView switch
    {
        _ when IsStream(host.Config.DesktopView) => false,
        "videos" => false,
        "nowplaying" => host.Config.DesktopQueueNow,
        _ => host.Config.DesktopQueueLibrary,
    };

    private bool QueueOpenHere => host.Config.DesktopView switch
    {
        _ when IsStream(host.Config.DesktopView) => false,
        "videos" => false,
        "nowplaying" => host.Config.DesktopQueueNow,
        _ => host.Config.DesktopQueueLibrary,
    };

    private void PaintViews()
    {
        viewTabs.Children.Clear();
        foreach ((string key, string view) in new[] { ("desktop.view_library", "library"), ("desktop.view_now", "nowplaying"), ("desktop.view_videos", "videos") })
        {
            bool on = host.Config.DesktopView == view;
            Border tab = new()
            {
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 4, 0),
                CornerRadius = new CornerRadius(DesktopLook.R(6)),
                // the chosen one on a card, or (without the card) underlined in the accent
                Background = on && look.TabCard ? look.HoverBrush : Brushes.Transparent,
                BorderBrush = on && !look.TabCard ? look.AccentBrush : Brushes.Transparent,
                BorderThickness = new Thickness(0, 0, 0, look.TabCard ? 0 : 2),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = look.Tab(host.Loc[key]), FontSize = 13.5, FontFamily = look.TitleFont,
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = on ? look.TextBrush : look.SecondaryBrush,
                    Effect = on ? look.Glow : null,
                },
            };
            if (!look.TabCard) tab.CornerRadius = new CornerRadius(0);
            WindowChrome.SetIsHitTestVisibleInChrome(tab, true);
            string target = view;
            tab.MouseLeftButtonUp += (_, _) => SetView(target);
            viewTabs.Children.Add(tab);
        }
        PaintStreamButtons();
    }

    public void SetQueueOpen(bool open)
    {
        if (host.Config.DesktopView == "videos" || IsStream(host.Config.DesktopView)) return;
        if (host.Config.DesktopView == "nowplaying") host.Config.DesktopQueueNow = open;
        else host.Config.DesktopQueueLibrary = open;
        host.SaveConfig();
        ApplyQueueVisibility(animate: true);
    }

    // ---- side panels shown on hover (Settings › Side panel): the panels hide a moment after the mouse leaves them and
    // come back when it reaches the window's edge on their side

    private bool queueAutoHidden, panelsOnHoverShown;
    private System.Windows.Threading.DispatcherTimer? leftHide, rightHide;

    private bool PanelsOnHover => host.Config.DesktopPanelsOnHover;
    private TimeSpan HideDelay => TimeSpan.FromSeconds(Math.Clamp(host.Config.DesktopPanelsHideSeconds, 0.2, 10));

    private System.Windows.Threading.DispatcherTimer HideTimer(Action hide)
    {
        System.Windows.Threading.DispatcherTimer t = new() { Interval = HideDelay };
        t.Tick += (_, _) => { t.Stop(); hide(); };
        return t;
    }

    /// <summary>The side panels as the setting says (on hover: hidden until the mouse comes; off: as they're asked for).</summary>
    public void ApplyPanelsOnHover()
    {
        leftHide?.Stop();
        rightHide?.Stop();
        leftHide = HideTimer(() => library.SetLeftAutoHidden(true));
        rightHide = HideTimer(() => SetQueueAutoHidden(true));
        library.SetLeftAutoHidden(PanelsOnHover);
        SetQueueAutoHidden(PanelsOnHover);
    }

    private void SetQueueAutoHidden(bool hidden)
    {
        if (queueAutoHidden == hidden) return;
        queueAutoHidden = hidden;
        ApplyQueueVisibility(animate: true);
    }

    private void PanelsFollowMouse(Point at, bool inside)
    {
        if (!PanelsOnHover || leftHide == null || rightHide == null) return;
        double width = middleGrid.ActualWidth;
        bool inMiddle = inside && at.Y >= 0 && at.Y <= middleGrid.ActualHeight;
        // the left one: the library's own
        if (host.Config.DesktopView == "library" && library.LeftPanelWanted)
        {
            double left = library.LeftPanelWidth;
            if (inMiddle && at.X <= (left > 0 ? left + 12 : 10))
            {
                leftHide.Stop();
                library.SetLeftAutoHidden(false);
            }
            else if (left > 0 && !leftHide.IsEnabled) { leftHide.Interval = HideDelay; leftHide.Start(); }
        }
        // the right one: the queue and the playlists
        if (QueueWanted)
        {
            double right = queue.Visibility == Visibility.Visible ? queue.ActualWidth : 0;
            if (inMiddle && at.X >= width - (right > 0 ? right + 12 : 10))
            {
                rightHide.Stop();
                SetQueueAutoHidden(false);
            }
            else if (right > 0 && !rightHide.IsEnabled && !queue.Dragging) { rightHide.Interval = HideDelay; rightHide.Start(); }
        }
    }

    private bool queueShown;   // what the side panel is becoming (while it opens or closes)

    private void ApplyQueueVisibility(bool animate)
    {
        bool open = QueueOpenHere && !(queueAutoHidden && PanelsOnHover);
        bool was = queueShown;
        queueShown = open;
        queueButton.SetLook(open ? look.AccentBrush : look.SecondaryBrush, look.HoverBrush);
        double width = queue.Width > 0 ? queue.Width : Math.Clamp(host.Config.DesktopQueueWidth, 260, 560);
        if (open == was && DeskAnim.Running(queueColumn)) return;   // (asked again while it moves: it goes on)
        if (!animate || open == was || !IsVisible)
        {
            DeskAnim.Stop(queueColumn);
            queue.BeginAnimation(OpacityProperty, null);
            queue.Visibility = queueSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            queueLine.Visibility = open && host.Config.DesktopLines ? Visibility.Visible : Visibility.Collapsed;
            queue.HorizontalAlignment = HorizontalAlignment.Stretch;
            ResetMiddleColumns();
            if (open && !was && IsVisible) host.RequestDesktopQueue();
            return;
        }
        // it opens by widening from the right edge (the albums making room as it comes) and closes by narrowing, fading;
        // its contents keep their width meanwhile (clipped, not squeezed)
        double from = queue.Visibility == Visibility.Visible ? queueColumn.ActualWidth : 0;
        queueSplitter.Visibility = Visibility.Collapsed;
        queue.HorizontalAlignment = HorizontalAlignment.Left;
        if (open)
        {
            queue.Visibility = Visibility.Visible;
            queueLine.Visibility = host.Config.DesktopLines ? Visibility.Visible : Visibility.Collapsed;
            queue.RenderTransform = Transform.Identity;
            queue.BeginAnimation(OpacityProperty, new DoubleAnimation(queue.Opacity < 1 ? queue.Opacity : 0, 1, Motion.DeskMs(200)));
            DeskAnim.Column(queueColumn, from, width, 260, () =>
            {
                queueSplitter.Visibility = Visibility.Visible;
                queue.HorizontalAlignment = HorizontalAlignment.Stretch;
                ResetMiddleColumns();
            });
            host.RequestDesktopQueue();
        }
        else
        {
            DeskAnim.FadeOut(queue, 200);
            DeskAnim.Column(queueColumn, from, 0, 240, () =>
            {
                queue.Visibility = Visibility.Collapsed;
                queueLine.Visibility = Visibility.Collapsed;
                queue.BeginAnimation(OpacityProperty, null);
                queue.Opacity = 1;
                queue.HorizontalAlignment = HorizontalAlignment.Stretch;
                ResetMiddleColumns();
            });
        }
    }

    /// <summary>The queue arrived from the player.</summary>
    public void OnQueue(List<LibTrack> list, int offset, int current) => queue.ShowQueue(list, offset, current);

    /// <summary>The player's playlists, a playlist's songs, a playlist changed: for the side panel's Playlists tab.</summary>
    public void OnPlaylists(List<PlaylistInfo> list) => queue.OnPlaylists(list);
    public void OnPlaylistTracks(string url, List<LibTrack> tracks) => queue.OnPlaylistTracks(url, tracks);
    public void OnPlaylistChanged(string? url) => queue.OnPlaylistChanged(url);

    /// <summary>The queue changed in the player (moved, removed, added): asked again in a moment.</summary>
    public void OnQueueChanged()
    {
        if (!QueueOpenHere) return;
        queueDelay.Stop();
        queueDelay.Start();
    }

    // ================================================================ look

    private System.Windows.Threading.DispatcherTimer? restyleTimer;

    /// <summary>A setting changed: the window is drawn again a moment later (once for several quick changes), so the
    /// settings' switch slides smoothly first instead of waiting for the whole window to be made again.</summary>
    private void RestyleSoon()
    {
        if (restyleTimer == null)
        {
            restyleTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            restyleTimer.Tick += (_, _) =>
            {
                restyleTimer!.Stop();
                Restyle();
            };
        }
        restyleTimer.Stop();
        restyleTimer.Start();
    }

    private void Restyle()
    {
        DeskGlass.BlurOn = host.Config.DesktopGlassBlur;
        look = DesktopLook.From(host);
        lookFrom = host.Style;
        root.Background = look.BackgroundBrush;
        Background = look.BackgroundBrush;   // (the window's own color: never white at an edge)
        // the mix: the cover blurred (under a shade in the base's tone), the cover's colors over it
        backdropShade.Background = DesktopLook.Frozen(look.CoverShade);
        backdrop.Visibility = backdropNext.Visibility = look.CoverBehind ? Visibility.Visible : Visibility.Collapsed;
        backdropShade.Visibility = backdrop.Visibility;
        tintLayer.Visibility = look.Tint ? Visibility.Visible : Visibility.Collapsed;
        tintUrl = null;
        topBar.Background = Brushes.Transparent;
        Visibility lines = host.Config.DesktopLines ? Visibility.Visible : Visibility.Collapsed;
        foreach (Border line in new[] { topLine, barLine, queueLine })
        {
            line.Background = look.Line;
            line.Visibility = lines;
        }
        appName.Text = AppMode.Name.ToUpperInvariant();
        appName.Foreground = look.DimBrush;
        appName.FontFamily = look.TitleFont;
        searchBox.BorderBrush = look.DividerBrush;
        searchButton.SetLook(look.SecondaryBrush, look.HoverBrush);
        searchText.Foreground = look.TextBrush;
        searchText.CaretBrush = look.TextBrush;
        searchText.FontFamily = look.Font;
        searchText.SelectionBrush = look.AccentBrush;
        searchHint.Text = host.Loc["desktop.search_hint"];
        searchHint.Foreground = look.DimBrush;
        searchHint.FontFamily = look.Font;
        DesktopIcons.Set(searchIcon, "search", look.DimBrush);
        clearSearch.SetLook(look.SecondaryBrush, look.HoverBrush);
        PaintSearchMode();
        foreach (DeskButton b in new[] { toolsButton, themeButton, settingsButton, miniButton, tvButton, minButton, maxButton })
            b.SetLook(look.SecondaryBrush, look.HoverBrush);
        videoButton?.SetLook(look.AccentBrush, look.HoverBrush);
        PaintToggles();
        closeButton.SetLook(look.SecondaryBrush, DesktopLook.Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C)));
        toast.Background = Brushes.Transparent;
        toast.BorderBrush = look.DividerBrush;
        toastGlass?.SetLook(look, DesktopLook.R(6));
        toastText.Foreground = look.TextBrush;
        toastText.FontFamily = look.Font;
        toast.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.3, Color = Colors.Black };
        PaintCategories();
        library.Restyle(look);
        videos.Restyle(look);
        ApplyVideoBar();
        bar.Restyle(look);
        nowPlaying?.Restyle(look);
        settings?.Refresh(look);
        queue?.Restyle(look);
        if (queueButton != null) ApplyQueueVisibility(animate: false);
        if (viewTabs.Children.Count > 0) PaintViews();
        backdropUrl = null;   // (drawn again on the next tick)
        ApplyEffects();
        ApplySpectrum();
    }

    // ================================================================ particles and the visualizer

    /// <summary>The theme's particles, as the main window has them (Settings › Look › Particles).</summary>
    public void ApplyEffects()
    {
        SparkleSpec? fx = host.Config.DesktopParticles ? host.DesktopSparkles : null;
        if (fx == shownSparkles) return;   // (the same: they keep floating where they are)
        shownSparkles = fx;
        sparkles.Stop();
        sparkles.Visibility = Visibility.Collapsed;
        if (fx == null) return;
        sparkles.Configure(fx.Count, fx.Color, fx.Size, fx.Speed, fx.Opacity, fx.Style);
        sparkles.Visibility = Visibility.Visible;
        sparkles.Start();
        PauseEffects();
    }

    /// <summary>The visualizer (Settings › Visualizer): along the foot, inside the controls, behind everything, or off.</summary>
    private void ApplySpectrum()
    {
        AppConfig c = host.Config;
        if (c.DesktopSpectrum is not ("bottom" or "full" or "controls"))
        {
            if (spectrumView != null) spectrumView.Visibility = Visibility.Collapsed;
            if (spectrumSource != null)
            {
                spectrumSource = null;
                if (!c.DesktopWaveBar) host.ReleaseDesktopSpectrum();   // (the wave progress bar may still read it)
            }
            return;
        }
        spectrumSource ??= host.DesktopSpectrum();
        if (spectrumSource == null)
        {
            c.DesktopSpectrum = "off";
            ShowMessage(host.Loc["toast.spectrum_failed"]);
            return;
        }
        spectrumView ??= new SpectrumView(spectrumSource) { MaxFps = 30 };
        spectrumView.Shape = c.DesktopSpectrumStyle;
        spectrumView.ColorMode = c.DesktopSpectrumColors;
        spectrumView.BarOpacity = c.DesktopSpectrumOpacity;
        spectrumView.Gain = c.SpectrumGain;
        spectrumView.Fall = c.SpectrumFall;
        spectrumView.ShowPeaks = c.SpectrumPeaks;
        spectrumSource.SetBands(c.SpectrumBands);
        spectrumView.Accent = look.Accent;
        spectrumView.Secondary = spectrumSecondary ?? look.Secondary;
        spectrumView.Mirrored = c.SpectrumMirrored;
        spectrumView.Centred = c.SpectrumCentred;
        bool full = c.DesktopSpectrum == "full";
        bool controls = c.DesktopSpectrum == "controls";
        spectrumView.Height = full || controls ? double.NaN : Math.Clamp(c.DesktopSpectrumHeight, 40, 600);
        spectrumView.VerticalAlignment = full || controls ? VerticalAlignment.Stretch : VerticalAlignment.Bottom;
        // behind everything (over the mix, under the window's content), along the foot of the middle, or in the controls
        (spectrumView.Parent as Panel)?.Children.Remove(spectrumView);
        bar.SetSpectrum(null);
        if (full)
        {
            Grid.SetRow(spectrumView, 0);
            Grid.SetRowSpan(spectrumView, 1);
            Panel.SetZIndex(spectrumView, 5);
            scene.Children.Add(spectrumView);
        }
        else if (controls)
        {
            // inside the strip itself, under its buttons (and a touch fainter, so they stay readable)
            Grid.SetRow(spectrumView, 0);
            Grid.SetRowSpan(spectrumView, 1);
            Panel.SetZIndex(spectrumView, 0);
            bar.SetSpectrum(spectrumView);
        }
        else
        {
            // along the foot of the library, above the playback bar
            Grid.SetRow(spectrumView, 1);
            Grid.SetRowSpan(spectrumView, 1);
            Panel.SetZIndex(spectrumView, 0);
            layoutGrid.Children.Insert(0, spectrumView);
        }
        spectrumView.Opacity = controls ? 0.75 : 1;
        spectrumView.Visibility = Visibility.Visible;
        PauseEffects();
    }

    private Color? spectrumSecondary;
    private SparkleSpec? shownSparkles;

    /// <summary>Nothing moves while nobody sees it (hidden, minimized).</summary>
    private void PauseEffects()
    {
        bool away = !IsVisible || WindowState == WindowState.Minimized;
        sparkles.Paused = away;
        if (spectrumView != null && spectrumSource != null)
            spectrumView.Visibility = away ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"What's new": the versions' notes in a card of the window's look.</summary>
    public void ShowWhatsNew(IReadOnlyList<ChangelogRelease> releases, string heading, string sub, string hint, string closeLabel)
    {
        if (settings.IsOpen) settings.Hide();
        WhatsNew.Open(releases, heading, sub, hint, closeLabel, new ChangelogView.Palette(
            look.BackgroundBrush, look.TextBrush, look.SecondaryBrush, look.DimBrush, look.AccentBrush, look.DividerBrush,
            look.Font, look.TitleFont, 1, DesktopLook.R(18)));
    }

    /// <summary>The settings, opened on a tab (the window was made again for a setting).</summary>
    public void OpenSettings(string tab) => settings.Show(look, tab);

    /// <summary>
    /// The tools: edit the song playing's tags; with the app's own library, look for new music, scan the new-music folder
    /// and review what it found (the review opens in the TV mode).
    /// </summary>
    private void ToolsMenu()
    {
        List<DeskMenu.Item> items = new();
        if (host.CanWatchVideos)
        {
            // YouTube (in the TV window; back here when it closes)
            if (host.PlayingSong() is PluginContext playing)
                items.Add(new DeskMenu.Item(host.Loc["desktop.music_video_playing"] + KeyHint(InputAction.ToolMusicVideo), () => host.WatchMusicVideo(playing), "film"));
            items.Add(new DeskMenu.Item(host.Loc["desktop.youtube_tv"] + KeyHint(InputAction.ToolYoutube), host.OpenYoutube, "play"));
            items.Add(DeskMenu.Item.Line);
        }
        if (host.CurrentTrack is TrackInfo now && host.Library.Find(now.Url) is LibTrack song)
            items.Add(new DeskMenu.Item(host.Loc["desktop.edit_tags_playing"] + KeyHint(InputAction.ToolEditPlaying), () => TagEditor.Begin(new[] { song }, false, song.DisplayTitle, look), "settings"));
        // the genres spelled in different ways, joined into one (both players)
        if (items.Count > 0) items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["genres.menu"] + KeyHint(InputAction.ToolGenres), () => Genres.Open(look), "tools"));
        items.Add(new DeskMenu.Item(host.Loc["stats.menu"] + KeyHint(InputAction.ToolStats), OpenStats, "queue_add"));
        if (host.Lyrics.Available)   // (the app's own library: not with MusicBee)
        {
            if (items.Count > 0) items.Add(DeskMenu.Item.Line);
            items.Add(new DeskMenu.Item(host.Loc["settings.scan_now"] + KeyHint(InputAction.ScanLibrary), ScanLibrary, "search"));
            items.Add(new DeskMenu.Item(host.Loc["desktop.inbox_check"] + KeyHint(InputAction.ToolInbox), () =>
            {
                host.Send(new { cmd = "inbox_check" });
                ShowMessage(host.Loc["tools.inbox_looking"]);
            }, "queue_add"));
            items.Add(new DeskMenu.Item(host.Loc["convert.tools"] + KeyHint(InputAction.ToolConvert), () => ConvertMenu.PickFiles(host, look, toolsButton), "queue_add"));
            items.Add(new DeskMenu.Item(host.Loc["review.library_page"] + KeyHint(InputAction.ToolReviewPage), () => Review.Open(look, true), "search"));
            foreach (PopupItem review in host.ReviewItems())
            {
                string waiting = review.Value?.Invoke() ?? "";
                items.Add(new DeskMenu.Item(review.Label + (waiting.Length > 0 ? "  ·  " + waiting : ""), () => Review.Open(look), "queue"));
            }
        }
        // the music moved into place by the folder patterns (Settings › Organizing), after a question with the first places
        if (host.CanOrganize)
        {
            if (items.Count > 0 && items[^1] != DeskMenu.Item.Line) items.Add(DeskMenu.Item.Line);
            items.Add(new DeskMenu.Item(host.Loc["tools.organize_all"] + KeyHint(InputAction.ToolOrganize), () =>
            {
                ShowMessage(host.Loc["desktop.organize_looking"]);
                host.OrganizeAsk(null);
            }, "queue_add"));
            items.Add(new DeskMenu.Item(host.Loc["tools.back"] + KeyHint(InputAction.ToolMoveBack), host.MoveBackAsk, "back"));
            items.Add(new DeskMenu.Item(host.Loc["remove.list"] + KeyHint(InputAction.ToolRemovedList), host.RemovedListAsk, "back"));
        }
        // the albums' videos kept elsewhere (where the video library put them): into their albums' folders
        int away = host.AlbumVideosAway();
        if (away > 0)
        {
            if (items.Count > 0) items.Add(DeskMenu.Item.Line);
            // a list of them, each ticked: untick the ones to leave where they are
            items.Add(new DeskMenu.Item(host.Loc.Format("desktop.videos_home", away), () =>
            {
                IReadOnlyList<(string Id, string Title, string To)> list = host.AlbumVideosAwayList();
                HashSet<string> chosen = new(list.Select(v => v.Id));
                List<PopupItem> rows = new()
                {
                    new PopupItem
                    {
                        Label = host.Loc["desktop.videos_home_go"], Value = () => host.Loc.Format("tools.organize_count", chosen.Count, list.Count),
                        Activate = async () =>
                        {
                            if (chosen.Count == 0) return;
                            ShowMessage(host.Loc["desktop.videos_moving"]);
                            int moved = await host.MoveAlbumVideosHome(chosen.ToList());
                            ShowMessage(host.Loc.Format("desktop.videos_moved", moved));
                            library.Refresh();
                        },
                    },
                    new PopupItem { Label = host.Loc["tools.pick_all"], KeepOpen = true, Activate = () => { foreach (var v in list) chosen.Add(v.Id); } },
                    new PopupItem { Label = host.Loc["tools.pick_none"], KeepOpen = true, Activate = () => chosen.Clear() },
                };
                foreach ((string id, string title, string to) in list)
                    rows.Add(new PopupItem
                    {
                        Label = title + "   →   " + System.IO.Path.GetFileName(to.TrimEnd('\\')), Value = () => chosen.Contains(id) ? "✓" : "",
                        KeepOpen = true, Activate = () => { if (!chosen.Remove(id)) chosen.Add(id); },
                    });
                ShowMenu(host.Loc.Format("desktop.videos_home_confirm", away), rows, 0);
            }, "film"));
        }
        if (host.CanUndoAlbumVideos)
        {
            if (away == 0 && items.Count > 0) items.Add(DeskMenu.Item.Line);
            items.Add(new DeskMenu.Item(host.Loc["desktop.videos_undo"], async () =>
            {
                ShowMessage(host.Loc["desktop.videos_moving"]);
                int back = await host.UndoAlbumVideos();
                ShowMessage(host.Loc.Format("desktop.videos_back", back));
                library.Refresh();
            }, "back"));
        }
        // the videos the media server converted for phones: deleted from here too (Settings › Add-ons › the server)
        if (host.Config.ServerCleanupInTools && host.ConvertedVideosSize() is long size && size > 0)
        {
            items.Add(DeskMenu.Item.Line);
            items.Add(new DeskMenu.Item(host.Loc["server.converted"] + "\t" + MusicSource.FormatSize(size), () =>
            {
                int gone = host.DeleteConvertedVideos();
                ShowMessage(host.Loc.Format("server.converted_gone", gone));
            }, "clear"));
        }
        // the plugins' tools (Find music on Soulseek...)
        List<PopupItem> plugins = host.PluginItems(new PluginContext { Place = "tools" });
        if (plugins.Count > 0)
        {
            if (items.Count > 0) items.Add(DeskMenu.Item.Line);
            foreach (PopupItem p in plugins) items.Add(new DeskMenu.Item(p.Label, p.Activate, "search"));
        }
        // what's new: the changelog
        if (items.Count > 0) items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["whatsnew.menu"] + KeyHint(InputAction.ToolChangelog), host.ShowWhatsNew, "book"));
        DeskMenu.Show(toolsButton, look, items);
    }

    // ---- the streaming services' tabs (their plugins' buttons beside the settings)

    private readonly Dictionary<string, DesktopStream> streams = new();

    private static bool IsStream(string view) => PluginService.StreamPlugin(view) != null;

    private void EnsureStream(string service)
    {
        if (streams.ContainsKey(service) || PluginService.StreamPlugin(service) is not PluginInfo plugin) return;
        DesktopStream one = new(host, look, plugin) { Visibility = Visibility.Collapsed };
        one.Reported += now => host.StreamReport(now);
        streams[service] = one;
        middleGrid.Children.Add(one);
    }

    /// <summary>A button of a service's tab: opens it, or goes back to the library when it is the one open.</summary>
    private void ToggleStream(string service) => SetView(host.Config.DesktopView == service ? "library" : service);

    /// <summary>A control of the app done in a service's page (the bar's buttons, the keys, the control API).</summary>
    public void StreamDo(string service, string command, double value = 0)
    {
        if (streams.TryGetValue(service, out DesktopStream? one)) one.Do(command, value);
    }

    /// <summary>The service's sign-in is forgotten (its cookies); its tab opens and goes to its home page.</summary>
    public void StreamSignOut(string service)
    {
        SetView(service);
        if (streams.TryGetValue(service, out DesktopStream? one)) _ = one.SignOutAsync();
    }

    public void StreamMute(string service, bool on)
    {
        if (streams.TryGetValue(service, out DesktopStream? one)) one.Mute(on);
    }

    /// <summary>The Discord and Last.fm switches (lit when on) and the streaming buttons (shown while their plugins are on).</summary>
    private void PaintToggles()
    {
        discordButton.SetLook(host.Config.DiscordPresence ? look.AccentBrush : look.DimBrush, look.HoverBrush);
        discordMark.Fill = host.Config.DiscordPresence ? look.AccentBrush : look.DimBrush;
        lastFmMark.Fill = host.Config.LastFmScrobble ? look.AccentBrush : look.DimBrush;
        discordButton.ToolTip = host.Loc[host.Config.DiscordPresence ? "desktop.discord_tip_on" : "desktop.discord_tip_off"];
        lastFmButton.SetLook(host.Config.LastFmScrobble ? look.AccentBrush : look.DimBrush, look.HoverBrush);
        lastFmButton.ToolTip = host.Loc[host.Config.LastFmScrobble ? "desktop.lastfm_tip_on" : "desktop.lastfm_tip_off"];
        listenBrainzMark.Fill = host.Config.ListenBrainzScrobble ? look.AccentBrush : look.DimBrush;
        listenBrainzButton.SetLook(host.Config.ListenBrainzScrobble ? look.AccentBrush : look.DimBrush, look.HoverBrush);
        listenBrainzButton.ToolTip = host.Loc[host.Config.ListenBrainzScrobble ? "desktop.listenbrainz_tip_on" : "desktop.listenbrainz_tip_off"];
        // (the icons can be hidden in Settings › Listening; the switches there still work)
        discordButton.Visibility = host.Config.HideDiscordIcon ? Visibility.Collapsed : Visibility.Visible;
        lastFmButton.Visibility = host.Config.HideLastFmIcon ? Visibility.Collapsed : Visibility.Visible;
        listenBrainzButton.Visibility = host.Config.HideListenBrainzIcon ? Visibility.Collapsed : Visibility.Visible;
        PaintStreamButtons();
    }

    /// <summary>A picture used as a shape: filled with the color given to it (an icon that follows the theme).</summary>
    private static System.Windows.Shapes.Rectangle Mark(string uri, double size)
    {
        BitmapImage image = new();
        image.BeginInit();
        image.UriSource = new Uri(uri);
        image.DecodePixelWidth = 96;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return new System.Windows.Shapes.Rectangle { Width = size, Height = size, OpacityMask = new ImageBrush(image) { Stretch = Stretch.Uniform } };
    }

    /// <summary>The picture a streaming plugin brings for its button (a .png in its folder; never outside it).</summary>
    private static ImageSource? PluginIconImage(PluginInfo plugin)
    {
        try
        {
            string icon = plugin.Manifest.Stream!.Icon;
            if (!icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return null;
            string folder = System.IO.Path.GetFullPath(plugin.Folder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            string file = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, icon));
            if (!file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(file)) return null;
            BitmapImage image = new();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(file);
            image.DecodePixelWidth = 64;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>One button per streaming plugin that is on (installed from a .lyraplugin); a plugin removed or switched off closes its tab.</summary>
    private void PaintStreamButtons()
    {
        List<PluginInfo> on = PluginService.StreamPlugins.ToList();
        streamButtons.Children.Clear();
        foreach (PluginInfo plugin in on)
        {
            string id = plugin.Manifest.Id;
            string icon = plugin.Manifest.Stream!.Icon;
            bool open = host.Config.DesktopView == id;
            DeskButton button = new(icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "play" : icon, 17, look.SecondaryBrush, tooltip: plugin.Manifest.Name);
            button.SetLook(open ? look.AccentBrush : look.SecondaryBrush, look.HoverBrush);
            if (PluginIconImage(plugin) is ImageSource picture)   // (the plugin's own picture: its shape, in the bar's colors)
                button.Child = new System.Windows.Shapes.Rectangle
                {
                    Width = 15, Height = 15, Fill = open ? look.AccentBrush : look.SecondaryBrush,
                    OpacityMask = new ImageBrush(picture) { Stretch = Stretch.Uniform },
                };
            button.Click += () => ToggleStream(id);
            streamButtons.Children.Add(button);
        }
        foreach (string gone in streams.Keys.Where(k => on.All(p => !p.Manifest.Id.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            DesktopStream closing = streams[gone];
            streams.Remove(gone);
            middleGrid.Children.Remove(closing);
            closing.Stop();
            if (host.Config.DesktopView == gone) SetView("library");
        }
    }

    /// <summary>A shortcut given to one of the Tools menu's items (blank until set in the Keys tab): that item, as the menu would run it.</summary>
    private bool ToolShortcut(List<InputAction> actions)
    {
        foreach (InputAction a in actions)
        {
            switch (a)
            {
                case InputAction.ToolMusicVideo when host.CanWatchVideos && host.PlayingSong() is PluginContext playing: host.WatchMusicVideo(playing); return true;
                case InputAction.ToolYoutube when host.CanWatchVideos: host.OpenYoutube(); return true;
                case InputAction.ToolEditPlaying when host.CurrentTrack is TrackInfo now && host.Library.Find(now.Url) is LibTrack song:
                    TagEditor.Begin(new[] { song }, false, song.DisplayTitle, look);
                    return true;
                case InputAction.ToolGenres: Genres.Open(look); return true;
                case InputAction.ToolStats: OpenStats(); return true;
                case InputAction.ToolInbox when host.Lyrics.Available:
                    host.Send(new { cmd = "inbox_check" });
                    ShowMessage(host.Loc["tools.inbox_looking"]);
                    return true;
                case InputAction.ToolConvert when host.Lyrics.Available: ConvertMenu.PickFiles(host, look, toolsButton); return true;
                case InputAction.ToolReviewPage when host.Lyrics.Available: Review.Open(look, true); return true;
                case InputAction.ToolOrganize when host.CanOrganize:
                    ShowMessage(host.Loc["desktop.organize_looking"]);
                    host.OrganizeAsk(null);
                    return true;
                case InputAction.ToolMoveBack when host.CanOrganize: host.MoveBackAsk(); return true;
                case InputAction.ToolRemovedList when host.CanOrganize: host.RemovedListAsk(); return true;
                case InputAction.ToolChangelog: host.ShowWhatsNew(); return true;
            }
        }
        return false;
    }

    /// <summary>A booklet was saved: the open album shows its link.</summary>
    public void RefreshOpenAlbum() => library.RefreshOpenAlbum();

    /// <summary>The video's picture became another element (a disc's menu gave way to its movie): taken again.</summary>
    public void RefreshVideoPicture()
    {
        if (videos.Visibility != Visibility.Visible) return;
        videos.Hidden();
        videos.Shown();
    }

    /// <summary>Which moves to undo (the last one, the last few, all of them), beside the tools button; Cancel first.</summary>
    public void AskMoveBack(string title, IReadOnlyList<(string Label, string Detail, Action Run)> choices)
    {
        List<DeskMenu.Item> items = new() { new DeskMenu.Item(title, null), DeskMenu.Item.Line, new DeskMenu.Item(host.Loc["tags.cancel"], null, "clear") };
        foreach (var c in choices)
            items.Add(new DeskMenu.Item(c.Label + (c.Detail.Length > 0 ? "  ·  " + c.Detail : ""), c.Run, "back"));
        Activate();
        DeskMenu.Show(toolsButton, look, items);
    }

    /// <summary>A music source's Find music window (Soulseek...), searching for the text given ("": none yet).</summary>
    public void OpenFindMusic(MusicSource source, string query)
    {
        Activate();
        FindMusic.Open(source, query, look);
    }

    /// <summary>A TV mode menu, here.</summary>
    public void ShowMenu(string title, IReadOnlyList<PopupItem> items, int selected)
    {
        Activate();
        Menu.ShowList(look, title, items, selected);
    }

    /// <summary>A TV mode text box, here.</summary>
    public void AskTextInCard(string title, string initial, Action<string> accept, Action<string>? changed, Action? cancel)
    {
        Activate();
        Menu.ShowText(look, title, initial, accept, changed, cancel);
    }

    /// <summary>The releases a lookup found: the picker opens (its choices go back to the engine as the lookup that asked needs).</summary>
    public void ShowReleasePicker(System.Text.Json.JsonElement found, bool review, string id)
    {
        Activate();
        string group = found.Str("group_id") ?? id;
        ReleasePickerActions actions = review
            ? new ReleasePickerActions(
                mbid => host.Send(new { cmd = "review_choose", id, mbid }),
                (artist, album, source, method) => host.Send(new { cmd = "review_search", id, artist, album, source, method }),
                () => { })
            : new ReleasePickerActions(
                release => host.Send(new { cmd = "mb_choose", group_id = group, release_id = release }),
                (artist, album, source, method) => host.Send(new { cmd = "mb_search", group_id = group, artist, album, source, method }),
                () => host.Send(new { cmd = "mb_skip", group_id = group }));
        ReleasePicker.Open(found, look, actions);
    }

    /// <summary>An artist's panel.</summary>
    public void OpenArtistInfo(string artist)
    {
        Activate();
        ArtistInfo.Open(look, artist, body => ArtistInfoView.Build(ArtistInfo, body, artist));
    }

    /// <summary>The listening stats.</summary>
    public void OpenStats()
    {
        Activate();
        Stats.Open(look, host.Loc["stats.title"], body => StatsView.Build(Stats, body, () => host.LastFmClient));
    }

    /// <summary>The small card to sign in to Last.fm (scrobbling was turned on without a login).</summary>
    public void OpenListenBrainzLogin()
    {
        Activate();
        ListenBrainzLogin.Open(look);
    }

    public void OpenLastFmLogin()
    {
        Activate();
        LastFmLogin.Open(look);
    }

    /// <summary>The media server's window.</summary>
    public void OpenMediaServer(MediaServerLink server)
    {
        Activate();
        MediaServer.Open(server, look);
    }

    /// <summary>The review of new music, over the window (music dropped for review has arrived).</summary>
    public void OpenReview(bool library = false)
    {
        Activate();
        Review.Open(look, library);
    }

    /// <summary>"Move 24 songs to their new places?" with the first of them under it, beside the tools button; Cancel first.</summary>
    public void AskOrganize(string question, string root, IReadOnlyList<string> places, string goText, Action go)
    {
        List<DeskMenu.Item> items = new() { new DeskMenu.Item(question, null) };
        if (root.Length > 0) items.Add(new DeskMenu.Item(root, null));
        foreach (string place in places) items.Add(new DeskMenu.Item("→  " + place, null));
        items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["tags.cancel"], null, "clear"));
        items.Add(new DeskMenu.Item(goText, go, "queue_add"));
        Activate();
        DeskMenu.Show(toolsButton, look, items);
    }

    private string KeyHint(InputAction action) => host.Input.PrimaryKey(action) is string k ? "  (" + k + ")" : "";

    /// <summary>Looks for new music in the library's folders (F5); the new albums show as they're found.</summary>
    private void ScanLibrary()
    {
        if (!host.Lyrics.Available)
        {
            ShowMessage(host.Loc["desktop.scan_standalone"]);
            return;
        }
        host.Send(new { cmd = "scan_library" });
        ShowMessage(host.Loc["desktop.scanning"]);
    }

    private void ThemeMenu()
    {
        string now = host.Config.DesktopTheme;
        List<DeskMenu.Item> items = new();
        items.Add(new DeskMenu.Item(host.Loc["desktop.look_heading"], null));
        foreach (string mode in new[] { "app", "dark", "light" })
        {
            items.Add(new DeskMenu.Item(host.Loc["desktop.look_" + mode] + (now == mode ? "  ✓" : ""), () =>
            {
                host.Config.DesktopTheme = mode;
                host.SaveConfig();
                Restyle();
            }));
        }
        // the mix: the cover blurred behind, its colors over the look
        items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["desktop.set_cover_behind"] + (host.Config.DesktopCoverBehind ? "  ✓" : ""), () =>
        {
            host.Config.DesktopCoverBehind = !host.Config.DesktopCoverBehind;
            host.SaveConfig();
            Restyle();
        }));
        items.Add(new DeskMenu.Item(host.Loc["desktop.set_tint"] + (host.Config.DesktopTint ? "  ✓" : ""), () =>
        {
            host.Config.DesktopTint = !host.Config.DesktopTint;
            host.SaveConfig();
            Restyle();
        }));
        // the control panel (the playback bar): its colors, under their own heading
        items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["desktop.bar_heading"], null));
        string barNow = !host.Config.DesktopBarColors ? "plain" : host.Config.DesktopBarLight ? (host.Config.DesktopBarBright ? "pastel_bright" : "pastel") : host.Config.DesktopBarBright ? "bright" : "deep";
        foreach (string kind in new[] { "deep", "bright", "pastel", "pastel_bright", "plain" })
        {
            string k = kind;
            items.Add(new DeskMenu.Item(host.Loc["desktop.bar_" + kind] + (barNow == kind ? "  ✓" : ""), () =>
            {
                host.Config.DesktopBarColors = k != "plain";
                host.Config.DesktopBarLight = k.StartsWith("pastel");
                host.Config.DesktopBarBright = k is "bright" or "pastel_bright";
                host.SaveConfig();
                Restyle();
            }));
        }
        DeskMenu.Show(themeButton, look, items);
    }

    private void PaintCategories()
    {
        categoryTabs.Children.Clear();
        IReadOnlyList<string> categories = host.Library.Categories;
        if (categories.Count <= 1) return;
        foreach (string c in categories)
        {
            bool on = c == library.Category;
            TextBlock text = new()
            {
                Text = look.Tab(host.Loc["category." + c]),
                Effect = c == library.Category ? look.Glow : null,
                FontSize = 14,
                FontFamily = look.TitleFont,
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = on ? look.TextBrush : look.SecondaryBrush,
            };
            Border underline = new() { Height = 2.5, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 6, 0, 0), Background = on ? look.AccentBrush : Brushes.Transparent };
            StackPanel tab = new() { Margin = new Thickness(10, 8, 10, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            tab.Children.Add(text);
            tab.Children.Add(underline);
            WindowChrome.SetIsHitTestVisibleInChrome(tab, true);
            string category = c;
            tab.MouseLeftButtonUp += (_, _) =>
            {
                library.SetCategory(category);
                PaintCategories();
            };
            categoryTabs.Children.Add(tab);
        }
    }

    // ================================================================ every tenth of a second

    private void Tick()
    {
        if (WindowState == WindowState.Minimized) return;   // (nothing seen: nothing to draw; it catches up when restored)
        // the app's theme changed — or only its accent (the cover's color, with another song): the highlights follow it in any mode
        if (!ReferenceEquals(host.Style, lookFrom) && (look.Mode == "app" || lookFrom == null || lookFrom.Accent != host.Style.Accent)) Restyle();
        bar.Update();
        string? url = host.CurrentTrack?.Url;
        if (url != playingUrl)
        {
            System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
            playingUrl = url;
            library.SetPlaying(url);
            long marked = took.ElapsedMilliseconds;
            queue.SetPlaying(url);
            OnQueueChanged();   // (the song playing moved in the queue)
            if (took.ElapsedMilliseconds > 100)
                CrashLog.Mark($"slow: desktop song change took {took.ElapsedMilliseconds} ms (library {marked} ms, queue {took.ElapsedMilliseconds - marked} ms)");
        }
        if (nowPlaying.Visibility == Visibility.Visible) nowPlaying.Update();
        else if (videos.Visibility == Visibility.Visible) videos.Tick();
        else library.Tick();
        if (categoryTabs.Children.Count != (host.Library.Categories.Count > 1 ? host.Library.Categories.Count : 0)) PaintCategories();
        // a video playing: its poster gives the window its colors (as a song's cover does)
        HtpcVideo.VideoItem? video = host.PlayingVideo;
        string? key = video != null ? "video:" + video.Id : url;
        void Picture(string k, Action<BitmapSource?> done)
        {
            if (!k.StartsWith("video:", StringComparison.Ordinal)) { host.Covers.Request(k, done); return; }
            string? file = video?.Fanart ?? video?.Poster;
            if (string.IsNullOrEmpty(file)) { done(null); return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                BitmapSource? image = null;
                try { image = ImageTools.Decode(System.IO.File.ReadAllBytes(file), 640); }
                catch { /* no picture */ }
                Dispatcher.BeginInvoke(new Action(() => done(image)));
            });
        }
        ApplyTheater(video != null && host.Config.DesktopTheater && host.Config.DesktopView == "videos" && videos.Watching);
        // the picture behind: the cover, or the artist's photo (Settings › Look › Picture behind); blurred as asked
        string backKey = key == null ? "" : key + "|" + host.Config.DesktopBackdropSource + "|" + Math.Round(host.Config.DesktopBlurAmount);
        if (look.CoverBehind && backKey != backdropUrl)
        {
            backdropUrl = backKey;
            if (key == null)
            {
                backdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Motion.DeskMs(600)));
                backdropNext.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Motion.DeskMs(600)));
            }
            else
            {
                string want = backKey;
                void Use(BitmapSource? bmp)
                {
                    if (bmp == null || backdropUrl != want) return;
                    CrossFade(new ImageBrush(Blurred(bmp, host.Config.DesktopBlurAmount)) { Stretch = Stretch.UniformToFill });
                }
                string artist = host.CurrentTrack?.Artist ?? "";
                // a soundtrack: its game's, film's or show's own picture (its wide background first) rather than the artist
                SoundtrackTitle? title = host.CurrentTrack is { Album.Length: > 0 } st ? host.Library.TitleInfoOf(st.Album) : null;
                string? titleArt = title == null ? null
                    : new[] { title.Background, title.Cover }.FirstOrDefault(f => !string.IsNullOrEmpty(f) && System.IO.File.Exists(f));
                if (host.Config.DesktopBackdropSource == "artist" && video == null && titleArt != null)
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        BitmapSource? art = null;
                        try { art = ImageTools.DecodeAny(System.IO.File.ReadAllBytes(titleArt), 640); }
                        catch { /* none */ }
                        Dispatcher.BeginInvoke(new Action(() => { if (art != null) Use(art); else Picture(key, Use); }));
                    });
                else if (host.Config.DesktopBackdropSource == "artist" && video == null && artist.Length > 0)
                    _ = ArtistBackdropAsync(artist, () => backdropUrl == want, bmp => { if (bmp != null) Use(bmp); else Picture(key, Use); });
                else Picture(key, Use);
            }
        }
        if (key != tintUrl)
        {
            tintUrl = key;
            if (key != null) Picture(key, bmp =>
            {
                if (bmp == null || tintUrl != key) return;
                (Color a, Color b) = AlbumPalette.Extract(bmp);
                bar.SetColors(a, b);
                spectrumSecondary = b;
                if (spectrumView != null) spectrumView.Secondary = b;
                if (!look.Tint) return;
                (Color from, Color to) = look.TintColors(a, b);
                if (look.CoverBehind)
                {
                    // over the blurred cover: see-through, so both show
                    from.A = 0xA0;
                    to.A = 0xA0;
                }
                BlendTint(from, to);
            });
        }
    }

    /// <summary>Theater mode: the window goes black around the video (its colors, its particles), and back.</summary>
    private void ApplyTheater(bool on)
    {
        if (on == theaterOn) return;
        theaterOn = on;
        theaterShade.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, Motion.DeskMs(on ? 700 : 500)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        bar.Theater = on;
        tintUrl = null;   // (the bar's colors again)
    }

    /// <summary>The artist's wide picture (their chosen background, or a fan art; else their photo) for behind the window.</summary>
    private async System.Threading.Tasks.Task ArtistBackdropAsync(string artist, Func<bool> stillWanted, Action<BitmapSource?> done)
    {
        BitmapSource? picture = null;
        try
        {
            string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
            ArtistData? data = await host.Artists.GetAsync(artist, language, host.Config.AudioDbKey);
            picture = data?.Background ?? data?.Fanart.FirstOrDefault() ?? data?.Thumb;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("desktop backdrop (artist): " + ex.Message);
        }
        if (stillWanted()) done(picture);
    }

    /// <summary>How blurred the picture behind is, 0 (sharp) to 100: a smaller picture and a wider blur as it goes up.</summary>
    private static BitmapSource Blurred(BitmapSource picture, double amount)
    {
        double p = Math.Clamp(amount, 0, 100) / 100;
        if (p < 0.02) return picture;
        int size = (int)Math.Round(320 - p * 272);   // (320 px … 48 px)
        double radius = 2 + p * 8;                     // (2 … 10)
        return BlurredOnce(picture, size, radius);
    }

    /// <summary>The cover blurred once into a small picture (96 px), which the window stretches smoothly: it looks the
    /// same as a live blur of radius 60 at a fraction of the cost (nothing is blurred again while the window draws).</summary>
    private static BitmapSource BlurredOnce(BitmapSource cover, int n = 96, double radius = 9)
    {
        try
        {
            int edge = (int)Math.Ceiling(radius * 1.5);
            Image picture = new() { Source = cover, Stretch = Stretch.UniformToFill, Width = n + 2 * edge, Height = n + 2 * edge, Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian } };
            Canvas room = new() { Width = n, Height = n, ClipToBounds = true };
            Canvas.SetLeft(picture, -edge);
            Canvas.SetTop(picture, -edge);
            room.Children.Add(picture);
            room.Measure(new Size(n, n));
            room.Arrange(new Rect(0, 0, n, n));
            room.UpdateLayout();
            RenderTargetBitmap small = new(n, n, 96, 96, PixelFormats.Pbgra32);
            small.Render(room);
            small.Freeze();
            return small;
        }
        catch
        {
            return cover;
        }
    }

    /// <summary>The new cover fades in over the old one (slowly, so the window's colors change gently).</summary>
    private void CrossFade(Brush next)
    {
        TimeSpan time = TimeSpan.FromMilliseconds(1100);
        CubicEase ease = new() { EasingMode = EasingMode.EaseInOut };
        // the layer shown stays below; the other one takes the new cover and comes up over it
        Border shown = backdropNext.Opacity >= backdrop.Opacity ? backdropNext : backdrop;
        Border incoming = ReferenceEquals(shown, backdrop) ? backdropNext : backdrop;
        double now = shown.Opacity;   // (kept as it is shown: clearing its animation alone would drop it to its base value)
        shown.BeginAnimation(OpacityProperty, null);
        shown.Opacity = now;
        Panel.SetZIndex(shown, 0);
        Panel.SetZIndex(incoming, 1);
        incoming.Background = next;
        DoubleAnimation up = new(0, 1, time) { EasingFunction = ease };
        up.Completed += (_, _) =>
        {
            // (the old one hidden under it, ready for the next song)
            shown.BeginAnimation(OpacityProperty, null);
            shown.Opacity = 0;
        };
        incoming.BeginAnimation(OpacityProperty, up);
    }

    /// <summary>The cover's colors blend from the last song's into this one's.</summary>
    private void BlendTint(Color from, Color to)
    {
        TimeSpan time = TimeSpan.FromMilliseconds(1100);
        CubicEase ease = new() { EasingMode = EasingMode.EaseInOut };
        bool first = tintLayer.Opacity < 0.01;
        if (first)
        {
            tintFrom.Color = from;
            tintTo.Color = to;
        }
        else
        {
            tintFrom.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(from, time) { EasingFunction = ease });
            tintTo.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, time) { EasingFunction = ease });
        }
        tintLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Motion.DeskMs(600)));
    }

    /// <summary>A short message at the foot of the window (what was played, added...).</summary>
    public void ShowMessage(string text)
    {
        toastText.Text = text;
        toastGlass?.Snapshot();
        toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Motion.DeskMs(160)));
        toastTimer.Stop();
        toastTimer.Start();
    }

    // ================================================================ keys

    /// <summary>A key pressed in the video's full screen window that the video didn't use.</summary>
    public void ForwardKey(KeyEventArgs e) => OnKey(this, e);

    private void OnKey(object sender, KeyEventArgs e)
    {
        ReleaseHiddenFocus();
        // Ctrl+Shift+C: every open card (settings, tags, review...) back to the middle of the window
        if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (DeskFloat.CenterAll()) ShowMessage(host.Loc["desktop.centered"]);
            e.Handled = true;
            return;
        }
        // a menu open (Remove from Library's, any other): Esc closes it, and only it
        if (e.Key == Key.Escape && DeskMenu.CloseOpen())
        {
            e.Handled = true;
            return;
        }
        bool typing = searchText.IsKeyboardFocusWithin || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;   // (the search, or a name being typed)
        // the lyrics editor without the keyboard focus (a line's text box gone, a click elsewhere): its keys go to it anyway
        if (LyricsEditor.IsOpen && !LyricsEditor.IsKeyboardFocusWithin)
        {
            LyricsEditor.TakeKey(e);
            return;
        }
        // the modes' shortcuts work whatever is open (an editor, the settings, a menu): they were ignored there before
        if (!(settings.IsOpen && settings.CapturingKey))
        {
            Key modeKey = e.Key == Key.System ? e.SystemKey : e.Key;
            if (!InputMap.IsModifierKey(modeKey))
            {
                List<InputAction> modeActions = host.Input.ForKey(InputMap.KeyString(modeKey, Keyboard.Modifiers));
                bool plainLetter = Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift;
                if (!(typing && plainLetter))
                {
                    if (modeActions.Contains(InputAction.TvMode)) { e.Handled = true; host.SwitchToTv(); return; }
                    if (modeActions.Contains(InputAction.MiniPlayer)) { e.Handled = true; host.SwitchToMini(); return; }
                    if (modeActions.Contains(InputAction.DesktopMode)) { e.Handled = true; return; }   // (already here)
                }
            }
        }
        // the left panel's search being typed in: Esc closes it (before anything else)
        if (e.Key == Key.Escape && library.FilterSearchActive)
        {
            library.CloseFilterSearch();
            e.Handled = true;
            return;
        }
        // choosing a picture (an artist's photo or background): Esc closes it first
        if (DeskPicturePicker.IsOpen)
        {
            if (e.Key == Key.Escape) DeskPicturePicker.CloseShown();
            e.Handled = true;
            return;
        }
        // a picture shown over everything (the open album's cover): Esc closes it first, and nothing under it gets the key
        if (DeskPictureView.IsOpen)
        {
            if (e.Key == Key.Escape) DeskPictureView.CloseShown();
            e.Handled = true;
            return;
        }
        // a TV menu shown here (a setting from More): Esc goes back or closes it, whatever has the focus
        if (Menu.IsOpen)
        {
            if (e.Key == Key.Escape) { Menu.Cancel(); e.Handled = true; }
            return;
        }
        // Esc closes whichever card is open, even while the keyboard is down in the library behind it (they float now)
        if (e.Key == Key.Escape && (TagEditor.IsOpen || LyricsEditor.IsOpen || Genres.IsOpen || Equalizer.IsOpen || FindMusic.IsOpen || MediaServer.IsOpen || LastFmLogin.IsOpen || ListenBrainzLogin.IsOpen || ArtistInfo.IsOpen || Stats.IsOpen || ReleasePicker.IsOpen))
        {
            if (ReleasePicker.IsOpen) ReleasePicker.Close();
            else if (TagEditor.IsOpen) TagEditor.Close();
            else if (LyricsEditor.IsOpen) LyricsEditor.Close();
            else if (Genres.IsOpen) Genres.Close();
            else if (Equalizer.IsOpen) Equalizer.Close();
            else if (FindMusic.IsOpen) FindMusic.Close();
            else if (ArtistInfo.IsOpen) ArtistInfo.Close();
            else if (Stats.IsOpen) Stats.Close();
            else if (LastFmLogin.IsOpen) LastFmLogin.Close();
            else if (ListenBrainzLogin.IsOpen) ListenBrainzLogin.Close();
            else MediaServer.Close();
            e.Handled = true;
            return;
        }
        if (TagEditor.IsOpen || Equalizer.IsOpen || LyricsEditor.IsOpen || Genres.IsOpen || Review.IsOpen || FindMusic.IsOpen || MediaServer.IsOpen || LastFmLogin.IsOpen || ListenBrainzLogin.IsOpen || ArtistInfo.IsOpen || Stats.IsOpen || ReleasePicker.IsOpen || Menu.IsOpen || Booklet.IsOpen || WhatsNew.IsOpen) return;   // (they take their own keys: typing, Ctrl+S)
        if (settings.IsOpen)
        {
            if (settings.CapturingKey)
            {
                // (a shortcut being chosen: the settings take the key)
                settings.CaptureKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
                e.Handled = true;
                return;
            }
            // Esc backs out a step at a time (a shortcut being chosen, then the search), and closes it at the last one
            if (e.Key == Key.Escape) { if (!settings.GoBack()) settings.Hide(); e.Handled = true; }
            return;
        }
        ModifierKeys mods = Keyboard.Modifiers;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        // the customizable shortcuts (the TV mode's Settings › Controls, or the desktop settings' Keys tab)
        List<InputAction> actions = InputMap.IsModifierKey(key) ? new() : host.Input.ForKey(InputMap.KeyString(key, mods));
        if (typing && actions.Contains(InputAction.SearchLyricsToggle))
        {
            ToggleLyricsSearch();
            e.Handled = true;
            return;
        }
        if (actions.Contains(InputAction.Search))
        {
            if (host.Config.DesktopView != "videos") SetView("library");   // (the Videos tab: the search finds videos)
            OpenSearch(true, focus: true);
            e.Handled = true;
            return;
        }
        if (actions.Contains(InputAction.DesktopMode) && !actions.Contains(InputAction.TvMode))
        {
            e.Handled = true;   // (already in the desktop mode: its shortcut doesn't go back to the TV mode any more)
            return;
        }
        if (actions.Contains(InputAction.TvMode))
        {
            host.SwitchToTv();
            e.Handled = true;
            return;
        }
        if (actions.Contains(InputAction.ScanLibrary) && !typing)
        {
            ScanLibrary();
            e.Handled = true;
            return;
        }
        if (!typing && ToolShortcut(actions))
        {
            e.Handled = true;
            return;
        }
        if (actions.Contains(InputAction.MiniPlayer) && !typing)
        {
            host.SwitchToMini();
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract or Key.D0 or Key.NumPad0 && !typing)
        {
            Zoom(e.Key is Key.OemPlus or Key.Add ? 1 : e.Key is Key.OemMinus or Key.Subtract ? -1 : 0);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.D1 && mods == ModifierKeys.Control) { SetView("library"); e.Handled = true; }
        else if (e.Key == Key.D2 && mods == ModifierKeys.Control) { SetView("nowplaying"); e.Handled = true; }
        else if (e.Key == Key.D3 && mods == ModifierKeys.Control) { SetView("videos"); e.Handled = true; }
        else if (videos.Visibility == Visibility.Visible && !typing && videos.HandleKey(e.Key)) e.Handled = true;   // (Space, the arrows, Esc, F)
        else if (e.Key == Key.Q && mods == ModifierKeys.Control) { SetQueueOpen(!QueueOpenHere); e.Handled = true; }
        else if (typing) return;
        else if (QueueOpenHere && queue.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, mods)) e.Handled = true;   // (the open playlist: Delete, Alt+Up/Down)
        else if (library.Visibility == Visibility.Visible && library.HandleKey(e.Key, mods)) e.Handled = true;   // (the arrows, Page Up/Down, Enter)
        else if (e.Key == Key.Space && mods == ModifierKeys.None)
        {
            host.TogglePlayPause();
            e.Handled = true;
        }
        else if (actions.Count > 0 && DesktopAction(actions)) e.Handled = true;
    }

    /// <summary>The Keys tab's playing shortcuts (volume, next, previous, stop, shuffle, repeat) and Ctrl+Z / Ctrl+Alt+Z.</summary>
    private bool DesktopAction(List<InputAction> actions)
    {
        if (actions.Contains(InputAction.DeskVolumeUp)) host.SetVolume(Math.Min(1, host.Player.Volume + 0.05));
        else if (actions.Contains(InputAction.DeskVolumeDown)) host.SetVolume(Math.Max(0, host.Player.Volume - 0.05));
        else if (actions.Contains(InputAction.DeskNext)) host.PlayerAction(InputAction.NextTrack);
        else if (actions.Contains(InputAction.DeskPrev)) host.PlayerAction(InputAction.PrevTrack);
        else if (actions.Contains(InputAction.DeskStop)) host.StopPlayback();
        else if (actions.Contains(InputAction.DeskShuffle)) host.PlayerAction(InputAction.ToggleShuffle);
        else if (actions.Contains(InputAction.DeskRepeat)) host.PlayerAction(InputAction.CycleRepeat);
        else if (actions.Contains(InputAction.DeskUndo)) host.UndoLastTagChange(false);
        else if (actions.Contains(InputAction.DeskRedo)) host.UndoLastTagChange(true);
        else if (actions.Contains(InputAction.DeskSettings))
        {
            if (settings.IsOpen) settings.Hide();
            else settings.Show(look, null);
        }
        else return false;
        return true;
    }

    /// <summary>Ctrl + / Ctrl − / Ctrl 0 (and Ctrl + wheel): the album covers and video posters bigger, smaller, or back to
    /// their size — 10% a step, from 60% to 180%.</summary>
    private void Zoom(int step)
    {
        double now = Math.Clamp(host.Config.DesktopZoom, 0.6, 1.8);
        double next = step == 0 ? 1.0 : Math.Clamp(Math.Round((now + step * 0.1) * 10) / 10, 0.6, 1.8);
        if (Math.Abs(next - now) < 0.001 && step != 0) return;
        host.Config.DesktopZoom = next;
        host.SaveConfig();
        library.ApplyZoom();
        if (videos.Visibility == Visibility.Visible) videos.RefreshTiles();
        ShowMessage(host.Loc.Format("desktop.zoom", (int)Math.Round(next * 100)));
    }

    /// <summary>A text box that kept the keyboard after its card closed (the review's, a tag editor's, a name being typed in
    /// a window now gone): the window takes the keys back — else typing a letter to jump to an artist did nothing.</summary>
    private void ReleaseHiddenFocus()
    {
        // (nothing has the keyboard — a card closed and let go of it: the letters typed went nowhere, so typing to jump to an
        // artist did nothing after an import. The window takes it, and the letter that follows comes here.)
        if (Keyboard.FocusedElement == null && IsActive) Focus();
        if (Keyboard.FocusedElement is FrameworkElement f && (!f.IsVisible || !ReferenceEquals(Window.GetWindow(f), this))
            && f is System.Windows.Controls.Primitives.TextBoxBase)
        {
            Keyboard.ClearFocus();
            Focus();
        }
    }

    /// <summary>Letters typed (not in the search, the library shown): jump to the artist whose name starts with them.</summary>
    private void OnTextTyped(object sender, TextCompositionEventArgs e)
    {
        ReleaseHiddenFocus();
        if (searchText.IsKeyboardFocusWithin || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase || settings.IsOpen || TagEditor.IsOpen || Equalizer.IsOpen || LyricsEditor.IsOpen || Genres.IsOpen || Review.IsOpen || FindMusic.IsOpen || MediaServer.IsOpen || LastFmLogin.IsOpen || ListenBrainzLogin.IsOpen || Menu.IsOpen || Booklet.IsOpen || host.Config.DesktopView != "library") return;
        if (Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        string text = e.Text;
        if (text.Length != 1 || !char.IsLetterOrDigit(text[0])) return;
        if (library.TypeAhead(text[0])) e.Handled = true;
    }

    private void ToggleLyricsSearch()
    {
        if (!host.Lyrics.Available) return;
        host.Lyrics.Toggle();
        PaintSearchMode();
        library.LyricsModeChanged();
        searchText.Focus();
    }

    // ================================================================ place, size, maximized

    private void PlaceFromConfig()
    {
        AppConfig c = host.Config;
        Rect work = SystemParameters.WorkArea;
        double w = c.DesktopWidth > 0 ? c.DesktopWidth : Math.Min(1360, work.Width - 80);
        double h = c.DesktopHeight > 0 ? c.DesktopHeight : Math.Min(860, work.Height - 80);
        Width = Math.Max(MinWidth, w);
        Height = Math.Max(MinHeight, h);
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        bool placed = c.DesktopLeft is double l && c.DesktopTop is double t
                      && l + 100 > vl && l < vl + vw - 100 && t > vt - 20 && t < vt + vh - 100;
        if (placed)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = c.DesktopLeft!.Value;
            Top = c.DesktopTop!.Value;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (c.DesktopMaximized) WindowState = WindowState.Maximized;
    }

    private void RememberPlace()
    {
        AppConfig c = host.Config;
        c.DesktopMaximized = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Normal || !IsVisible) return;
        c.DesktopLeft = Math.Round(Left);
        c.DesktopTop = Math.Round(Top);
        c.DesktopWidth = Math.Round(ActualWidth);
        c.DesktopHeight = Math.Round(ActualHeight);
    }

    /// <summary>Maximized, a window without Windows' frame goes past the screen's edges: the content stays inside.</summary>
    private void FitMaximized()
    {
        bool max = WindowState == WindowState.Maximized;
        Thickness edge = SystemParameters.WindowResizeBorderThickness;
        // (the window is held inside the work area while maximized, see WndProc: no margin needed, and no edge to resize)
        root.Margin = new Thickness(0);
        if (WindowChrome.GetWindowChrome(this) is WindowChrome chrome) chrome.ResizeBorderThickness = max ? new Thickness(0) : new Thickness(6);
        maxButton.SetKind(max ? "restore" : "maximize", look.SecondaryBrush);
        maxButton.ToolTip = host.Loc[max ? "desktop.restore" : "desktop.maximize"];
        RememberPlace();
    }
}
