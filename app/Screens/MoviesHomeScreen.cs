using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcVideo;
using HtpcVideo.Ui;

namespace HtpcPlayer.Screens;

/// <summary>What the Media Center home screen needs from the app.</summary>
public interface IMoviesHomeHost
{
    VideoLibrary VideoLibrary { get; }

    /// <summary>Opens the library on a tab: continue, movies, shows, anime, discs, collections, tags, other ("" = as it was; "search").</summary>
    void OpenVideoTab(string tab);

    /// <summary>Plays (or asks: resume / start over / which part).</summary>
    void PlayVideo(VideoItem item);

    /// <summary>The video's options menu (the same as in the library).</summary>
    void VideoMenu(VideoItem item);

    /// <summary>A video keeps playing in the background (Back with "keep playing" on).</summary>
    bool VideoPlaying { get; }

    /// <summary>The video playing in the background, full screen again.</summary>
    void ShowVideo();
}

/// <summary>
/// Media Center' home screen, its own look (not the music player's menu): the backdrop of a film fills the screen; its title, details and story sit over it; under them, a row of destinations (the library's categories, search,
/// settings) and shelves of posters — Continue watching, Recently added, Favorites, Unwatched films. Moving onto a poster
/// brings its backdrop and story up; A plays it.
/// </summary>
public sealed class MoviesHomeScreen : ScreenPage, IHoldBar
{
    private sealed record NavEntry(string Id, string Label, Action Activate);
    private sealed record Shelf(string Title, List<VideoItem> Items);

    // the shelves' look: "standard" (posters only) or "bold" (bigger posters with their titles, on a panel)
    private bool Bold => Host.Config.MoviesShelfStyle == "bold";
    private double CardW => Bold ? 172 : 150;
    private double CardH => Bold ? 258 : 225;
    private double CardGap => Bold ? 22 : 18;
    private double CaptionH => Bold ? 30 : 0;

    /// <summary>The home screen's buttons that can be turned off, as (id, label key or text).</summary>
    public static readonly string[] NavIds = { "library", "favorites", "movies", "shows", "anime", "discs", "collections", "tags", "other", "search", "exit" };

    private readonly IMoviesHomeHost movies;

    // backdrop: two pictures cross-fading
    private readonly Image backA = new() { Stretch = Stretch.UniformToFill, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
    private readonly Image backB = new() { Stretch = Stretch.UniformToFill, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
    private bool frontIsA;
    private string? backPath;
    private int backVersion;

    // top bar
    private readonly TextBlock appName = new() { FontSize = 26, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border appDot = new() { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock clock = new() { FontSize = 26, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    // the film in front
    private readonly Grid heroArea = new() { ClipToBounds = true };
    private readonly StackPanel hero = new() { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 28) };
    private readonly TextBlock kicker = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock heroTitle = new() { FontSize = 60, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 160, LineHeight = 70 };
    private readonly TextBlock heroMeta = new() { FontSize = 18, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock heroPlot = new() { FontSize = 17, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 78, LineHeight = 25 };

    // destinations
    private readonly StackPanel navPanel = new() { Orientation = Orientation.Horizontal };
    // all the buttons always fit: the row shrinks when there are too many for the screen
    private readonly Viewbox navFit = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 26) };
    private readonly Grid brand = new();
    private readonly List<Border> pills = new();
    private readonly List<TextBlock> pillTexts = new();

    // shelves
    private readonly TextBlock shelfTitle = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly StackPanel shelfNames = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border shelfViewport = new() { ClipToBounds = true };
    private readonly Border shelfPanel = new();   // "bold" shelves: a dark glass panel behind the shelf
    private readonly Border shelfAccent = new() { Width = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 4, 12, 4) };
    private readonly StackPanel shelfRow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(SidePad, 0, 0, 10) };

    // room around the posters inside the clipped row, so the chosen one (a little bigger, with its frame) is never cut
    // = the page's side margin: the row reaches the screen's edges, so nothing is cut before it gets there
    private const double SidePad = 76;
    private readonly TranslateTransform shelfShift = new();
    private double shelfOffset;
    /// <summary>
    /// Holds the row without clipping it: a panel arranged narrower than its posters is cut at that width (and the cut
    /// moves with the row when it slides), so the row sits on a canvas, which lets it be as wide as it needs.
    /// </summary>
    private readonly Canvas shelfCanvas = new();
    private readonly List<(Grid Box, Border Outline, ScaleTransform Scale)> cards = new();

    // holding Back: a bar fills along the bottom, then the mini player opens
    private readonly Border holdBar = new() { Height = 5, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Point(0, 0.5) };
    private readonly ScaleTransform holdScale = new(0, 1);

    private readonly DispatcherTimer rotateTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer clockTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly DispatcherTimer heroDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };

