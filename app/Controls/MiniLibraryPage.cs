using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// A biblioteca do mini player: abas Artistas · Álbuns · Faixas, entrar em um artista ou álbum, busca (com romanização) e opções da faixa.
/// Usa as mesmas linhas da biblioteca do player principal.
/// </summary>
public sealed class MiniLibraryPage : MiniPage
{
    private enum Kind { Artists, Albums, Tracks, ArtistAlbums, AlbumTracks, Periods, PeriodComposers, Titles }
    private enum CellType { None, Artist, Album, Track }
    /// <summary>Source: which albums an Albums list shows ("main"; classical's Albums tab: "second", the real albums, its works being the third tab).</summary>
    private sealed record ViewState(Kind Kind, ArtistEntry? Artist = null, AlbumInfo? Album = null, string Source = "main");

    private static readonly string[] PeriodKeys = { "renaissance", "baroque", "classical", "romantic", "modern20", "contemporary" };
    private static readonly string[] TabKeys = { "library.artists", "library.albums", "library.tracks" };

    private readonly VirtualGrid grid = new() { SidePadding = 0, EdgePadding = 4 };
    private readonly Grid tabRow = new();
    // the categories (Modern · Classical · Soundtracks), as in the main library: shown when there is more than one
    private readonly StackPanel categoryRow = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
    private string shownCategories = "";
    private readonly TextBlock[] tabLabels = new TextBlock[3];
    private readonly Border[] tabBoxes = new Border[3];
    private readonly TextBlock subTitle = new() { FontSize = 18, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed, Margin = new Thickness(6, 4, 6, 8) };
    private readonly Border searchBox = new() { Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 8), Cursor = Cursors.Hand, BorderThickness = new Thickness(1.5) };
    private readonly TextBlock searchText = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock status = new() { FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0), IsHitTestVisible = false };

    private readonly Stack<(ViewState State, int Cursor)> trail = new();
    private ViewState view = new(Kind.Albums);
    private int tab = 1;
    private string query = "";
    private string[] tokens = Array.Empty<string>();
    private IReadOnlyList<ArtistEntry> artists = Array.Empty<ArtistEntry>();
    private IReadOnlyList<AlbumInfo> albums = Array.Empty<AlbumInfo>();
    private IReadOnlyList<LibTrack> tracks = Array.Empty<LibTrack>();
    private CellType cellType;

    private bool Searching => query.Length > 0;

    // classical: the periods as buttons over the composers (they were a tab of their own before). Empty: every period.
    private readonly StackPanel periodRow = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer periodScroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Margin = new Thickness(6, 0, 6, 6), Focusable = false,
    };
    private string periodPicked = "";
    private int periodOn;          // the button the keys are on
    private bool onPeriods;        // the keys are up in the buttons, not down in the list

    // a work played on more than one release: a button for each, over its tracks (the desktop panel has the same)
    private readonly StackPanel releaseRow = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer releaseScroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Margin = new Thickness(6, 0, 6, 6), Focusable = false,
    };
    private List<int> releaseSections = new();
    private int? shownSection;     // null: every recording of the work
    private int releaseOn;
    private bool onReleases;

    /// <summary>
    /// A work's releases as buttons over its tracks: the year and who plays it. The chosen one shows only its own tracks;
    /// choosing it again shows them all. The strip is dragged sideways, and the keys walk it like the period buttons.
    /// </summary>
    private void BuildReleases()
    {
        AlbumInfo? work = view.Kind == Kind.AlbumTracks ? view.Album : null;
        releaseSections = work is { IsWork: true }
            ? work.Tracks.Select(work.SectionOf).Distinct().OrderBy(s => s).ToList()
            : new List<int>();
        bool show = releaseSections.Count > 1;
        releaseScroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        releaseRow.Children.Clear();
        if (!show || work == null)
        {
            onReleases = false;
            shownSection = null;
            return;
        }
        if (shownSection is int had && !releaseSections.Contains(had)) shownSection = null;   // (another work: all of it again)
        ScreenTheme style = Host.Style;
        releaseOn = Math.Clamp(releaseOn, 0, releaseSections.Count - 1);
        for (int i = 0; i < releaseSections.Count; i++)
        {
            int section = releaseSections[i];
            LibTrack? first = work.Tracks.FirstOrDefault(t => work.SectionOf(t) == section);
            if (first == null) continue;
            bool on = shownSection == section;
            bool under = onReleases && i == releaseOn;
            string who = first.Orchestra.Length > 0 ? first.Orchestra : first.Conductor.Length > 0 ? first.Conductor : first.Artist;
            string label = first.Year.Length >= 4 ? first.Year[..4] + (who.Length > 0 ? " · " + who : "") : who.Length > 0 ? who : first.Album;
            TextBlock text = new()
            {
                Text = label, FontSize = 12.5, FontFamily = style.TitleFont, MaxWidth = 190,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = on ? OnAccent(style) : style.DimBrush,
            };
            Border chip = new()
            {
                Child = text, Padding = new Thickness(9, 4, 9, 5), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                CornerRadius = new CornerRadius(10),
                Background = on ? style.AccentBrush : under ? new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)) : Brushes.Transparent,
                BorderThickness = new Thickness(under ? 2 : 1),
                BorderBrush = under ? style.FrameBrush : on ? style.AccentBrush : style.DimBrush,
            };
            if (under && !on) text.Foreground = style.TextBrush;
            int which = i;
            chip.MouseLeftButtonUp += (_, _) =>
            {
                releaseOn = which;
                shownSection = shownSection == section ? null : section;
                ShowView(0);
            };
            releaseRow.Children.Add(chip);
            if (under) chip.Loaded += (_, _) => chip.BringIntoView();
        }
    }

    private string backdropKey = "";

    /// <summary>
    /// The page's own background: an opened album's artwork (a work: the recording being shown), or an artist's,
    /// composer's, franchise's or title's picture. Anywhere else the playing song's background comes back.
    /// </summary>
    private void PageBackdrop()
    {
        string who = "";
        string coverKey = "";
        switch (view.Kind)
        {
            case Kind.AlbumTracks when view.Album != null:
                // (from the album itself, not from the song list: that is made after this, and is still the last page's)
                if (view.Album.IsWork)
                {
                    LibTrack? first = shownSection is int one ? view.Album.Tracks.FirstOrDefault(t => view.Album.SectionOf(t) == one) : view.Album.Tracks.FirstOrDefault();
                    coverKey = first == null ? view.Album.CoverUrl : first.CoverUrl.Length > 0 ? first.CoverUrl : first.Url;
                }
                else coverKey = view.Album.CoverUrl.Length > 0 ? view.Album.CoverUrl : view.Album.Tracks.FirstOrDefault()?.Url ?? "";
                break;
            case Kind.ArtistAlbums when view.Artist != null:
                // a game, film or show has no artist page of its own: its albums' artwork instead
                if (view.Artist.Kind != "title") who = view.Artist.Name;
                coverKey = view.Artist.Albums.FirstOrDefault()?.CoverUrl ?? "";   // (what to show if they have no picture)
                break;
        }
        string key = (who.Length > 0 ? "a:" + who : "") + (coverKey.Length > 0 ? "c:" + coverKey : "");
        if (key == backdropKey) return;
        backdropKey = key;
        if (key.Length == 0)
        {
            Shell.SetPageBackdrop(null, null);
            return;
        }
        string asked = key;
        string whose = who;
        if (coverKey.Length == 0)
        {
            Shell.SetPageBackdrop(null, whose);
            return;
        }
        if (Host.Covers.TryGet(coverKey) is { } ready)
        {
            Shell.SetPageBackdrop(ready, whose);
            return;
        }
        Shell.SetPageBackdrop(null, whose);   // (the picture meanwhile; the artwork follows when it is read)
        Host.Covers.Request(coverKey, bitmap =>
        {
            if (backdropKey != asked || bitmap == null) return;   // (another page in the meantime)
            Shell.SetPageBackdrop(bitmap, whose);
        });
    }

    /// <summary>Black or white over the accent, whichever reads on it (a chosen button is filled with the accent).</summary>
    private static Brush OnAccent(ScreenTheme style)
    {
        Color a = style.Accent;
        return a.R * 0.299 + a.G * 0.587 + a.B * 0.114 < 150 ? Brushes.White : Brushes.Black;
    }

    /// <summary>The period buttons over the composers: one each, the chosen one marked. Only on classical's first tab.</summary>
    private void BuildPeriods()
    {
        bool show = Host.Library.Category == "classical" && view.Kind == Kind.Artists && trail.Count == 0;
        periodScroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        periodRow.Children.Clear();
        if (!show)
        {
            onPeriods = false;
            return;
        }
        ScreenTheme style = Host.Style;
        periodOn = Math.Clamp(periodOn, 0, PeriodKeys.Length - 1);
        for (int i = 0; i < PeriodKeys.Length; i++)
        {
            string key = PeriodKeys[i];
            string period = key;
            bool on = periodPicked == key;
            bool under = onPeriods && i == periodOn;
            TextBlock text = new()
            {
                Text = Host.Loc["period." + key], FontSize = 12.5, FontFamily = style.TitleFont,
                Foreground = on ? style.TextBrush : style.DimBrush,
            };
            Border chip = new()
            {
                Child = text, Padding = new Thickness(9, 4, 9, 5), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                CornerRadius = new CornerRadius(10),
                Background = on ? style.AccentBrush : under ? new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)) : Brushes.Transparent,
                BorderThickness = new Thickness(under ? 2 : 1),
                BorderBrush = under ? style.FrameBrush : on ? style.AccentBrush : style.DimBrush,
            };
            if (on) text.Foreground = OnAccent(style);
            else if (under) text.Foreground = style.TextBrush;
            int which = i;
            chip.MouseLeftButtonUp += (_, _) =>
            {
                periodOn = which;
                periodPicked = periodPicked == period ? "" : period;
                ShowView(0);
            };
            periodRow.Children.Add(chip);
            if (under) chip.Loaded += (_, _) => chip.BringIntoView();
        }
    }
    public override string TitleKey => "menu.library";

    public MiniLibraryPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // abas ou título
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // busca
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });   // lista

        // ---- abas
        for (int i = 0; i < 3; i++)
        {
            tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int index = i;
            tabLabels[i] = new TextBlock { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            tabBoxes[i] = new Border { Child = tabLabels[i], Padding = new Thickness(4, 6, 4, 8), BorderThickness = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            tabBoxes[i].MouseLeftButtonUp += (_, _) => SwitchTo(index);
            SetColumn(tabBoxes[i], i);
            tabRow.Children.Add(tabBoxes[i]);
        }
        Grid header = new() { Margin = new Thickness(0, 0, 0, 6) };
        header.Children.Add(tabRow);
        header.Children.Add(subTitle);
        StackPanel top = new();
        top.Children.Add(categoryRow);
        top.Children.Add(header);
        periodScroll.Content = periodRow;
        top.Children.Add(periodScroll);
        DragScroll.Attach(periodScroll);   // dragged sideways with the mouse
        EdgeFade.AttachSideways(periodScroll);
        releaseScroll.Content = releaseRow;
        top.Children.Add(releaseScroll);
        DragScroll.Attach(releaseScroll);
        EdgeFade.AttachSideways(releaseScroll);
        SetRow(top, 0);
        Children.Add(top);

        // ---- busca
        searchBox.Child = searchText;
        searchBox.MouseLeftButtonUp += (_, _) => OpenSearch();
        SetRow(searchBox, 1);
        Children.Add(searchBox);

        // ---- lista
        SetRow(grid, 2);
        Children.Add(grid);
        SetRow(status, 2);
        Children.Add(status);
        EdgeFade.Attach(grid);

        grid.Activated += index =>
        {
            grid.SetCursor(index, scroll: false);
            Activate();
        };
        grid.PreviewMouseWheel += (_, e) =>
        {
            JumpBy(e.Delta > 0 ? -2 : 2);
            e.Handled = true;
        };

        host.Library.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsVisible) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)));
            else staleWhileHidden = true;   // (read when shown again, not left empty)
        }));
        IsVisibleChanged += (_, _) =>
        {
            // the library's own background goes with the page: away when it is left, back when it is opened again
            if (!IsVisible)
            {
                backdropKey = "";
                Shell.SetPageBackdrop(null, null);
            }
            else PageBackdrop();
            if (!IsVisible || !staleWhileHidden) return;
            staleWhileHidden = false;
            Dispatcher.BeginInvoke(new Action(() => ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)))), System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    private bool staleWhileHidden;

    // ================================================================ entrada na página

    public override void OnEnter(object? argument)
    {
        if (argument is MiniLibraryRequest request)
        {
            if (request.Tab is int t)
            {
                tab = Math.Clamp(t, 0, 2);
                trail.Clear();
                view = RootFor(tab);
            }
            if (request.Query != null) SetQuery(request.Query, refresh: false);
            Restyle();
            ShowView(0);
            if (request.OpenSearch) Dispatcher.BeginInvoke(new Action(OpenSearch), System.Windows.Threading.DispatcherPriority.Background);
            return;
        }

        Restyle();
        ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)));
    }

    public override void Tick()
    {
        // a faixa que toca mudou: atualiza o "tocando" das linhas
        grid.Refresh();
    }

    // ================================================================ aparência

    /// <summary>The category labels: the one shown in its own color and underlined, the others dim (a click shows one).</summary>
    private void RefreshCategories()
    {
        IReadOnlyList<string> list = Host.Library.Categories;
        bool show = Host.Library.Loaded && list.Count > 1 && trail.Count == 0;
        categoryRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        ScreenTheme style = Host.Style;
        bool colors = Host.Config.CategoryTextColors;
        string key = string.Join("|", list) + "|" + Host.Library.Category + "|" + style.GetHashCode() + "|" + colors;
        if (key == shownCategories) return;
        shownCategories = key;
        categoryRow.Children.Clear();
        foreach (string category in list)
        {
            string c = category;
            bool on = c == Host.Library.Category;
            // its category's color, or (Names in their category's color off) the theme's text and accent
            Brush mark = colors ? new SolidColorBrush(LibraryScreen.CategoryColor(c)) : style.AccentBrush;
            Brush text = colors ? mark : style.TextBrush;
            TextBlock label = new()
            {
                Text = Host.MenuText(Host.Loc["category." + c]),
                FontSize = 13,
                FontFamily = style.Font,
                Foreground = on ? text : style.DimBrush,
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            };
            Border box = new()
            {
                Child = label,
                Padding = new Thickness(8, 2, 8, 4),
                Margin = new Thickness(2, 0, 2, 0),
                BorderThickness = new Thickness(0, 0, 0, 2),
                BorderBrush = on ? mark : Brushes.Transparent,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
            };
            box.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowCategory(c); };
            categoryRow.Children.Add(box);
        }
    }

    /// <summary>Another category (the main library follows: it is the same library).</summary>
    private void ShowCategory(string category)
    {
        if (category == Host.Library.Category || !Host.Library.Categories.Contains(category)) return;
        trail.Clear();
        Host.Library.SetCategory(category);
        Host.Config.LibraryCategory = category;
        view = RootFor(tab);
        shownCategories = "";
        Restyle();
        ShowView(0);
    }

    private void StepCategory(int d)
    {
        IReadOnlyList<string> list = Host.Library.Categories;
        if (list.Count < 2) return;
        int at = Math.Max(0, list.ToList().IndexOf(Host.Library.Category));
        ShowCategory(list[((at + d) % list.Count + list.Count) % list.Count]);
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        shownCategories = "";
        RefreshCategories();
        for (int i = 0; i < 3; i++)
        {
            bool on = i == tab;
            tabLabels[i].Text = Host.MenuText(Host.Loc[TabKey(i)]);
            tabLabels[i].FontFamily = style.TitleFont;
            tabLabels[i].Foreground = on ? style.TextBrush : style.DimBrush;
            tabBoxes[i].BorderBrush = on ? style.FrameBrush : Brushes.Transparent;
        }

        subTitle.FontFamily = style.TitleFont;
        subTitle.Foreground = style.TextBrush;
        searchText.FontFamily = style.Font;
        bool lyricsOn = Host.Lyrics.On;
        searchText.Text = (lyricsOn ? "♪  " : "🔍  ") + (Searching ? query : Host.Loc[lyricsOn ? "mini.search_lyrics" : "mini.search"]);
        searchText.Foreground = Searching ? style.TextBrush : style.DimBrush;
        searchBox.CornerRadius = new CornerRadius(Math.Max(6, style.Def.RowRadius));
        searchBox.BorderBrush = Searching ? style.AccentBrush : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        searchBox.Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255));
        status.FontFamily = style.Font;
        status.Foreground = style.DimBrush;
    }

    // ================================================================ dados

    /// <summary>
    /// A tab's list. Classical: Composers · Albums (the real albums) · Works; Soundtracks: Franchises · Albums · Tracks;
    /// Modern: Album artists · Albums · Tracks.
    /// </summary>
    private ViewState RootFor(int tabIndex)
    {
        bool classical = Host.Library.Category == "classical";
        return tabIndex switch
        {
            0 => new ViewState(Kind.Artists),
            1 => new ViewState(Kind.Albums, Source: classical ? "second" : "main"),
            _ => classical ? new ViewState(Kind.Albums)
                : Host.Library.Category == "soundtracks" ? new ViewState(Kind.Titles)
                : new ViewState(Kind.Tracks),
        };
    }

    /// <summary>The tabs' names in this category.</summary>
    private string TabKey(int i) => (Host.Library.Category, i) switch
    {
        ("classical", 0) => "library.composers",
        ("classical", 2) => "library.works",
        ("soundtracks", 2) => "library.titles",
        ("soundtracks", 0) => "library.franchises",
        _ => TabKeys[i],
    };

    private void EnsureCells(CellType type)
    {
        if (cellType == type) return;
        cellType = type;
        grid.ResetCells();
        grid.CreateCell = type switch
        {
            CellType.Artist => () => new ArtistRow(),
            CellType.Album => () => new AlbumRow(),
            _ => () => new TrackRow(),
        };
    }

    private void ShowView(int cursor, bool center = false)
    {
        bool drilled = trail.Count > 0;
        tabRow.Visibility = drilled ? Visibility.Collapsed : Visibility.Visible;
        BuildPeriods();
        BuildReleases();
        PageBackdrop();
        RefreshCategories();
        subTitle.Visibility = drilled ? Visibility.Visible : Visibility.Collapsed;
        subTitle.Text = view.Kind switch
        {
            Kind.ArtistAlbums or Kind.PeriodComposers => view.Artist?.Name ?? "",
            Kind.AlbumTracks => view.Album == null ? "" : CellHelper.AlbumName(view.Album, Host.Loc),
            _ => "",
        };
        searchBox.Visibility = drilled ? Visibility.Collapsed : Visibility.Visible;

        LibraryService library = Host.Library;
        // the main library may have left another tab's lists chosen (a soundtrack tab's games, the classical performers):
        // the mini player lists the category's own artists and albums
        library.UseSources("main", "main");
        if (!library.Loaded)
        {
            grid.SetItems(0);
            status.Text = Host.Loc.Format("library.loading", library.LoadedCount, library.TotalCount);
            status.Visibility = Visibility.Visible;
            Host.EnsureLibrary();
            return;
        }

        AppConfig c = Host.Config;
        switch (view.Kind)
        {
            case Kind.Titles:
            {
                // soundtracks: the games, films and shows, each opening its own albums
                IReadOnlyList<AlbumInfo> all = library.GetAlbums(c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc);
                artists = FilterArtists(all.GroupBy(CategoryText.ShelfTitleOf, StringComparer.OrdinalIgnoreCase).Select(g =>
                {
                    ArtistEntry title = new() { Name = g.Key, Kind = "title" };
                    title.Albums.AddRange(g);
                    title.TrackCount = title.Albums.Sum(a => a.Tracks.Count);
                    return title;
                }).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
                ConfigureArtists(cursor, center);
                break;
            }
            case Kind.Artists:
                artists = FilterArtists(library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc));
                // classical: only the composers of the period chosen with the buttons above
                if (library.Category == "classical" && periodPicked.Length > 0)
                    artists = artists.Where(a => a.Period == periodPicked).ToList();
                // Franchises: a title marked "Not part of a franchise" isn't listed (as in the library)
                if (library.Category == "soundtracks")
                    artists = artists.Where(a => a.Albums.Count == 0 || !a.Albums.All(al => library.TitleInfoOf(al.Title)?.NoFranchise == true)).ToList();
                ConfigureArtists(cursor, center);
                break;
            case Kind.Albums:
                library.UseSources("main", view.Source);   // classical: the real albums, or the works
                albums = FilterAlbums(library.GetAlbums(c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc));
                library.UseSources("main", "main");
                ConfigureAlbums(cursor, center);
                break;
            case Kind.Tracks:
                tracks = FilterTracks(library.GetTracks(c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc));
                ConfigureTracks(cursor, center, albumPage: false);
                break;
            case Kind.ArtistAlbums:
                albums = view.Artist!.Albums;
                ConfigureAlbums(cursor, center);
                break;
            case Kind.Periods:
            case Kind.PeriodComposers:
            {
                // classical's Periods tab (instead of Works): the periods (by the composers' years), each with its composers
                IReadOnlyList<ArtistEntry> composers = library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc);
                if (view.Kind == Kind.PeriodComposers)
                    artists = composers.Where(a => a.Period == view.Source).ToList();
                else
                    artists = PeriodKeys.Select(key =>
                    {
                        ArtistEntry period = new() { Name = Host.Loc["period." + key], Kind = "period", Info = key };
                        foreach (ArtistEntry a in composers.Where(a => a.Period == key)) period.Albums.AddRange(a.Albums);
                        period.TrackCount = period.Albums.Sum(al => al.Tracks.Count);
                        return period;
                    }).Where(p => p.Albums.Count > 0).ToList();
                ConfigureArtists(cursor, center);
                break;
            }
            case Kind.AlbumTracks:
                tracks = shownSection is int onlyOne && view.Album!.IsWork
                    ? view.Album!.Tracks.Where(t => view.Album!.SectionOf(t) == onlyOne).ToList()
                    : view.Album!.Tracks;
                ConfigureTracks(cursor, center, albumPage: true);
                break;
        }

        status.Text = Searching && Host.Lyrics.On && Host.Lyrics.Busy
                ? (Host.Lyrics.Progress.Length > 0 ? Host.Loc.Format("search.lyrics_reading", Host.Lyrics.Progress) : Host.Loc["search.lyrics_searching"])
            : grid.Count == 0 && Searching ? Host.Loc.Format("search.no_results", query) : "";
        status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MiniMotion.Fade(grid, 1, Shell.Ms(220), from: 0.0);
    }

    private void ConfigureArtists(int cursor, bool center)
    {
        const double height = 56;
        EnsureCells(CellType.Artist);
        grid.MinCellWidth = 100000;
        grid.Gap = 3;
        grid.HeightForWidth = _ => height;
        IReadOnlyList<ArtistEntry> list = artists;
        grid.BindCell = (cell, i, isCursor) => ((ArtistRow)cell).Bind(list[i], isCursor, Host, height);
        grid.SetItems(list.Count, cursor, center);
    }

    private void ConfigureAlbums(int cursor, bool center)
    {
        const double height = 60;
        EnsureCells(CellType.Album);
        grid.MinCellWidth = 100000;
        grid.Gap = 3;
        grid.HeightForWidth = _ => height;
        IReadOnlyList<AlbumInfo> list = albums;
        // classical's Works tab: names only (a work has no cover of its own)
        bool pictures = !(Host.Library.Category == "classical" && view.Kind == Kind.Albums && view.Source == "main");
        bool kind = Host.Config.MiniAlbumKind;
        grid.BindCell = (cell, i, isCursor) => ((AlbumRow)cell).Bind(list[i], isCursor, Host, height, pictures, artistOnly: view.Kind == Kind.Albums || kind, kind: kind);
        grid.SetItems(list.Count, cursor, center);
    }

    private void ConfigureTracks(int cursor, bool center, bool albumPage)
    {
        double height = albumPage ? 46 : 54;
        EnsureCells(CellType.Track);
        grid.MinCellWidth = 100000;
        grid.Gap = 3;
        grid.HeightForWidth = _ => height;
        IReadOnlyList<LibTrack> list = tracks;
        // a work's page: its movements (numbers) by their own number and name, with the part they're in (Part One, Act II)
        AlbumInfo? work = albumPage && view.Album is { IsWork: true } w ? w : null;
        string form = work != null ? WorkStructure.FormOf(work) : "";
        grid.BindCell = (cell, i, isCursor) =>
        {
            LibTrack t = list[i];
            string? number = work != null && t.Movement > 0 ? WorkStructure.NumberText(t.Movement, form)
                           : albumPage && t.TrackNo > 0 ? t.TrackNo.ToString() : null;
            // (the movement's own name, short; the part or act it's in named once, on its first movement)
            bool classicalHere = albumPage && t.Category == "classical" && t.Work.Length > 0 && t.MovementName.Length > 0;
            string? title = work != null || classicalHere ? (t.MovementName.Length > 0 ? t.MovementName : null) : null;
            bool firstOfPart = t.Section.Length > 0 && (i == 0 || !string.Equals(list[i - 1].Section, t.Section, StringComparison.OrdinalIgnoreCase));
            bool firstOfWork = work == null && classicalHere && (i == 0 || !string.Equals(list[i - 1].Work, t.Work, StringComparison.OrdinalIgnoreCase));
            string? side = !albumPage ? null
                : firstOfWork ? t.Work + (t.Section.Length > 0 ? "  ·  " + t.Section : "")
                : firstOfPart ? t.Section
                : t.Section.Length > 0 || classicalHere ? "" : null;
            ((TrackRow)cell).Bind(t, isCursor, t.Url == Host.CurrentTrack?.Url, number, Host, rowHeight: height, showCover: !albumPage, showAlbum: !albumPage,
                titleText: title, sideText: side);
        };
        grid.SetItems(list.Count, cursor, center);
    }

    // ================================================================ busca (também pela romanização que já se conhece)

    private string RomanKey(params string[] names)
    {
        StringBuilder sb = new();
        foreach (string name in names)
        {
            if (!Romanizer.NeedsRomanization(name)) continue;
            string? roman = Host.Romanizer.Peek(name);
            if (roman != null) sb.Append(' ').Append(SearchText.Normalize(roman));
        }
        return sb.ToString();
    }

    private bool Matches(string key, params string[] names) =>
        SearchText.Matches(key, tokens) || (Host.Config.RomanizeEnabled && SearchText.Matches(key + RomanKey(names), tokens));

    private IReadOnlyList<ArtistEntry> FilterArtists(IReadOnlyList<ArtistEntry> list)
    {
        if (Host.Config.ArtistFilter == "favorites") list = list.Where(a => ArtistMarks.Current.IsFavorite(a.Name)).ToList();
        if (tokens.Length == 0) return list;
        if (Host.Lyrics.On) return list.Where(a => a.Albums.Any(al => al.Tracks.Any(t => Host.Lyrics.Has(t.Url)))).ToList();
        return list.Where(a => Matches(a.SearchKey, a.Name)).ToList();
    }

    private IReadOnlyList<AlbumInfo> FilterAlbums(IReadOnlyList<AlbumInfo> list)
    {
        // filtro de álbuns favoritos/avaliados (só na lista de álbuns da raiz; nas páginas de artista a lista é completa)
        if (view.Kind == Kind.Albums)
        {
            AlbumMarks store = AlbumMarks.Current;
            string marks = Host.Config.AlbumFilter;
            if (marks == "favorites") list = list.Where(store.IsFavorite).ToList();
            else if (marks == "rated") list = list.Where(a => store.HalvesOf(a) > 0).ToList();
        }
        if (tokens.Length == 0) return list;
        if (Host.Lyrics.On) return list.Where(a => a.Tracks.Any(t => Host.Lyrics.Has(t.Url))).ToList();
        return list.Where(a => Matches(a.SearchKey, a.Title, a.Artist)).ToList();
    }

    private IReadOnlyList<LibTrack> FilterTracks(IReadOnlyList<LibTrack> list) =>
        tokens.Length == 0 ? list
        : Host.Lyrics.On ? list.Where(t => Host.Lyrics.Has(t.Url)).ToList()
        : list.Where(t => Matches(t.SearchKey, t.DisplayTitle, t.Artist, t.Album, t.AlbumArtist)).ToList();

    private bool lyricsHooked;

    /// <summary>Search lyrics ↔ search music: the same switch as the main library's (it is remembered for both).</summary>
    private void HookLyrics()
    {
        if (lyricsHooked) return;
        lyricsHooked = true;
        Host.Lyrics.Changed += () =>
        {
            if (!IsVisible) return;
            if (Host.Lyrics.On && Searching && Host.Lyrics.Query != query) Host.Lyrics.Ask(query);
            Restyle();
            if (Searching && trail.Count == 0) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)));
        };
    }

    public void OpenSearch()
    {
        Host.EnsureLibrary();
        HookLyrics();
        string before = query;
        Shell.Entry.Show(Host.Loc[Host.Lyrics.On ? "search.lyrics_title" : "search.title"], query, text => SetQuery(text),
            Host.Config.SearchLive ? text => SetQuery(text) : null,
            () => SetQuery(before));
        Shell.Entry.SetSuggestions((text, answer) => Host.Lyrics.SuggestFor(Host.Library, text, answer), (text, pick) => Host.Lyrics.ApplySuggestion(text, pick));
        if (Host.Lyrics.Available)
            Shell.Entry.SetToggle(() => Host.Loc[Host.Lyrics.On ? "search.switch_music" : "search.switch_lyrics"], () => Host.Lyrics.Toggle(),
                () => Host.Loc[Host.Lyrics.On ? "search.lyrics_title" : "search.title"]);
    }

    private void SetQuery(string text, bool refresh = true)
    {
        string trimmed = text.Trim();
        if (trimmed == query) return;
        query = trimmed;
        tokens = SearchText.Tokens(query);
        if (Host.Lyrics.On) { HookLyrics(); Host.Lyrics.Ask(query); }

        // A busca vale para as listas principais: sai das páginas de artista e álbum
        if (trail.Count > 0)
        {
            trail.Clear();
            view = RootFor(tab);
        }
        if (!refresh) return;
        Restyle();
        ShowView(0);
    }

    // ================================================================ navegação

    private void SwitchTo(int index)
    {
        if (trail.Count > 0 || index == tab) return;
        tab = index;
        view = RootFor(tab);
        Restyle();
        ShowView(0);
        MiniMotion.Pop(tabBoxes[tab], Shell.Ms(160), 1.06);
    }

    private void Push(ViewState next)
    {
        trail.Push((view, grid.CursorIndex));
        view = next;
        ShowView(0);
    }

    private void Activate()
    {
        if (grid.Count == 0) return;
        int index = grid.CursorIndex;

        switch (view.Kind)
        {
            case Kind.Artists:
            case Kind.PeriodComposers:
            case Kind.Titles:   // a game, film, show or anime: its own albums
                if (index < artists.Count) Push(new ViewState(Kind.ArtistAlbums, Artist: artists[index]));
                break;
            case Kind.Periods:
                if (index < artists.Count) Push(new ViewState(Kind.PeriodComposers, Artist: artists[index], Source: artists[index].Info));
                break;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                if (index < albums.Count) Push(new ViewState(Kind.AlbumTracks, Album: albums[index]));
                break;
            default:
                if (index < tracks.Count)
                {
                    // plays from the chosen track, with the tracks before it in the queue too
                    int from = Math.Max(0, Math.Min(index - 499, tracks.Count - 1000));
                    Host.PlayTracks(tracks.Skip(from).Take(1000).Select(t => t.Url).ToList(), index - from);
                }
                break;
        }
    }

    private LibTrack? SelectedTrack() =>
        view.Kind is Kind.Tracks or Kind.AlbumTracks && grid.Count > 0 && grid.CursorIndex < tracks.Count ? tracks[grid.CursorIndex] : null;

    private List<string> SelectedUrls()
    {
        int i = grid.CursorIndex;
        switch (view.Kind)
        {
            case Kind.Artists or Kind.Periods or Kind.PeriodComposers or Kind.Titles when i < artists.Count:
                return artists[i].Albums.SelectMany(a => a.Tracks).Select(t => t.Url).ToList();
            case Kind.Albums or Kind.ArtistAlbums when i < albums.Count:
                return albums[i].Tracks.Select(t => t.Url).ToList();
            case Kind.Tracks or Kind.AlbumTracks when i < tracks.Count:
                return new List<string> { tracks[i].Url };
        }
        return new List<string>();
    }

    private PopupItem AlbumFavoriteItem(AlbumInfo album)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = Host.Loc["library.album_favorite"],
            Kind = "favorite",
            Value = () => HeartStyle.Glyph(marks.IsFavorite(album)),
            KeepOpen = true,
            Change = _ => { marks.SetFavorite(album, !marks.IsFavorite(album)); grid.Refresh(); },
            Activate = () => { marks.SetFavorite(album, !marks.IsFavorite(album)); grid.Refresh(); },
        };
    }

    private PopupItem AlbumRatingItem(AlbumInfo album)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = Host.Loc["library.album_rating"],
            Kind = "rating",
            ValueStars = () => marks.HalvesOf(album),
            KeepOpen = true,
            Change = d => { marks.SetHalves(album, Math.Clamp(marks.HalvesOf(album) + d, 0, 10)); grid.Refresh(); },
            Activate = () => { marks.SetHalves(album, (marks.HalvesOf(album) + 1) % 11); grid.Refresh(); },
        };
    }

    private void SetTrackHalves(LibTrack track, int halves)
    {
        track.Rating = halves / 2.0;
        Host.SetTrackRating(track.Url, halves);
        grid.Refresh();
    }

    private void OpenOptions()
    {
        List<PopupItem> trackOpts = new(), queue = new(), favorites = new();
        string title = Host.Loc["library.track_options"];

        string? artistName = null;
        AlbumInfo? album = null;
        if (grid.Count > 0)
        {
            if (SelectedTrack() is LibTrack track)
            {
                title = track.DisplayTitle;
                trackOpts.Add(new PopupItem { Label = Host.Loc["mini.play"], Activate = () => Host.PlayTracks(new[] { track.Url }, 0) });
                Action toggleFavorite = () =>
                {
                    track.Favorite = !track.Favorite;
                    if (track.Favorite) track.Banned = false;
                    Host.SetFavorite(track.Url, track.Favorite);
                    grid.Refresh();
                };
                favorites.Add(new PopupItem
                {
                    Label = Host.Loc["library.track_favorite"],
                    Kind = "favorite",
                    Value = () => HeartStyle.Glyph(track.Favorite),
                    KeepOpen = true,
                    Change = _ => toggleFavorite(),
                    Activate = toggleFavorite,
                });
                queue.Add(new PopupItem { Label = Host.Loc["mini.play_next"], Activate = () => Host.QueueWith(QueueMode.Next, new[] { track.Url }) });
                queue.Add(new PopupItem { Label = Host.Loc["mini.add_queue"], Activate = () => Host.QueueWith(QueueMode.Last, new[] { track.Url }) });
                favorites.Add(new PopupItem
                {
                    Label = Host.Loc["library.track_rating"],
                    Kind = "rating",
                    ValueStars = () => (int)Math.Round(track.Rating * 2),
                    KeepOpen = true,
                    Change = d => SetTrackHalves(track, Math.Clamp((int)Math.Round(track.Rating * 2) + d, 0, 10)),
                    Activate = () => SetTrackHalves(track, ((int)Math.Round(track.Rating * 2) + 1) % 11),
                });
                if (view.Kind == Kind.AlbumTracks) album = view.Album;   // favorito e nota do álbum só na página do álbum
            }
            else
            {
                List<string> urls = SelectedUrls();
                if (urls.Count > 0)
                {
                    queue.Add(new PopupItem { Label = Host.Loc["mini.play"], Activate = () => Host.PlayTracks(urls.Take(2000).ToList(), 0) });
                    queue.Add(new PopupItem { Label = Host.Loc["mini.shuffle"], Activate = () => Host.QueueWith(QueueMode.Shuffle, urls) });
                    queue.Add(new PopupItem { Label = Host.Loc["mini.play_next"], Activate = () => Host.QueueWith(QueueMode.Next, urls) });
                    queue.Add(new PopupItem { Label = Host.Loc["mini.add_queue"], Activate = () => Host.QueueWith(QueueMode.Last, urls) });
                }
                if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < albums.Count) album = albums[grid.CursorIndex];
                if (view.Kind == Kind.Artists && grid.CursorIndex < artists.Count) artistName = artists[grid.CursorIndex].Name;
                else if (view.Kind == Kind.ArtistAlbums && view.Artist != null) artistName = view.Artist.Name;
            }
        }

        if (album != null)
        {
            favorites.Add(AlbumFavoriteItem(album));
            favorites.Add(AlbumRatingItem(album));
        }
        if (!string.IsNullOrWhiteSpace(artistName))
        {
            string name = artistName;
            favorites.Add(new PopupItem
            {
                Label = Host.Loc["library.artist_favorite"],
                Kind = "favorite",
                Value = () => HeartStyle.Glyph(ArtistMarks.Current.IsFavorite(name)),
                KeepOpen = true,
                Change = _ => ArtistMarks.Current.Toggle(name),
                Activate = () => ArtistMarks.Current.Toggle(name),
            });
        }

        List<PopupItem> plugins = new();
        if (SelectedTrack() is LibTrack pluginTrack)
        {
            // the song's music video (in the mini player itself)
            if (Host.MusicVideoItem(PluginContext.FromTrack(pluginTrack)) is PopupItem watch) plugins.Add(watch);
            plugins.AddRange(Host.PluginItems(PluginContext.FromTrack(pluginTrack)));
        }
        else if (album != null) plugins.AddRange(Host.PluginItems(PluginContext.FromAlbum(album)));
        if (!string.IsNullOrWhiteSpace(artistName)) plugins.AddRange(Host.PluginItems(PluginContext.FromArtist(artistName)));

        if (Host.Config.MenuGroupRatings) favorites = favorites.OrderBy(i => i.Kind switch { "rating" => 0, "ban" => 2, _ => 1 }).ToList();
        bool optWord = Host.Config.MenuHeaderOptionsWord;
        string kindTitle = Host.Loc[view.Kind switch
        {
            Kind.Artists => optWord ? "hint.artist_options" : "menu.kind_artist",
            Kind.Albums or Kind.ArtistAlbums => optWord ? "hint.album_options" : "menu.kind_album",
            _ => optWord ? "hint.track_options" : "menu.kind_track",
        }];
        MenuGroups.Show((t, list) => Shell.ShowPopup(t, list), title, new (string, List<PopupItem>)[]
        {
            (Host.Loc["library.cat_track"], trackOpts),
            (Host.Loc["library.cat_queue"], queue),
            (Host.Loc["library.cat_favorites"], favorites),
            (Host.Loc["library.cat_plugins"], plugins),
        }, Host.Loc["hint.back"], Host.Config.MenuFlattenSingle, kindTitle, Host.Config.MenuHeader);
    }

    // ------------------------------------------------------------ opções de exibição (Select): ordenar, filtrar

    private static string Step(string[] options, string current, int delta)
    {
        int at = Math.Max(0, Array.IndexOf(options, current));
        return options[((at + delta) % options.Length + options.Length) % options.Length];
    }

    private (string First, bool FirstDesc, string Second, bool SecondDesc) SortOf()
    {
        AppConfig c = Host.Config;
        return view.Kind switch
        {
            Kind.Artists => (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc),
            Kind.Albums => (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc),
            _ => (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc),
        };
    }

    private void SetSort(string first, bool firstDesc, string second, bool secondDesc)
    {
        AppConfig c = Host.Config;
        switch (view.Kind)
        {
            case Kind.Artists: (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc) = (first, firstDesc, second, secondDesc); break;
            case Kind.Albums: (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc) = (first, firstDesc, second, secondDesc); break;
            default: (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc) = (first, firstDesc, second, secondDesc); break;
        }
    }

    /// <summary>Opções de exibição: busca, ordenação e filtros da lista da raiz (o que vale para a lista, não para o item).</summary>
    private void OpenViewOptions()
    {
        if (!Host.Library.Loaded) return;
        bool atRoot = trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks;
        List<PopupItem> items = new();
        items.Add(new PopupItem { Label = Host.Loc["search.title"], Activate = OpenSearch });

        if (atRoot)
        {
            string[] fields = view.Kind switch
            {
                Kind.Artists => LibraryService.ArtistSortFields,
                Kind.Albums => LibraryService.AlbumSortFields,
                _ => LibraryService.TrackSortFields,
            };
            string[] secondFields = new[] { "none" }.Concat(fields).ToArray();
            void Apply() => ShowView(0);

            items.Add(new PopupItem { Label = Host.Loc["sort.by"], Value = () => Host.Loc["sort.field." + SortOf().First], KeepOpen = true,
                Change = d => { var x = SortOf(); SetSort(Step(fields, x.First, d), x.FirstDesc, x.Second, x.SecondDesc); Apply(); } });
            items.Add(new PopupItem { Label = Host.Loc["sort.order"], Value = () => Host.Loc[SortOf().FirstDesc ? "sort.desc" : "sort.asc"], KeepOpen = true,
                Change = _ => { var x = SortOf(); SetSort(x.First, !x.FirstDesc, x.Second, x.SecondDesc); Apply(); } });
            items.Add(new PopupItem { Label = Host.Loc["sort.then"], Value = () => Host.Loc["sort.field." + SortOf().Second], KeepOpen = true,
                Change = d => { var x = SortOf(); SetSort(x.First, x.FirstDesc, Step(secondFields, x.Second, d), x.SecondDesc); Apply(); } });
            items.Add(new PopupItem { Label = Host.Loc["sort.then_order"], Value = () => Host.Loc[SortOf().SecondDesc ? "sort.desc" : "sort.asc"], KeepOpen = true,
                Change = _ => { var x = SortOf(); SetSort(x.First, x.FirstDesc, x.Second, !x.SecondDesc); Apply(); } });

            if (view.Kind == Kind.Artists)
            {
                items.Add(new PopupItem
                {
                    Label = Host.Loc["library.artist_filter"],
                    Value = () => Host.Loc["value.artistfilter_" + Host.Config.ArtistFilter],
                    KeepOpen = true,
                    Change = _ =>
                    {
                        Host.Config.ArtistFilter = Host.Config.ArtistFilter == "all" ? "favorites" : "all";
                        ShowView(0);
                    },
                });
            }
            if (view.Kind == Kind.Albums)
            {
                string[] filters = { "all", "favorites", "rated" };
                items.Add(new PopupItem
                {
                    Label = Host.Loc["library.album_filter"],
                    Value = () => Host.Loc["value.albumfilter_" + Host.Config.AlbumFilter],
                    KeepOpen = true,
                    Change = d =>
                    {
                        Host.Config.AlbumFilter = Step(filters, Host.Config.AlbumFilter, d);
                        ShowView(0);
                    },
                });
            }
        }

        Shell.ShowPopup(Host.Loc["library.options"], items);
    }

    private void ToggleBanSelected()
    {
        if (SelectedTrack() is not LibTrack track) return;
        track.Banned = !track.Banned;
        if (track.Banned) track.Favorite = false;
        Host.SetBan(track.Url, track.Banned);
        grid.Refresh();
        Host.ShowToast(Host.Loc[track.Banned ? "toast.banned" : "toast.unbanned"]);
    }

    /// <summary>R3: favorita a faixa, o álbum ou o artista selecionado.</summary>
    private void ToggleFavoriteSelected()
    {
        if (grid.Count == 0) return;
        if (SelectedTrack() is LibTrack track)
        {
            track.Favorite = !track.Favorite;
            if (track.Favorite) track.Banned = false;
            Host.SetFavorite(track.Url, track.Favorite);
            grid.Refresh();
            Host.ShowToast(Host.Loc[track.Favorite ? "toast.favorited" : "toast.unfavorited"]);
        }
        else if (view.Kind == Kind.Artists && grid.CursorIndex < artists.Count)
        {
            string name = artists[grid.CursorIndex].Name;
            ArtistMarks.Current.Toggle(name);
            grid.Refresh();
            Host.ShowToast(Host.Loc[ArtistMarks.Current.IsFavorite(name) ? "toast.artist_favorited" : "toast.artist_unfavorited"]);
        }
        else if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < albums.Count)
        {
            AlbumInfo album = albums[grid.CursorIndex];
            bool value = !AlbumMarks.Current.IsFavorite(album);
            AlbumMarks.Current.SetFavorite(album, value);
            grid.Refresh();
            Host.ShowToast(Host.Loc[value ? "toast.album_favorited" : "toast.album_unfavorited"]);
        }
    }

    /// <summary>The name a row files under (for the letter jumps): the artist's, or the album's or song's title or artist as sorted.</summary>
    private string NameAt(int i)
    {
        AppConfig c = Host.Config;
        return view.Kind switch
        {
            Kind.Artists or Kind.PeriodComposers => i < artists.Count ? artists[i].Name : "",
            Kind.Albums or Kind.ArtistAlbums => i < albums.Count ? (c.SortAlbums == "title" ? albums[i].Title : albums[i].Artist) : "",
            _ => i < tracks.Count ? (c.SortTracks == "title" ? tracks[i].Title : tracks[i].Artist) : "",
        };
    }

    private string LetterAt(int i) => Controls.Desktop.LetterBar.LetterFor(NameAt(i));

    /// <summary>Page Down: the first row of the next letter; Page Up: the start of this letter, or of the one before.</summary>
    private void JumpLetter(int direction)
    {
        if (grid.Count == 0) return;
        int at = Math.Clamp(grid.CursorIndex, 0, grid.Count - 1), to = at;
        string here = LetterAt(at);
        if (direction > 0)
        {
            while (to < grid.Count && LetterAt(to) == here) to++;
            if (to >= grid.Count) to = grid.Count - 1;
        }
        else
        {
            while (to > 0 && LetterAt(to - 1) == here) to--;
            if (to == at && to > 0)
            {
                string before = LetterAt(to - 1);
                to--;
                while (to > 0 && LetterAt(to - 1) == before) to--;
            }
        }
        grid.SetCursor(to);
    }

    /// <summary>Pula vários itens de uma vez (LT/RT e a roda do mouse), parando no começo e no fim da lista.</summary>
    private void JumpBy(int delta)
    {
        if (grid.Count == 0) return;
        grid.SetCursor(Math.Clamp(grid.CursorIndex + delta, 0, grid.Count - 1));
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up:
                // from the top of the list up into the buttons above it (the periods, a work's releases), and back down
                if (onPeriods || onReleases) return true;
                if (grid.CursorIndex < grid.Columns && periodScroll.Visibility == Visibility.Visible)
                {
                    onPeriods = true;
                    BuildPeriods();
                    return true;
                }
                if (grid.CursorIndex < grid.Columns && releaseScroll.Visibility == Visibility.Visible)
                {
                    onReleases = true;
                    BuildReleases();
                    return true;
                }
                grid.Move(0, -1);
                return true;
            case InputAction.Down:
                if (onPeriods)
                {
                    onPeriods = false;
                    BuildPeriods();
                    return true;
                }
                if (onReleases)
                {
                    onReleases = false;
                    BuildReleases();
                    return true;
                }
                grid.Move(0, 1);
                return true;
            // LT/RT: the categories, as in the main library (unless the triggers are set to jump through the list)
            case InputAction.SeekBack:
                if (trail.Count == 0 && Host.Library.Categories.Count > 1 && Host.Config.LibraryTriggers != "letters") StepCategory(-1);
                else JumpBy(-8);
                return true;
            case InputAction.SeekForward:
                if (trail.Count == 0 && Host.Library.Categories.Count > 1 && Host.Config.LibraryTriggers != "letters") StepCategory(1);
                else JumpBy(8);
                return true;
            case InputAction.Accept:
                if (onReleases && releaseSections.Count > 0)
                {
                    int section = releaseSections[Math.Clamp(releaseOn, 0, releaseSections.Count - 1)];
                    shownSection = shownSection == section ? null : section;
                    ShowView(0);
                    return true;
                }
                if (onPeriods)
                {
                    string key = PeriodKeys[Math.Clamp(periodOn, 0, PeriodKeys.Length - 1)];
                    periodPicked = periodPicked == key ? "" : key;
                    ShowView(0);
                    return true;
                }
                Activate();
                return true;
            case InputAction.TrackOptions: OpenOptions(); return true;   // opções do item selecionado (faixa, álbum, artista)
            case InputAction.Options: OpenViewOptions(); return true;    // Select: opções de exibição da lista
            case InputAction.ToggleFavorite: ToggleFavoriteSelected(); return true;
            case InputAction.ToggleBan: ToggleBanSelected(); return true;
            case InputAction.Search: OpenSearch(); return true;
            case InputAction.ToggleLyrics:   // triângulo / Y: volta ao "Tocando agora"
            case InputAction.RemoveItem:
                Shell.GoHome();
                return true;
            case InputAction.PrevTrack:   // LB/RB trocam de aba (como na biblioteca do player principal); Page Up: the letter before
                if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.PageUp)) JumpLetter(-1);
                else SwitchTo((tab + 2) % 3);
                return true;
            case InputAction.NextTrack:   // Page Down: the next letter
                if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.PageDown)) JumpLetter(1);
                else SwitchTo((tab + 1) % 3);
                return true;
            // ← →: the tabs; past the last (or before the first) tab, the next (or previous) category
            case InputAction.Left when onReleases && releaseSections.Count > 0:
                releaseOn = (releaseOn - 1 + releaseSections.Count) % releaseSections.Count;
                BuildReleases();
                return true;
            case InputAction.Right when onReleases && releaseSections.Count > 0:
                releaseOn = (releaseOn + 1) % releaseSections.Count;
                BuildReleases();
                return true;
            case InputAction.Left when onPeriods:
                periodOn = (periodOn - 1 + PeriodKeys.Length) % PeriodKeys.Length;
                BuildPeriods();
                return true;
            case InputAction.Right when onPeriods:
                periodOn = (periodOn + 1) % PeriodKeys.Length;
                BuildPeriods();
                return true;
            case InputAction.Left when trail.Count == 0:
                if (tab > 0) SwitchTo(tab - 1);
                else if (Host.Library.Categories.Count > 1) { StepCategory(-1); SwitchTo(2); }
                return true;
            case InputAction.Right when trail.Count == 0:
                if (tab < 2) SwitchTo(tab + 1);
                else if (Host.Library.Categories.Count > 1) { StepCategory(1); SwitchTo(0); }
                return true;
            case InputAction.Back:
                if (trail.Count > 0)
                {
                    (ViewState state, int cursor) = trail.Pop();
                    view = state;
                    ShowView(cursor, center: true);
                    return true;
                }
                if (Searching)
                {
                    SetQuery("");
                    return true;
                }
                Shell.GoBackOrHome();
                return true;
        }
        return false;
    }
}