    private List<NavEntry> nav = new();
    private List<Shelf> shelves = new();
    private List<VideoItem> featured = new();
    private int featuredIndex;
    private int zone = -1;          // -1: the destinations; 0..: a shelf
    private int navIndex;
    private int shelfIndex;
    private readonly Dictionary<int, int> shelfCursor = new();
    private bool shown;
    private Grid? shelfHeadRef;

    private VideoLibrary Lib => movies.VideoLibrary;

    public MoviesHomeScreen(IScreenHost host, IMoviesHomeHost movies) : base(host)
    {
        this.movies = movies;
        ClipToBounds = true;
        Background = Brushes.Black;

        backA.RenderTransform = new ScaleTransform(1, 1);
        backB.RenderTransform = new ScaleTransform(1, 1);
        Children.Add(backA);
        Children.Add(backB);

        // the backdrop darkens to the left (the text) and to the bottom (the shelves)
        Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xF0, 0, 0, 0), 0), new(Color.FromArgb(0xB0, 0, 0, 0), 0.38), new(Color.FromArgb(0x10, 0, 0, 0), 0.8),
            }, new Point(0, 0.5), new Point(1, 0.5)),
        });
        Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x90, 0, 0, 0), 0), new(Color.FromArgb(0x00, 0, 0, 0), 0.18), new(Color.FromArgb(0x00, 0, 0, 0), 0.42),
                new(Color.FromArgb(0xD8, 0, 0, 0), 0.72), new(Color.FromArgb(0xF8, 0, 0, 0), 1),
            }, new Point(0.5, 0), new Point(0.5, 1)),
        });

        Grid content = new() { Margin = new Thickness(76, 40, 76, 70) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid top = new();
        StackPanel brandRow = new() { Orientation = Orientation.Horizontal };
        brandRow.Children.Add(appDot);
        brandRow.Children.Add(appName);
        brand.Children.Add(brandRow);
        top.Children.Add(brand);
        top.Children.Add(clock);
        content.Children.Add(top);

        hero.Children.Add(kicker);
        hero.Children.Add(heroTitle);
        hero.Children.Add(heroMeta);
        hero.Children.Add(heroPlot);
        // a soft shadow keeps the text readable over a bright backdrop
        hero.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 0, Opacity = 0.85, Color = Colors.Black };
        heroArea.Children.Add(hero);
        heroArea.SizeChanged += (_, _) => FitHero();
        Grid.SetRow(heroArea, 1);
        content.Children.Add(heroArea);

        navFit.Child = navPanel;
        Grid.SetRow(navFit, 2);
        content.Children.Add(navFit);

        // the shelf: its name (and the others' names on the right), then the posters; in the "bold" look on a panel
        Grid shelfArea = new();
        shelfArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shelfArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRowSpan(shelfPanel, 2);
        shelfArea.Children.Add(shelfPanel);
        Grid shelfHead = new() { Margin = new Thickness(0, 0, 0, 2) };
        StackPanel titleRow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        titleRow.Children.Add(shelfAccent);
        titleRow.Children.Add(shelfTitle);
        shelfHead.Children.Add(titleRow);
        shelfHead.Children.Add(shelfNames);
        shelfArea.Children.Add(shelfHead);
        shelfRow.RenderTransform = shelfShift;
        Canvas.SetLeft(shelfRow, 0);
        Canvas.SetBottom(shelfRow, 0);
        shelfCanvas.Children.Add(shelfRow);
        shelfViewport.Child = shelfCanvas;
        shelfViewport.Margin = new Thickness(-SidePad, 0, -SidePad, 0);   // the row still lines up with the text
        Grid.SetRow(shelfViewport, 1);
        shelfArea.Children.Add(shelfViewport);
        Grid.SetRow(shelfArea, 3);
        Grid.SetRowSpan(shelfArea, 2);
        content.Children.Add(shelfArea);
        shelfHeadRef = shelfHead;
        Children.Add(content);
        holdBar.RenderTransform = holdScale;
        Children.Add(holdBar);

        rotateTimer.Tick += (_, _) =>
        {
            if (zone >= 0 || featured.Count < 2) return;
            featuredIndex = (featuredIndex + 1) % featured.Count;
            ShowHero(featured[featuredIndex], FeaturedKicker(featured[featuredIndex]));
        };
        clockTimer.Tick += (_, _) => UpdateClock();
        heroDelay.Tick += (_, _) =>
        {
            heroDelay.Stop();
            if (zone >= 0 && CurrentItem() is VideoItem item) ShowHero(item, shelves[zone].Title);
        };
        SizeChanged += (_, _) => ScrollShelf(false, true);
        Lib.Changed += () => { if (shown) DataChanged(); };
        Restyle();
    }

    // ================================================================ showing

    public override void OnShow()
    {
        shown = true;
        Restyle();
        DataChanged();
        UpdateClock();
        clockTimer.Start();
        rotateTimer.Start();
    }

    public override void OnHide()
    {
        shown = false;
        clockTimer.Stop();
        rotateTimer.Stop();
        heroDelay.Stop();
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        brand.Visibility = Host.Config.MoviesHomeTitle ? Visibility.Visible : Visibility.Collapsed;
        ApplyShelfLook();
        appName.Text = AppMode.Name;
        appName.FontFamily = style.TitleFont;
        appName.Foreground = Brushes.White;
        appDot.Background = style.AccentBrush;
        clock.FontFamily = style.Font;
        clock.FontWeight = FontWeights.Light;
        clock.Foreground = new SolidColorBrush(Color.FromArgb(0xD0, 255, 255, 255));

        kicker.FontFamily = style.Font;
        kicker.Foreground = style.AccentBrush;
        heroTitle.FontFamily = style.TitleFont;
        heroTitle.Foreground = Brushes.White;
        heroMeta.FontFamily = style.Font;
        heroMeta.Foreground = new SolidColorBrush(Color.FromArgb(0xD8, 255, 255, 255));
        heroPlot.FontFamily = style.Font;
        heroPlot.Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 255, 255, 255));
        shelfTitle.FontFamily = style.TitleFont;
        shelfTitle.Foreground = Brushes.White;
        foreach (TextBlock t in pillTexts) t.FontFamily = style.Font;
        UpdatePills();
        UpdateShelfNames();
        UpdateCards(false);
    }

    /// <summary>The shelves' look: standard (posters on the backdrop) or bold (bigger posters with titles, on a panel).</summary>
    private void ApplyShelfLook()
    {
        bool bold = Bold;
        shelfViewport.Height = CardH + CaptionH + (bold ? 56 : 46);
        shelfTitle.FontSize = bold ? 30 : 22;
        shelfTitle.FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold;
        shelfAccent.Visibility = bold ? Visibility.Visible : Visibility.Collapsed;
        shelfAccent.Background = Host.Style.AccentBrush;
        shelfPanel.Visibility = bold ? Visibility.Visible : Visibility.Collapsed;
        shelfPanel.Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x08, 0x08, 0x0C));
        shelfPanel.BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        shelfPanel.BorderThickness = new Thickness(1);
        shelfPanel.CornerRadius = new CornerRadius(16);
        shelfPanel.Margin = new Thickness(-22, -14, -22, -6);
        if (shelfHeadRef != null) shelfHeadRef.Margin = new Thickness(0, 0, 0, bold ? 4 : 2);
    }

    private string CardTitle(VideoItem item)
    {
        string titles = Lib.Settings.Titles;
        if (!item.IsSeries) return item.TitleFor(titles);
        VideoShow? show = Lib.ShowOf(item);
        return VideoSettings.Combine(!string.IsNullOrWhiteSpace(show?.DisplayName) ? show!.DisplayName! : item.Show ?? item.Title, show?.OriginalName, titles);
    }

    public void BeginHoldVisual(int ms)
    {
        holdBar.Background = Host.Style.AccentBrush;
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        holdScale.ScaleX = 0;
        holdBar.BeginAnimation(OpacityProperty, null);
        holdBar.Opacity = 1;
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)));
    }

    public void EndHoldVisual()
    {
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        holdScale.ScaleX = 0;
        holdBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)));
    }

    private void UpdateClock() => clock.Text = DateTime.Now.ToString("t", CultureInfo.CurrentCulture);

    public override void DataChanged()
    {
        List<VideoItem> all = Lib.Items.Where(i => !i.Missing && i.Extra == null).ToList();   // a show's extras stay inside the show
        string? keepShelf = zone >= 0 && zone < shelves.Count ? shelves[zone].Title : null;

        BuildNav(all);
        BuildShelves(all);

        featured = all.Where(i => i.InProgress).OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue)
            .Concat(all.Where(i => !i.Watched && i.EffectiveKind != VideoKind.Other).OrderByDescending(i => i.Added))
            .Where(i => !string.IsNullOrEmpty(i.Fanart) || !string.IsNullOrEmpty(i.Poster))
            .DistinctBy(i => i.IsSeries ? "show:" + i.Show : i.Id)
            .Take(8).ToList();
        featuredIndex = Math.Min(featuredIndex, Math.Max(0, featured.Count - 1));

        zone = keepShelf != null ? shelves.FindIndex(s => s.Title == keepShelf) : -1;
        if (zone < 0 && keepShelf != null) zone = shelves.Count > 0 ? 0 : -1;
        navIndex = Math.Clamp(navIndex, 0, Math.Max(0, nav.Count - 1));
        shelfIndex = zone >= 0 ? zone : Math.Clamp(shelfIndex, 0, Math.Max(0, shelves.Count - 1));

        ShowShelf(false);
        UpdatePills();
        if (zone >= 0 && CurrentItem() is VideoItem item) ShowHero(item, shelves[zone].Title);
        else if (featured.Count > 0) ShowHero(featured[featuredIndex], FeaturedKicker(featured[featuredIndex]));
        else ShowEmpty();
        Host.RefreshHints();
    }

    private void BuildNav(List<VideoItem> all)
    {
        List<string> off = Host.Config.MoviesHiddenHome;
        nav = new List<NavEntry>();
        if (movies.VideoPlaying) nav.Add(new NavEntry("nowwatching", "▶  " + L("mini.m_now_watching"), movies.ShowVideo));   // back to the video
        void Add(string id, string label, Action activate)
        {
            if (!off.Contains(id)) nav.Add(new NavEntry(id, label, activate));
        }
        Add("library", VideoText.T("vid.title_movies", "Library"), () => movies.OpenVideoTab(""));
        void Tab(string key, string label, Func<VideoItem, bool> has)
        {
            if (all.Any(has)) Add(key, label, () => movies.OpenVideoTab(key));
        }
        Tab("favorites", VideoText.T("vid.tab_favorites", "Favorites"), i => i.Favorite);
        Tab("movies", VideoText.T("vid.tab_movies", "Movies"), i => i.EffectiveKind == VideoKind.Movie);
        Tab("shows", VideoText.T("vid.tab_shows", "TV shows"), i => i.EffectiveKind == VideoKind.Episode);
        Tab("anime", VideoText.T("vid.tab_anime", "Anime"), i => i.EffectiveKind == VideoKind.Anime);
        Tab("discs", VideoText.T("vid.tab_discs", "Discs"), i => i.EffectiveKind == VideoKind.Disc);
        Tab("collections", VideoText.T("vid.tab_collections", "Collections"), i => !string.IsNullOrWhiteSpace(i.Collection));
        Tab("tags", VideoText.T("vid.tab_tags", "Groups"), i => i.Tags.Count > 0);
        Tab("other", VideoText.T("vid.tab_other", "Other videos"), i => i.EffectiveKind == VideoKind.Other);
        Add("search", VideoText.T("vid.search", "Search…").TrimEnd('…'), () => movies.OpenVideoTab("search"));
        nav.Add(new NavEntry("settings", L("menu.settings"), () => Host.Navigate(ScreenId.Settings)));   // always there
        Add("exit", L("menu.exit"), Host.ExitApp);

        navPanel.Children.Clear();
        pills.Clear();
        pillTexts.Clear();
        for (int i = 0; i < nav.Count; i++)
        {
            int index = i;
            TextBlock text = new() { Text = Host.MenuText(nav[i].Label), FontSize = 19, FontFamily = Host.Style.Font };
            Border pill = new()
            {
                Child = text,
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(20, 9, 20, 10),
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.5),
            };
            pill.MouseLeftButtonUp += (_, _) =>
            {
                zone = -1;
                navIndex = index;
                UpdatePills();
                nav[index].Activate();
            };
            pill.MouseEnter += (_, e) =>
            {
                if (!MouseNav.Hover(e)) return;
                SetZone(-1);
                navIndex = index;
                UpdatePills();
            };
            pills.Add(pill);
            pillTexts.Add(text);
            navPanel.Children.Add(pill);
        }
    }

    private void BuildShelves(List<VideoItem> all)
    {
        // one entry per show (its newest episode) so a season does not fill a shelf
        static IEnumerable<VideoItem> OnePerShow(IEnumerable<VideoItem> items) =>
            items.DistinctBy(i => i.IsSeries ? "show:" + i.Show : i.Id);

        shelves = new List<Shelf>();
        List<VideoItem> going = all.Where(i => i.InProgress).OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue).Take(20).ToList();
        if (going.Count > 0) shelves.Add(new Shelf(VideoText.T("vid.tab_continue", "Continue"), going));

        List<VideoItem> recent = OnePerShow(all.Where(i => i.EffectiveKind != VideoKind.Other).OrderByDescending(i => i.Added)).Take(24).ToList();
        if (recent.Count > 0) shelves.Add(new Shelf(L("movies.recently_added"), recent));

        // a different handful every day
        Random daily = new(DateTime.Today.DayOfYear + DateTime.Today.Year * 400);
        List<VideoItem> unwatched = all.Where(i => i.EffectiveKind == VideoKind.Movie && !i.Watched && !i.InProgress)
            .OrderBy(_ => daily.Next()).Take(20).ToList();
        if (unwatched.Count > 0) shelves.Add(new Shelf(L("movies.unwatched"), unwatched));
    }

    // ================================================================ the film in front

    private string FeaturedKicker(VideoItem item) =>
        item.InProgress ? VideoText.T("vid.tab_continue", "Continue") : L("movies.recently_added");

    private void ShowHero(VideoItem item, string kickerText)
    {
        kicker.Text = kickerText.ToUpper(CultureInfo.CurrentCulture);
        bool series = item.IsSeries;
        string titles = Lib.Settings.Titles;
        VideoSettings vs = Lib.Settings;
        // 幻の光 · Maborosi · 1995: the other name thinner and the year bolder, both smaller than the title
        if (series)
        {
            VideoShow? show = Lib.ShowOf(item);
            string name = !string.IsNullOrWhiteSpace(show?.DisplayName) ? show!.DisplayName! : item.Show ?? item.Title;
            heroParts = VideoSettings.TitleParts(name, show?.OriginalName, titles);
            heroYear = vs.ShowsInfo("year") ? show?.Year : null;
        }
        else
        {
            heroParts = VideoSettings.TitleParts(item.Title, item.OriginalTitle, titles);
            heroYear = vs.ShowsInfo("year") ? item.Year : null;
        }
        TitleRuns.Fill(heroTitle, heroParts.Main, heroParts.Second, heroYear, heroTitle.FontSize);

        List<string> meta = new();
        if (vs.ShowsInfo("episode") && series && item.Season is int s && item.Episode is int e)
            meta.Add($"S{s:00}E{e:00}" + (string.IsNullOrWhiteSpace(item.EpisodeTitle) ? "" : "  " + item.EpisodeTitle));
        if (vs.ShowsInfo("kind") && !series) meta.Add(VideoLibraryView.KindName(item.EffectiveKind));
        if (vs.ShowsInfo("runtime") && item.RuntimeMin is int min && min > 0) meta.Add(min >= 60 ? $"{min / 60} h {min % 60:00} min" : $"{min} min");
        if (vs.ShowsInfo("rating") && item.Rating is double rating && rating > 0) meta.Add("★ " + rating.ToString("0.0", CultureInfo.CurrentCulture));
        if (vs.ShowsInfo("genres") && item.Genres.Count > 0) meta.Add(string.Join(", ", item.Genres.Take(3)));
        if (vs.ShowsInfo("director") && !string.IsNullOrWhiteSpace(item.Director)) meta.Add(item.Director!);
        if (vs.ShowsInfo("progress") && item.InProgress) meta.Add(VideoText.F("vid.resume_from", "Resume from {0}", VideoEngine.FormatTime(item.ResumeMs)));
        if (vs.ShowsInfo("watched") && item.Watched) meta.Add(VideoText.T("vid.watched", "Watched"));
        heroMeta.Text = string.Join("   ·   ", meta);

        heroPlot.Text = vs.ShowsInfo("plot") ? item.Plot ?? item.Tagline ?? "" : "";
        heroPlot.Visibility = heroPlot.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FitHero();
        FadeIn(hero);
        string? fanart = !string.IsNullOrEmpty(item.Fanart) ? item.Fanart : series ? Lib.ShowOf(item)?.Fanart : null;
        SetBackdrop(!string.IsNullOrEmpty(fanart) ? fanart : item.Poster, poster: string.IsNullOrEmpty(fanart));
    }

    /// <summary>
    /// The film's text always fits the room above the buttons (the bold shelves take more of the screen): the story gets
    /// shorter, then goes, then the title gets smaller, instead of the text running under the top bar.
    /// </summary>
    private (string Main, string? Second) heroParts = ("", null);
    private int? heroYear;

    private void FitHero()
    {
        double room = heroArea.ActualHeight - hero.Margin.Bottom;
        if (room <= 0) return;
        bool hasPlot = heroPlot.Text.Length > 0;
        (double title, double plot, bool showPlot)[] steps =
        {
            (60, 78, true), (60, 52, true), (52, 26, true), (52, 0, false), (44, 0, false), (36, 0, false),
        };
        foreach ((double title, double plot, bool showPlot) in steps)
        {
            heroTitle.FontSize = title;
            if (heroParts.Main.Length > 0) TitleRuns.Fill(heroTitle, heroParts.Main, heroParts.Second, heroYear, title);
            heroTitle.LineHeight = title * 1.17;
            heroTitle.MaxHeight = title * 1.17 * (title >= 52 ? 2 : 1) + 4;
            heroPlot.MaxHeight = plot;
            heroPlot.Visibility = hasPlot && showPlot ? Visibility.Visible : Visibility.Collapsed;
            hero.Measure(new Size(hero.MaxWidth, double.PositiveInfinity));
            if (hero.DesiredSize.Height <= room) return;
        }
    }

    private void ShowEmpty()
    {
        kicker.Text = AppMode.Name.ToUpper(CultureInfo.CurrentCulture);
        heroParts = ("", null);
        heroTitle.Text = L("movies.empty_title");
        heroMeta.Text = "";
        heroPlot.Text = L("movies.empty_text");
        heroPlot.Visibility = Visibility.Visible;
        SetBackdrop(null);
    }

    private static void FadeIn(UIElement element)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new QuadraticEase() });
    }

    /// <summary>The backdrop cross-fades to the new picture (it stays still, behind everything).</summary>
    private bool posterOnly;

    private void SetBackdrop(string? path, bool poster = false)
    {
        if (path == backPath) return;
        posterOnly = poster;
        backPath = path;
        int version = ++backVersion;
        if (string.IsNullOrEmpty(path))
        {
            Fade(backA, 0);
            Fade(backB, 0);
            return;
        }
        ImageLoader.LoadAsync(path, 1920, this, bitmap =>
        {
            if (version != backVersion) return;
            Image next = frontIsA ? backB : backA;
            Image old = frontIsA ? backA : backB;
            frontIsA = !frontIsA;
            next.Source = bitmap;
            // a poster (no backdrop) is tall: blurred and dimmed it stays a background, not a giant cover
            next.Effect = posterOnly ? new System.Windows.Media.Effects.BlurEffect { Radius = 40 } : null;
            next.Opacity = 0;
            // both pictures stay BEHIND the shading and the text (negative order): only their fade changes
            Panel.SetZIndex(next, -1);
            Panel.SetZIndex(old, -2);
            Fade(next, bitmap == null ? 0 : posterOnly ? 0.55 : 1);
            Fade(old, 0);
        });
    }

    private static void Fade(UIElement element, double to) =>
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(700)) { EasingFunction = new QuadraticEase() });

    // ================================================================ destinations

    private void UpdatePills()
    {
        ScreenTheme style = Host.Style;
        Color accent = style.Accent;
        bool darkText = 0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B > 150;
        bool glass = Host.Config.MoviesPillStyle == "glass";
        for (int i = 0; i < pills.Count; i++)
        {
            bool on = zone < 0 && i == navIndex;
            if (glass)
            {
                // see-through: a tint of the accent and a brighter edge, the backdrop still shows through
                pills[i].Background = on ? new SolidColorBrush(Color.FromArgb(0x4C, accent.R, accent.G, accent.B)) : new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255));
                pills[i].BorderBrush = on ? new SolidColorBrush(Color.FromArgb(0xE0, accent.R, accent.G, accent.B)) : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
                pills[i].BorderThickness = new Thickness(on ? 2 : 1.5);
                pillTexts[i].Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromArgb(zone < 0 ? (byte)0xE0 : (byte)0xA0, 255, 255, 255));
            }
            else
            {
                pills[i].Background = on ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
                pills[i].BorderBrush = on ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
                pills[i].BorderThickness = new Thickness(1.5);
                pillTexts[i].Foreground = on ? (darkText ? new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x14)) : Brushes.White)
                                             : new SolidColorBrush(Color.FromArgb(zone < 0 ? (byte)0xE8 : (byte)0xA0, 255, 255, 255));
            }
            pillTexts[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    // ================================================================ shelves

    private void ShowShelf(bool animate)
    {
        shelfRow.Children.Clear();
        cards.Clear();
        if (shelves.Count == 0)
        {
            shelfTitle.Text = "";
            UpdateShelfNames();
            return;
        }
        Shelf shelf = shelves[shelfIndex];
        shelfTitle.Text = shelf.Title;
        foreach (VideoItem item in shelf.Items) cards.Add(MakeCard(item));
        foreach (var c in cards) shelfRow.Children.Add(c.Box);
        UpdateShelfNames();
        UpdateCards(false);
        ScrollShelf(false, true);
        if (animate)
        {
            shelfRow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            shelfTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }
    }

    private void UpdateShelfNames()
    {
        shelfNames.Children.Clear();
        for (int i = 0; i < shelves.Count; i++)
        {
            bool current = i == shelfIndex;
            shelfNames.Children.Add(new TextBlock
            {
                Text = shelves[i].Title,
                FontSize = Bold ? 17 : 15,
                FontFamily = Host.Style.Font,
                Margin = new Thickness(18, 0, 0, 4),
                Foreground = current ? (Bold ? Host.Style.AccentBrush : new SolidColorBrush(Color.FromArgb(0xF0, 255, 255, 255)))
                                     : new SolidColorBrush(Color.FromArgb(Bold ? (byte)0x98 : (byte)0x70, 255, 255, 255)),
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            });
        }
    }

    private (Grid Box, Border Outline, ScaleTransform Scale) MakeCard(VideoItem item)
    {
        // the poster (it grows when chosen, from its bottom edge) and, in the "bold" look, its title under it
        Grid box = new() { Width = CardW, Margin = new Thickness(0, Bold ? 32 : 24, CardGap, 4), Cursor = Cursors.Hand };
        Grid posterBox = new() { Width = CardW, Height = CardH, RenderTransformOrigin = new Point(0.5, 1) };
        ScaleTransform scale = new(1, 1);
        posterBox.RenderTransform = scale;
        box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        box.Children.Add(posterBox);
        if (Bold)
        {
            TextBlock caption = new()
            {
                Text = CardTitle(item),
                FontSize = 15,
                FontFamily = Host.Style.Font,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
                Height = CaptionH,
                Padding = new Thickness(2, 8, 2, 0),
                Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 255, 255, 255)),
            };
            Grid.SetRow(caption, 1);
            box.Children.Add(caption);
        }

        Border picture = new() { CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) };
        TextBlock placeholder = new()
        {
            Text = CardTitle(item),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10),
            FontSize = 15,
            FontFamily = Host.Style.Font,
            Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)),
        };
        picture.Child = placeholder;
        posterBox.Children.Add(picture);
        // an episode shows its show's cover (the one chosen for the show, when there is one)
        VideoShow? ofShow = item.IsSeries ? Lib.ShowOf(item) : null;
        string? poster = !string.IsNullOrEmpty(ofShow?.Poster) ? ofShow!.Poster : !string.IsNullOrEmpty(item.Poster) ? item.Poster : item.Fanart;
        if (!string.IsNullOrEmpty(poster))
        {
            ImageLoader.LoadAsync(poster, 320, this, bitmap =>
            {
                if (bitmap == null) return;
                picture.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                picture.Child = null;
            });
        }

        if (item.InProgress)
        {
            double fraction = item.RuntimeMin is int min && min > 0 ? Math.Clamp(item.ResumeMs / (min * 60_000.0), 0.02, 1) : 0.3;
            Grid bar = new() { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 10) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)) });
            bar.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = Host.Style.AccentBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = (CardW - 20) * fraction,
            });
            posterBox.Children.Add(bar);
        }
        else if (item.Watched && Lib.Settings.WatchedMarks)
        {
            posterBox.Children.Add(new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 8, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
                Child = new TextBlock { Text = "✓", Foreground = Brushes.White, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        }

        Border outline = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(3), Margin = new Thickness(-4), Opacity = 0, IsHitTestVisible = false };
        posterBox.Children.Add(outline);

        int index = cards.Count;
        box.MouseLeftButtonUp += (_, _) =>
        {
            SetZone(shelfIndex);
            shelfCursor[shelfIndex] = index;
            UpdateCards(true);
            movies.PlayVideo(item);
        };
        box.MouseRightButtonUp += (_, _) => movies.VideoMenu(item);
        box.MouseEnter += (_, e) =>
        {
            if (!MouseNav.Hover(e)) return;
            SetZone(shelfIndex);
            shelfCursor[shelfIndex] = index;
            UpdateCards(true);
            heroDelay.Stop();
            heroDelay.Start();
        };
        return (box, outline, scale);
    }

    private int CursorAt => shelfCursor.TryGetValue(shelfIndex, out int c) ? c : 0;

    private VideoItem? CurrentItem()
    {
        if (shelves.Count == 0 || shelfIndex >= shelves.Count) return null;
        List<VideoItem> items = shelves[shelfIndex].Items;
        return items.Count == 0 ? null : items[Math.Clamp(CursorAt, 0, items.Count - 1)];
    }

    private void UpdateCards(bool animate)
    {
        int cursor = CursorAt;
        ScreenTheme style = Host.Style;
        for (int i = 0; i < cards.Count; i++)
        {
            bool on = zone >= 0 && i == cursor;
            var (box, outline, scale) = cards[i];
            outline.BorderBrush = style.AccentBrush;
            double target = on ? 1.08 : 1.0;
            if (animate)
            {
                DoubleAnimation a = new(target, TimeSpan.FromMilliseconds(160)) { EasingFunction = new QuadraticEase() };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                outline.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(160)));
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                outline.BeginAnimation(OpacityProperty, null);
                scale.ScaleX = scale.ScaleY = target;
                outline.Opacity = on ? 1 : 0;
            }
            box.Opacity = zone >= 0 || i < 8 ? 1 : 0.85;
            if (box.Children.Count > 1 && box.Children[1] is TextBlock caption)
            {
                caption.Foreground = new SolidColorBrush(on ? Colors.White : Color.FromArgb(0xB8, 255, 255, 255));
                caption.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
    }

    /// <summary>
    /// The row slides only when the chosen poster would leave the screen (with one poster of context on that side),
    /// so moving along the shelf moves the highlight, not every poster. A new shelf starts with its chosen poster in view.
    /// </summary>
    private void ScrollShelf(bool animate, bool reset = false)
    {
        double step = CardW + CardGap;
        double viewport = shelfViewport.ActualWidth;
        if (viewport <= 0) return;
        double total = cards.Count * step;
        double max = Math.Max(0, total + SidePad * 2 - CardGap - viewport);
        double left = CursorAt * step;
        double offset = shelfOffset;
        if (reset) offset = (CursorAt - 1) * step;
        else
        {
            double usable = viewport - SidePad * 2;
            if (left - step < offset) offset = left - step;
            else if (left + CardW + step > offset + usable) offset = left + CardW + step - usable;
        }
        offset = Math.Clamp(offset, 0, max);
        if (Math.Abs(offset - shelfOffset) < 0.5 && !reset && shelfShift.X == -offset) return;
        shelfOffset = offset;
        if (animate) shelfShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-offset, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() });
        else
        {
            shelfShift.BeginAnimation(TranslateTransform.XProperty, null);
            shelfShift.X = -offset;
        }
    }

    // ================================================================ moving around

    private void SetZone(int z)
    {
        if (z == zone) return;
        zone = z;
        UpdatePills();
        UpdateCards(true);
        if (zone < 0 && featured.Count > 0) ShowHero(featured[featuredIndex], FeaturedKicker(featured[featuredIndex]));
        Host.RefreshHints();
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Left:
            case InputAction.Right:
                {
                    int d = action == InputAction.Right ? 1 : -1;
                    if (zone < 0)
                    {
                        if (nav.Count == 0) return true;
                        navIndex = Math.Clamp(navIndex + d, 0, nav.Count - 1);
                        UpdatePills();
                    }
                    else if (CurrentShelfCount() > 0)
                    {
                        int next = Math.Clamp(CursorAt + d, 0, CurrentShelfCount() - 1);
                        if (next == CursorAt) return true;
                        shelfCursor[shelfIndex] = next;
                        UpdateCards(true);
                        ScrollShelf(true);
                        heroDelay.Stop();
                        heroDelay.Start();
                    }
                    return true;
                }
            case InputAction.Down:
                if (shelves.Count == 0) return true;
                if (zone < 0)
                {
                    SetZone(shelfIndex);
                    heroDelay.Stop();
                    heroDelay.Start();
                }
                else if (shelfIndex < shelves.Count - 1)
                {
                    shelfIndex++;
                    zone = shelfIndex;
                    ShowShelf(true);
                    heroDelay.Stop();
                    heroDelay.Start();
                }
                return true;
            case InputAction.Up:
                // up always goes back to the buttons, from any shelf (LB / RB change the shelf)
                if (zone >= 0) SetZone(-1);
                return true;
            case InputAction.Accept:
            case InputAction.PlayPause:
                if (zone < 0)
                {
                    if (navIndex < nav.Count) nav[navIndex].Activate();
                }
                else if (CurrentItem() is VideoItem item) movies.PlayVideo(item);
                return true;
            case InputAction.Options:
            case InputAction.TrackOptions:
                if (zone >= 0 && CurrentItem() is VideoItem chosen) movies.VideoMenu(chosen);
                return true;
            case InputAction.ToggleLyrics:   // Y / triangle: the library
                movies.OpenVideoTab("");
                return true;
            case InputAction.Search:
                movies.OpenVideoTab("search");
                return true;
            case InputAction.Back:
                if (zone >= 0) SetZone(-1);
                return true;   // the home screen is the bottom: Back stays here
            case InputAction.PrevTrack:
            case InputAction.NextTrack:
                {
                    if (shelves.Count < 2) return true;
                    int d = action == InputAction.NextTrack ? 1 : -1;
                    shelfIndex = (shelfIndex + d + shelves.Count) % shelves.Count;
                    if (zone >= 0) zone = shelfIndex;
                    ShowShelf(true);
                    if (zone >= 0)
                    {
                        heroDelay.Stop();
                        heroDelay.Start();
                    }
                    return true;
                }
        }
        return false;
    }

    private int CurrentShelfCount() => shelves.Count == 0 ? 0 : shelves[shelfIndex].Items.Count;

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            List<(InputAction, string)> hints = new() { (InputAction.Accept, zone >= 0 ? "hint.play" : "hint.open") };
            if (zone >= 0) hints.Add((InputAction.Options, "hint.options"));
            if (shelves.Count > 1) hints.Add((InputAction.NextTrack, "movies.hint_shelves"));
            hints.Add((InputAction.ToggleLyrics, "movies.hint_library"));
            if (Host.Config.MenuHoldForMini) hints.Add((InputAction.Back, "hint.hold_mini"));
            return hints;
        }
    }
}
