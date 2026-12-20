using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// Biblioteca com quatro abas (Artistas do álbum, Álbuns, Faixas, Playlists) e navegação em níveis:
/// Artistas → página do artista (álbuns, foto e biografia) → página do álbum (capa, faixas e discos);
/// Álbuns → página do álbum; Playlists → faixas da playlist. Voltar sobe um nível.
/// Cada lista pode ser grade, lista ou compacta e ter o tamanho ajustado; a ordenação tem dois níveis; o botão de opções
/// funciona em todos os níveis; as páginas do artista e do álbum podem ter fundo com a foto/capa.
/// </summary>
public sealed class LibraryScreen : ScreenPage
{
    private enum Kind { Artists, Albums, Tracks, Playlists, ArtistAlbums, AlbumTracks, PlaylistTracks }
    private enum CellType { None, ArtistTile, ArtistRow, AlbumTile, AlbumRow, TrackRow, AlbumList, PlaylistRow, ArtistCard, WorkRow, ShelfRow, TitleTile, DetailCard }

    private sealed record ViewState(Kind Kind, ArtistEntry? Artist = null, AlbumInfo? Album = null);
    private sealed record TabMemory(ViewState View, (ViewState State, int Cursor)[] Trail, int Cursor);

    private const int TabCount = 8;   // the most tabs a category has (the others are hidden)

    /// <summary>A tab: its name, what it shows, and (classical, soundtracks) which grouping of the category it lists.</summary>
    private sealed record TabDef(string Key, Kind Kind, string ArtistSource = "main", string AlbumSource = "main", bool Favorites = false);

    /// <summary>Every tab a category can have, in order (the first is always shown).</summary>
    private static List<TabDef> AllTabs(string category) => category switch
    {
        "classical" => new()
        {
            new("library.composers", Kind.Artists), new("library.works", Kind.Albums), new("library.performers", Kind.Artists, ArtistSource: "second"),
            new("library.albums", Kind.Albums, AlbumSource: "second"), new("library.tracks", Kind.Tracks), new("library.favorites", Kind.Albums, Favorites: true),
        },
        "soundtracks" => new()
        {
            new("library.franchises", Kind.Artists), new("library.games", Kind.Albums, AlbumSource: "games"), new("library.movies", Kind.Albums, AlbumSource: "movies"),
            new("library.shows", Kind.Albums, AlbumSource: "shows"), new("library.albums", Kind.Albums), new("library.st_composers", Kind.Artists, ArtistSource: "second"),
            new("library.tracks", Kind.Tracks),
        },
        _ => new()
        {
            new("library.artists", Kind.Artists), new("library.albums", Kind.Albums), new("library.genres", Kind.Artists, ArtistSource: "genre"),
            new("library.tracks", Kind.Tracks), new("library.playlists", Kind.Playlists), new("library.favorites", Kind.Albums, Favorites: true),
        },
    };

    /// <summary>The tabs a category can have, for the settings: (key, name key).</summary>
    public static IEnumerable<string> TabKeys(string category) => AllTabs(category).Skip(1).Select(d => d.Key);

    /// <summary>A tab is shown unless it was turned off (Settings › Appearance › Library › Tabs).</summary>
    public static bool TabShown(AppConfig config, string category, string key) =>
        !config.HiddenTabs.Contains(category + "/" + key) && !(key == "library.favorites" && !config.FavoritesTab)
        && !(key == "library.genres" && !config.GenresTab);   // (the Genres tab: off until turned on)

    /// <summary>The tabs of the category shown (the ones turned off are left out).</summary>
    private List<TabDef> Defs
    {
        get
        {
            string category = Host.Library.Category;
            List<TabDef> all = AllTabs(category);
            return all.Where((d, i) => i == 0 || TabShown(Host.Config, category, d.Key)).ToList();
        }
    }

    private TabDef Def
    {
        get
        {
            List<TabDef> defs = Defs;
            return defs[Math.Clamp(tab, 0, defs.Count - 1)];
        }
    }

    private bool CategoriesShown => Host.Library.Categories.Count > 1;

    private readonly StackPanel categoryBar = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel periodBar = new() { Orientation = Orientation.Horizontal };

    private static readonly string[] PeriodIds = { "all", "renaissance", "baroque", "classical", "romantic", "modern20", "contemporary" };

    /// <summary>Each category's color (the pill of the one shown, its tab underline).</summary>
    public static Color CategoryColor(string category) => category switch
    {
        "classical" => Color.FromRgb(0xE0, 0xA8, 0x4A),
        "soundtracks" => Color.FromRgb(0xA6, 0x8B, 0xFF),
        _ => Color.FromRgb(0x3A, 0xA0, 0xFF),
    };

    /// <summary>A button's glyph (LT, RT, LB, RB) in the controller style chosen, or its name in a small box.</summary>
    private FrameworkElement Glyph(InputAction action, string fallback, double size)
    {
        if (Host.HintGlyph(action, size * 1.1) is FrameworkElement glyph)
        {
            glyph.Margin = new Thickness(6, 0, 6, 0);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            return glyph;
        }
        return Chip(fallback, size);
    }

    private Border Chip(string text, double size) => new()
    {
        Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255)),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(7, 2, 7, 3),
        Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = size * 0.62, FontWeight = FontWeights.Bold, Foreground = Host.Style.SecondaryBrush },
    };

    /// <summary>A pill button (category, period), in the look chosen in the settings (PillLook).</summary>
    private Border Pill(string text, bool on, bool focused, Color color, double size, Action click)
    {
        TextBlock label = new() { Text = text, FontSize = size, FontFamily = Host.Style.TitleFont };
        Border pill = new()
        {
            Padding = new Thickness(size * 0.8, size * 0.25, size * 0.8, size * 0.3),
            Margin = new Thickness(2, 0, 2, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = label,
        };
        PillLook.Apply(pill, label, on, focused, PillLook.ColorOf(Host.Config.PillColor, color, Host.Style), Host.Config.PillStyle, Host.Style);
        pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return pill;
    }

    // ---- the header's buttons with the controller: ↑ from the top of the list reaches the period buttons, then the categories
    private enum HeaderZone { None, Periods, Categories, Recordings, Versions }
    private HeaderZone headerZone;
    private int headerIndex;
    private readonly List<Action> periodActions = new(), categoryActions = new();

    private void FocusHeader(HeaderZone zone)
    {
        headerZone = zone;
        if (zone == HeaderZone.Versions) versionRow = 0;
        headerIndex = zone switch
        {
            HeaderZone.Periods => Math.Max(0, VisiblePeriods().IndexOf(Host.Config.ComposerPeriod)),
            HeaderZone.Categories => Math.Max(0, Host.Library.Categories.ToList().IndexOf(Host.Library.Category)),
            HeaderZone.Recordings => recording,
            HeaderZone.Versions => ValueIndex(),
            _ => 0,
        };
        grid.Opacity = zone == HeaderZone.None ? 1 : 0.7;   // the list steps back while a button is chosen
        UpdateCategoryBars();
        if (WorkPage) ShowRecordings();
        if (VersionPage) ShowVersions();
        Host.RefreshHints();
    }

    /// <summary>The controller on the header's buttons: ← → choose, A presses, ↑ ↓ go between the rows and back to the list.</summary>
    private bool HandleHeader(InputAction action)
    {
        int count = headerZone switch
        {
            HeaderZone.Periods => periodActions.Count,
            HeaderZone.Categories => categoryActions.Count,
            HeaderZone.Recordings => recordingSections.Count,
            HeaderZone.Versions => VersionLevels() is { Count: > 0 } lv ? lv[Math.Min(versionRow, lv.Count - 1)].Values.Count : 0,
            _ => 0,
        };
        switch (action)
        {
            case InputAction.Left:
            case InputAction.Right:
                if (count == 0) return true;
                headerIndex = Math.Clamp(headerIndex + (action == InputAction.Right ? 1 : -1), 0, count - 1);
                if (headerZone == HeaderZone.Recordings) ShowRecordings();
                else if (headerZone == HeaderZone.Versions) ShowVersions();
                else UpdateCategoryBars();
                SoundService.Instance?.Play(UiSound.Move);
                return true;
            case InputAction.Accept:
                if (headerZone == HeaderZone.Periods && headerIndex < periodActions.Count) periodActions[headerIndex]();
                else if (headerZone == HeaderZone.Categories && headerIndex < categoryActions.Count) categoryActions[headerIndex]();
                else if (headerZone == HeaderZone.Recordings && headerIndex != recording) ChooseRecording(headerIndex);
                else if (headerZone == HeaderZone.Versions) ChooseVersionAt(headerIndex);
                return true;
            case InputAction.Up:
                if (headerZone == HeaderZone.Versions && versionRow > 0) { versionRow--; headerIndex = ValueIndex(); ShowVersions(); SoundService.Instance?.Play(UiSound.Move); }
                else if (headerZone == HeaderZone.Periods && CategoriesShown) FocusHeader(HeaderZone.Categories);
                return true;
            case InputAction.Down:
                if (headerZone == HeaderZone.Versions && VersionLevels() is { } below && versionRow < below.Count - 1)
                {
                    versionRow++;
                    headerIndex = ValueIndex();
                    ShowVersions();
                    SoundService.Instance?.Play(UiSound.Move);
                    return true;
                }
                FocusHeader(headerZone == HeaderZone.Categories && periodBar.Visibility == Visibility.Visible ? HeaderZone.Periods : HeaderZone.None);
                return true;
            case InputAction.Back:
                FocusHeader(HeaderZone.None);
                return true;
            default:
                FocusHeader(HeaderZone.None);
                return false;   // anything else works as usual
        }
    }

    private List<string> VisiblePeriods()
    {
        HashSet<string> has = Host.Library.GetArtists("name", false).Select(a => a.Period).Where(p => p.Length > 0).ToHashSet();
        return PeriodIds.Where(p => p == "all" || has.Contains(p)).ToList();
    }

    /// <summary>The category switch (when there is more than one), the search for the mouse, and the composers' period buttons.</summary>
    private void UpdateCategoryBars()
    {
        categoryBar.Children.Clear();
        periodBar.Children.Clear();
        categoryActions.Clear();
        periodActions.Clear();
        double size = Math.Max(15, Host.Style.Def.TitleSize * 0.5);
        if (CategoriesShown)
        {
            categoryBar.Visibility = Visibility.Visible;
            StackPanel inside = new() { Orientation = Orientation.Horizontal };
            if (Host.Config.LibraryTriggers != "letters") inside.Children.Add(Glyph(InputAction.SeekBack, "LT", size));
            int i = 0;
            foreach (string category in Host.Library.Categories)
            {
                string c = category;
                bool focused = headerZone == HeaderZone.Categories && headerIndex == i++;
                // searching: how many songs each category has for it (the search looks in all three)
                string name = Caps(L("category." + c)) + (Searching && categoryCounts.TryGetValue(c, out int found) ? "  " + found : "");
                inside.Children.Add(Pill(name, c == Host.Library.Category, focused, CategoryColor(c), size, () => SwitchCategoryTo(c)));
                categoryActions.Add(() => SwitchCategoryTo(c));
            }
            if (Host.Config.LibraryTriggers != "letters") inside.Children.Add(Glyph(InputAction.SeekForward, "RT", size));
            categoryBar.Children.Add(inside);
        }
        else categoryBar.Visibility = Visibility.Collapsed;
        UpdateSearchButton(size);
        topLine.Visibility = Visibility.Visible;   // the count is there too

        // composers: All periods · Baroque · Classical · Romantic...
        bool periods = Host.Library.Category == "classical" && trail.Count == 0 && view.Kind == Kind.Artists && Def.ArtistSource == "main"
                       && Host.Library.GetArtists("name", false).Any(a => a.Period.Length > 0);
        periodBar.Visibility = periods ? Visibility.Visible : Visibility.Collapsed;
        if (!periods)
        {
            if (headerZone == HeaderZone.Periods) { headerZone = HeaderZone.None; grid.Opacity = 1; }
            return;
        }
        int at = 0;
        foreach (string period in VisiblePeriods())
        {
            string p = period;
            void Choose()
            {
                Host.Config.ComposerPeriod = p;
                ShowView(0, animate: false);
            }
            bool focused = headerZone == HeaderZone.Periods && headerIndex == at++;
            Border chip = Pill(Caps(L("period." + p)), Host.Config.ComposerPeriod == p, focused, CategoryColor("classical"), size * 0.8, Choose);
            chip.Margin = new Thickness(0, 0, 6, 4);
            periodBar.Children.Add(chip);
            periodActions.Add(Choose);
        }
    }

    // ---- the search for the mouse (top right): a bar with what is searched, or only the magnifier
    private readonly Border searchButton = new() { Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
    private readonly Grid topLine = new();

    // the two buttons beside the search: finding music (Soulseek…) and the new music waiting to be looked over
    private readonly Border findMusicButton = new() { Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly Border queueButton = new() { Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly StackPanel tabLine = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl tabLeft = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 6), Focusable = false };
    private readonly ContentControl tabRight = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6), Focusable = false };

    private void UpdateSearchButton(double size)
    {
        string mode = Host.Config.LibrarySearchButton;
        searchButton.Visibility = mode is "bar" or "icon" ? Visibility.Visible : Visibility.Collapsed;
        if (searchButton.Visibility != Visibility.Visible) return;
        ScreenTheme style = Host.Style;
        StackPanel inside = new() { Orientation = Orientation.Horizontal };
        double glyph = size * 0.95;
        System.Windows.Shapes.Path lens = new()
        {
            Data = Geometry.Parse("M10,3 A7,7 0 1 1 9.99,3 Z M15.2,15.2 L21,21"),
            Stroke = Searching ? style.TextBrush : style.SecondaryBrush,
            StrokeThickness = 2.2,
            Stretch = Stretch.Uniform,
            Width = glyph, Height = glyph,
            VerticalAlignment = VerticalAlignment.Center,
        };
        inside.Children.Add(lens);
        if (mode == "bar")
        {
            inside.Children.Add(new TextBlock
            {
                Text = Searching ? query : L(LyricsOn ? "search.lyrics_everything" : "search.everything"),
                FontSize = size * 0.9,
                FontFamily = style.Font,
                Foreground = Searching ? style.TextBrush : style.SecondaryBrush,
                Margin = new Thickness(size * 0.5, 0, Searching ? size * 0.4 : 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 340,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (Searching) inside.Children.Add(new TextBlock { Text = "✕", FontSize = size * 0.8, Foreground = style.DimBrush, VerticalAlignment = VerticalAlignment.Center, Tag = "clear" });
        }
        // the switch: what the search looks in now, a click changes it (Search lyrics ↔ Search music)
        if (Host.Lyrics.Available)
            inside.Children.Add(new TextBlock
            {
                Text = LyricsOn ? "♪  " + L("search.mode_lyrics") : L("search.mode_music"),
                FontSize = size * 0.72,
                FontFamily = style.Font,
                Foreground = LyricsOn ? style.AccentBrush : style.DimBrush,
                Margin = new Thickness(size * 0.6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Tag = "mode",
            });
        searchButton.Child = inside;
        searchButton.Padding = mode == "bar" ? new Thickness(size * 0.9, size * 0.5, size * 0.9, size * 0.55) : new Thickness(size * 0.6);
        searchButton.Background = Host.Config.LibrarySearchBackground ? CellHelper.Brush(Color.FromArgb(0x1E, 255, 255, 255)) : Brushes.Transparent;
        searchButton.CornerRadius = new CornerRadius(style.Def.RowRadius);

        // the two buttons beside it: finding music, and the library queue (only when there is something to open)
        void SideButton(Border button, string labelKey, bool show, int count)
        {
            button.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            StackPanel line = new() { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock
            {
                Text = L(labelKey) + (count > 0 ? "  " + count : ""), FontSize = size * 0.8, FontFamily = style.Font,
                Foreground = style.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center,
            });
            button.Child = line;
            button.Padding = new Thickness(size * 0.8, size * 0.45, size * 0.8, size * 0.5);
            button.Background = CellHelper.Brush(Color.FromArgb(0x1E, 255, 255, 255));
            button.CornerRadius = searchButton.CornerRadius;
        }
        SideButton(findMusicButton, "menu.find_music", PluginService.All.Any(p => p.Enabled && p.IsSource), 0);
        int waiting = Host.ReviewItems().Count();
        SideButton(queueButton, "menu.review", waiting > 0, waiting);
    }

    private readonly HashSet<string> askedComposers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The composers' years and periods come from MusicBrainz (through the engine), once each.</summary>
    private void AskComposerYears(LibraryService library)
    {
        List<string> names = library.ComposersWithoutYears.Where(n => askedComposers.Add(n)).Take(200).ToList();
        if (names.Count > 0) Host.Send(new { cmd = "composer_info", names });
    }

    private void SwitchCategoryTo(string category)
    {
        IReadOnlyList<string> list = Host.Library.Categories;
        int from = list.ToList().IndexOf(Host.Library.Category), to = list.ToList().IndexOf(category);
        if (from < 0 || to < 0 || from == to) return;
        SwitchCategory(to - from);
    }

    /// <summary>LT / RT: the next or previous category (back at the top of the same tab).</summary>
    /// <summary>Each category's last tab and place in it (the tab is also kept between sessions).</summary>
    private readonly Dictionary<string, (string Tab, int Cursor)> categoryPlace = new();
    private bool placeRestored;

    private void SwitchCategory(int d)
    {
        IReadOnlyList<string> list = Host.Library.Categories;
        if (list.Count < 2) return;
        int at = Math.Max(0, list.ToList().IndexOf(Host.Library.Category));
        string next = list[((at + d) % list.Count + list.Count) % list.Count];
        // where we were here (inside a page: the place in the tab's list)
        int rootCursor = trail.Count > 0 ? trail.ToArray()[^1].Cursor : grid.CursorIndex;
        categoryPlace[Host.Library.Category] = (Def.Key, rootCursor);
        memory.Clear();
        trail.Clear();
        shelfPick = 0;
        seenCategory = next;   // this screen's own switch (its place is restored below)
        Host.Library.SetCategory(next);
        Host.Config.LibraryCategory = next;
        if (headerZone == HeaderZone.Categories) headerIndex = Math.Max(0, Host.Library.Categories.ToList().IndexOf(Host.Library.Category));
        else if (headerZone != HeaderZone.None) { headerZone = HeaderZone.None; grid.Opacity = 1; }
        // back to this category's own tab and place (its first tab the first time)
        int cursor = 0;
        string? lastTab = categoryPlace.TryGetValue(next, out var place) ? place.Tab : Host.Config.LastTabs.GetValueOrDefault(next);
        if (place.Tab != null) cursor = place.Cursor;
        tab = Math.Max(0, Defs.FindIndex(t => t.Key == lastTab));
        view = RootFor(tab);
        ShowView(cursor, center: cursor > 0);
        SoundService.Instance?.Play(UiSound.Tab);
    }

    private readonly PageBackdrop backdrop = new();
    private readonly Grid root = new();
    private readonly Border[] tabs = new Border[TabCount];
    private readonly TextBlock[] tabLabels = new TextBlock[TabCount];
    private readonly TextBlock subtitle = new() { FontSize = 18 };
    private readonly TextBlock countText = new() { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock statusText = new() { FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly VirtualGrid grid = new();
    private readonly TranslateTransform gridShift = new();
    private readonly Stack<(ViewState State, int Cursor)> trail = new();
    private readonly Dictionary<string, TabMemory> memory = new();   // by the tab's key (a tab turned on or off moves the others' places)

    // Painel lateral das páginas do artista e do álbum
    private readonly Grid content = new();
    private readonly ColumnDefinition detailColumn = new() { Width = new GridLength(0) };
    private readonly Border detail = new() { Width = 300, Margin = new Thickness(0, 14, 34, 0), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly ContentControl detailVisual = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock detailTitle = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock detailArtist = new() { FontSize = 17, FontWeight = FontWeights.Light, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Border videosButton = new()
    {
        Margin = new Thickness(0, 12, 0, 4), Padding = new Thickness(14, 7, 16, 8), CornerRadius = new CornerRadius(18), Cursor = System.Windows.Input.Cursors.Hand,
        HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)),
    };
    private readonly TextBlock videosButtonText = new() { FontSize = 15 };
    private readonly TextBlock detailMeta = new() { FontSize = 14, FontWeight = FontWeights.Light, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock detailBio = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    private readonly ScrollViewer detailBioScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Image albumCover = new() { Stretch = Stretch.UniformToFill, Width = 300, Height = 300 };
    private readonly Border albumCoverHost = new() { Width = 300, Height = 300, ClipToBounds = false };
    private ShapedImage? artistPhoto;

    // the work's page (in place of the side panel)
    private readonly StackPanel workPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 4) };
    private readonly TextBlock pageBack = new() { FontSize = 14, Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock workTitle = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock workMeta = new() { FontSize = 16, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock workFacts = new() { FontSize = 15, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock workAbout = new() { FontSize = 14, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 64, MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
    // ---- the versions of an album (bundled by release version, media type or file format)
    private readonly StackPanel versionStrip = new() { Orientation = Orientation.Vertical };   // (a row for each level: edition, medium, format)
    private readonly ScrollViewer versionScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(0, 12, 0, 4), Visibility = Visibility.Collapsed };

    private bool VersionPage => view.Kind == Kind.AlbumTracks && view.Album is { IsWork: false, Versions.Count: > 1 };

    private int VersionIndex() => view.Album?.Versions?.IndexOf(view.Album) ?? -1;

    private int versionRow;

    /// <summary>One row of version buttons: the values to choose from, the one shown, and the version each leads to.</summary>
    private sealed record VersionLevelInfo(List<string> Values, Func<string, string> Label, string Current, Func<string, AlbumInfo> Pick);

    /// <summary>The rows, as on the desktop: the editions; under them the media of the chosen edition; under those the file
    /// formats of the chosen medium. A row with only one choice is left out.</summary>
    private List<VersionLevelInfo> VersionLevels()
    {
        List<VersionLevelInfo> levels = new();
        if (view.Album is not { Versions: { Count: > 1 } versions } album) return levels;
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        List<string> editions = versions.Select(v => v.VersionEdition).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<AlbumInfo> ofEdition = versions.Where(v => Same(v.VersionEdition, album.VersionEdition)).ToList();
        List<string> medias = ofEdition.Select(v => v.VersionMedia).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<AlbumInfo> ofMedia = ofEdition.Where(v => Same(v.VersionMedia, album.VersionMedia)).ToList();
        List<string> formats = ofMedia.Select(v => v.VersionFormat).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AlbumInfo Closest(IEnumerable<AlbumInfo> among) =>
            among.OrderByDescending(v => Same(v.VersionMedia, album.VersionMedia) ? 2 : 0)
                 .ThenByDescending(v => Same(v.VersionFormat, album.VersionFormat) ? 1 : 0).First();
        if (editions.Count > 1)
            levels.Add(new(editions, e => e.Length > 0 ? e : L("version.standard"), album.VersionEdition, e => Closest(versions.Where(v => Same(v.VersionEdition, e)))));
        if (medias.Count > 1)
            levels.Add(new(medias, m => m.Length > 0 ? m : "—", album.VersionMedia, m => Closest(ofEdition.Where(v => Same(v.VersionMedia, m)))));
        if (formats.Count > 1)
            levels.Add(new(formats, f => f.Length > 0 ? f : "—", album.VersionFormat, f => ofMedia.First(v => Same(v.VersionFormat, f))));
        // (several versions told apart in a way the rows don't show: the plain list)
        if (levels.Count == 0)
            levels.Add(new(versions.Select((v, n) => n.ToString()).ToList(), n => versions[int.Parse(n)].VersionLabel is { Length: > 0 } l ? l : L("version.standard"),
                VersionIndex().ToString(), n => versions[int.Parse(n)]));
        return levels;
    }

    /// <summary>Where the version shown is in the row being chosen from.</summary>
    private int ValueIndex()
    {
        List<VersionLevelInfo> levels = VersionLevels();
        if (levels.Count == 0) return 0;
        VersionLevelInfo level = levels[Math.Clamp(versionRow, 0, levels.Count - 1)];
        return Math.Max(0, level.Values.FindIndex(v => string.Equals(v, level.Current, StringComparison.OrdinalIgnoreCase)));
    }

    private void ShowVersions()
    {
        versionStrip.Children.Clear();
        List<VersionLevelInfo> levels = VersionLevels();
        if (levels.Count == 0) return;
        versionRow = Math.Clamp(versionRow, 0, levels.Count - 1);
        ScreenTheme style = Host.Style;
        Color color = InfoColor;
        for (int r = 0; r < levels.Count; r++)
        {
            int row = r;
            VersionLevelInfo level = levels[r];
            StackPanel line = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            for (int i = 0; i < level.Values.Count; i++)
            {
                int index = i;
                string value = level.Values[i];
                bool chosen = string.Equals(value, level.Current, StringComparison.OrdinalIgnoreCase);
                bool focused = headerZone == HeaderZone.Versions && versionRow == r && headerIndex == i;
                Border chip = new()
                {
                    Child = new TextBlock { Text = level.Label(value), FontSize = 15, FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = style.Font, Foreground = style.TextBrush },
                    Padding = new Thickness(14, 6, 14, 7), Margin = new Thickness(0, 0, 10, 0), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2),
                    BorderBrush = focused ? style.FrameBrush : chosen ? CellHelper.Brush(Color.FromArgb(0x90, color.R, color.G, color.B)) : Brushes.Transparent,
                    Background = chosen ? CellHelper.Brush(Color.FromArgb(0x33, color.R, color.G, color.B)) : CellHelper.Brush(Color.FromArgb(0x14, 255, 255, 255)),
                    Cursor = System.Windows.Input.Cursors.Hand,
                };
                chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; versionRow = row; ChooseVersionAt(index); };
                line.Children.Add(chip);
                if (focused) chip.Loaded += (_, _) => chip.BringIntoView();
            }
            versionStrip.Children.Add(line);
        }
    }

    /// <summary>The button at this place in the chosen row pressed.</summary>
    private void ChooseVersionAt(int index)
    {
        List<VersionLevelInfo> levels = VersionLevels();
        if (levels.Count == 0 || view.Album?.Versions is not { Count: > 1 } versions) return;
        VersionLevelInfo level = levels[Math.Clamp(versionRow, 0, levels.Count - 1)];
        if (index < 0 || index >= level.Values.Count) return;
        AlbumInfo target = level.Pick(level.Values[index]);
        if (ReferenceEquals(target, view.Album)) return;
        ChooseVersion(versions.IndexOf(target));
    }

    /// <summary>Shows another version of the album (its songs below).</summary>
    private void ChooseVersion(int index)
    {
        if (view.Album?.Versions is not { Count: > 1 } versions) return;
        index = ((index % versions.Count) + versions.Count) % versions.Count;
        view = view with { Album = versions[index] };
        if (headerZone == HeaderZone.Versions) headerIndex = ValueIndex();
        ShowView(0, animate: false);
        SoundService.Instance?.Play(UiSound.Tab);
    }

    private readonly StackPanel recordingStrip = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer recordingScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(0, 14, 0, 0) };
    private List<int> recordingSections = new();
    private int recording;
    private string? detailCoverKey;
    private int detailVersion;
    private int backdropVersion;

    private int ActiveTabs => Defs.Count;
    private bool OnFavoritesTab => Def.Favorites;

    private ViewState view = new(Kind.Artists);
    private int tab;

    // Busca: filtra as listas principais (artistas, álbuns e faixas) pelo texto digitado
    private string query = "";
    private string[] queryTokens = Array.Empty<string>();
    private readonly int[] queryCounts = new int[3];
    private CellType cellType = CellType.None;
    private bool centerNext;

    // O que a grade mostra agora (a mesma lista usada para desenhar, abrir e adicionar à fila)
    private IReadOnlyList<ArtistEntry> shownArtists = Array.Empty<ArtistEntry>();
    private IReadOnlyList<AlbumInfo> shownAlbums = Array.Empty<AlbumInfo>();
    private IReadOnlyList<LibTrack> shownTracks = Array.Empty<LibTrack>();
    private List<object> albumItems = new();          // faixas e cabeçalhos de disco da página do álbum
    private List<int> itemTrackIndex = new();         // posição na lista de faixas (ou -1 para cabeçalho)

    // Playlists
    private List<PlaylistInfo> playlists = new();
    private List<LibTrack> playlistTracks = new();
    private PlaylistInfo? openPlaylist;
    private bool waitingPlaylist;

    private (string Artist, string? Album)? pendingJump;

    public LibraryScreen(IScreenHost host) : base(host)
    {
        Children.Add(backdrop);

        root.Margin = PageMargin;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        StackPanel tabBar = new() { Orientation = Orientation.Horizontal };
        for (int i = 0; i < TabCount; i++)
        {
            int index = i;
            TextBlock label = new() { FontSize = 34 };
            Border border = new()
            {
                Child = label,
                Padding = new Thickness(2, 0, 2, 6),
                Margin = new Thickness(0, 0, 36, 0),
                BorderThickness = new Thickness(0, 0, 0, 4),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            border.MouseLeftButtonUp += (_, _) => SwitchTab(index);
            tabs[i] = border;
            tabLabels[i] = label;
            tabBar.Children.Add(border);
        }
        // the category switch above the tabs (Modern · Classical · Soundtracks, LT / RT) with the search for the mouse at the right,
        // the tabs with the count at the right, and, for composers, their periods
        StackPanel header = new();
        topLine.Margin = new Thickness(0, 0, 0, 14);
        topLine.Children.Add(categoryBar);
        categoryBar.HorizontalAlignment = HorizontalAlignment.Left;
        // at the right: how many are shown, and the search for the mouse (they never sit under the tabs)
        StackPanel topRight = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        countText.VerticalAlignment = VerticalAlignment.Center;
        topRight.Children.Add(countText);
        // Find music and the library queue, as buttons you can reach with the controller or the keyboard
        topRight.Children.Add(findMusicButton);
        topRight.Children.Add(queueButton);
        topRight.Children.Add(searchButton);
        findMusicButton.MouseLeftButtonUp += (_, e) => { e.Handled = true; Host.OpenFindMusic(); };
        queueButton.MouseLeftButtonUp += (_, e) => { e.Handled = true; Host.OpenReviewScreen(); };
        topLine.Children.Add(topRight);
        searchButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (e.OriginalSource is TextBlock { Tag: "clear" }) SetQuery("");
            else if (e.OriginalSource is TextBlock { Tag: "mode" }) ToggleLyricsSearch();
            else OpenSearch();
        };
        periodBar.Margin = new Thickness(0, 14, 0, 0);
        header.Children.Add(topLine);
        // the tabs, between their LB / RB glyphs; when they don't fit, they get smaller (never under something else)
        tabLine.Children.Add(tabLeft);
        tabLine.Children.Add(tabBar);
        tabLine.Children.Add(tabRight);
        header.Children.Add(new Viewbox { Child = tabLine, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        header.Children.Add(periodBar);
        root.Children.Add(header);

        Grid.SetRow(subtitle, 1);
        subtitle.Margin = new Thickness(0, 8, 0, 6);
        root.Children.Add(subtitle);

        // a work's page: what it is, when it was composed, what Wikipedia says, and its recordings as cards
        pageBack.MouseLeftButtonUp += (_, e) => { e.Handled = true; HandleAction(InputAction.Back); };
        workPanel.Children.Add(pageBack);
        workPanel.Children.Add(workTitle);
        workPanel.Children.Add(workMeta);
        workPanel.Children.Add(workFacts);
        workPanel.Children.Add(workAbout);
        recordingScroll.Content = recordingStrip;
        workPanel.Children.Add(recordingScroll);
        Grid.SetRow(workPanel, 1);
        root.Children.Add(workPanel);
        // an album with other versions bundled with it: a button each, above its songs
        versionScroll.Content = versionStrip;
        Grid.SetRow(versionScroll, 1);
        root.Children.Add(versionScroll);

        // Área de conteúdo: painel lateral (opcional) + lista
        content.ColumnDefinitions.Add(detailColumn);
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        albumCoverHost.Child = albumCover;
        albumCoverHost.SizeChanged += (_, _) => CellHelper.RoundClip(albumCoverHost, Host.Style.Look.CoverRadius);
        detailBioScroll.Content = detailBio;
        StackPanel detailStack = new();
        detailStack.Children.Add(detailVisual);
        detailStack.Children.Add(detailTitle);
        detailStack.Children.Add(detailArtist);
        detailStack.Children.Add(detailMeta);
        // on an artist's page: a button to the artist's videos
        videosButton.Child = videosButtonText;
        videosButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (view.Artist is ArtistEntry a) Host.OpenArtistVideos(a.Name);
        };
        videosButton.MouseEnter += (_, _) => videosButton.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
        videosButton.MouseLeave += (_, _) => videosButton.Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255));
        detailStack.Children.Add(videosButton);
        detailStack.Children.Add(detailBioScroll);
        detail.Child = detailStack;
        content.Children.Add(detail);
        content.SizeChanged += (_, e) => detailBioScroll.MaxHeight = Math.Max(90, e.NewSize.Height - 360);

        grid.RenderTransform = gridShift;
        grid.Activated += index => Activate(index);
        grid.CursorChanged += OnCursorChanged;
        Grid.SetColumn(grid, 1);
        content.Children.Add(grid);
        EdgeFade.Attach(grid);   // esmaece o que as abas cortam em cima
        Grid.SetColumnSpan(statusText, 2);
        content.Children.Add(statusText);

        Grid.SetRow(content, 2);
        root.Children.Add(content);
        Children.Add(root);
    }

    // ------------------------------------------------------------ ciclo de vida

    /// <summary>The category this screen last showed: another one chosen elsewhere (the mini player) starts over at its tab.</summary>
    private string? seenCategory;

    private void SyncCategory()
    {
        string now = Host.Library.Category;
        if (seenCategory != null && seenCategory != now)
        {
            memory.Clear();
            trail.Clear();
            shelfPick = 0;
            string? lastTab = categoryPlace.TryGetValue(now, out var place) ? place.Tab : Host.Config.LastTabs.GetValueOrDefault(now);
            tab = Math.Max(0, Defs.FindIndex(t => t.Key == lastTab));
            view = RootFor(tab);
        }
        seenCategory = now;
    }

    public override void OnShow()
    {
        Host.EnsureLibrary();
        SyncCategory();
        headerZone = HeaderZone.None;
        grid.Opacity = 1;
        if (!placeRestored && Host.Config.LastTabs.TryGetValue(Host.Library.Category, out string? saved) && Defs.FindIndex(t => t.Key == saved) is int savedAt and > 0)
        {
            tab = savedAt;
            trail.Clear();
            view = RootFor(tab);
        }
        placeRestored = true;
        if (tab >= ActiveTabs)
        {
            tab = 0;
            trail.Clear();
            view = RootFor(0);
        }
        AlbumMarks.Current.Changed -= OnMarksChanged;
        AlbumMarks.Current.Changed += OnMarksChanged;
        ArtistMarks.Current.Changed -= OnMarksChanged;
        ArtistMarks.Current.Changed += OnMarksChanged;
        if (Def.Kind == Kind.Playlists) Host.Send(new { cmd = "get_playlists" });
        Restyle();
        if (!TryApplyJump())
        {
            int at = restoreCursor >= 0 ? restoreCursor : grid.CursorIndex;
            restoreCursor = -1;
            ShowView(at, animate: false);
        }
    }

    private void OnMarksChanged()
    {
        // favoritou ou deu nota: refaz os rótulos (e, na aba Favoritos, a própria lista)
        if (view.Kind == Kind.Artists && Host.Config.ArtistFilter == "favorites") ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
        else if (OnFavoritesTab && view.Kind == Kind.Albums) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
        else
        {
            UpdateDetail();
            grid.Refresh();
        }
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        root.Margin = PageMargin;
        subtitle.Foreground = style.SecondaryBrush;
        countText.Foreground = style.DimBrush;
        statusText.Foreground = style.SecondaryBrush;
        detailTitle.Foreground = style.TextBrush;
        detailArtist.Foreground = style.SecondaryBrush;
        detailMeta.Foreground = style.DimBrush;
        detailBio.Foreground = style.SecondaryBrush;
        CellHelper.RoundClip(albumCoverHost, style.Look.CoverRadius);
        UpdateHeader();
        grid.Refresh();
    }

    public override void DataChanged()
    {
        SyncCategory();
        if (TryApplyJump()) return;
        RecountQuery();   // a biblioteca mudou (carregou, ou tags foram editadas): refaz as contagens da busca
        ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
    }

    public override void PlayingChanged() => grid.Refresh();

    // ------------------------------------------------------------ abertura direta de uma aba (atalho de playlists)

    /// <summary>The Playlists tab (it is in the modern category).</summary>
    public void ShowPlaylists()
    {
        if (Host.Library.Category != "modern")
        {
            memory.Clear();
            trail.Clear();
            seenCategory = "modern";
            Host.Library.SetCategory("modern");
            Host.Config.LibraryCategory = "modern";
        }
        ShowTab(Math.Max(0, Defs.FindIndex(d => d.Kind == Kind.Playlists)));
    }

    public void ShowTab(int index)
    {
        if (index == tab && trail.Count == 0) return;
        SwitchTab(index);
    }

    // ------------------------------------------------------------ playlists

    public void SetPlaylists(List<PlaylistInfo> list)
    {
        playlists = list;
        if (view.Kind == Kind.Playlists) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, list.Count - 1)), animate: false);
    }

    public void SetPlaylistTracks(string url, List<LibTrack> list)
    {
        if (openPlaylist == null || openPlaylist.Url != url) return;
        bool again = !waitingPlaylist;   // the same playlist, changed: the cursor stays where it was
        playlistTracks = list;
        waitingPlaylist = false;
        if (view.Kind == Kind.PlaylistTracks) ShowView(again ? Math.Min(grid.CursorIndex, Math.Max(0, list.Count - 1)) : 0, animate: false);
    }

    // ------------------------------------------------------------ playlists: make, fill, rename, delete

    /// <summary>A playlist was made, changed or deleted: the list again, and the open playlist's songs.</summary>
    public void OnPlaylistChanged(string? url)
    {
        Host.Send(new { cmd = "get_playlists" });
        if (openPlaylist != null && (url == null || url == openPlaylist.Url))
            Host.Send(new { cmd = "get_playlist_tracks", url = openPlaylist.Url, offset = 0, limit = 2000 });
    }

    /// <summary>The track menu's "Playlists" group: add to one, make one with these songs, take one out of this one.</summary>
    private List<PopupItem> PlaylistItems(List<string> urls)
    {
        List<PopupItem> items = new();
        if (urls.Count == 0) return items;
        items.Add(new PopupItem { Label = L("playlists.add_to"), IsGroup = true, Activate = () => AddToPlaylistMenu(urls) });
        items.Add(new PopupItem { Label = L("playlists.new_with"), IsGroup = true, Activate = () => NewPlaylist(urls) });
        if (view.Kind == Kind.PlaylistTracks && openPlaylist is PlaylistInfo list && SelectedTrack() != null)
        {
            int index = grid.CursorIndex;
            items.Add(new PopupItem
            {
                Label = L("playlists.remove_from"),
                Activate = () =>
                {
                    Host.Send(new { cmd = "playlist_remove", url = list.Url, indices = new[] { index } });
                    Host.ShowToast(Host.Loc.Format("playlists.removed", list.Name));
                },
            });
        }
        return items;
    }

    private void AddToPlaylistMenu(List<string> urls)
    {
        Host.Send(new { cmd = "get_playlists" });   // fresh for next time
        List<PopupItem> items = new() { new PopupItem { Label = "＋  " + L("playlists.new"), IsGroup = true, Activate = () => NewPlaylist(urls) } };
        foreach (PlaylistInfo p in playlists)
        {
            PlaylistInfo target = p;
            items.Add(new PopupItem
            {
                Label = target.Name,
                Activate = () =>
                {
                    Host.Send(new { cmd = "playlist_add", url = target.Url, urls });
                    Host.ShowToast(Host.Loc.Format("playlists.added", urls.Count, target.Name));
                },
            });
        }
        items.Add(new PopupItem { Label = "‹  " + L("hint.back"), IsBack = true, Activate = () => OpenTrackOptions("playlists") });
        Host.ShowPopup(L("playlists.add_to").TrimEnd('…'), items);
    }

    private void NewPlaylist(List<string> urls) =>
        Host.ShowTextEntry(L("playlists.new_name"), "", name =>
        {
            if (name.Trim().Length == 0) return;
            Host.Send(new { cmd = "playlist_create", name = name.Trim(), urls });
            Host.ShowToast(Host.Loc.Format("playlists.created", name.Trim()));
        });

    /// <summary>A playlist's options (on the list of playlists): play, rename, delete; or make a new, empty one.</summary>
    private void PlaylistOptions()
    {
        List<PopupItem> items = new();
        string title = L("playlists.title");
        if (grid.CursorIndex < playlists.Count && playlists.Count > 0)
        {
            PlaylistInfo p = playlists[grid.CursorIndex];
            title = p.Name;
            items.Add(new PopupItem { Label = L("playlists.play"), Activate = () => Host.Send(new { cmd = "play_playlist", url = p.Url }) });
            items.Add(new PopupItem
            {
                Label = L("playlists.rename"),
                IsGroup = true,
                Activate = () => Host.ShowTextEntry(L("playlists.rename").TrimEnd('…'), p.Name, name =>
                {
                    if (name.Trim().Length > 0) Host.Send(new { cmd = "playlist_rename", url = p.Url, name = name.Trim() });
                }),
            });
            items.Add(new PopupItem
            {
                Label = L("playlists.delete"),
                // a question, not a menu: delete or cancel (Cancel is first, so a quick A never deletes)
                Activate = () => Host.ShowPopup(Host.Loc.Format("playlists.delete_ask", p.Name), new List<PopupItem>
                {
                    new() { Label = L("playlists.delete_no"), Activate = () => { } },
                    new() { Label = L("playlists.delete_yes"), Activate = () =>
                    {
                        Host.Send(new { cmd = "playlist_delete", url = p.Url });
                        Host.ShowToast(Host.Loc.Format("playlists.deleted", p.Name));
                    } },
                }),
            });
        }
        items.Add(new PopupItem { Label = "＋  " + L("playlists.new"), IsGroup = true, Activate = () => NewPlaylist(new List<string>()) });
        Host.ShowPopup(title, items);
    }

    // ------------------------------------------------------------ each tab's own view (per category): mode, size, pictures, sort

    /// <summary>"classical/library.works", and its pages: "classical/library.composers/artistalbums".</summary>
    private string RootKey => Host.Library.Category + "/" + Def.Key;
    private string ViewKey => RootKey + (trail.Count == 0 ? "" : "/" + view.Kind.ToString().ToLowerInvariant());

    private TabView? Saved => Host.Config.TabViews.TryGetValue(ViewKey, out TabView? v) ? v : null;

    private TabView Saving
    {
        get
        {
            if (!Host.Config.TabViews.TryGetValue(ViewKey, out TabView? v)) Host.Config.TabViews[ViewKey] = v = new TabView();
            return v;
        }
    }

    private bool IsClassical => Host.Library.Category == "classical";
    private bool WorkList => IsClassical && view.Kind == Kind.Albums && Def.AlbumSource == "main";
    private bool ComposerPage => IsClassical && view.Kind == Kind.ArtistAlbums && Def.ArtistSource == "main";
    private bool FranchisePage => Host.Library.Category == "soundtracks" && view.Kind == Kind.ArtistAlbums && Def.ArtistSource == "main" && view.Artist?.Kind != "title";
    /// <summary>The Franchises tab (its rows can be shelves: the franchise, then all its albums side by side).</summary>
    private bool FranchiseList => Host.Library.Category == "soundtracks" && view.Kind == Kind.Artists && Def.ArtistSource == "main";
    private bool TitleList => Host.Library.Category == "soundtracks" && view.Kind == Kind.Albums && Def.AlbumSource is "games" or "movies" or "shows";
    private bool TitlePage => view.Kind == Kind.ArtistAlbums && view.Artist?.Kind == "title";

    /// <summary>Pages with a title across the top in place of the side panel (like the mockup): a franchise's, a game's.</summary>
    private bool HeaderPage => FranchisePage || TitlePage;
    private bool WorkPage => view.Kind == Kind.AlbumTracks && view.Album?.IsWork == true;
    /// <summary>An album's page whose album has a booklet: R2 (Seek forward) opens it.</summary>
    private bool AlbumPageBooklet => view.Kind == Kind.AlbumTracks && view.Album != null && !WorkPage && Host.HasBooklet(view.Album);

    /// <summary>The ways the list shown can be drawn.</summary>
    private string[] Modes => view.Kind switch
    {
        Kind.Artists when FranchiseList => new[] { "cards", "shelves", "cardlist", "grid", "list", "names" },
        Kind.Artists => new[] { "cards", "cardlist", "grid", "list", "names" },
        Kind.Albums when WorkList => new[] { "works", "cardlist", "grid", "list", "names" },
        Kind.Albums when TitleList => new[] { "titles", "cardlist", "grid", "list", "names" },
        Kind.ArtistAlbums when ComposerPage => new[] { "works", "cardlist", "grid", "list", "names" },
        Kind.ArtistAlbums when FranchisePage => new[] { "shelves", "cardlist", "grid", "list", "names" },
        Kind.Albums or Kind.ArtistAlbums => new[] { "grid", "cardlist", "list", "names" },
        Kind.Tracks or Kind.PlaylistTracks => new[] { "list", "compact" },
        _ => Array.Empty<string>(),
    };

    /// <summary>A tab's view before it is changed: the general setting (or the theme's), and the mockup's for the new pages.</summary>
    private string DefaultMode
    {
        get
        {
            LibraryLook look = Host.Style.Look;
            return view.Kind switch
            {
                Kind.Artists => Host.Library.Category != "modern" ? "cards" : look.ArtistsView,
                Kind.Albums when WorkList => "works",
                Kind.Albums when TitleList => "titles",
                Kind.ArtistAlbums when ComposerPage => "works",
                Kind.ArtistAlbums when FranchisePage => "shelves",
                Kind.Albums or Kind.ArtistAlbums => look.AlbumsView,
                _ => look.TracksView,
            };
        }
    }

    private string Mode => Saved?.View is string v && Modes.Contains(v) ? v : DefaultMode;

    private int Scale
    {
        get
        {
            LibraryLook look = Host.Style.Look;
            return Math.Clamp(Saved?.Scale ?? view.Kind switch
            {
                Kind.Artists => look.ArtistsScale,
                Kind.Albums or Kind.ArtistAlbums => look.AlbumsScale,
                Kind.AlbumTracks => look.AlbumTracksScale,
                _ => look.TracksScale,
            }, 50, 220);
        }
    }

    /// <summary>Pictures on the rows (never in the names-only view).</summary>
    private bool Pictures
    {
        get
        {
            if (Mode is "names" or "compact" && view.Kind != Kind.AlbumTracks) return false;
            LibraryLook look = Host.Style.Look;
            return Saved?.Pictures ?? view.Kind switch
            {
                Kind.Tracks or Kind.PlaylistTracks => look.TracksCovers,
                Kind.AlbumTracks => look.AlbumTrackCovers && !WorkPage,
                _ => true,
            };
        }
    }

    // ---- the pictures' shape of games, shows and franchises (each tab its own): their own shape, or a preset
    private static readonly string[] Aspects = { "own", "1:1", "2:3", "3:4", "4:3", "16:9" };

    private string Aspect => Saved?.Aspect is string a && Aspects.Contains(a) ? a : "own";

    /// <summary>The shape as width ÷ height ("own": a 3:4 box the picture fits in whole).</summary>
    private double AspectRatio => Aspect switch { "1:1" => 1, "2:3" => 2.0 / 3, "4:3" => 4.0 / 3, "16:9" => 16.0 / 9, _ => 0.75 };

    private bool AspectFit => Aspect == "own";

    /// <summary>The list shows pictures of things (games, movies, shows, franchises) whose shape can be chosen.</summary>
    private bool ShapedPictures => Host.Library.Category == "soundtracks" && (Mode is "titles" or "cardlist" || (Mode == "cards" && view.Kind == Kind.Artists && Def.ArtistSource == "main"));

    /// <summary>The color of what is about where you are: the category's (classical, soundtracks), else the quiet text color.</summary>
    private Color InfoColor => Host.Library.Category == "modern" || !Host.Config.CategoryTextColors ? Host.Style.Secondary : CategoryColor(Host.Library.Category);

    // ---- names that follow the tab: a composer, performer or franchise (not "artist"), a work (not "album"), a movement
    private string ArtistNoun => Host.Library.Category switch
    {
        "classical" => Def.ArtistSource == "second" ? "performer" : "composer",
        "soundtracks" => Def.ArtistSource == "second" ? "composer" : "franchise",
        _ => "artist",
    };

    private static string AlbumNoun(AlbumInfo? album) => album?.IsWork == true ? "work" : "album";

    /// <summary>What the cursor is on in an album list: a work, an album, or a title (a game, movie or show).</summary>
    private string CursorAlbumNoun => titles != null && view.Kind == Kind.Albums ? "title" : AlbumNoun(AlbumAt(grid.CursorIndex));
    private string TrackNoun => WorkPage ? "movement" : "track";

    /// <summary>The text for this noun ("library.opt_play_" + "composer"), else the general one ("…artist", "…album", "…track").</summary>
    private string Named(string prefix, string noun, string fallback, string suffix = "") =>
        Host.Loc.Has(prefix + noun + suffix) ? L(prefix + noun + suffix) : L(prefix + fallback + suffix);

    // ------------------------------------------------------------ ordenação (principal + segunda), each tab its own

    private static readonly string[] TitleSortFields = { "title", "year", "albums" };

    private string[] SortFields => Def.Kind switch
    {
        Kind.Artists => IsClassical && Def.ArtistSource == "main" ? LibraryService.ComposerSortFields : LibraryService.ArtistSortFields,
        Kind.Albums when Host.Library.Category == "soundtracks" && Def.AlbumSource is "games" or "movies" or "shows" => TitleSortFields,
        Kind.Albums => IsClassical && Def.AlbumSource == "main" ? LibraryService.WorkSortFields : LibraryService.AlbumSortFields,
        _ => LibraryService.TrackSortFields,
    };

    private (string First, bool FirstDesc, string Second, bool SecondDesc) CurrentSort()
    {
        AppConfig c = Host.Config;
        (string, bool, string, bool) general = Def.Kind switch
        {
            Kind.Artists => (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc),
            Kind.Albums => (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc),
            _ => (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc),
        };
        string[] fields = SortFields;
        TabView? t = Host.Config.TabViews.TryGetValue(RootKey, out TabView? saved) ? saved : null;
        string first = t?.Sort ?? general.Item1;
        if (!fields.Contains(first)) first = fields[0];
        string second = t?.Sort2 ?? general.Item3;
        if (second != "none" && !fields.Contains(second)) second = "none";
        return (first, t != null && t.Sort != null ? t.SortDesc : general.Item2, second, t != null && t.Sort2 != null ? t.Sort2Desc : general.Item4);
    }

    private void SetSort(string first, bool firstDesc, string second, bool secondDesc)
    {
        if (!Host.Config.TabViews.TryGetValue(RootKey, out TabView? t)) Host.Config.TabViews[RootKey] = t = new TabView();
        (t.Sort, t.SortDesc, t.Sort2, t.Sort2Desc) = (first, firstDesc, second, secondDesc);
    }

    /// <summary>A sort field's name in this tab: "Composer" for works, "Franchise" for soundtracks, "Number of works".</summary>
    private string SortLabel(string field) => field switch
    {
        "artist" when IsClassical && Def.AlbumSource == "main" && Def.Kind == Kind.Albums => L("sort.field.composer"),
        "artist" when Host.Library.Category == "soundtracks" && Def.AlbumSource != "second" && Def.Kind == Kind.Albums => L("sort.field.franchise"),
        "albums" when IsClassical && Def.ArtistSource == "main" => L("sort.field.works"),
        _ => L("sort.field." + field),
    };

    private static string Step(string[] options, string current, int delta)
    {
        int at = Math.Max(0, Array.IndexOf(options, current));
        return options[((at + delta) % options.Length + options.Length) % options.Length];
    }

    private IEnumerable<PopupItem> SortItems()
    {
        string[] fields = SortFields;
        string[] secondFields = new[] { "none" }.Concat(fields).ToArray();

        void Apply() => ShowView(0, animate: false);

        yield return new PopupItem
        {
            Label = L("sort.by"),
            Value = () => SortLabel(CurrentSort().First),
            KeepOpen = true,
            Change = d => { var s = CurrentSort(); SetSort(Step(fields, s.First, d), s.FirstDesc, s.Second, s.SecondDesc); Apply(); },
        };
        yield return new PopupItem
        {
            Label = L("sort.order"),
            Value = () => L(CurrentSort().FirstDesc ? "sort.desc" : "sort.asc"),
            KeepOpen = true,
            Change = _ => { var s = CurrentSort(); SetSort(s.First, !s.FirstDesc, s.Second, s.SecondDesc); Apply(); },
        };
        yield return new PopupItem
        {
            Label = L("sort.then"),
            Value = () => CurrentSort().Second == "none" ? L("sort.field.none") : SortLabel(CurrentSort().Second),
            KeepOpen = true,
            Change = d => { var s = CurrentSort(); SetSort(s.First, s.FirstDesc, Step(secondFields, s.Second, d), s.SecondDesc); Apply(); },
        };
        yield return new PopupItem
        {
            Label = L("sort.then_order"),
            Value = () => L(CurrentSort().SecondDesc ? "sort.desc" : "sort.asc"),
            KeepOpen = true,
            Change = _ => { var s = CurrentSort(); SetSort(s.First, s.FirstDesc, s.Second, !s.SecondDesc); Apply(); },
        };
    }

    // ------------------------------------------------------------ aparência (modo, tamanho, imagens), of this tab

    private void Relayout()
    {
        int cursor = grid.CursorIndex;
        Host.RefreshStyle();
        ShowView(cursor, animate: false);
    }

    private IEnumerable<PopupItem> AppearanceItems()
    {
        string[] modes = Modes;
        if (modes.Length > 1)
        {
            yield return new PopupItem
            {
                Label = L("library.view"),
                Value = () => L("library.mode." + Mode),
                KeepOpen = true,
                Change = d => { Saving.View = Step(modes, Mode, d); Relayout(); },
            };
        }
        if (view.Kind != Kind.Playlists)
        {
            yield return new PopupItem
            {
                Label = L("library.size"),
                Value = () => Scale + "%",
                KeepOpen = true,
                Change = d => { Saving.Scale = Math.Clamp(Scale + d * 10, 50, 220); Relayout(); },
            };
        }
        bool rows = view.Kind is Kind.Tracks or Kind.PlaylistTracks or Kind.AlbumTracks;
        if (Mode is not ("names" or "compact" or "grid") || view.Kind == Kind.AlbumTracks)
        {
            yield return new PopupItem
            {
                Label = L(rows ? "library.row_covers" : "library.pictures"),
                Value = () => L(Pictures ? "value.on" : "value.off"),
                KeepOpen = true,
                Change = _ => { Saving.Pictures = !Pictures; Relayout(); },
            };
        }
        if (ShapedPictures && Pictures)
        {
            yield return new PopupItem
            {
                Label = L("library.aspect"),
                Value = () => L("library.aspect_" + Aspect.Replace(':', '_')),
                KeepOpen = true,
                Change = d => { Saving.Aspect = Step(Aspects, Aspect, d); Relayout(); },
            };
        }
        // Classical's composers and performers: their own picture shape (else the general one, Appearance › Artists and Bio)
        if (Host.Library.Category == "classical" && view.Kind is Kind.Artists or Kind.ArtistAlbums && Pictures && !ShapedPictures)
        {
            string[] shapes = { "", "circle", "squircle", "rounded" };
            yield return new PopupItem
            {
                Label = L("library.picture_shape"),
                Value = () => string.IsNullOrEmpty(Host.Config.ClassicalArtistShape) ? L("library.shape_general") : L("value.shape_" + Host.Config.ClassicalArtistShape),
                KeepOpen = true,
                Change = d =>
                {
                    Host.Config.ClassicalArtistShape = Step(shapes, Host.Config.ClassicalArtistShape ?? "", d) is { Length: > 0 } shape ? shape : null;
                    Host.Config.Save();
                    Relayout();
                },
            };
        }
        if (Host.Config.TabViews.ContainsKey(ViewKey) || (trail.Count == 0 && Host.Config.TabViews.ContainsKey(RootKey)))
        {
            yield return new PopupItem
            {
                Label = L("library.view_reset"),
                Activate = () =>
                {
                    Host.Config.TabViews.Remove(ViewKey);
                    Relayout();
                },
            };
        }
    }

    private IEnumerable<LibTrack> ContextTracks() => view.Kind switch
    {
        Kind.ArtistAlbums => view.Artist!.Albums.SelectMany(a => a.Tracks),
        Kind.AlbumTracks => WorkPage ? shownTracks : view.Album!.Tracks,   // a work: the recording shown
        Kind.PlaylistTracks => playlistTracks,
        _ => Enumerable.Empty<LibTrack>(),
    };

    private string? ContextArtistName() => view.Kind switch
    {
        Kind.ArtistAlbums when view.Artist?.Kind == "title" => null,   // a game's page: no artist
        Kind.ArtistAlbums => view.Artist?.Name,
        Kind.Artists when shownArtists.Count > 0 && grid.CursorIndex < shownArtists.Count => shownArtists[grid.CursorIndex].Name,
        _ => null,
    };

    /// <summary>Opções da tela em qualquer nível: ordenar (nas listas principais), aparência, tocar tudo, foto do artista e ir para a fila.</summary>
    /// <summary>
    /// OPÇÕES (selecionar/voltar, tecla O): o que muda a APARÊNCIA da lista: ordenação (nas listas principais), modo e tamanho,
    /// foto/fundo do artista e ir para a fila. As ações da faixa/álbum selecionado ficam nas "Opções da faixa" (quadrado/X).
    /// </summary>
    private void OpenOptions()
    {
        if (view.Kind == Kind.Playlists) return;   // a lista de playlists não tem opções de exibição (só depois de abrir uma)
        bool isPlaylistView = view.Kind is Kind.PlaylistTracks;
        if (!isPlaylistView && !Host.Library.Loaded) return;

        // grouped like the item options: Search first, then Look (view, size, pictures), Sort, Show (filters), then the shortcuts
        List<PopupItem> leading = new(), look = new(), sort = new(), filter = new(), shortcuts = new();
        bool atRoot = trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks;
        if (atRoot) leading.Add(new PopupItem { Label = L("search.title"), Activate = OpenSearch });
        if (atRoot) sort.AddRange(SortItems());
        if (atRoot && view.Kind == Kind.Artists)
        {
            filter.Add(new PopupItem
            {
                Label = Named("library.", ArtistNoun, "artist", "_filter"),
                Value = () => L("value.artistfilter_" + Host.Config.ArtistFilter),
                KeepOpen = true,
                Change = d =>
                {
                    Host.Config.ArtistFilter = Host.Config.ArtistFilter == "all" ? "favorites" : "all";
                    ShowView(0, animate: false);
                },
            });
        }
        if (atRoot && view.Kind == Kind.Artists && Host.Library.Category == "classical" && Def.ArtistSource == "main")
        {
            filter.Add(new PopupItem
            {
                Label = L("library.period_filter"),
                Value = () => L("period." + Host.Config.ComposerPeriod),
                KeepOpen = true,
                Change = d =>
                {
                    Host.Config.ComposerPeriod = Step(PeriodIds, Host.Config.ComposerPeriod, d);
                    ShowView(0, animate: false);
                },
            });
        }
        if (atRoot && view.Kind == Kind.Albums && !OnFavoritesTab)
        {
            string[] filters = { "all", "favorites", "rated" };
            filter.Add(new PopupItem
            {
                Label = L("library.album_filter"),
                Value = () => L("value.albumfilter_" + Host.Config.AlbumFilter),
                KeepOpen = true,
                Change = d =>
                {
                    Host.Config.AlbumFilter = Step(filters, Host.Config.AlbumFilter, d);
                    RecountQuery();
                    ShowView(0, animate: false);
                },
            });
        }
        look.AddRange(AppearanceItems());

        // the artist's videos (music videos, concerts, DVDs), on the Videos page
        if (!HeaderPage && ArtistNoun != "franchise" && ContextArtistName() is string videoArtist && Host.ArtistVideoCount(videoArtist) is int videoCount && videoCount > 0)
            shortcuts.Add(new PopupItem { Label = L("library.artist_videos"), Activate = () => Host.OpenArtistVideos(videoArtist) });

        shortcuts.Add(new PopupItem { Label = L("library.go_queue"), Activate = () => Host.Navigate(ScreenId.Queue) });
        shortcuts.AddRange(Host.ReviewItems());   // new music waiting in the review (Music Player)
        if (PluginService.All.Any(p => p.Enabled && p.IsSource))   // finding music (Soulseek…)
            shortcuts.Add(new PopupItem { Label = L("menu.find_music"), Activate = Host.OpenFindMusic });

        string title = L("library.options");   // sempre "Opções de exibição", em qualquer página
        MenuGroups.Show((t, list) => Host.ShowPopup(t, list), title, new (string, List<PopupItem>)[]
        {
            (L("library.cat_look"), look),
            (L("library.cat_sort"), sort),
            (L("library.cat_filter"), filter),
        }, L("hint.back"), Host.Config.MenuFlattenSingle, title, Host.Config.MenuHeader == "off" ? "off" : "item", leading: leading, trailing: shortcuts);
    }

    /// <summary>
    /// OPÇÕES DA FAIXA (quadrado/X, tecla T): ações sobre o que está selecionado: a faixa (tocar só ela, fila, favoritar, banir),
    /// o disco, o álbum ou o artista (tocar, embaralhar, adicionar à fila). Nas páginas do álbum/artista/playlist também há "tocar tudo".
    /// </summary>
    /// <summary>Favoritar e dar nota ao álbum (guardados no Music Player).</summary>
    private PopupItem AlbumFavoriteItem(AlbumInfo album, string? label = null)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = label ?? L("library.album_favorite"),
            Kind = "favorite",
            Value = () => HeartStyle.Glyph(marks.IsFavorite(album)),
            KeepOpen = true,
            Change = _ => marks.SetFavorite(album, !marks.IsFavorite(album)),
            Activate = () => marks.SetFavorite(album, !marks.IsFavorite(album)),
        };
    }

    private PopupItem AlbumRatingItem(AlbumInfo album, string? label = null)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = label ?? L("library.album_rating"),
            Kind = "rating",
            ValueStars = () => marks.HalvesOf(album),
            KeepOpen = true,
            Change = d => marks.SetHalves(album, Math.Clamp(marks.HalvesOf(album) + d, 0, 10)),
            Activate = () => marks.SetHalves(album, (marks.HalvesOf(album) + 1) % 11),
        };
    }

    /// <summary>Favoritar o artista (guardado no Music Player).</summary>
    private static PopupItem ArtistFavoriteItem(string name, Localizer loc, string? label = null) => new()
    {
        Label = label ?? loc["library.artist_favorite"],
        Kind = "favorite",
        Value = () => HeartStyle.Glyph(ArtistMarks.Current.IsFavorite(name)),
        KeepOpen = true,
        Change = _ => ArtistMarks.Current.Toggle(name),
        Activate = () => ArtistMarks.Current.Toggle(name),
    };

    /// <summary>O álbum do item selecionado: o tile do álbum, o álbum aberto ou o álbum da faixa selecionada.</summary>
    private AlbumInfo? ContextAlbum()
    {
        if (view.Kind == Kind.AlbumTracks && view.Album != null) return view.Album;
        if (view.Kind is Kind.Albums or Kind.ArtistAlbums && AlbumAt(grid.CursorIndex) is AlbumInfo shown) return shown;
        if (SelectedTrack() is LibTrack track) return Host.Library.AlbumOf(track.Url);
        return null;
    }

    private void ToggleFavoriteAlbumSelected()
    {
        AlbumInfo? album = ContextAlbum();
        if (album == null)
        {
            Host.ShowToast(L("toast.album_not_found"));
            return;
        }
        bool value = !AlbumMarks.Current.IsFavorite(album);
        AlbumMarks.Current.SetFavorite(album, value);
        Host.ShowToast(L(value ? "toast.album_favorited" : "toast.album_unfavorited"));
    }

    /// <summary>Nota da faixa (estrelas, meio ponto) no menu: muda a nota no MusicBee.</summary>
    private PopupItem TrackRatingItem(LibTrack track) => new()
    {
        Label = L("library.track_rating"),
        Kind = "rating",
        ValueStars = () => (int)Math.Round(track.Rating * 2),
        KeepOpen = true,
        Change = d => SetTrackHalves(track, Math.Clamp((int)Math.Round(track.Rating * 2) + d, 0, 10)),
        Activate = () => SetTrackHalves(track, ((int)Math.Round(track.Rating * 2) + 1) % 11),
    };

    private void SetTrackHalves(LibTrack track, int halves)
    {
        track.Rating = halves / 2.0;
        Host.SetTrackRating(track.Url, halves);
        grid.Refresh();
    }

    /// <summary>Opção "agrupar notas": notas juntas, depois os favoritos e, por último, banir.</summary>
    private static List<PopupItem> OrderRatings(List<PopupItem> items) =>
        items.OrderBy(i => i.Kind switch { "rating" => 0, "ban" => 2, _ => 1 }).ToList();

    /// <summary>
    /// A genre's own menu: play it, rename it, put it under another genre, the genre manager — not the usual album and
    /// track rows, which mean nothing for a genre.
    /// </summary>
    private void GenreOptions(ArtistEntry genre)
    {
        List<string> urls = genre.Albums.SelectMany(a => a.Tracks).Select(t => t.Url).Distinct().ToList();
        List<PopupItem> items = new()
        {
            new PopupItem { Label = L("library.opt_play_album"), Activate = () => Host.PlayTracks(urls.Take(2000).ToList(), 0) },
            new PopupItem { Label = L("library.opt_shuffle_album"), Activate = () => Host.QueueWith(QueueMode.Shuffle, urls) },
            new PopupItem { Label = L("library.opt_queue_album"), Activate = () => Host.AddToQueue(urls) },
            new PopupItem { Label = L("library.opt_next_album"), Activate = () => Host.QueueWith(QueueMode.Next, urls) },
            new PopupItem
            {
                Label = L("genres.rename"),
                Activate = () => Host.ShowTextEntry(Host.Loc.Format("genres.rename_prompt", genre.Name), genre.Name, value =>
                {
                    if (value.Trim().Length == 0 || value.Trim() == genre.Name) return;
                    Host.RenameGenre(genre.Name, value.Trim());
                }),
            },
        };
        Host.ShowPopup(genre.Name, items);
    }

    /// <summary>"Join with another": the albums found by typing part of a name, then how this one differs (its edition or medium).</summary>
    private void JoinWithAnother(AlbumInfo album)
    {
        Host.ShowTextEntry(L("version.join_pick"), "", typed =>
        {
            string[] words = SearchText.Normalize(typed).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            List<AlbumInfo> found = Host.Library.Albums
                .Where(a => !a.IsWork && !ReferenceEquals(a, album) && a.Versions?.Contains(album) != true)
                .Where(a => { string hay = SearchText.Normalize(a.Title + " " + a.Artist); return words.All(hay.Contains); })
                .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase).Take(14).ToList();
            if (found.Count == 0) { Host.ShowToast(L("review.filter_none")); return; }
            List<PopupItem> items = new();
            foreach (AlbumInfo target in found)
            {
                AlbumInfo t = target;
                items.Add(new PopupItem
                {
                    Label = t.Title + "  —  " + t.Artist + (t.Year.Length >= 4 ? "  (" + t.Year[..4] + ")" : ""),
                    Activate = () => JoinAs(album, t),
                });
            }
            Host.ShowPopup(L("version.join_pick"), items);
        });
    }

    private void JoinAs(AlbumInfo album, AlbumInfo target)
    {
        void Join(string key, string value)
        {
            if (value.Trim().Length == 0) return;
            string artist = target.Tracks.Select(t => t.AlbumArtist).FirstOrDefault(a => a.Length > 0) ?? target.Artist;
            List<string> urls = album.Tracks.Select(t => t.Url).ToList();
            Dictionary<string, string> tags = new() { ["album"] = target.Title, ["album_artist"] = artist, [key] = value.Trim() };
            Host.Send(new { cmd = "set_tags", urls, tags });
            Host.Library.ApplyTagChanges(urls, tags);
            AppConfig c = Host.Config;
            if (key == "release_version") c.BundleByVersion = true; else c.BundleByMedia = true;
            Host.SaveConfig();
            Host.Library.SetBundles(c.BundleByVersion, c.BundleByMedia, c.BundleByFormat);
            Host.ShowToast(Host.Loc.Format("version.joined", album.Title, target.Title));
        }
        List<PopupItem> how = new();
        List<string> presets = Host.Library.Tracks.Select(t => t.ReleaseVersion.Trim()).Where(v => v.Length > 0)
            .Concat(new[] { L("version.standard"), "Deluxe", "Japanese", "Remaster", "Limited" })
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Take(12).ToList();
        foreach (string preset in presets)
        {
            string chosen = preset;
            how.Add(new PopupItem { Label = L("version.as_version") + ": " + chosen, Activate = () => Join("release_version", chosen) });
        }
        how.Add(new PopupItem { Label = L("version.as_version") + "…", Activate = () => Host.ShowTextEntry(L("version.as_version"), "", v => Join("release_version", v)) });
        how.Add(new PopupItem { Label = L("version.as_media") + "…", Activate = () => Host.ShowTextEntry(L("version.as_media"), "", v => Join("media_type", v)) });
        Host.ShowPopup(L("version.join_as"), how);
    }

    private void OpenTrackOptions() => OpenTrackOptions(null);

    /// <summary>The options of what is chosen; <paramref name="openGroup"/> (album, artist, tagging) opens that category's menu at once (coming back from one of its menus).</summary>
    private void OpenTrackOptions(string? openGroup)
    {
        if (view.Kind == Kind.Playlists)
        {
            PlaylistOptions();
            return;
        }
        if (grid.Count == 0) return;
        // a genre: a menu of its own, with the genre's own things and nothing else
        ArtistEntry? underCursor = view.Kind == Kind.ArtistAlbums ? view.Artist
            : grid.CursorIndex >= 0 && grid.CursorIndex < shownArtists.Count ? shownArtists[grid.CursorIndex] : null;
        if (underCursor is { Kind: "genre" or "genre_all" } pickedGenre)
        {
            GenreOptions(pickedGenre);
            return;
        }
        if (view.Kind == Kind.AlbumTracks && view.Album != null && grid.CursorIndex >= 0 && grid.CursorIndex < albumItems.Count
            && albumItems[grid.CursorIndex] is Controls.Desktop.AlbumVideo albumVideo)
        {
            AlbumVideoOptions(view.Album, albumVideo);
            return;
        }
        // the groups: what to play, the thing itself (the work, the composer: its details, pictures), favorites, tags
        List<PopupItem> queue = new(), trackOpts = new(), favorites = new(), tagging = new(), artistOpts = new(), albumOpts = new(), linked = new();
        string title = L("library.track_options");
        AlbumInfo? album = null;       // álbum com favorito/nota: o tile do álbum, ou a página do álbum
        string? artistName = null;     // artista: o tile do artista, ou a página do artista

        if (SelectedTrack() is LibTrack track)
        {
            title = track.DisplayTitle;
            // the music video / live show / DVD linked to this song (only when its file is there): last, outside the categories
            linked.AddRange(Host.LinkedVideoItems(track.Url));
            trackOpts.Add(new PopupItem { Label = L("library.opt_play_only"), Activate = () => Host.PlayTracks(new[] { track.Url }, 0) });
            if (Host.MusicVideoItem(PluginContext.FromTrack(track)) is PopupItem watch) linked.Insert(0, watch);   // (built in: the song's music video, outside the categories)
            trackOpts.Add(new PopupItem
            {
                Label = L("library.play_mode"),
                Value = () => L("value.playmode_" + Host.Config.TrackPlayMode),
                KeepOpen = true,
                Change = _ => Host.Config.TrackPlayMode = Host.Config.TrackPlayMode == "only_track" ? "from_here" : "only_track",
            });
            favorites.Add(new PopupItem
            {
                Label = L("library.track_favorite"),
                Kind = "favorite",
                Value = () => HeartStyle.Glyph(track.Favorite),
                KeepOpen = true,
                Change = _ => ToggleFavoriteSelected(),
                Activate = ToggleFavoriteSelected,
            });
            favorites.Add(new PopupItem
            {
                Label = L("library.track_ban"),
                Kind = "ban",
                Value = () => track.Banned ? "⊘" : "○",
                KeepOpen = true,
                Change = _ => ToggleBanSelected(),
                Activate = ToggleBanSelected,
            });
            favorites.Add(TrackRatingItem(track));
            queue.Add(new PopupItem { Label = L("library.opt_queue_this"), Activate = () => Host.AddToQueue(new[] { track.Url }) });
            queue.Add(new PopupItem { Label = L("library.opt_play_next"), Activate = () => Host.QueueWith(QueueMode.Next, new[] { track.Url }) });
            tagging.Add(new PopupItem { Label = L("tags.edit_track"), Activate = () => Host.EditTags(new[] { track }, false, track.DisplayTitle) });
            if (SongVersions.Others(track, Host.Library.Tracks) is { Count: > 0 } sameSong)
            {
                tagging.Add(new PopupItem
                {
                    Label = L("version.others"),
                    IsGroup = true,
                    Activate = () => Host.ShowPopup(L("version.others"), sameSong.Take(20).Select(o => new PopupItem
                    {
                        Label = o.Title + "  —  " + o.Artist + (SongVersions.KindLabel(o, L) is { Length: > 0 } k ? "  ·  " + k : ""),
                        Activate = () => Host.PlayTracks(new List<string> { o.Url }, 0),
                    }).ToList()),
                });
            }

            // só na página do álbum: favorito e nota do álbum também
            if (view.Kind == Kind.AlbumTracks && view.Album != null) album = view.Album;
        }
        else
        {
            List<string> urls = SelectedUrls();
            if (urls.Count == 0) return;

            // the words follow the tab: "Play this composer", "Play this work"...
            string kindKey = view.Kind switch
            {
                Kind.Artists => ArtistNoun,
                Kind.AlbumTracks => "disc",   // cabeçalho de disco
                _ when titles != null => "title",
                _ => AlbumNoun(AlbumAt(grid.CursorIndex)),
            };
            string fallbackKey = view.Kind switch { Kind.Artists => "artist", Kind.AlbumTracks => "disc", _ => "album" };
            title = view.Kind switch
            {
                Kind.Artists when grid.CursorIndex < shownArtists.Count => shownArtists[grid.CursorIndex].Name,
                Kind.Albums when titles != null && grid.CursorIndex < titles.Count => titles[grid.CursorIndex].Title,
                Kind.Albums or Kind.ArtistAlbums when AlbumAt(grid.CursorIndex) is AlbumInfo shown => CellHelper.AlbumName(shown, Host.Loc),
                _ => title,
            };
            queue.Add(new PopupItem { Label = Named("library.opt_play_", kindKey, fallbackKey), Activate = () => Host.PlayTracks(urls.Take(2000).ToList(), 0) });
            if (kindKey != "disc")
                queue.Add(new PopupItem { Label = Named("library.opt_shuffle_", kindKey, fallbackKey), Activate = () => Host.QueueWith(QueueMode.Shuffle, urls) });
            queue.Add(new PopupItem { Label = Named("library.opt_queue_", kindKey, fallbackKey), Activate = () => Host.AddToQueue(urls) });
            queue.Add(new PopupItem { Label = Named("library.opt_next_", kindKey, fallbackKey), Activate = () => Host.QueueWith(QueueMode.Next, urls) });

            if (view.Kind is Kind.Albums or Kind.ArtistAlbums) album = AlbumAt(grid.CursorIndex);
            if (view.Kind == Kind.Albums && titles != null && grid.CursorIndex < titles.Count)
            {
                Shelf shelf = titles[grid.CursorIndex];
                List<LibTrack> songs = shelf.Albums.SelectMany(a => a.Tracks).ToList();
                albumOpts.Add(KindItem(songs));
                albumOpts.Add(FindItem(songs, shelf.Title, BackToAlbum));
                albumOpts.Add(new PopupItem { Label = L("st.details"), IsGroup = true, Activate = () => SoundtrackMenu(songs, shelf.Title, BackToAlbum) });
                albumOpts.Add(new PopupItem { Label = L("st.pictures"), IsGroup = true, Activate = () => TitleArtMenu(songs, shelf.Title, null, BackToAlbum) });
                if (songs.Any(t => t.StGuessed)) tagging.Add(new PopupItem { Label = L("st.save_found"), Activate = () => SaveFoundSoundtracks(songs, BackToTagging) });
                tagging.Add(new PopupItem { Label = L("tags.edit_title"), Activate = () => Host.EditTags(songs, true, shelf.Title) });
            }
            artistName = ContextArtistName();   // tile do artista ou página do artista
        }

        if (album != null)
        {
            string noun = AlbumNoun(album);
            favorites.Add(AlbumFavoriteItem(album, Named("library.", noun, "album", "_favorite")));
            favorites.Add(AlbumRatingItem(album, Named("library.", noun, "album", "_rating")));
            AlbumInfo pickedAlbum = album;
            tagging.Add(new PopupItem { Label = Named("tags.edit_", noun, "album"), Activate = () => Host.EditTags(pickedAlbum.Tracks, true, CellHelper.AlbumName(pickedAlbum, Host.Loc)) });
            if (!pickedAlbum.IsWork) tagging.Add(new PopupItem { Label = L("version.join"), Activate = () => JoinWithAnother(pickedAlbum) });
            if (Host.HasBooklet(pickedAlbum)) albumOpts.Add(new PopupItem { Label = L("booklet.open"), Activate = () => Host.OpenBooklet(pickedAlbum) });
            // its booklet looked for online (the scans go beside the album)
            albumOpts.Add(new PopupItem
            {
                Label = L("booklet.find"),
                Activate = () =>
                {
                    Host.Send(new { cmd = "booklets_find", urls = pickedAlbum.Tracks.Select(t => t.Url).ToList() });
                    Host.ShowToast(L("booklet.looking"));
                },
            });
            if (pickedAlbum.IsWork) albumOpts.Add(new PopupItem { Label = L("work.edit_details"), IsGroup = true, Activate = () => WorkDetailsMenu(pickedAlbum) });
            if (Host.Library.Category == "soundtracks")
            {
                albumOpts.Add(KindItem(pickedAlbum.Tracks));
                albumOpts.Add(FindItem(pickedAlbum.Tracks, CellHelper.AlbumName(pickedAlbum, Host.Loc), BackToAlbum));
                albumOpts.Add(new PopupItem { Label = L("st.details"), IsGroup = true, Activate = () => SoundtrackMenu(pickedAlbum.Tracks, CellHelper.AlbumName(pickedAlbum, Host.Loc), BackToAlbum) });
                albumOpts.Add(new PopupItem { Label = L("st.pictures"), IsGroup = true, Activate = () => TitleArtMenu(pickedAlbum.Tracks, CellHelper.AlbumName(pickedAlbum, Host.Loc), null, BackToAlbum) });
                if (pickedAlbum.Tracks.Any(t => t.StGuessed)) tagging.Add(new PopupItem { Label = L("st.save_found"), Activate = () => SaveFoundSoundtracks(pickedAlbum.Tracks, BackToTagging) });
            }
            if (pickedAlbum.Tracks.Any(t => t.WorkGuessed)) tagging.Add(new PopupItem { Label = L("work.save_guessed"), Activate = () => SaveGuessedWorks(pickedAlbum.Tracks) });
        }

        List<PopupItem> plugins = new();
        if (SelectedTrack() is LibTrack pluginTrack) plugins.AddRange(Host.PluginItems(PluginContext.FromTrack(pluginTrack)));
        else if (album != null) plugins.AddRange(Host.PluginItems(PluginContext.FromAlbum(album)));
        if (!string.IsNullOrWhiteSpace(artistName)) plugins.AddRange(Host.PluginItems(PluginContext.FromArtist(artistName)));
        // (the album's and its artist's actions can be the same one — "Find on Soulseek" twice: once)
        plugins = plugins.GroupBy(p => p.Label, StringComparer.CurrentCultureIgnoreCase).Select(g => g.First()).ToList();

        if (!string.IsNullOrWhiteSpace(artistName))
        {
            string pickedArtist = artistName;
            string noun = ArtistNoun;
            favorites.Add(ArtistFavoriteItem(pickedArtist, Host.Loc, Named("library.", noun, "artist", "_favorite")));
            if (noun != "franchise")
            {
                artistOpts.Add(new PopupItem { Label = Named("library.choose_picture_", noun, "artist"), Activate = () => Host.ChooseArtistPicture(pickedArtist) });
                artistOpts.Add(new PopupItem { Label = Named("library.choose_background_", noun, "artist"), Activate = () => Host.ChooseArtistBackground(pickedArtist) });
            }
            // the composer's (artist's...) songs, all at once in the tag editor; a composer's years by hand
            ArtistEntry? entry = view.Kind == Kind.ArtistAlbums ? view.Artist : grid.CursorIndex < shownArtists.Count ? shownArtists[grid.CursorIndex] : null;
            if (entry != null)
            {
                List<LibTrack> all = entry.Albums.SelectMany(a => a.Tracks).Distinct().ToList();
                // the name itself, in every tag of its songs (artist, album artist, composer — each where it is this name)
                artistOpts.Add(new PopupItem
                {
                    Label = L("artist.rename"), IsGroup = true,
                    Activate = () => Host.ShowTextEntry(Host.Loc.Format("artist.rename_prompt", pickedArtist), pickedArtist, value =>
                    {
                        if (Host.RenameArtistEverywhere(pickedArtist, value) == 0) return;
                        Host.Library.NotifyChanged();
                        Restyle();   // (the library is read again: the page drawn from the new names)
                    }),
                });
                // its name in Latin letters, typed (empty: found by itself again)
                artistOpts.Add(new PopupItem { Label = L("roman.edit"), IsGroup = true, Activate = () => Host.EditRomanization(new[] { pickedArtist }) });
                // its songs' tags cleaned up; the editor is reached from an album or a song
                tagging.Add(new PopupItem { Label = L("tools.clean"), Activate = () => Host.CleanTags(all.Select(t => t.Url).ToList()) });
                if (noun == "composer" && IsClassical)
                    artistOpts.Insert(0, new PopupItem { Label = L("library.composer_years"), IsGroup = true, Activate = () => ComposerYearsEntry(entry) });
                if (Host.Library.Category == "soundtracks" && Def.ArtistSource == "main")
                {
                    // a franchise: find the right one, its details, its pictures, or "not a franchise" (its titles on their own)
                    bool isFranchise = entry.Kind == "franchise";
                    int place = 0;
                    if (isFranchise)
                        artistOpts.Insert(place++, new PopupItem
                        {
                            Label = L("st.find_franchise"), IsGroup = true,
                            Activate = () => Host.FindSoundtrack(new SoundtrackFindRequest(pickedArtist, pickedArtist, "", "", AlbumRefs(all), pickedArtist, BackToArtist)),
                        });
                    artistOpts.Insert(place++, new PopupItem { Label = L("st.details"), IsGroup = true, Activate = () => SoundtrackMenu(all, pickedArtist, BackToArtist) });
                    if (isFranchise)
                    {
                        artistOpts.Insert(place++, new PopupItem { Label = L("st.franchise_pictures"), IsGroup = true, Activate = () => FranchiseArtMenu(pickedArtist, all, null, BackToArtist) });
                        artistOpts.Insert(place++, new PopupItem { Label = L("st.split_franchise"), IsGroup = true, Activate = () => SplitFranchise(pickedArtist, all, BackToArtist) });
                    }
                    else artistOpts.Insert(place++, FindItem(all, pickedArtist, BackToArtist));   // a title on its own (no franchise)
                    if (all.Any(t => t.StGuessed)) tagging.Add(new PopupItem { Label = L("st.save_found"), Activate = () => SaveFoundSoundtracks(all, BackToTagging) });
                }
                if (IsClassical && all.Any(t => t.WorkGuessed))
                    tagging.Add(new PopupItem { Label = L("work.save_guessed"), Activate = () => SaveGuessedWorks(all) });
            }
        }

        // Editar a romanização dos nomes do item selecionado (título, artista, álbum)
        List<string> romanNames = SelectedNames();
        if (romanNames.Any(Romanizer.NeedsRomanization))
        {
            tagging.Add(new PopupItem { Label = L("roman.edit"), Activate = () => Host.EditRomanization(romanNames) });
            tagging.Add(new PopupItem { Label = L("trans.edit"), Activate = () => Host.EditTranslation(romanNames) });
        }

        // the tag tools: the song, or the album, artist or disc chosen
        List<string> toolUrls = SelectedTrack() is LibTrack toolTrack ? new List<string> { toolTrack.Url }
                              : album != null ? album.Tracks.Select(t => t.Url).ToList()
                              : SelectedUrls();
        if (toolUrls.Count > 0) tagging.AddRange(Host.TagToolItems(toolUrls, title, BackToTagging));

        // (a playlist's page keeps its own "all of it" rows; an album's and an artist's have Play Album, Shuffled Play
        // and Add to Queue already, so Play All, Play All Shuffled and Add all to the queue are gone from there)
        if (view.Kind is Kind.PlaylistTracks)
        {
            List<string> all = ContextTracks().Select(t => t.Url).ToList();
            if (all.Count > 0)
            {
                queue.Add(new PopupItem { Label = L("library.play_all"), Activate = () => Host.PlayTracks(all.Take(2000).ToList(), 0) });
                queue.Add(new PopupItem { Label = L("library.shuffle_all"), Activate = () => Host.QueueWith(QueueMode.Shuffle, all) });
                queue.Add(new PopupItem { Label = L("library.add_all"), Activate = () => Host.AddToQueue(all) });
            }
        }

        if (Host.Config.MenuGroupRatings) favorites = OrderRatings(favorites);
        List<PopupItem> playlistOpts = PlaylistItems(SelectedTrack() is LibTrack one ? new List<string> { one.Url } : SelectedUrls());
        bool optWord = Host.Config.MenuHeaderOptionsWord;
        string kindTitle = view.Kind switch
        {
            Kind.Artists => optWord ? Named("hint.", ArtistNoun, "artist", "_options") : Named("menu.kind_", ArtistNoun, "artist"),
            Kind.Albums or Kind.ArtistAlbums => optWord ? Named("hint.", CursorAlbumNoun, "album", "_options") : Named("menu.kind_", CursorAlbumNoun, "album"),
            _ => optWord ? Named("hint.", TrackNoun, "track", "_options") : Named("menu.kind_", TrackNoun, "track"),
        };
        // the same order everywhere: the track, play/queue, the work or album, the composer or artist, favorites, tags, playlists, plugins
        MenuGroups.Show((t, list) => Host.ShowPopup(t, list), title, new (string, List<PopupItem>)[]
        {
            (Named("library.cat_", TrackNoun, "track"), trackOpts),
            (L("library.cat_queue"), queue),
            (Named("library.cat_", AlbumNoun(album), "album"), albumOpts),
            (Named("library.cat_", ArtistNoun, "artist"), artistOpts),
            (L("library.cat_favorites"), favorites),
            (L("library.cat_tagging"), tagging),
            (L("library.cat_playlists"), playlistOpts),
            (L("library.cat_plugins"), plugins),
        }, L("hint.back"), Host.Config.MenuFlattenSingle, kindTitle, Host.Config.MenuHeader, trailing: linked,
           open: openGroup switch
           {
               "album" => Named("library.cat_", AlbumNoun(album), "album"),
               "artist" => Named("library.cat_", ArtistNoun, "artist"),
               "tagging" => L("library.cat_tagging"),
               "playlists" => L("library.cat_playlists"),
               _ => null,
           });
    }

    // back from a menu opened in the options: to the category it was in, not the first list
    private void BackToAlbum() => OpenTrackOptions("album");
    private void BackToArtist() => OpenTrackOptions("artist");
    private void BackToTagging() => OpenTrackOptions("tagging");

    /// <summary>A work's details by hand (they are kept, and shown in place of what was found): composed, catalogue, key, about.</summary>
    private void WorkDetailsMenu(AlbumInfo work)
    {
        WorkDetails now = Host.Library.DetailsOf(work) ?? new WorkDetails("", "", "", "", "", "");
        PopupItem Field(string key, Func<WorkDetails, string> get, string field) => new()
        {
            Label = L("work.field_" + key),
            Value = () => get(Host.Library.DetailsOf(work) ?? now) is { Length: > 0 } v ? (v.Length > 30 ? v[..30] + "…" : v) : "—",
            Activate = () => Host.ShowTextEntry(L("work.field_" + key), get(Host.Library.DetailsOf(work) ?? now), text =>
            {
                if (field == "description")
                {
                    // the description is the app's own (too long for a tag)
                    Host.Send(new Dictionary<string, object> { ["cmd"] = "work_set", ["composer"] = work.Artist, ["work"] = work.Title, ["description"] = text.Trim() });
                    return;
                }
                // the rest goes into the work's songs' tags (COMPOSITIONDATE, OPUS, KEY), so other apps see it too
                List<string> urls = work.Tracks.Select(t => t.Url).ToList();
                Dictionary<string, string> tags = new() { [field] = text.Trim() };
                Host.Send(new { cmd = "set_tags", urls, tags });
                Host.Library.ApplyTagChanges(urls, tags);
            }),
        };
        Host.ShowPopup(CellHelper.AlbumName(work, Host.Loc), new List<PopupItem>
        {
            Field("composed", d => d.Composed, "composed"),
            Field("catalog", d => d.Catalog, "opus"),
            Field("key", d => d.Key, "work_key"),
            Field("description", d => d.Description, "description"),
            new() { Label = "‹  " + L("hint.back"), IsBack = true, Activate = BackToAlbum },
        });
    }

    /// <summary>
    /// Writes the works and movements read from the titles (songs without a WORK tag) into their tags: WORK, MOVEMENTNAME,
    /// MOVEMENT. Asks first, saying how many songs.
    /// </summary>
    private void SaveGuessedWorks(IEnumerable<LibTrack> songs)
    {
        List<LibTrack> guessed = songs.Where(t => t.WorkGuessed || t.SectionGuessed).ToList();
        if (guessed.Count == 0) return;
        Host.ShowPopup(Host.Loc.Format("work.save_guessed_ask", guessed.Count), new List<PopupItem>
        {
            new() { Label = L("tags.cancel"), Activate = () => { } },
            new()
            {
                Label = L("tags.confirm_save"),
                Activate = () =>
                {
                    var items = LibraryService.GuessedWorkTags(guessed).Select(kv => new { url = kv.Key, tags = kv.Value }).ToList();
                    Host.Send(new { cmd = "set_tags_each", items });
                    foreach (LibTrack t in guessed) t.WorkGuessed = t.SectionGuessed = false;   // the tags now say the same
                    Host.ShowToast(Host.Loc.Format("work.save_guessed_done", guessed.Count));
                },
            },
        });
    }

    private static readonly string[] SoundtrackTypes = { "Game", "Movie", "TV", "Anime" };

    /// <summary>
    /// "It's a: Game / Movie / TV / Anime" for these songs, right in the options: ← → (or A) changes it, kept where the details
    /// are kept (the album's soundtrack.json, the app or the tags), so the album moves to the right tab at once.
    /// </summary>
    private PopupItem KindItem(List<LibTrack> songs)
    {
        string Current() => songs.Select(t => t.SoundtrackType).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: 1 } one ? one[0] : "";
        void Cycle(int d)
        {
            int at = Array.FindIndex(SoundtrackTypes, x => x.Equals(Current(), StringComparison.OrdinalIgnoreCase));
            string next = SoundtrackTypes[((at < 0 ? -1 : at) + d + SoundtrackTypes.Length) % SoundtrackTypes.Length];
            WriteSoundtrack(songs, "st_type", next);
        }
        return new PopupItem
        {
            Label = L("st.kind"),
            Value = () => Current() is { Length: > 0 } k ? L("st.kind_" + k.ToLowerInvariant()) : "—",
            KeepOpen = true,
            Change = Cycle,
            Activate = () => Cycle(1),
        };
    }

    /// <summary>The albums of these songs, with their folders (where soundtrack.json goes).</summary>
    private static List<SoundtrackAlbumRef> AlbumRefs(IEnumerable<LibTrack> songs) =>
        songs.GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => new SoundtrackAlbumRef(g.Key, LibraryService.FolderOf(g))).ToList();

    /// <summary>"Find the right game (movie, show, anime)…" for a title: every site's results to choose from (the noun follows its kind).</summary>
    private PopupItem FindItem(List<LibTrack> songs, string heading, Action back)
    {
        string kind = songs.Select(t => t.SoundtrackType).FirstOrDefault(k => k.Length > 0) ?? "";
        kind = SoundtrackTypes.FirstOrDefault(k => k.Equals(kind, StringComparison.OrdinalIgnoreCase)) ?? "";
        return new PopupItem
        {
            Label = L("st.find_" + (kind.Length > 0 ? kind.ToLowerInvariant() : "any")),
            IsGroup = true,
            Activate = () =>
            {
                // every album of the same title, so the choice reaches them all
                HashSet<string> titlesOf = songs.Select(t => t.SoundtrackFor.Trim()).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
                HashSet<string> names = songs.Select(t => t.Album.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                List<LibTrack> all = Host.Library.Albums.Where(a => names.Contains(a.Title.Trim()) || (titlesOf.Count > 0 && titlesOf.Contains(a.Tracks[0].SoundtrackFor.Trim())))
                    .SelectMany(a => a.Tracks).ToList();
                if (all.Count == 0) all = songs;
                SoundtrackTitle? info = Host.Library.TitleInfoOf(songs[0].Album);
                string guess = Core.Local.SoundtrackInfoLookup.TitleFromAlbum(songs[0].Album);
                string name = titlesOf.FirstOrDefault() is { } tagged ? tagged : info?.Title is { Length: > 0 } found ? found : guess;
                Host.FindSoundtrack(new SoundtrackFindRequest(heading, name, guess, kind.Length > 0 ? kind : info?.Kind ?? "", AlbumRefs(all), "", back));
            },
        };
    }

    /// <summary>
    /// A franchise's (or a lone title's) soundtrack actions, asked from the desktop mode's left panel: the TV mode's own
    /// menus (they show in the desktop window): find it, its details, its pictures, "not a franchise".
    /// </summary>
    public void SoundtrackAction(string name, List<LibTrack> all, string what)
    {
        void Back() { }
        switch (what)
        {
            case "find": Host.FindSoundtrack(new SoundtrackFindRequest(name, name, "", "", AlbumRefs(all), name, Back)); break;
            case "details": SoundtrackMenu(all, name, Back); break;
            case "art": FranchiseArtMenu(name, all, null, Back); break;
            case "split": SplitFranchise(name, all, Back); break;
            case "find_title": if (FindItem(all, name, Back).Activate is Action find) find(); break;
        }
    }

    /// <summary>"Not a franchise…": its titles stand on their own (asks first; Edit details › Not part of a franchise undoes one).</summary>
    private void SplitFranchise(string franchise, List<LibTrack> songs, Action back)
    {
        int count = songs.Select(t => t.SoundtrackFor.Trim().Length > 0 ? t.SoundtrackFor.Trim() : t.Album.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Host.ShowPopup(Host.Loc.Format("st.split_ask", franchise, count), new List<PopupItem>
        {
            new() { Label = L("tags.cancel"), IsBack = true, Activate = back },
            new() { Label = L("st.split_go"), Activate = () => SetStandalone(songs, true) },
        });
    }

    /// <summary>Writes the details (found online, in soundtrack.json or typed in) into the songs' tags too: soundtrack for, type, franchise. Asks first.</summary>
    private void SaveFoundSoundtracks(IEnumerable<LibTrack> songs, Action back)
    {
        List<LibTrack> found = songs.Where(t => t.StGuessed).ToList();
        if (found.Count == 0) return;
        Host.ShowPopup(Host.Loc.Format("st.save_found_ask", found.Count), new List<PopupItem>
        {
            new() { Label = L("tags.cancel"), IsBack = true, Activate = back },
            new()
            {
                Label = L("tags.confirm_save"),
                Activate = () =>
                {
                    var items = LibraryService.GuessedSoundtrackTags(found).Where(kv => kv.Value.Count > 0).Select(kv => new { url = kv.Key, tags = kv.Value }).ToList();
                    if (items.Count > 0) Host.Send(new { cmd = "set_tags_each", items });
                    foreach (LibTrack t in found) t.StGuessed = false;
                    Host.ShowToast(Host.Loc.Format("work.save_guessed_done", found.Count));
                },
            },
        });
    }

    /// <summary>Where the soundtrack details are kept: "folder" (each album's soundtrack.json), "app" or "tags".</summary>
    private string SoundtrackStore => Host.Config.SoundtrackStore is "app" or "tags" ? Host.Config.SoundtrackStore! : "folder";

    /// <summary>
    /// A soundtrack detail changed by hand for these songs. Kept in the tags (FRANCHISE, SOUNDTRACK FOR, SOUNDTRACK TYPE) when the
    /// details are kept there; else in the album's soundtrack.json (or the app) and shown at once, the tags left as they are.
    /// </summary>
    private void WriteSoundtrack(List<LibTrack> songs, string field, string value)
    {
        List<string> urls = songs.Select(t => t.Url).ToList();
        Dictionary<string, string> tags = new() { [field] = value.Trim() };
        if (field == "no_franchise")
        {
            SetStandalone(songs, value.Length > 0);
            return;
        }
        bool detail = field is "franchise" or "st_title" or "st_type" or "st_year" or "st_studio" or "st_about";
        if (!detail)
        {
            Host.Send(new { cmd = "set_tags", urls, tags });
            Host.Library.ApplyTagChanges(urls, tags);
            return;
        }
        var albums = songs.GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new { album = g.Key, folder = LibraryService.FolderOf(g) }).ToList();
        string engineField = field switch { "st_title" => "title", "st_type" => "kind", "st_year" => "year", "st_studio" => "studio", "st_about" => "description", _ => "franchise" };
        // the details kept (soundtrack.json, the app) follow even when the tags keep them: a detail changed by hand before
        // would otherwise win over the new tag
        Host.Send(new { cmd = "soundtrack_set", albums, field = engineField, value = value.Trim() });
        if (SoundtrackStore == "tags" && field is "franchise" or "st_title" or "st_type") Host.Send(new { cmd = "set_tags", urls, tags });
        // kept here at once too: the lists are rebuilt now, and the old detail must not come back before the engine answers
        Host.Library.EditSoundtrackTitles(albums.Select(a => a.album), field, value.Trim());
        if (field is "franchise" or "st_title" or "st_type") Host.Library.ApplyTagChanges(urls, tags);
        else Host.Library.SetSoundtrackTitles(Array.Empty<(string, SoundtrackTitle)>());   // year, studio, description: shown now
    }

    /// <summary>
    /// "Not part of a franchise": the titles stand on their own (their franchise tag is ignored, and no lookup gives them one
    /// again); off again, the franchise comes back from the tags.
    /// </summary>
    private void SetStandalone(List<LibTrack> songs, bool on)
    {
        List<string> urls = songs.Select(t => t.Url).ToList();
        var albums = songs.GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new { album = g.Key, folder = LibraryService.FolderOf(g) }).ToList();
        Host.Send(new { cmd = "soundtrack_set", albums, field = "no_franchise", value = on ? "1" : "" });
        Host.Library.EditSoundtrackTitles(albums.Select(a => a.album), "no_franchise", on ? "1" : "");
        if (on)
        {
            Dictionary<string, string> tags = new() { ["franchise"] = "" };
            if (SoundtrackStore == "tags") Host.Send(new { cmd = "set_tags", urls, tags });
            Host.Library.ApplyTagChanges(urls, tags);
            Host.ShowToast(L("st.standalone_on"));
        }
        else
        {
            Host.ReloadLibrary();   // the franchise the tags have comes back
            Host.ShowToast(L("st.standalone_off"));
        }
    }

    /// <summary>
    /// What a soundtrack is, for every song of an album, a game or a franchise at once: its franchise, what it is for (the game,
    /// movie or show), what kind (Game, Movie, TV, Anime), and (kept in soundtrack.json or the app) its year, studio and description.
    /// </summary>
    private void SoundtrackMenu(List<LibTrack> songs, string heading, Action back, int selected = 0)
    {
        if (songs.Count == 0) return;
        List<PopupItem> items = new();
        // after typing (or not) a detail, this menu comes back on the same row
        void Again(PopupItem row) => SoundtrackMenu(songs, heading, back, Math.Max(0, items.IndexOf(row)));
        List<string> albumNames = songs.Select(t => t.Album.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SoundtrackTitle? Info() => albumNames.Select(a => Host.Library.TitleInfoOf(a)).FirstOrDefault(x => x != null);
        string Common(Func<LibTrack, string> get)
        {
            List<string> values = songs.Select(get).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return values.Count == 1 ? values[0] : values.Count == 0 ? "" : L("st.mixed");
        }
        void CycleType(int d)
        {
            int at = Array.FindIndex(SoundtrackTypes, x => x.Equals(Common(t => t.SoundtrackType), StringComparison.OrdinalIgnoreCase));
            WriteSoundtrack(songs, "st_type", SoundtrackTypes[((at < 0 ? -1 : at) + d + SoundtrackTypes.Length) % SoundtrackTypes.Length]);
        }
        static string Short(string v) => v.Length > 28 ? v[..28] + "…" : v;
        PopupItem Text(string field, string label, Func<LibTrack, string> get)
        {
            PopupItem row = null!;
            row = new()
            {
                Label = L(label),
                Value = () => Common(get) is { Length: > 0 } v ? Short(v) : "—",
                Activate = () => Host.ShowTextEntry(L(label), Common(get) == L("st.mixed") ? "" : Common(get),
                    text => { WriteSoundtrack(songs, field, text); Again(row); }, null, () => Again(row)),
            };
            return row;
        }
        // year, studio and description are not tags: only in soundtrack.json or the app
        PopupItem Detail(string field, string label, Func<SoundtrackTitle, string> get)
        {
            PopupItem row = null!;
            row = new()
            {
                Label = L(label),
                Value = () => Info() is { } info && get(info) is { Length: > 0 } v ? Short(v) : "—",
                Activate = () => Host.ShowTextEntry(L(label), Info() is { } info ? get(info) : "",
                    text => { WriteSoundtrack(songs, field, text); Again(row); }, null, () => Again(row)),
            };
            return row;
        }
        bool Alone() => albumNames.Count > 0 && albumNames.All(a => Host.Library.TitleInfoOf(a)?.NoFranchise == true);
        items.Add(Text("franchise", "tags.franchise", t => t.Franchise));
        items.Add(new()
        {
            Label = L("st.standalone"),
            Value = () => L(Alone() ? "value.on" : "value.off"),
            KeepOpen = true,
            Change = _ => WriteSoundtrack(songs, "no_franchise", Alone() ? "" : "1"),
            Activate = () => WriteSoundtrack(songs, "no_franchise", Alone() ? "" : "1"),
        });
        items.Add(Text("st_title", "tags.st_title", t => t.SoundtrackFor));
        items.Add(new()
        {
            Label = L("tags.st_type"),
            Value = () => Common(t => t.SoundtrackType) is { Length: > 0 } v ? KindName(v) : "—",
            KeepOpen = true,
            Change = CycleType,
            Activate = () => CycleType(1),
        });
        if (SoundtrackStore != "tags")
        {
            items.Add(Detail("st_year", "st.year", i => i.Year));
            items.Add(Detail("st_studio", "st.studio", i => i.Studio));
            items.Add(Detail("st_about", "st.about", i => i.Description));
        }
        // the pictures are in their own menu now (Change pictures…), beside this one
        items.Add(new() { Label = "‹  " + L("hint.back"), IsBack = true, Activate = back });
        Host.ShowPopup(heading, items, Math.Min(selected, items.Count - 1));
    }

    /// <summary>A soundtrack kind in the app's words (Game → "Game", "Jogo"...); one it doesn't know as it is written.</summary>
    private string KindName(string kind) =>
        SoundtrackTypes.FirstOrDefault(k => k.Equals(kind, StringComparison.OrdinalIgnoreCase)) is string known ? L("st.kind_" + known.ToLowerInvariant()) : kind;

    /// <summary>
    /// Pictures… : choose a cover or a background among every source's (a gallery), or take the first ones of one source
    /// ("From IGDB"), the sources of its kind in the order chosen ("Search for" changes the name looked up; "Sources…" orders them).
    /// </summary>
    private void ArtSourcesMenu(string heading, string query, string group, Action<string> search, Action<string> requery, Action<bool> gallery, Action back)
    {
        void Again() => ArtSourcesMenu(heading, query, group, search, requery, gallery, back);
        List<PopupItem> items = new()
        {
            // 1) choose it yourself, among every site's pictures
            new() { Label = L("st.choose_cover"), IsGroup = true, Activate = () => gallery(false) },
            new() { Label = L("st.choose_background"), IsGroup = true, Activate = () => gallery(true) },
            // 2) let one site give both
            new() { Label = L("st.art_again"), IsGroup = true, Activate = () => ArtFromSiteMenu(heading, query, group, search, Again) },
            // what is searched, and the sites
            new()
            {
                Label = L("st.art_query"),
                Value = () => query.Length > 30 ? query[..30] + "…" : query,
                Activate = () => Host.ShowTextEntry(L("st.art_query"), query, text => { if (text.Trim().Length > 0) requery(text.Trim()); else Again(); }, null, Again),
            },
            new()
            {
                Label = Host.Loc.Format("st.sources_of", L("st.group_" + group)),
                IsGroup = true,
                Activate = () => Host.SoundtrackSourcesMenu(group, Again),
            },
            new() { Label = "‹  " + L("hint.back"), IsBack = true, Activate = back },
        };
        Host.ShowPopup(Host.Loc.Format("st.pictures_of", heading), items, 0);
    }

    /// <summary>"Download both again from…": one site's first cover and background, the sites of its kind in the order chosen.</summary>
    private void ArtFromSiteMenu(string heading, string query, string group, Action<string> search, Action back)
    {
        Core.Local.SoundtrackInfoLookup.Options options = Core.Local.LocalBridge.SoundtrackOptionsFor(Host.Config);
        List<PopupItem> items = new();
        string[] sources = options.Use(group);
        for (int i = 0; i < sources.Length; i++)
        {
            string source = sources[i];
            string name = Core.Local.SoundtrackInfoLookup.SourceNames.GetValueOrDefault(source, source);
            string missing = Core.Local.SoundtrackInfoLookup.Missing(source, options);
            bool best = i == 0;
            items.Add(new PopupItem
            {
                Label = name,
                Value = () => missing == "key" ? L("st.source_needs_key") : missing == "download" ? L("st.source_needs_download") : best ? L("st.art_best") : "",
                Activate = () =>
                {
                    if (missing == "key") { Host.ShowToast(Host.Loc.Format("st.art_key", name)); return; }
                    if (missing == "download") { Host.ShowToast(L("st.art_launchbox")); return; }
                    search(source);
                    Host.ShowToast(Host.Loc.Format("st.art_looking", name, query));
                },
            });
        }
        items.Add(new() { Label = "‹  " + L("hint.back"), IsBack = true, Activate = back });
        Host.ShowPopup(Host.Loc.Format("st.art_again_of", heading), items, 0);
    }

    /// <summary>Pictures… for a game, movie or show (all the albums of that title), from the sources that fit its kind.</summary>
    private void TitleArtMenu(List<LibTrack> songs, string heading, string? query, Action back)
    {
        if (songs.Count == 0) return;
        // every album of the same title, so its tile and page change too
        HashSet<string> names = songs.Select(t => t.Album.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> titlesOf = songs.Select(t => t.SoundtrackFor.Trim()).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<AlbumInfo> albums = Host.Library.Albums.Where(a => names.Contains(a.Title.Trim()) || (titlesOf.Count > 0 && titlesOf.Contains(a.Tracks[0].SoundtrackFor.Trim()))).ToList();
        var list = albums.Count > 0
            ? albums.Select(a => new { album = a.Title, folder = LibraryService.FolderOf(a.Tracks) }).ToList()
            : songs.GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => new { album = g.Key, folder = LibraryService.FolderOf(g) }).ToList();
        SoundtrackTitle? info = list.Select(a => Host.Library.TitleInfoOf(a.album)).FirstOrDefault(x => x is { Title.Length: > 0 });
        string kind = songs.Select(t => t.SoundtrackType).FirstOrDefault(k => k.Length > 0) ?? info?.Kind ?? "";
        kind = SoundtrackTypes.FirstOrDefault(k => k.Equals(kind, StringComparison.OrdinalIgnoreCase)) ?? "";
        string name = query ?? (titlesOf.FirstOrDefault() is { } tagged ? tagged : info?.Title is { Length: > 0 } found ? found : Core.Local.SoundtrackInfoLookup.TitleFromAlbum(list[0].album));
        List<SoundtrackAlbumRef> refs = list.Select(a => new SoundtrackAlbumRef(a.album, a.folder)).ToList();
        ArtSourcesMenu(heading, name, Core.Local.SoundtrackInfoLookup.GroupOfKind(kind),
            source => Host.Send(new { cmd = "soundtrack_art", albums = list, source, query = name, kind }),
            other => TitleArtMenu(songs, heading, other, back),
            wide => Host.ChooseSoundtrackPicture(new SoundtrackPictureRequest(heading, name, kind, refs, "", wide, () => TitleArtMenu(songs, heading, query, back))), back);
    }

    /// <summary>Pictures… for a franchise: from IGDB (its best-known game's art), TMDB's collections or Wikipedia.</summary>
    private void FranchiseArtMenu(string franchise, List<LibTrack> songs, string? query, Action back)
    {
        var albums = songs.GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => new { album = g.Key, folder = LibraryService.FolderOf(g) }).ToList();
        string name = query ?? franchise;
        List<SoundtrackAlbumRef> refs = albums.Select(a => new SoundtrackAlbumRef(a.album, a.folder)).ToList();
        ArtSourcesMenu(franchise, name, "franchises",
            source => Host.Send(new { cmd = "franchise_art", name = franchise, query = name, source, albums }),
            other => FranchiseArtMenu(franchise, songs, other, back),
            wide => Host.ChooseSoundtrackPicture(new SoundtrackPictureRequest(franchise, name, "", refs, franchise, wide, () => FranchiseArtMenu(franchise, songs, query, back))), back);
    }

    /// <summary>A composer's years by hand ("1770–1827", "1935–" for one living): their period follows.</summary>
    private void ComposerYearsEntry(ArtistEntry composer)
    {
        Host.ShowTextEntry(L("library.composer_years").TrimEnd('…'), composer.Info, text =>
        {
            System.Text.RegularExpressions.MatchCollection years = System.Text.RegularExpressions.Regex.Matches(text, @"\d{3,4}");
            int born = years.Count > 0 ? int.Parse(years[0].Value) : 0, died = years.Count > 1 ? int.Parse(years[1].Value) : 0;
            if (born == 0 && died == 0) return;
            Host.Send(new { cmd = "composer_set", name = composer.Name, born, died });
        });
    }

    // ------------------------------------------------------------ busca por letra (gatilhos LT/RT)

    private string? KeyAt(int i)
    {
        AppConfig c = Host.Config;
        switch (view.Kind)
        {
            case Kind.Artists:
                return i < shownArtists.Count ? shownArtists[i].Name : null;
            case Kind.Albums when titles != null:
                return i < titles.Count ? titles[i].Title : null;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                if (AlbumAt(i) is not AlbumInfo at) return null;
                return view.Kind == Kind.Albums && CurrentSort().First == "artist" ? at.Artist : at.Title;
            case Kind.Tracks:
                if (i >= shownTracks.Count) return null;
                return CurrentSort().First switch { "artist" => shownTracks[i].Artist, "album" => shownTracks[i].Album, _ => shownTracks[i].DisplayTitle };
            case Kind.PlaylistTracks:
                return i < playlistTracks.Count ? playlistTracks[i].DisplayTitle : null;
            case Kind.Playlists:
                return i < playlists.Count ? playlists[i].Name : null;
            default:
                return null;   // páginas de álbum: poucas faixas, a busca não faz sentido
        }
    }

    private static char LetterOf(string? text)
    {
        string t = (text ?? "").TrimStart();
        char c = t.Length > 0 ? char.ToUpperInvariant(t[0]) : '#';
        return char.IsLetter(c) ? c : '#';
    }

    /// <summary>Pula para o começo do próximo (ou do anterior) grupo de itens com a mesma letra inicial.</summary>
    private void JumpLetter(int direction)
    {
        if (grid.Count == 0 || KeyAt(grid.CursorIndex) == null) return;
        int index = grid.CursorIndex;
        char current = LetterOf(KeyAt(index));

        if (direction > 0)
        {
            for (int i = index + 1; i < grid.Count; i++)
            {
                if (LetterOf(KeyAt(i)) == current) continue;
                grid.SetCursor(i);
                return;
            }
            return;
        }

        // Para trás: sai do grupo atual (se já está no começo dele) e vai até o começo do grupo anterior
        int at = index;
        while (at > 0 && LetterOf(KeyAt(at - 1)) == current) at--;
        if (at < index) { grid.SetCursor(at); return; }   // estava no meio do grupo: vai ao começo dele
        if (at == 0) return;

        char previous = LetterOf(KeyAt(at - 1));
        int start = at - 1;
        while (start > 0 && LetterOf(KeyAt(start - 1)) == previous) start--;
        grid.SetCursor(start);
    }

    // ------------------------------------------------------------ durações na aba Faixas (pedidas aos poucos)

    private readonly HashSet<string> lengthRequested = new();
    private readonly List<string> lengthPending = new();
    private System.Windows.Threading.DispatcherTimer? lengthTimer;

    /// <summary>Uma linha de faixa apareceu sem duração: anota para pedir ao MusicBee junto com as vizinhas (sem pedir 20 mil de uma vez).</summary>
    private void NoteLength(LibTrack track)
    {
        if (track.Length.Length > 0 || !lengthRequested.Add(track.Url)) return;
        lengthPending.Add(track.Url);

        lengthTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        lengthTimer.Tick -= FlushLengths;
        lengthTimer.Tick += FlushLengths;
        lengthTimer.Stop();
        lengthTimer.Start();   // espera a rolagem sossegar
    }

    private void FlushLengths(object? sender, EventArgs e)
    {
        lengthTimer?.Stop();
        if (lengthPending.Count == 0) return;
        List<string> batch = lengthPending.TakeLast(120).ToList();   // as mais recentes são as que estão na tela
        lengthPending.Clear();
        Host.RequestTrackLengths(batch);
    }

    // ------------------------------------------------------------ cabeçalho e painel lateral

    private void UpdateHeader()
    {
        ScreenTheme style = Host.Style;
        string tabStyle = (Host.Config.TabStyle ?? style.Ui.TabStyle).ToLowerInvariant();
        UpdateCategoryBars();
        List<TabDef> defs = Defs;
        for (int i = 0; i < TabCount; i++)
        {
            bool on = i == tab;
            tabs[i].Visibility = i < defs.Count ? Visibility.Visible : Visibility.Collapsed;
            if (i >= defs.Count) continue;
            string text = Host.TabText(L(defs[i].Key));
            int countAt = defs[i].Kind switch { Kind.Artists => 0, Kind.Albums => 1, Kind.Tracks => 2, _ => -1 };
            if (Searching && countAt >= 0 && !defs[i].Favorites) text += "  " + queryCounts[countAt];   // quantos resultados a busca achou em cada aba
            tabLabels[i].FontSize = style.Def.TitleSize;
            tabLabels[i].FontFamily = style.TitleFont;
            tabLabels[i].Text = text;
            tabLabels[i].Foreground = on ? style.TextBrush : style.DimBrush;
            ApplyTabStyle(tabs[i], tabLabels[i], on, tabStyle, style);
            if (on && CategoriesShown && tabStyle is not ("pill" or "plain")) tabs[i].BorderBrush = CellHelper.Brush(CategoryColor(Host.Library.Category));
        }

        // Nas páginas do artista e do álbum o painel ao lado já mostra o nome; as playlists mostram o título; com busca ativa, o texto buscado
        subtitle.Text = view.Kind == Kind.PlaylistTracks ? openPlaylist?.Name ?? ""
            : Searching && trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks
                ? (LyricsOn ? "♪  " : "🔍  ") + query + LyricsStatus()
            : "";

        countText.Margin = new Thickness(0);
        double glyph = Math.Max(15, style.Def.TitleSize * 0.5);
        tabLeft.Content = defs.Count > 1 ? Glyph(InputAction.PrevTrack, "LB", glyph) : null;
        tabRight.Content = defs.Count > 1 ? Glyph(InputAction.NextTrack, "RB", glyph) : null;
        subtitle.Visibility = subtitle.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Aparência das abas: sublinhado (padrão), pílula ou só o texto.</summary>
    private static void ApplyTabStyle(Border border, TextBlock label, bool on, string tabStyle, ScreenTheme style)
    {
        switch (tabStyle)
        {
            case "pill":
                border.BorderThickness = new Thickness(0);
                border.CornerRadius = new CornerRadius(999);
                border.Padding = new Thickness(18, 3, 18, 5);
                border.Margin = new Thickness(0, 0, 10, 0);
                border.Background = on ? CellHelper.Brush(Color.FromArgb(0x48, style.Accent.R, style.Accent.G, style.Accent.B)) : Brushes.Transparent;
                border.BorderBrush = Brushes.Transparent;
                label.FontWeight = FontWeights.Normal;
                break;
            case "plain":
                border.BorderThickness = new Thickness(0);
                border.CornerRadius = new CornerRadius(0);
                border.Padding = new Thickness(2, 0, 2, 6);
                border.Margin = new Thickness(0, 0, 36, 0);
                border.Background = Brushes.Transparent;
                border.BorderBrush = Brushes.Transparent;
                label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Light;
                break;
            default:
                border.BorderThickness = new Thickness(0, 0, 0, 4);
                border.CornerRadius = new CornerRadius(0);
                border.Padding = new Thickness(2, 0, 2, 6);
                border.Margin = new Thickness(0, 0, 36, 0);
                border.Background = Brushes.Transparent;
                border.BorderBrush = on ? style.FrameBrush : Brushes.Transparent;
                label.FontWeight = FontWeights.Normal;
                break;
        }
    }

    private string LangCode() => Host.Config.Language == "auto" ? Host.Loc.Language : Host.Config.Language;

    private void UpdateDetail()
    {
        int version = ++detailVersion;
        bool work = WorkPage, header = HeaderPage;
        workPanel.Visibility = work || header ? Visibility.Visible : Visibility.Collapsed;
        versionScroll.Visibility = VersionPage ? Visibility.Visible : Visibility.Collapsed;
        if (VersionPage) ShowVersions();
        if (work) ShowWorkPanel();
        else if (header) ShowHeaderPanel();
        bool show = view.Kind is Kind.ArtistAlbums or Kind.AlbumTracks && !work && !header;
        detail.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        detailColumn.Width = show ? GridLength.Auto : new GridLength(0);
        detailBioScroll.Visibility = Visibility.Collapsed;
        if (videosFocused && view.Kind != Kind.ArtistAlbums) SetVideosFocus(false);
        if (!show) return;

        ScreenTheme style = Host.Style;
        if (view.Kind == Kind.ArtistAlbums && view.Artist is ArtistEntry artist)
        {
            artistPhoto = new ShapedImage(200, CellHelper.ArtistShape(Host));
            // (a genre's page has no picture: it looked like an artist's photo)
            bool genrePage = artist.Kind is "genre" or "genre_all";
            detailVisual.Content = genrePage ? null : artistPhoto;
            detailTitle.Text = artist.Name;
            // composers: their years and period, then their works and recordings in the category's color
            detailArtist.Text = CategoryText.InfoLine(artist, Host.Loc);
            detailMeta.Text = CategoryText.CountsLine(artist, Host.Loc);
            detailMeta.Foreground = CellHelper.Brush(InfoColor);
            int videos = artist.Kind is "franchise" or "title" or "genre" or "genre_all" || ArtistNoun == "franchise" ? 0 : Host.ArtistVideoCount(artist.Name);
            videosButton.Visibility = videos > 0 ? Visibility.Visible : Visibility.Collapsed;
            videosButtonText.Text = "▶  " + L("library.artist_videos_short");
            if (videos == 0 && videosFocused) SetVideosFocus(false);
            videosButtonText.Foreground = style.TextBrush;
            videosButtonText.FontFamily = style.Font;
            detailBio.Text = "";
            detailBioScroll.Visibility = Visibility.Visible;
            SmoothScroll.Reset(detailBioScroll);

            ShapedImage target = artistPhoto;
            if (!genrePage) Host.Covers.Request(artist.CoverUrl, bitmap =>
            {
                if (version == detailVersion && bitmap != null && target.Source == null) target.Source = bitmap;
            });
            if (artist.Kind is "genre" or "genre_all") _ = LoadGenreDetailAsync(view.Artist?.Kind == "genre" && artist.Kind == "genre_all" ? view.Artist.Name : artist.Name, version);
            else _ = LoadArtistDetailAsync(artist.Name, target, version);
        }
        else if (view.Album is AlbumInfo album)
        {
            videosButton.Visibility = Visibility.Collapsed;
            detailVisual.Content = albumCoverHost;
            detailTitle.Text = CellHelper.AlbumName(album, Host.Loc);
            detailArtist.Text = album.Artist;

            string meta = CellHelper.AlbumMeta(album, Host.Loc);
            string count = Host.Loc.Format("library.count_tracks", album.Tracks.Count);
            detailMeta.Text = meta.Length > 0 ? meta + " · " + count : count;
            // its main genre, and the others it has (under the album's line); classical: the composer's period first
            List<string> genres = album.Tracks.SelectMany(t => GenreTree.All(t.Genre)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (album.Tracks.FirstOrDefault()?.Category == "classical")
            {
                if (genres.Count == 0 && WorkStructure.FormOf(album) is var albumForm && albumForm != "other") genres.Add(L("form." + albumForm));
                if (WorkStructure.PeriodOf(album, Host.Library) is { Length: > 0 } albumPeriod)
                {
                    if (genres.Count == 0) genres.Add(L("period." + albumPeriod));
                    else genres[0] = L("period." + albumPeriod) + "  ·  " + genres[0];
                }
            }
            detailMeta.Foreground = Host.Style.DimBrush;
            if (genres.Count > 0)
            {
                // the main genre under the album's line; the others under it, smaller and fainter, between the list's dots
                detailMeta.Inlines.Add(new System.Windows.Documents.LineBreak());
                detailMeta.Inlines.Add(new System.Windows.Documents.Run(genres[0]) { FontWeight = FontWeights.Normal });
                if (genres.Count > 1)
                {
                    Brush faint = Host.Style.DimBrush is SolidColorBrush d
                        ? new SolidColorBrush(Color.FromArgb((byte)(d.Color.A * 0.6), d.Color.R, d.Color.G, d.Color.B))
                        : Host.Style.DimBrush;
                    detailMeta.Inlines.Add(new System.Windows.Documents.LineBreak());
                    detailMeta.Inlines.Add(new System.Windows.Documents.Run(string.Join("  •  ", genres.Skip(1).Take(5)))
                        { FontSize = detailMeta.FontSize * 0.82, Foreground = faint });
                }
            }

            detailCoverKey = null;
            albumCover.Source = null;
            ShowDetailCover(album.CoverUrl, version);
        }
    }

    /// <summary>"‹ Beethoven", "‹ Franchises": where Back goes (it can be clicked).</summary>
    private void SetBackLink()
    {
        string to = trail.Count > 0 && trail.Peek().State is { Kind: Kind.ArtistAlbums, Artist: ArtistEntry parent } ? parent.Name : Host.TabText(L(Def.Key));
        pageBack.Text = "‹  " + to;
        pageBack.Foreground = Host.Style.SecondaryBrush;
        pageBack.FontFamily = Host.Style.Font;
    }

    private void StyleTitle()
    {
        ScreenTheme style = Host.Style;
        workTitle.FontSize = Math.Max(24, style.Def.TitleSize * 0.8);
        workTitle.FontFamily = style.TitleFont;
        workTitle.Foreground = style.TextBrush;
        workMeta.Foreground = style.SecondaryBrush;
        workMeta.FontFamily = style.Font;
    }

    /// <summary>A franchise's or a game's page: its name across the top and what it has ("9 titles · 21 albums · games, movies").</summary>
    private void ShowHeaderPanel()
    {
        if (view.Artist is not ArtistEntry entry) return;
        SetBackLink();
        StyleTitle();
        workTitle.Text = entry.Name;
        List<string> meta = new();
        if (FranchisePage)
        {
            meta.Add(CategoryText.CountsLine(entry, Host.Loc));
            List<string> media = new[] { "games", "movies", "shows" }.Where(g => entry.Albums.Any(a => a.Group == g)).Select(g => L("medium.plural_" + g)).ToList();
            if (media.Count > 0) meta.Add(string.Join(", ", media));
        }
        else
        {
            if (entry.Info.Length > 0) meta.Add(entry.Info);
            meta.Add(Host.Loc.Format(entry.Albums.Count == 1 ? "library.count_album" : "library.count_albums", entry.Albums.Count));
        }
        // what was found online: the franchise's description and year, the game's studio, year and description
        string about = "", source = "";
        if (FranchisePage && Host.Library.FranchiseOf(entry.Name) is FranchiseDetails f)
        {
            if (f.Year.Length > 0) meta.Insert(0, Host.Loc.Format("st.since", f.Year));
            (about, source) = (f.Description, f.Source);
        }
        else if (TitlePage && Host.Library.TitleInfoOf(entry.Albums) is SoundtrackTitle t)
        {
            List<string> facts = new[] { t.Kind.Length > 0 ? L("st.kind_" + t.Kind.ToLowerInvariant()) : "", t.Studio, t.Franchise }.Where(x => x.Length > 0).ToList();
            workFacts.Text = string.Join(" · ", facts);
            (about, source) = (t.Description, t.Source);
        }
        workMeta.Text = string.Join(" · ", meta);
        workFacts.Visibility = TitlePage && workFacts.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        workFacts.Foreground = CellHelper.Brush(InfoColor);
        workAbout.Text = about;   // where it was found is not shown (it is in soundtrack.json and the details)
        workAbout.Visibility = about.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        workAbout.Foreground = Host.Style.SecondaryBrush;
        recordingScroll.Visibility = Visibility.Collapsed;
    }

    /// <summary>The work's page: its name, composer, when it was composed, its catalogue number and key, a few lines about it, and the recordings.</summary>
    private void ShowWorkPanel()
    {
        if (view.Album is not AlbumInfo work) return;
        ScreenTheme style = Host.Style;
        WorkDetails? details = Host.Library.DetailsOf(work);
        SetBackLink();
        StyleTitle();
        workTitle.Text = CellHelper.AlbumName(work, Host.Loc);

        List<string> meta = new() { work.Artist };
        if (details?.Composed is { Length: > 0 } composed) meta.Add(Host.Loc.Format("work.composed", composed));
        meta.Add(Host.Loc.Format(work.DiscCount == 1 ? "library.recording" : "library.recordings", work.DiscCount));
        workMeta.Text = string.Join(" · ", meta.Where(x => x.Length > 0));

        List<string> facts = new();
        // the composer's period, the kind of work (its genre, else its form), and how it's built (2 parts · 68 numbers)
        if (WorkStructure.PeriodOf(work, Host.Library) is { Length: > 0 } period) facts.Add(L("period." + period));
        string workGenre = work.Tracks.Select(t => GenreTree.Primary(t.Genre)).FirstOrDefault(g => g.Length > 0) ?? "";
        if (workGenre.Length > 0 && !string.Equals(workGenre, "Classical", StringComparison.OrdinalIgnoreCase)) facts.Add(workGenre);
        else if (work.Group.Length > 0 && work.Group != "other") facts.Add(L("form." + work.Group));
        if (WorkShape(work) is { Length: > 0 } shape) facts.Add(shape);
        if (details?.Catalog is { Length: > 0 } catalog && !work.Title.Contains(catalog, StringComparison.OrdinalIgnoreCase)) facts.Add(catalog);
        if (details?.Key is { Length: > 0 } key && !work.Title.Contains(key, StringComparison.OrdinalIgnoreCase)) facts.Add(key);
        if (details?.Premiere is { Length: > 0 } premiere) facts.Add(Host.Loc.Format("work.premiere", premiere));
        workFacts.Text = string.Join(" · ", facts);
        workFacts.Visibility = facts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        workFacts.Foreground = CellHelper.Brush(InfoColor);
        workFacts.FontFamily = style.Font;

        workAbout.Text = details?.Description ?? "";
        workAbout.Visibility = workAbout.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        workAbout.Foreground = style.SecondaryBrush;
        workAbout.FontFamily = style.Font;
        ShowRecordings();
    }

    /// <summary>How a work is built, in its kind's words: "2 parts · 68 numbers", "3 acts · 27 numbers", "4 movements".</summary>
    private string WorkShape(AlbumInfo work)
    {
        int first = work.Tracks.Count > 0 ? work.SectionOf(work.Tracks[0]) : 0;
        List<LibTrack> one = work.Tracks.Where(t => work.SectionOf(t) == first).ToList();   // (one recording)
        if (one.Count < 2) return "";
        string form = WorkStructure.FormOf(work);
        int parts = one.Select(t => t.Section).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        string pieces = Host.Loc.Format("library.count_" + WorkStructure.ItemNoun(form) + "s", one.Count);
        return parts > 1 ? Host.Loc.Format("library.count_" + WorkStructure.SectionNoun(form) + "s", parts) + " · " + pieces : pieces;
    }

    /// <summary>The work's recordings as cards: cover, who plays it, the orchestra or album, the year. The one shown is tinted; the cursor is the ring.</summary>
    private void ShowRecordings()
    {
        recordingStrip.Children.Clear();
        if (view.Album is not AlbumInfo work) return;
        ScreenTheme style = Host.Style;
        Color color = InfoColor;
        List<int> sections = work.Tracks.Select(work.SectionOf).Distinct().ToList();
        for (int i = 0; i < sections.Count; i++)
        {
            int index = i;
            LibTrack r = work.Tracks.First(t => work.SectionOf(t) == sections[i]);
            string who = r.Conductor.Length > 0 ? r.Conductor : r.AlbumArtist.Length > 0 ? r.AlbumArtist : r.Artist;
            string with = r.Conductor.Length > 0 && r.AlbumArtist.Length > 0 && r.AlbumArtist != r.Conductor ? r.AlbumArtist : r.Album;
            string year = work.Tracks.Where(t => work.SectionOf(t) == sections[i]).Select(t => t.Year).Where(y => y.Length > 0).DefaultIfEmpty("").Min() ?? "";
            bool chosen = i == recording, focused = headerZone == HeaderZone.Recordings && headerIndex == i;

            Image cover = new() { Stretch = Stretch.UniformToFill };
            Border art = new() { Width = 64, Height = 64, Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255)), Child = cover };
            art.Loaded += (_, _) => CellHelper.RoundClip(art, Math.Min(10, Host.Style.Look.CoverRadius));
            Host.Covers.Request(r.CoverUrl.Length > 0 ? r.CoverUrl : r.Url, bitmap => { if (bitmap != null) cover.Source = bitmap; });

            StackPanel texts = new() { Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Width = 180 };
            texts.Children.Add(new TextBlock { Text = who, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = style.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = style.Font });
            texts.Children.Add(new TextBlock { Text = with, FontSize = 13, Foreground = style.SecondaryBrush, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), FontFamily = style.Font });
            texts.Children.Add(new TextBlock { Text = year, FontSize = 13, Foreground = CellHelper.Brush(color), Margin = new Thickness(0, 2, 0, 0), FontFamily = style.Font });
            StackPanel inside = new() { Orientation = Orientation.Horizontal };
            inside.Children.Add(art);
            inside.Children.Add(texts);
            Border card = new()
            {
                Child = inside,
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 12, 0),
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(2),
                BorderBrush = focused ? style.FrameBrush : chosen ? CellHelper.Brush(Color.FromArgb(0x90, color.R, color.G, color.B)) : Brushes.Transparent,
                Background = chosen ? CellHelper.Brush(Color.FromArgb(0x33, color.R, color.G, color.B)) : CellHelper.Brush(Color.FromArgb(0x14, 255, 255, 255)),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            card.MouseLeftButtonUp += (_, e) => { e.Handled = true; ChooseRecording(index); };
            recordingStrip.Children.Add(card);
            if (focused) card.Loaded += (_, _) => card.BringIntoView();
        }
        recordingScroll.Visibility = sections.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows another recording of the work (its movements below).</summary>
    private void ChooseRecording(int index)
    {
        if (recordingSections.Count == 0) return;
        recording = Math.Clamp(index, 0, recordingSections.Count - 1);
        if (headerZone == HeaderZone.Recordings) headerIndex = recording;
        ShowView(0, animate: false);
        SoundService.Instance?.Play(UiSound.Tab);
    }

    private readonly HashSet<string> askedWorks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The works' details (composed, catalogue, key, description) come from the engine, once each.</summary>
    private void AskWorkInfo(LibraryService library)
    {
        var works = library.Albums.Where(a => a.IsWork && !library.HasDetails(a) && askedWorks.Add(a.Artist + "\u0001" + a.Title))
            .Take(400).Select(a => new { composer = a.Artist, work = a.Title }).ToList();
        if (works.Count > 0) Host.Send(new { cmd = "work_info", works });
    }

    private string? largeCoverShown;   // the album page shows this cover in high quality (a late thumbnail does not replace it)

    /// <summary>Mostra a capa na página do álbum (discos diferentes podem ter capas diferentes).</summary>
    private void ShowDetailCover(string key, int version)
    {
        if (detailCoverKey == key) return;
        detailCoverKey = key;
        largeCoverShown = null;
        Host.Covers.Request(key, bitmap =>
        {
            if (version != detailVersion || detailCoverKey != key || bitmap == null || largeCoverShown == key) return;
            albumCover.Source = bitmap;
            CellHelper.FadeIn(albumCover, 200);
        });
        // the thumbnail shows first; the high-quality cover replaces it when it arrives
        if (Host.Config.AlbumPageHqCover)
        {
            Host.Covers.RequestLarge(key, bitmap =>
            {
                if (version != detailVersion || detailCoverKey != key || bitmap == null) return;
                bool fade = albumCover.Source == null;
                largeCoverShown = key;
                albumCover.Source = bitmap;
                if (fade) CellHelper.FadeIn(albumCover, 200);
            });
        }
    }

    /// <summary>A franchise as a shelf: what it is (games · movies · anime), since when and how much, and all its albums.</summary>
    private Shelf FranchiseShelf(ArtistEntry a)
    {
        FranchiseDetails? f = a.Kind == "franchise" ? Host.Library.FranchiseOf(a.Name) : null;
        string[] order = { "Game", "Movie", "TV", "Anime" };
        List<string> kinds = a.Albums.Select(al => al.Tracks.Count > 0 ? al.Tracks[0].SoundtrackType : "")
            .Select(k => order.FirstOrDefault(o => o.Equals(k, StringComparison.OrdinalIgnoreCase)) ?? "").Where(k => k.Length > 0)
            .Distinct().OrderBy(k => Array.IndexOf(order, k)).ToList();
        string kicker = string.Join(" · ", kinds.Select(k => L("st.among_" + k switch { "Movie" => "movies", "TV" => "shows", "Anime" => "anime", _ => "games" })));
        int titleCount = a.Albums.Select(al => al.Tracks.Count > 0 && al.Tracks[0].SoundtrackFor.Trim().Length > 0 ? al.Tracks[0].SoundtrackFor.Trim() : al.Title.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();
        string year = f?.Year is { Length: > 0 } since ? Host.Loc.Format("st.since", since)
            : a.Albums.Select(al => al.Year).Where(y => y.Length >= 4).OrderBy(y => y, StringComparer.Ordinal).FirstOrDefault() ?? "";
        string meta = string.Join(" · ", new[] { year, Host.Loc.Format("library.count_titles", titleCount), Host.Loc.Format("library.count_albums", a.Albums.Count) }.Where(x => x.Length > 0));
        string name = string.IsNullOrWhiteSpace(a.Name) ? Named("library.unknown_", ArtistNoun, "artist") : a.Name;
        return new Shelf(name, "", meta, a.Albums, PictureOf(a) ?? "", f?.Description ?? "", kicker);
    }

    /// <summary>Shelves of franchises: the chosen row's franchise background behind the list (a moment after the cursor stops).</summary>
    private void FranchiseRowBackdrop(int index)
    {
        int version = ++backdropVersion;
        if (index < 0 || index >= shownArtists.Count || Host.Config.AlbumPageBackground == "off") { backdrop.Clear(); return; }
        ArtistEntry entry = shownArtists[index];
        _ = Task.Delay(140).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (version != backdropVersion) return;
            if (Host.Config.AlbumPageBackground != "colors" && HeaderBackdropFile(entry) is string file && CellHelper.FileImage(file, 1280) is BitmapSource own)
                _ = ShowBlurredAsync(own, 24, version);
            else if (entry.Albums.Count > 0)
                AlbumBackdrop(entry.Albums[0], version, Host.Config.AlbumPageBackground);
            else backdrop.Clear();
        })));
    }

    /// <summary>Na página do álbum, a capa do painel acompanha o disco da faixa selecionada.</summary>
    private void OnCursorChanged(int index)
    {
        if (view.Kind == Kind.Artists && shelves != null) { FranchiseRowBackdrop(index); return; }
        if (LyricsOn && Searching && view.Kind == Kind.Tracks) UpdateHeader();   // the chosen song's line with the words
        if (view.Kind != Kind.AlbumTracks || index < 0 || index >= albumItems.Count) return;

        LibTrack? track = albumItems[index] as LibTrack;
        if (track == null && albumItems[index] is DiscHeader header)
            track = view.Album!.Tracks.FirstOrDefault(t => view.Album!.SectionOf(t) == header.Disc);
        if (track != null && track.CoverUrl.Length > 0) ShowDetailCover(track.CoverUrl, detailVersion);
    }

    /// <summary>A genre's description (Wikipedia's, or the one written for it) beside it, instead of a biography.</summary>
    private async Task LoadGenreDetailAsync(string genre, int version)
    {
        GenreInfo.Entry? e = await GenreInfo.GetAsync(genre, LangCode());
        if (version != detailVersion) return;
        detailBio.Text = e is { Text.Length: > 0 } ? e.Text + (e.Custom ? "" : "\n\n— Wikipedia") : L("desktop.genre_info_none");
    }

    private async Task LoadArtistDetailAsync(string name, ShapedImage target, int version)
    {
        ArtistData? data = await Host.Artists.GetAsync(name, LangCode(), Host.Config.AudioDbKey);
        if (version != detailVersion) return;

        if (data?.Thumb != null) target.Source = data.Thumb;

        string text = data?.Bio ?? L("bio.none");
        if (data != null && data.Bio != null && Host.Config.ShowBioSource && !string.IsNullOrEmpty(data.BioSource)) text += "\n\n— " + data.BioSource;
        detailBio.Text = text;
    }

    // ------------------------------------------------------------ fundo da página (foto do artista, capa ou cores do álbum)

    /// <summary>A category's or period's name, in capitals when chosen (Appearance › Library › Names in capitals).</summary>
    private string Caps(string name) => Host.Config.CategoryCaps ? name.ToUpper(System.Globalization.CultureInfo.CurrentCulture) : name;

    private void UpdateBackdrop()
    {
        int version = ++backdropVersion;
        AppConfig c = Host.Config;

        if (HeaderPage && c.AlbumPageBackground != "off" && view.Artist is { Albums.Count: > 0 } owner)
        {
            // a franchise or game is not a person: its own background (or cover) when one was downloaded, else its first album's cover
            if (c.AlbumPageBackground != "colors" && HeaderBackdropFile(owner) is string file && CellHelper.FileImage(file, 1280) is BitmapSource own)
                _ = ShowBlurredAsync(own, 24, version);
            else
                AlbumBackdrop(owner.Albums[0], version, c.AlbumPageBackground);
        }
        else if (view.Kind == Kind.ArtistAlbums && view.Artist is { Kind: "genre" or "genre_all", Albums.Count: > 0 } genre && c.AlbumPageBackground != "off")
            AlbumBackdrop(genre.Albums[0], version, c.AlbumPageBackground);   // (a genre has no photo: its first album)
        else if (view.Kind == Kind.ArtistAlbums && c.ArtistPageBackground == "photo" && view.Artist != null)
            _ = ArtistBackdropAsync(view.Artist, version);
        else if (view.Kind == Kind.AlbumTracks && c.AlbumPageBackground != "off" && view.Album != null)
            AlbumBackdrop(view.Album, version, c.AlbumPageBackground);
        else
            backdrop.Clear();
    }

    private async Task ArtistBackdropAsync(ArtistEntry artist, int version)
    {
        try
        {
            ArtistData? data = await Host.Artists.GetAsync(artist.Name, LangCode(), Host.Config.AudioDbKey);
            if (version != backdropVersion) return;

            BitmapSource? image = data?.Background ?? data?.Fanart.FirstOrDefault() ?? data?.Thumb;   // 1º o fundo escolhido
            if (image == null)
            {
                // Sem foto do artista: usa a capa do primeiro álbum
                Host.Covers.Request(artist.CoverUrl, bitmap =>
                {
                    if (version != backdropVersion || bitmap == null) return;
                    _ = ShowBlurredAsync(bitmap, 40, version);
                });
                return;
            }
            await ShowBlurredAsync(image, 16, version);
        }
        catch
        {
            // sem internet: o fundo simplesmente não aparece
        }
    }

    private async Task ShowBlurredAsync(BitmapSource source, double strength, int version)
    {
        (BitmapSource blurred, double luminance) = await PageBackdrop.BlurAsync(source, strength);
        if (version != backdropVersion) return;
        backdrop.Dim = Host.BackdropDim(luminance);   // o mesmo escurecimento adaptativo do resto do aplicativo
        backdrop.ShowImage(blurred);
    }

    /// <summary>The downloaded background (or cover) of the franchise or title shown; null when there is none or pictures are the albums'.</summary>
    private string? HeaderBackdropFile(ArtistEntry owner)
    {
        if (Host.Config.SoundtrackPictures == "album") return null;
        (string background, string cover) = owner.Kind == "title"
            ? (Host.Library.TitleInfoOf(owner.Albums) is { } t ? (t.Background, t.Cover) : ("", ""))
            : (Host.Library.FranchiseOf(owner.Name) is { } f ? (f.Background, f.Cover) : ("", ""));
        return background.Length > 0 && File.Exists(background) ? background : cover.Length > 0 && File.Exists(cover) ? cover : null;
    }

    private void AlbumBackdrop(AlbumInfo album, int version, string mode)
    {
        Host.Covers.Request(album.CoverUrl, bitmap =>
        {
            if (version != backdropVersion || bitmap == null) return;
            if (mode == "colors")
            {
                ImageStats stats = ImageTools.Analyze(bitmap);
                backdrop.Dim = Host.BackdropDim(stats.Luminance * 0.6);   // o degradê já é escurecido: conta menos que uma foto
                backdrop.ShowBrush(PageBackdrop.GradientFrom(stats.Palette));
            }
            else
            {
                _ = ShowBlurredAsync(bitmap, 42, version);
            }
        });
    }

    // ------------------------------------------------------------ montagem da vista atual

    private void EnsureCells(CellType type)
    {
        if (cellType == type) return;
        cellType = type;
        grid.ResetCells();
        grid.CreateCell = type switch
        {
            CellType.ArtistTile => () => new ArtistCell(),
            CellType.ArtistRow => () => new ArtistRow(),
            CellType.AlbumTile => () => new AlbumCell(),
            CellType.AlbumRow => () => new AlbumRow(),
            CellType.AlbumList => () => new AlbumListRow(),
            CellType.PlaylistRow => () => new ListRow(),
            CellType.ArtistCard => () => new ArtistCard(),
            CellType.WorkRow => () => new WorkRow(),
            CellType.ShelfRow => () => new ShelfRow(),
            CellType.TitleTile => () => new TitleTile(),
            CellType.DetailCard => () => new DetailCard(),
            _ => () => new TrackRow(),
        };
    }

    /// <param name="center">Centraliza o item selecionado (ao voltar de uma página) em vez de só deixá-lo visível.</param>
    private void ShowView(int cursor, bool animate = true, bool center = false)
    {
        LibraryService library = Host.Library;
        // (the tabs changed under it — one turned on or off moves the others —: the tab's own list, not the one before)
        if (trail.Count == 0 && view.Kind != Def.Kind) view = RootFor(tab);
        library.UseSources(Def.ArtistSource, Def.AlbumSource);   // what this tab of the category lists
        UpdateHeader();
        if (library.Category == "classical" && library.Loaded) AskComposerYears(library);
        centerNext = center;

        bool isPlaylistView = view.Kind is Kind.Playlists or Kind.PlaylistTracks;
        if (!isPlaylistView && !library.Loaded)
        {
            grid.ResetCells();
            cellType = CellType.None;
            grid.SetItems(0);
            countText.Text = "";
            detail.Visibility = Visibility.Collapsed;
            detailColumn.Width = new GridLength(0);
            backdrop.Clear();
            statusText.Text = library.Loading
                ? Host.Loc.Format("library.loading", library.LoadedCount, library.TotalCount)
                : L("library.not_loaded");
            statusText.Visibility = Visibility.Visible;
            return;
        }

        statusText.Visibility = Visibility.Collapsed;
        if (!isPlaylistView && library.Tracks.Count == 0)
        {
            statusText.Text = L("library.empty");
            statusText.Visibility = Visibility.Visible;
        }

        pageRows = null;
        shelves = null;
        titles = null;
        if (library.Category == "classical" && library.Loaded) AskWorkInfo(library);
        if (library.Category == "soundtracks" && library.Loaded) AskSoundtrackInfo(library);
        UpdateDetail();
        UpdateBackdrop();
        AppConfig c = Host.Config;
        var sort = CurrentSort();

        switch (view.Kind)
        {
            case Kind.Artists when Def.ArtistSource == "genre":
                {
                    // the Genres tab: the top genres; a genre with sub-genres opens on them, "All of it" first
                    library.ChosenGenreParents = Host.Config.GenreParents;
                    library.GenreRollUp = Host.Config.GenreRollUp;
                    if (view.Artist is ArtistEntry parent && parent.Kind == "genre")
                    {
                        ArtistEntry all = new() { Name = Host.Loc.Format("library.genre_all", parent.Name), Kind = "genre_all", TrackCount = parent.TrackCount };
                        all.Albums.AddRange(parent.Albums);
                        List<ArtistEntry> list = new() { all };
                        list.AddRange(FilterArtists(library.GenreChildren(parent.Name)));
                        shownArtists = list;
                    }
                    else shownArtists = FilterArtists(library.GetArtists(sort.First, sort.FirstDesc, sort.Second, sort.SecondDesc));
                    ConfigureArtists(shownArtists, cursor);
                    break;
                }
            case Kind.Artists:
                shownArtists = FilterArtists(library.GetArtists(sort.First, sort.FirstDesc, sort.Second, sort.SecondDesc));
                // the Franchises tab: a title marked "Not part of a franchise" is only in its own tab (Games, Movies...)
                if (library.Category == "soundtracks" && Def.ArtistSource == "main")
                    shownArtists = shownArtists.Where(a => a.Albums.Count == 0 || !a.Albums.All(al => library.TitleInfoOf(al.Title)?.NoFranchise == true)).ToList();
                ConfigureArtists(shownArtists, cursor);
                break;
            case Kind.Albums:
                shownAlbums = FilterAlbums(library.GetAlbums(sort.First, sort.FirstDesc, sort.Second, sort.SecondDesc), OnFavoritesTab ? "favorites" : c.AlbumFilter);
                ConfigureAlbums(shownAlbums, cursor);
                break;
            case Kind.ArtistAlbums:
                shownAlbums = GroupedByType(view.Artist!.Albums);
                ConfigureAlbums(shownAlbums, cursor);
                break;
            case Kind.Tracks:
                shownTracks = FilterTracks(library.GetTracks(sort.First, sort.FirstDesc, sort.Second, sort.SecondDesc));
                ConfigureTracks(shownTracks, cursor);
                break;
            case Kind.AlbumTracks:
                BuildAlbumItems(view.Album!);
                ConfigureAlbumList(view.Album!, cursor);

                // As durações não vêm com a biblioteca inteira (pesaria); pedimos só as deste álbum
                List<string> withoutLength = view.Album!.Tracks.Where(t => t.Length.Length == 0).Select(t => t.Url).ToList();
                if (withoutLength.Count > 0) Host.RequestTrackLengths(withoutLength);
                break;
            case Kind.Playlists:
                ConfigurePlaylists(cursor);
                break;
            case Kind.PlaylistTracks:
                shownTracks = playlistTracks;
                ConfigureTracks(shownTracks, cursor);
                if (waitingPlaylist)
                {
                    statusText.Text = L("playlists.loading");
                    statusText.Visibility = Visibility.Visible;
                }
                break;
        }

        if (OnFavoritesTab && view.Kind == Kind.Albums && grid.Count == 0 && !Searching)
        {
            statusText.Text = L("library.no_favorites");
            statusText.Visibility = Visibility.Visible;
        }

        if (Searching && trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks && grid.Count == 0)
        {
            // nothing here: say where there is something (LT / RT go there)
            List<string> elsewhere = Host.Library.Categories.Where(c => c != Host.Library.Category && categoryCounts.GetValueOrDefault(c) > 0)
                .Select(c => L("category." + c) + " (" + categoryCounts[c] + ")").ToList();
            statusText.Text = elsewhere.Count > 0 ? Host.Loc.Format("search.found_elsewhere", query, string.Join(", ", elsewhere))
                            : Host.Loc.Format("search.no_results", query);
            statusText.Visibility = Visibility.Visible;
        }

        if (animate) SlideIn();
        Host.RefreshHints();
    }

    private void SlideIn()
    {
        grid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(260)));
        gridShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(36, 0, Motion.TvMs(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>"12 composers", "40 works", "4 movements": the count in the tab's own words.</summary>
    private string CountText(string noun, int count) => Host.Loc.Format(Host.Loc.Has("library.count_" + noun) ? "library.count_" + noun : "library.count_artists", count);

    private void ConfigureArtists(IReadOnlyList<ArtistEntry> artists, int cursor)
    {
        double scale = Scale / 100.0;
        string mode = Mode;
        bool pictures = Pictures;
        Color info = InfoColor;

        if (mode == "shelves")
        {
            // like the mockup: the franchise's name, since when and what it is on the left, all its albums beside it;
            // the row chosen shows the franchise's background behind the list
            List<Shelf> list = shelves = artists.Select(FranchiseShelf).ToList();
            double height = Math.Round(Math.Max(pictures ? 120 : 70, (pictures ? 172 : 90) * scale));
            EnsureCells(CellType.ShelfRow);
            grid.MinCellWidth = 100000;
            grid.Gap = 10;
            grid.HeightForWidth = _ => height;
            grid.BindCell = (cell, i, isCursor) => ((ShelfRow)cell).Bind(list[i], isCursor, isCursor ? shelfPick : 0, Host, height, info, pictures, pick =>
            {
                shelfPick = pick;
                grid.SetCursor(i, scroll: false);
                Activate(i);
            });
            grid.SetItems(artists.Count, cursor, centerNext);
            countText.Text = CountText(ArtistNoun + "s", artists.Count);
            FranchiseRowBackdrop(grid.CursorIndex);
            return;
        }

        if (mode == "cards")
        {
            double height = Math.Round(Math.Max(70, 104 * scale));
            EnsureCells(CellType.ArtistCard);
            grid.MinCellWidth = 300 * scale;
            grid.Gap = 16;
            grid.HeightForWidth = _ => height;
            double? shape = ShapedPictures ? AspectRatio : null;   // franchises: a picture of the chosen shape (not a person's)
            bool fit = AspectFit;
            grid.BindCell = (cell, i, isCursor) => ((ArtistCard)cell).Bind(artists[i], isCursor, Host, height, info, pictures, PictureOf(artists[i]),
                artists[i].Kind is "franchise" or "title" ? shape : null, fit);
        }
        else if (mode == "cardlist")
        {
            // one card per row: picture, name, years · period (or what it is), counts, and a few lines about it
            double height = Math.Round(Math.Max(96, 150 * scale));
            double ratio = ShapedPictures ? AspectRatio : 1;
            bool fit = ShapedPictures && AspectFit;
            EnsureCells(CellType.DetailCard);
            grid.MinCellWidth = 100000;
            grid.Gap = 12;
            grid.HeightForWidth = _ => height;
            grid.BindCell = (cell, i, isCursor) =>
            {
                ArtistEntry a = artists[i];
                FranchiseDetails? f = a.Kind == "franchise" ? Host.Library.FranchiseOf(a.Name) : null;
                string line = f != null ? string.Join(" · ", new[] { f.Year }.Where(x => x.Length > 0)) : CategoryText.InfoLine(a, Host.Loc);
                ((DetailCard)cell).Bind(string.IsNullOrWhiteSpace(a.Name) ? Named("library.unknown_", ArtistNoun, "artist") : a.Name, line, CategoryText.CountsLine(a, Host.Loc),
                    f?.Description ?? "", isCursor, Host, height, info, pictures, person: a.Kind is not ("franchise" or "title"), a.CoverUrl, PictureOf(a), ratio, fit);
            };
        }
        else if (mode == "grid")
        {
            EnsureCells(CellType.ArtistTile);
            grid.MinCellWidth = 230 * scale;
            grid.Gap = 18;
            grid.HeightForWidth = width => ArtistCell.PhotoSizeFor(width) + ArtistCell.Extra + 12;
            grid.BindCell = (cell, i, isCursor) => ((ArtistCell)cell).Bind(artists[i], isCursor, Host, grid.CellWidth);
        }
        else
        {
            double height = Math.Round(mode == "names" ? Math.Max(30, 46 * scale) : Math.Max(34, 60 * scale));
            EnsureCells(CellType.ArtistRow);
            grid.MinCellWidth = 100000;
            grid.Gap = 4;
            grid.HeightForWidth = _ => height;
            grid.BindCell = (cell, i, isCursor) => ((ArtistRow)cell).Bind(artists[i], isCursor, Host, height, pictures);
        }
        grid.SetItems(artists.Count, cursor, centerNext);
        countText.Text = CountText(ArtistNoun + "s", artists.Count);
    }

    // ---- album lists drawn as rows with headings (works by form or composer) or as shelves (a franchise's titles)
    private List<object>? pageRows;
    private List<Shelf>? shelves;
    private int shelfPick;   // the album chosen in the shelf the cursor is on
    private List<Shelf>? titles;   // Games, Movies, Shows & anime: the titles (each with its albums)

    /// <summary>A franchise's own picture (downloaded), when the setting shows them; else null (its covers).</summary>
    private string? PictureOf(ArtistEntry a) =>
        a.Kind == "franchise" && Host.Config.SoundtrackPictures != "album" && Host.Library.FranchiseOf(a.Name)?.Cover is { Length: > 0 } cover ? cover : null;

    private string? PictureFile(string file) => Host.Config.SoundtrackPictures != "album" && file.Length > 0 ? file : null;

    private readonly HashSet<string> askedSoundtracks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each soundtrack album is for, and its franchise: asked to the engine (found online once, then kept).</summary>
    private void AskSoundtrackInfo(LibraryService library)
    {
        var albums = library.Albums.Where(a => !library.HasSoundtrackTitle(a.Title) && askedSoundtracks.Add("a:" + a.Title)).Take(300).Select(a =>
        {
            LibTrack t = a.Tracks[0];
            return new { album = a.Title, genre = t.Genre, type = t.StGuessed ? "" : t.SoundtrackType, title = t.StGuessed ? "" : t.SoundtrackFor, franchise = t.Franchise,
                folder = LibraryService.FolderOf(a.Tracks) };
        }).ToList();
        List<string> franchises = library.Albums.SelectMany(a => a.Tracks.Take(1)).Select(t => t.Franchise)
            .Where(f => f.Length > 0 && library.FranchiseOf(f) == null && askedSoundtracks.Add("f:" + f)).Distinct(StringComparer.OrdinalIgnoreCase).Take(200).ToList();
        if (albums.Count > 0 || franchises.Count > 0) Host.Send(new { cmd = "soundtrack_info", albums, franchises });
    }

    /// <summary>A game, movie or show as a page of its own (its albums).</summary>
    private static ArtistEntry TitleEntry(Shelf shelf)
    {
        ArtistEntry entry = new() { Name = shelf.Title, Kind = "title", Info = shelf.Meta, TrackCount = shelf.Albums.Sum(a => a.Tracks.Count) };
        entry.Albums.AddRange(shelf.Albums);
        return entry;
    }

    private List<Shelf> SortTitles(List<Shelf> list)
    {
        var sort = CurrentSort();
        IEnumerable<Shelf> sorted = sort.First switch
        {
            "year" => list.OrderBy(t => t.Albums.Select(a => a.Year).Where(y => y.Length > 0).DefaultIfEmpty("\uFFFF").Min(), StringComparer.Ordinal),
            "albums" => list.OrderBy(t => t.Albums.Count),
            _ => list.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase),
        };
        List<Shelf> result = sorted.ToList();
        if (sort.FirstDesc) result.Reverse();
        return result;
    }

    /// <summary>The album at a place in the list shown (the chosen one of a shelf; null on a heading).</summary>
    private AlbumInfo? AlbumAt(int i)
    {
        if (titles != null) return null;   // a title (several albums), not one album
        if (shelves != null)
            return i >= 0 && i < shelves.Count && shelves[i].Albums.Count > 0 ? shelves[i].Albums[Math.Clamp(shelfPick, 0, shelves[i].Albums.Count - 1)] : null;
        if (pageRows != null) return i >= 0 && i < pageRows.Count ? pageRows[i] as AlbumInfo : null;
        return i >= 0 && i < shownAlbums.Count ? shownAlbums[i] : null;
    }

    private static readonly string[] FormGroups = WorkStructure.FormOrder;

    /// <summary>Works with a heading before each group: their form on a composer's page; the composer, or the form, in the Works tab.</summary>
    /// <summary>
    /// An artist's albums by release type (Albums, EPs, Singles, Live…) when that is on (Settings › Library › Group by
    /// release type): the groups in their usual order, each keeping the sort inside it.
    /// </summary>
    private IReadOnlyList<AlbumInfo> GroupedByType(IReadOnlyList<AlbumInfo> albums)
    {
        if (!Host.Config.GroupByReleaseType || albums.Count < 2) return albums;
        return albums.OrderBy(a => TrackTags.ReleaseTypeRank(TypeGroupOf(a)))
                     .ThenBy(TypeGroupOf, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private string TypeGroupOf(AlbumInfo album) => album.ReleaseType.Length > 0 ? album.ReleaseType : L("desktop.type_other");

    /// <summary>The groups folded away (a composer's forms): Enter on a heading folds and unfolds it.</summary>
    private readonly HashSet<string> folded = new(StringComparer.CurrentCultureIgnoreCase);

    private List<object> WorkRows(IReadOnlyList<AlbumInfo> albums)
    {
        List<object> rows = new();
        Func<AlbumInfo, string>? group = null;
        if (ComposerPage) group = a => L(a.IsWork ? "form.group_" + (FormGroups.Contains(a.Group) ? a.Group : "other") : "form.group_albums");
        else if (view.Kind == Kind.Albums && !Searching)
        {
            string first = CurrentSort().First;
            if (first == "artist") group = a => a.Artist;
            else if (first == "form") group = a => L("form.group_" + (a.IsWork && FormGroups.Contains(a.Group) ? a.Group : "other"));
        }
        // an artist's albums by release type, each group under its heading (Settings › Library)
        if (view.Kind == Kind.ArtistAlbums && Host.Config.GroupByReleaseType && !Searching) group = TypeGroupOf;
        string? last = null;
        bool canFold = group != null && ComposerPage;   // a composer's works: each form (Symphonies, Sonatas…) folds away
        foreach (AlbumInfo album in albums)
        {
            if (group != null && group(album) is string g && g != last)
            {
                rows.Add(new SectionHeader(g, canFold ? folded.Contains(g) : null));
                last = g;
            }
            if (last == null || !canFold || !folded.Contains(last)) rows.Add(album);
        }
        return rows;
    }

    /// <summary>A franchise's albums grouped by the game, movie or show they are for (in the order they come: by medium, then year).</summary>
    private List<Shelf> ShelvesOf(IReadOnlyList<AlbumInfo> albums)
    {
        List<Shelf> list = new();
        foreach (IGrouping<string, AlbumInfo> g in albums.GroupBy(CategoryText.ShelfTitleOf, StringComparer.OrdinalIgnoreCase))
        {
            List<AlbumInfo> items = g.ToList();
            string year = items.Select(a => a.Year).Where(y => y.Length > 0).OrderBy(y => y, StringComparer.Ordinal).FirstOrDefault() ?? "";
            string composer = items.SelectMany(a => a.Tracks).Select(t => t.Composer.Length > 0 ? t.Composer : t.AlbumArtist).Where(x => x.Length > 0)
                .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault() ?? "";
            // what was found online about it: its year, cover and description
            SoundtrackTitle? found = Host.Library.TitleInfoOf(items);
            if (found?.Year is { Length: > 0 } foundYear) year = foundYear;
            list.Add(new Shelf(g.Key, items[0].Group, string.Join(" · ", new[] { year, composer }.Where(x => x.Length > 0)), items, found?.Cover ?? "", found?.Description ?? ""));
        }
        return list;
    }

    /// <summary>The first place at or after the cursor that is not a heading.</summary>
    private static int SkipHeading(List<object> rows, int cursor)
    {
        int at = Math.Clamp(cursor, 0, Math.Max(0, rows.Count - 1));
        while (at < rows.Count - 1 && rows[at] is SectionHeader) at++;
        return at;
    }

    private void ConfigureAlbums(IReadOnlyList<AlbumInfo> albums, int cursor)
    {
        LibraryLook look = Host.Style.Look;
        double scale = Scale / 100.0;
        string mode = Mode;
        bool pictures = Pictures;
        string noun = albums.Count > 0 && albums.All(a => a.IsWork) ? "works" : "albums";

        switch (mode)
        {
            case "works":
                {
                    List<object> rows = pageRows = WorkRows(albums);
                    double height = Math.Round(Math.Max(46, 70 * scale));
                    bool showComposer = view.Kind == Kind.Albums;
                    EnsureCells(CellType.WorkRow);
                    grid.MinCellWidth = 100000;
                    grid.Gap = 4;
                    grid.HeightForWidth = _ => height;
                    grid.BindCell = (cell, i, isCursor) => ((WorkRow)cell).Bind(rows[i], isCursor, Host, height, pictures, showComposer);
                    grid.SetItems(rows.Count, SkipHeading(rows, cursor), centerNext);
                    break;
                }
            case "shelves":
                {
                    List<Shelf> list = shelves = ShelvesOf(albums);
                    double height = Math.Round(Math.Max(pictures ? 120 : 70, (pictures ? 172 : 90) * scale));
                    Color info = InfoColor;
                    EnsureCells(CellType.ShelfRow);
                    grid.MinCellWidth = 100000;
                    grid.Gap = 10;
                    grid.HeightForWidth = _ => height;
                    grid.BindCell = (cell, i, isCursor) => ((ShelfRow)cell).Bind(list[i], isCursor, isCursor ? shelfPick : 0, Host, height, info, pictures, pick =>
                    {
                        shelfPick = pick;
                        grid.SetCursor(i, scroll: false);
                        Activate(i);
                    });
                    grid.SetItems(list.Count, cursor, centerNext);
                    countText.Text = Host.Loc.Format("library.count_titles", list.Count) + " · " + Host.Loc.Format("library.count_albums", albums.Count);
                    return;
                }
            case "titles":
                {
                    List<Shelf> list = titles = SortTitles(ShelvesOf(albums));
                    bool pics = pictures;
                    double ratio = AspectRatio;
                    bool fit = AspectFit;
                    EnsureCells(CellType.TitleTile);
                    grid.MinCellWidth = (pics ? (ratio > 1.2 ? 300 : 200) : 260) * scale;
                    grid.Gap = 22;
                    grid.HeightForWidth = width => (pics ? TitleTile.ArtHeight(width, ratio) : 0) + TitleTile.Extra + 6;
                    grid.BindCell = (cell, i, isCursor) => ((TitleTile)cell).Bind(Host.Config.SoundtrackPictures == "album" ? list[i] with { Cover = "" } : list[i], isCursor, Host, grid.CellWidth, pics, ratio, fit);
                    grid.SetItems(list.Count, cursor, centerNext);
                    countText.Text = Host.Loc.Format("library.count_titles", list.Count) + " · " + Host.Loc.Format("library.count_albums", albums.Count);
                    return;
                }
            case "cardlist":
                {
                    double height = Math.Round(Math.Max(96, 150 * scale));
                    Color info = InfoColor;
                    double ratio = ShapedPictures ? AspectRatio : 1;
                    bool fit = ShapedPictures && AspectFit;
                    EnsureCells(CellType.DetailCard);
                    grid.MinCellWidth = 100000;
                    grid.Gap = 12;
                    grid.HeightForWidth = _ => height;
                    if (TitleList)
                    {
                        // the games (movies, shows) as cards: cover, name, year · composer, albums, what it is about
                        List<Shelf> list = titles = SortTitles(ShelvesOf(albums));
                        grid.BindCell = (cell, i, isCursor) => ((DetailCard)cell).Bind(list[i].Title, list[i].Meta,
                            Host.Loc.Format(list[i].Albums.Count == 1 ? "library.count_album" : "library.count_albums", list[i].Albums.Count), list[i].About,
                            isCursor, Host, height, info, pictures, person: false, list[i].Albums.Count > 0 ? list[i].Albums[0].CoverUrl : "", PictureFile(list[i].Cover), ratio, fit);
                        grid.SetItems(list.Count, cursor, centerNext);
                        countText.Text = Host.Loc.Format("library.count_titles", list.Count) + " · " + Host.Loc.Format("library.count_albums", albums.Count);
                        return;
                    }
                    grid.BindCell = (cell, i, isCursor) =>
                    {
                        AlbumInfo a = albums[i];
                        string meta = a.IsWork ? CategoryText.WorkMeta(a, Host, view.Kind == Kind.Albums) : CellHelper.AlbumMeta(a, Host.Loc);
                        string about = a.IsWork ? Host.Library.DetailsOf(a)?.Description ?? "" : Host.Library.TitleInfoOf(new[] { a })?.Description ?? "";
                        ((DetailCard)cell).Bind(CellHelper.AlbumName(a, Host.Loc), a.IsWork ? "" : a.Artist, meta, about, isCursor, Host, height, info, pictures, person: false, a.CoverUrl);
                    };
                    grid.SetItems(albums.Count, cursor, centerNext);
                    break;
                }
            case "grid":
                EnsureCells(CellType.AlbumTile);
                grid.MinCellWidth = 200 * scale;
                grid.Gap = 20;
                grid.HeightForWidth = width => width + (look.CaptionOverlay ? 0 : AlbumCell.CaptionHeight(look));
                grid.BindCell = (cell, i, isCursor) => ((AlbumCell)cell).Bind(albums[i], isCursor, Host);
                grid.SetItems(albums.Count, cursor, centerNext);
                break;
            default:
                {
                    double height = Math.Round(mode == "names" ? Math.Max(30, 46 * scale) : Math.Max(36, 64 * scale));
                    EnsureCells(CellType.AlbumRow);
                    grid.MinCellWidth = 100000;
                    grid.Gap = 4;
                    grid.HeightForWidth = _ => height;
                    grid.BindCell = (cell, i, isCursor) => ((AlbumRow)cell).Bind(albums[i], isCursor, Host, height, pictures);
                    grid.SetItems(albums.Count, cursor, centerNext);
                    break;
                }
        }
        countText.Text = CountText(noun, albums.Count);
    }

    private void ConfigureTracks(IReadOnlyList<LibTrack> tracks, int cursor)
    {
        bool compact = Mode == "compact";
        double height = Math.Round(Math.Max(28, (compact ? 40 : 58) * Scale / 100.0));
        bool covers = !compact && Pictures;

        EnsureCells(CellType.TrackRow);
        grid.MinCellWidth = 100000;      // uma coluna só
        grid.Gap = 4;
        grid.HeightForWidth = _ => height;
        grid.BindCell = (cell, i, isCursor) =>
        {
            LibTrack t = tracks[i];
            NoteLength(t);
            ((TrackRow)cell).Bind(t, isCursor, t.Url == Host.CurrentTrack?.Url, null, Host, rowHeight: height, showCover: covers);
        };
        grid.SetItems(tracks.Count, cursor, centerNext);
        countText.Text = Host.Loc.Format("library.count_tracks", tracks.Count);
    }

    private void ConfigurePlaylists(int cursor)
    {
        EnsureCells(CellType.PlaylistRow);
        grid.MinCellWidth = 100000;
        grid.Gap = 4;
        grid.HeightForWidth = _ => ListRow.Height_;
        grid.BindCell = (cell, i, isCursor) => ((ListRow)cell).Bind(playlists[i].Name, null, isCursor, Host);
        grid.SetItems(playlists.Count, cursor, centerNext);
        countText.Text = "";
        if (playlists.Count == 0)
        {
            statusText.Text = L("playlists.empty");
            statusText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Faixas do álbum, com um cabeçalho antes de cada disco quando há mais de um.</summary>
    private void BuildAlbumItems(AlbumInfo album)
    {
        albumItems = new List<object>();
        itemTrackIndex = new List<int>();
        shownTracks = album.Tracks;

        // a work's page: the movements of the recording chosen (the recordings are the cards above)
        if (album.IsWork)
        {
            recordingSections = album.Tracks.Select(album.SectionOf).Distinct().ToList();
            recording = Math.Clamp(recording, 0, Math.Max(0, recordingSections.Count - 1));
            int section = recordingSections.Count > 0 ? recordingSections[recording] : 0;
            List<LibTrack> movements = album.Tracks.Where(t => album.SectionOf(t) == section).ToList();
            shownTracks = movements;
            string part = "";
            for (int i = 0; i < movements.Count; i++)
            {
                // a big work's parts (Part One, Act II…) as headers between its numbers
                if (movements[i].Section.Length > 0 && !string.Equals(movements[i].Section, part, StringComparison.OrdinalIgnoreCase))
                {
                    part = movements[i].Section;
                    albumItems.Add(new DiscHeader(-1, part));
                    itemTrackIndex.Add(-1);
                }
                albumItems.Add(movements[i]);
                itemTrackIndex.Add(i);
            }
            return;
        }

        // discs, or a classical work's recordings (each with who plays it)
        bool multiDisc = album.IsWork || album.DiscCount > 1 || album.Tracks.Select(t => t.DiscNo).Where(d => d > 0).Distinct().Count() > 1;
        int lastDisc = int.MinValue;
        string lastPart = "", lastWork = "";
        // a classical album with two works or more: each work as a header, its movements under it
        static bool InWork(LibTrack x) => x.Work.Length > 0 && !(x.WorkLoose && string.Equals(x.Work, x.DisplayTitle.Trim(), StringComparison.OrdinalIgnoreCase));
        bool workHeads = album.Tracks.FirstOrDefault()?.Category == "classical"
            && album.Tracks.Where(InWork).Select(x => x.Work).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2;
        for (int i = 0; i < album.Tracks.Count; i++)
        {
            LibTrack t = album.Tracks[i];
            int section = album.SectionOf(t);
            if (multiDisc && section != lastDisc)
            {
                album.DiscNames.TryGetValue(section, out string? name);
                albumItems.Add(new DiscHeader(section, name));
                itemTrackIndex.Add(-1);
                lastDisc = section;
                lastPart = "";
            }
            if (workHeads && (InWork(t) ? t.Work : "") is var work && !string.Equals(work, lastWork, StringComparison.OrdinalIgnoreCase))
            {
                lastWork = work;
                lastPart = "";
                if (work.Length > 0)
                {
                    albumItems.Add(new DiscHeader(-1, work));
                    itemTrackIndex.Add(-1);
                }
            }
            // a big work's parts (Part One, Act II…), inside the disc (when its name doesn't say it already)
            if (t.Section.Length > 0 && !string.Equals(t.Section, lastPart, StringComparison.OrdinalIgnoreCase))
            {
                lastPart = t.Section;
                album.DiscNames.TryGetValue(section, out string? discName);
                if (!string.Equals(discName?.Trim(), t.Section, StringComparison.OrdinalIgnoreCase))
                {
                    albumItems.Add(new DiscHeader(-1, t.Section));
                    itemTrackIndex.Add(-1);
                }
            }
            albumItems.Add(t);
            itemTrackIndex.Add(i);
        }

        // the album's videos (as in the desktop mode): after the songs, under their own header
        IReadOnlyList<Controls.Desktop.AlbumVideo> videos = Host.AlbumVideosFor(album);
        if (videos.Count > 0)
        {
            albumItems.Add(new DiscHeader(-1, L("desktop.album_videos")));
            itemTrackIndex.Add(-1);
            foreach (Controls.Desktop.AlbumVideo v in videos)
            {
                albumItems.Add(v);
                itemTrackIndex.Add(-1);
            }
        }
    }

    /// <summary>An album's video: play it, or "not part of this album".</summary>
    private void AlbumVideoOptions(AlbumInfo album, Controls.Desktop.AlbumVideo video)
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = L("desktop.play"), Activate = () => Host.PlayVideoFromMini(video.Item) },
            new PopupItem
            {
                Label = L("video.not_this_album"),
                Activate = () =>
                {
                    Host.ExcludeAlbumVideo(album, video.Item);
                    int cursor = grid.CursorIndex;
                    BuildAlbumItems(album);
                    ConfigureAlbumList(album, Math.Min(cursor, Math.Max(0, albumItems.Count - 1)));
                },
            },
        };
        Host.ShowPopup(video.Title, items);
    }

    private void ConfigureAlbumList(AlbumInfo album, int cursor)
    {
        double height = Math.Round(Math.Max(34, 54 * Scale / 100.0));
        bool covers = Pictures;
        bool work = album.IsWork;
        string form = WorkStructure.FormOf(album);
        bool underWork = !work && albumItems.Any(x => x is DiscHeader { Disc: -1 } h && album.Tracks.Any(t => string.Equals(t.Work, h.Name, StringComparison.OrdinalIgnoreCase)));

        EnsureCells(CellType.AlbumList);
        grid.MinCellWidth = 100000;
        grid.Gap = 4;
        grid.HeightForWidth = _ => height;
        grid.BindCell = (cell, i, isCursor) =>
        {
            object item = albumItems[i];
            string? number = null;
            bool playing = false;
            string? title = null;
            if (item is LibTrack t)
            {
                // a movement: its Roman numeral and its own name ("I", "Allegro con brio")
                number = work ? WorkStructure.NumberText(t.Movement > 0 ? t.Movement : itemTrackIndex[i] + 1, form)
                       : t.TrackNo > 0 ? t.TrackNo.ToString() : (itemTrackIndex[i] + 1).ToString();
                // (a work's page, or a classical album shown under its works' headers: the movement's own name)
                if ((work || underWork) && t.MovementName.Length > 0 && t.Work.Length > 0) title = t.MovementName;
                playing = t.Url == Host.CurrentTrack?.Url;
            }
            ((AlbumListRow)cell).Bind(item, isCursor, playing, number, Host, height, covers, title);
        };

        int start = Math.Clamp(cursor, 0, Math.Max(0, albumItems.Count - 1));
        if (albumItems.Count > start && albumItems[start] is DiscHeader) start = Math.Min(albumItems.Count - 1, start + 1);   // não começa num cabeçalho
        grid.SetItems(albumItems.Count, start, centerNext);
        int pieces = albumItems.Count(x => x is LibTrack);
        countText.Text = work ? Host.Loc.Format("library.count_" + WorkStructure.ItemNoun(form) + "s", pieces) : Host.Loc.Format("library.count_tracks", album.Tracks.Count);
        OnCursorChanged(grid.CursorIndex);
    }

    private bool IsHeader(int index) =>
        (view.Kind == Kind.AlbumTracks && index >= 0 && index < albumItems.Count && albumItems[index] is DiscHeader)
        || (pageRows != null && index >= 0 && index < pageRows.Count && pageRows[index] is SectionHeader { Folded: null });


    private static string Roman(int n)
    {
        if (n <= 0 || n > 39) return n.ToString();
        string[] tens = { "", "X", "XX", "XXX" }, ones = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX" };
        return tens[n / 10] + ones[n % 10];
    }

    /// <summary>Cima/baixo: pula os cabeçalhos (discos, formas). ↑ no topo chega aos botões de cima (gravações, períodos, categorias).</summary>
    private void MoveVertical(int dy)
    {
        int before = grid.CursorIndex;
        bool moved = grid.Move(0, dy);
        while (moved && IsHeader(grid.CursorIndex)) moved = grid.Move(0, dy);
        if (!moved)
        {
            if (grid.CursorIndex != before) grid.SetCursor(before);   // só há cabeçalho daqui para a frente: fica onde estava
            if (dy < 0) ReachTop();
            return;
        }
        if (shelves != null && grid.CursorIndex < shelves.Count)
        {
            shelfPick = Math.Clamp(shelfPick, FranchiseList ? -1 : 0, Math.Max(0, shelves[grid.CursorIndex].Albums.Count - 1));
            grid.RefreshItem(grid.CursorIndex);
        }
    }

    /// <summary>↑ at the top of the list: the buttons above it, when there are any.</summary>
    private void ReachTop()
    {
        if (WorkPage && recordingSections.Count > 1) FocusHeader(HeaderZone.Recordings);
        else if (VersionPage) FocusHeader(HeaderZone.Versions);
        else if (trail.Count == 0 && periodBar.Visibility == Visibility.Visible) FocusHeader(HeaderZone.Periods);
        else if (trail.Count == 0 && CategoriesShown) FocusHeader(HeaderZone.Categories);
    }

    /// <summary>← → on a franchise's shelf: the album beside.</summary>
    private bool MoveShelf(int d)
    {
        if (shelves == null || grid.CursorIndex >= shelves.Count) return false;
        int next = Math.Clamp(shelfPick + d, FranchiseList ? -1 : 0, Math.Max(0, shelves[grid.CursorIndex].Albums.Count - 1));
        if (next == shelfPick && d < 0 && !FranchiseList && videosButton.Visibility == Visibility.Visible) SetVideosFocus(true);   // past the first album: the videos button
        else if (next != shelfPick)
        {
            shelfPick = next;
            grid.RefreshItem(grid.CursorIndex);
            SoundService.Instance?.Play(UiSound.Move);
        }
        return true;
    }

    // ------------------------------------------------------------ pular direto para um artista ou álbum

    /// <summary>Pede para abrir um artista (ou um álbum dele). Aplica quando a tela abrir e a biblioteca estiver carregada.</summary>
    public void RequestJump(string artist, string? album, bool backOut = false)
    {
        pendingJump = (artist, album);
        pendingBackOut = backOut;
    }

    // opened from elsewhere (the home screen's albums): Back on that page leaves the library, and the library is left as it was
    private bool pendingBackOut;
    private (ViewState View, List<(ViewState State, int Cursor)> Trail, int Tab, int Cursor, int Depth)? beforeJump;

    public override void OnHide()
    {
        base.OnHide();
        beforeJump = null;   // left some other way (playing it, the menu): the album stays, and Back goes up as usual
    }

    private void RestoreBeforeJump((ViewState View, List<(ViewState State, int Cursor)> Trail, int Tab, int Cursor, int Depth) before)
    {
        beforeJump = null;
        tab = before.Tab;
        view = before.View;
        trail.Clear();
        for (int i = before.Trail.Count - 1; i >= 0; i--) trail.Push(before.Trail[i]);
        memory.Clear();
        restoreCursor = before.Cursor;
    }

    private int restoreCursor = -1;

    private static ArtistEntry? FindArtist(LibraryService library, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        ArtistEntry? exact = library.Artists.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        // O artista da faixa pode ser diferente do "artista do álbum" (participações, coletâneas)
        return library.Artists.FirstOrDefault(a => a.Albums.Any(al => al.Tracks.Any(t => t.Artist.Equals(name, StringComparison.OrdinalIgnoreCase))));
    }

    private bool TryApplyJump()
    {
        if (pendingJump == null || !Host.Library.Loaded) return false;

        (string artistName, string? albumTitle) = pendingJump.Value;
        pendingJump = null;
        bool backOut = pendingBackOut;
        pendingBackOut = false;
        beforeJump = null;
        var saved = (view, trail.ToList(), tab, grid.CursorIndex, 0);
        if (Searching) { query = ""; queryTokens = Array.Empty<string>(); RecountQuery(); }   // a busca não pode esconder o artista procurado

        ArtistEntry? artist = FindArtist(Host.Library, artistName);
        if (artist == null)
        {
            Host.ShowToast(Host.Loc.Format("toast.not_in_library", artistName));
            return false;
        }

        tab = 0;
        trail.Clear();
        Host.Library.UseSources("main", "main");
        var sort = CurrentSort();
        IReadOnlyList<ArtistEntry> artists = Host.Library.GetArtists(sort.First, sort.FirstDesc, sort.Second, sort.SecondDesc);
        int artistIndex = 0;
        for (int i = 0; i < artists.Count; i++)
        {
            if (!ReferenceEquals(artists[i], artist)) continue;
            artistIndex = i;
            break;
        }

        // Voltar leva de volta ao artista (e, no caso do álbum, à lista de álbuns dele)
        trail.Push((new ViewState(Kind.Artists), artistIndex));
        if (albumTitle == null)
        {
            view = new ViewState(Kind.ArtistAlbums, artist);
            ShowView(0);
            return true;
        }

        int albumIndex = artist.Albums.FindIndex(a => a.Title.Equals(albumTitle, StringComparison.OrdinalIgnoreCase));
        if (albumIndex < 0)
        {
            // O álbum não está na biblioteca com esse nome: abre o artista
            view = new ViewState(Kind.ArtistAlbums, artist);
            ShowView(0);
            return true;
        }

        trail.Push((new ViewState(Kind.ArtistAlbums, artist), albumIndex));
        view = new ViewState(Kind.AlbumTracks, artist, artist.Albums[albumIndex]);
        if (backOut) beforeJump = saved with { Item5 = trail.Count };
        ShowView(0);
        return true;
    }

    // ------------------------------------------------------------ navegação

    // ------------------------------------------------------------ busca

    private bool Searching => query.Length > 0;

    /// <summary>A romanização já conhecida de cada nome, em texto de busca (sem consultas online): digitar "wang fei" acha 王菲.</summary>
    private string RomanKey(params string[] names)
    {
        System.Text.StringBuilder sb = new();
        foreach (string name in names)
        {
            if (!Romanizer.NeedsRomanization(name)) continue;
            string? roman = Host.Romanizer.Peek(name);
            if (roman != null) sb.Append(' ').Append(SearchText.Normalize(roman));
        }
        return sb.ToString();
    }

    private bool Matches(string key, params string[] names) =>
        SearchText.Matches(key, queryTokens) || (Host.Config.RomanizeEnabled && SearchText.Matches(key + RomanKey(names), queryTokens));

    private IReadOnlyList<ArtistEntry> FilterArtists(IReadOnlyList<ArtistEntry> list)
    {
        if (Host.Library.Category == "classical" && Def.ArtistSource == "main" && Host.Config.ComposerPeriod is string period && period != "all")
            list = list.Where(a => a.Period == period).ToList();
        if (Host.Config.ArtistFilter == "favorites") list = list.Where(ArtistMarks.Current.IsFavorite).ToList();
        if (queryTokens.Length == 0) return list;
        if (LyricsOn) return list.Where(a => a.Albums.Any(al => al.Tracks.Any(LyricHit))).ToList();
        return list.Where(a => Matches(a.SearchKey, a.Name)).ToList();
    }

    /// <param name="marks">all | favorites | rated: filtro por favoritos e notas (vale também para os resultados da busca).</param>
    private IReadOnlyList<AlbumInfo> FilterAlbums(IReadOnlyList<AlbumInfo> list, string marks = "all")
    {
        AlbumMarks store = AlbumMarks.Current;
        if (marks == "favorites") list = list.Where(store.IsFavorite).ToList();
        else if (marks == "rated") list = list.Where(a => store.HalvesOf(a) > 0).ToList();
        else if (marks is "games" or "movies" or "shows" && Host.Library.Category == "soundtracks")
            list = list.Where(a => SoundtrackKind(a) == marks).ToList();
        if (queryTokens.Length == 0) return list;
        if (LyricsOn) return list.Where(a => a.Tracks.Any(LyricHit)).ToList();
        return list.Where(a => Matches(a.SearchKey, a.Title, a.Artist)).ToList();
    }

    /// <summary>What a soundtrack album is for: games, movies or shows (TV, anime), from its "soundtrack type" field.</summary>
    private static string SoundtrackKind(AlbumInfo album)
    {
        string type = album.Tracks.Select(t => t.SoundtrackType).FirstOrDefault(x => x.Length > 0)?.ToLowerInvariant() ?? "";
        if (type.Contains("game") || type.Contains("jogo") || type.Contains("juego")) return "games";
        if (type.Contains("movie") || type.Contains("film") || type.Contains("filme") || type.Contains("pel")) return "movies";
        if (type.Length > 0) return "shows";   // TV, anime, series, show...
        return "";
    }

    private IReadOnlyList<LibTrack> FilterTracks(IReadOnlyList<LibTrack> list) =>
        queryTokens.Length == 0 ? list
        : LyricsOn ? list.Where(LyricHit).ToList()
        : list.Where(t => Matches(t.SearchKey, t.DisplayTitle, t.Artist, t.Album, t.AlbumArtist)).ToList();

    // ---- Search lyrics: the songs whose own lyrics have the words (the engine reads them; Core/LyricSearch.cs)
    private bool LyricsOn => Host.Lyrics.On;
    private bool LyricHit(LibTrack t) => Host.Lyrics.Has(t.Url);

    /// <summary>The line under the search: still reading (how far), or the chosen song's line with the words.</summary>
    private string LyricsStatus()
    {
        if (!LyricsOn) return "";
        LyricSearch lyrics = Host.Lyrics;
        if (lyrics.Busy) return "  ·  " + (lyrics.Progress.Length > 0 ? Host.Loc.Format("search.lyrics_reading", lyrics.Progress) : L("search.lyrics_searching"));
        if (view.Kind == Kind.Tracks && grid.CursorIndex >= 0 && grid.CursorIndex < shownTracks.Count && lyrics.LineOf(shownTracks[grid.CursorIndex].Url) is { Length: > 0 } line)
            return "  ·  “" + (line.Length > 90 ? line[..90] + "…" : line) + "”";
        return "";
    }

    /// <summary>Search lyrics ↔ search music (the button's switch, RT or Tab in the search box).</summary>
    private void ToggleLyricsSearch()
    {
        if (!Host.Lyrics.Available) return;
        Host.Lyrics.Toggle();
        // Changed (below) asks the engine and shows the list again
    }

    private bool lyricsHooked;

    private void HookLyrics()
    {
        if (lyricsHooked) return;
        lyricsHooked = true;
        Host.Lyrics.Changed += () =>
        {
            if (!IsVisible) return;
            if (LyricsOn && Searching && Host.Lyrics.Query != query) Host.Lyrics.Ask(query);   // switched: the words again, in the lyrics
            RecountQuery();
            if (Host.Library.Loaded && Searching && trail.Count == 0) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
            else UpdateHeader();
        };
    }

    /// <summary>Pede o texto da busca. Com a busca ao vivo, a lista filtra a cada letra; cancelar volta ao que estava.</summary>
    public void OpenSearch()
    {
        Host.EnsureLibrary();
        HookLyrics();
        string before = query;
        Host.ShowTextEntry(L(LyricsOn ? "search.lyrics_title" : "search.title"), query, text => SetQuery(text),
            Host.Config.SearchLive ? text => SetQuery(text) : null,
            () => SetQuery(before));
        Host.SetEntrySuggestions((text, answer) => Host.Lyrics.SuggestFor(Host.Library, text, answer), (text, pick) => Host.Lyrics.ApplySuggestion(text, pick));
        if (Host.Lyrics.Available)
            Host.SetEntryToggle(() => L(LyricsOn ? "search.switch_music" : "search.switch_lyrics"), ToggleLyricsSearch,
                () => L(LyricsOn ? "search.lyrics_title" : "search.title"));
    }

    private void SetQuery(string text)
    {
        string trimmed = text.Trim();
        if (trimmed == query) return;
        query = trimmed;
        queryTokens = SearchText.Tokens(query);
        memory.Clear();   // as posições lembradas de cada aba não valem mais para a lista filtrada

        // A busca vale para as listas principais: sai das páginas de artista/álbum/playlist
        if (trail.Count > 0 || view.Kind is not (Kind.Artists or Kind.Albums or Kind.Tracks))
        {
            trail.Clear();
            if (Def.Kind is not (Kind.Artists or Kind.Albums or Kind.Tracks)) tab = Math.Max(0, Defs.FindIndex(d => d.Kind == Kind.Tracks));
            view = RootFor(tab);
        }

        if (LyricsOn) { HookLyrics(); Host.Lyrics.Ask(query); }
        RecountQuery();
        if (Host.Library.Loaded) ShowView(0, animate: false);
        else UpdateHeader();
    }

    /// <summary>Quantos resultados cada aba (artistas, álbuns, faixas) tem para o texto buscado.</summary>
    private readonly Dictionary<string, int> categoryCounts = new();

    private void RecountQuery()
    {
        Array.Clear(queryCounts);
        categoryCounts.Clear();
        LibraryService library = Host.Library;
        if (!Searching || !library.Loaded) return;
        foreach (LibTrack t in library.AllTracks)
            if (LyricsOn ? LyricHit(t) : Matches(t.SearchKey, t.DisplayTitle, t.Artist, t.Album, t.AlbumArtist))
                categoryCounts[t.Category] = categoryCounts.GetValueOrDefault(t.Category) + 1;

        AppConfig c = Host.Config;
        queryCounts[0] = FilterArtists(library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc)).Count;
        queryCounts[1] = FilterAlbums(library.GetAlbums(c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc), c.AlbumFilter).Count;
        queryCounts[2] = FilterTracks(library.GetTracks(c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc)).Count;
    }

    private ViewState RootFor(int tabIndex)
    {
        List<TabDef> defs = Defs;
        return new(tabIndex >= 0 && tabIndex < defs.Count ? defs[tabIndex].Kind : Kind.Artists);   // Favoritos: a lista de álbuns, filtrada
    }

    private void SwitchTab(int newTab)
    {
        int active = ActiveTabs;
        newTab = (newTab % active + active) % active;
        if (newTab == tab && trail.Count == 0) return;

        // Guarda onde o usuário estava nesta aba (artista/álbum aberto) para voltar a ela depois
        if (Host.Config.RememberTabSelection)
            memory[Host.Library.Category + "/" + Def.Key] = new TabMemory(view, trail.ToArray(), grid.CursorIndex);

        tab = newTab;
        trail.Clear();
        Host.Config.LastTabs[Host.Library.Category] = Def.Key;
        if (Def.Kind == Kind.Playlists) Host.Send(new { cmd = "get_playlists" });

        if (Host.Config.RememberTabSelection && memory.TryGetValue(Host.Library.Category + "/" + Def.Key, out TabMemory? saved) && (saved.Trail.Length > 0 ? saved.Trail[^1].State.Kind : saved.View.Kind) == Def.Kind)
        {
            view = saved.View;
            for (int i = saved.Trail.Length - 1; i >= 0; i--) trail.Push(saved.Trail[i]);   // a pilha é lida do topo para a base
            ShowView(saved.Cursor, center: true);
            return;
        }

        view = RootFor(tab);
        ShowView(0);
    }

    private void Push(ViewState next)
    {
        trail.Push((view, grid.CursorIndex));
        view = next;
        ShowView(0);
    }

    private void Activate(int index)
    {
        bool isPlaylistView = view.Kind is Kind.Playlists or Kind.PlaylistTracks;
        if ((!isPlaylistView && !Host.Library.Loaded) || grid.Count == 0) return;
        // a heading that folds: it folds its works away, or brings them back
        if (pageRows != null && index >= 0 && index < pageRows.Count && pageRows[index] is SectionHeader { Folded: not null } head)
        {
            if (!folded.Remove(head.Text)) folded.Add(head.Text);
            ShowView(index, animate: false);
            return;
        }

        switch (view.Kind)
        {
            case Kind.Artists when shelves != null && shelfPick < 0:
                // a franchise's shelf, its name chosen (← past the first album, or a click on it): the franchise's page
                shelfPick = 0;
                Push(new ViewState(Kind.ArtistAlbums, shownArtists[index]));
                break;
            case Kind.Artists when shelves != null:
                // a franchise's shelf: the album chosen in it (its page opens; Back returns to the shelves)
                if (AlbumAt(index) is not AlbumInfo shelfAlbum) return;
                recording = 0;
                Push(new ViewState(Kind.AlbumTracks, shownArtists[index], shelfAlbum));
                break;
            case Kind.Artists when Def.ArtistSource == "genre" && shownArtists[index].Kind == "genre" && Host.Library.HasSubgenres(shownArtists[index].Name):
                Push(new ViewState(Kind.Artists, shownArtists[index]));   // (its sub-genres, and "All of it")
                break;
            case Kind.Artists:
                shelfPick = 0;
                Push(new ViewState(Kind.ArtistAlbums, shownArtists[index]));
                break;
            case Kind.Albums when titles != null:
                if (index < titles.Count) Push(new ViewState(Kind.ArtistAlbums, TitleEntry(titles[index])));
                break;
            case Kind.Albums:
                if (AlbumAt(index) is not AlbumInfo picked) return;
                recording = 0;
                Push(new ViewState(Kind.AlbumTracks, null, picked));
                break;
            case Kind.ArtistAlbums:
                if (AlbumAt(index) is not AlbumInfo chosen) return;
                recording = 0;
                Push(new ViewState(Kind.AlbumTracks, view.Artist, chosen));
                break;
            case Kind.Tracks:
                PlayTrack(shownTracks, index);
                break;
            case Kind.Playlists:
                openPlaylist = playlists[index];
                waitingPlaylist = true;
                playlistTracks = new List<LibTrack>();
                Host.Send(new { cmd = "get_playlist_tracks", url = openPlaylist.Url, offset = 0, limit = 2000 });
                Push(new ViewState(Kind.PlaylistTracks));
                break;
            case Kind.PlaylistTracks:
                if (!waitingPlaylist) PlayTrack(playlistTracks, index);
                break;
            case Kind.AlbumTracks:
                {
                    if (index < albumItems.Count && albumItems[index] is Controls.Desktop.AlbumVideo video)
                    {
                        Host.PlayVideoFromMini(video.Item);   // the album's video: in the video player
                        break;
                    }
                    int trackIndex = itemTrackIndex[index];
                    if (trackIndex < 0)
                    {
                        // cabeçalho de disco: toca a partir da primeira faixa dele
                        while (index < itemTrackIndex.Count && itemTrackIndex[index] < 0) index++;
                        trackIndex = index < itemTrackIndex.Count ? itemTrackIndex[index] : 0;
                    }
                    PlayTrack(shownTracks, trackIndex);
                    break;
                }
        }
    }

    /// <summary>A numa faixa: toca dali em diante ou só ela, conforme a opção.</summary>
    private void PlayTrack(IReadOnlyList<LibTrack> list, int index)
    {
        if (Host.Config.TrackPlayMode == "only_track") Host.PlayTracks(new[] { list[index].Url }, 0);
        else PlayFrom(list, index);
    }

    /// <summary>
    /// Plays from the chosen track with the whole list in the queue, the tracks before it included (as if the album had been
    /// playing and got there). Long lists: up to 2000 tracks around the chosen one.
    /// </summary>
    private void PlayFrom(IReadOnlyList<LibTrack> list, int index)
    {
        int from = Math.Max(0, Math.Min(index - 999, list.Count - 2000));
        List<string> urls = list.Skip(from).Take(2000).Select(t => t.Url).ToList();
        Host.PlayTracks(urls, index - from);
    }

    /// <summary>A faixa selecionada, se a vista atual é uma lista de faixas.</summary>
    private LibTrack? SelectedTrack()
    {
        if (grid.Count == 0) return null;
        int i = grid.CursorIndex;
        return view.Kind switch
        {
            Kind.Tracks => i < shownTracks.Count ? shownTracks[i] : null,
            Kind.PlaylistTracks => i < playlistTracks.Count ? playlistTracks[i] : null,
            Kind.AlbumTracks => i < albumItems.Count ? albumItems[i] as LibTrack : null,
            _ => null,
        };
    }

    /// <summary>As músicas do item selecionado (artista = todas as dele, álbum = as do álbum, faixa = ela, disco = as dele).</summary>
    private List<string> SelectedUrls()
    {
        if (grid.Count == 0) return new List<string>();
        int i = grid.CursorIndex;

        IEnumerable<LibTrack> tracks;
        switch (view.Kind)
        {
            case Kind.Artists:
                tracks = shownArtists[i].Albums.SelectMany(a => a.Tracks);
                break;
            case Kind.Albums when titles != null:
                if (i >= titles.Count) return new List<string>();
                tracks = titles[i].Albums.SelectMany(a => a.Tracks);
                break;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                if (AlbumAt(i) is not AlbumInfo selected) return new List<string>();
                tracks = selected.Tracks;
                break;
            case Kind.AlbumTracks:
                if (albumItems[i] is DiscHeader header)
                    tracks = view.Album!.Tracks.Where(t => view.Album!.SectionOf(t) == header.Disc);
                else
                    tracks = new[] { (LibTrack)albumItems[i] };
                break;
            case Kind.Playlists:
                return new List<string>();
            default:
                if (SelectedTrack() is LibTrack t) tracks = new[] { t };
                else return new List<string>();
                break;
        }
        return tracks.Select(t => t.Url).ToList();
    }

    private void ToggleFavoriteSelected()
    {
        // fora de uma faixa: favorita o artista ou o álbum selecionado
        if (SelectedTrack() is not LibTrack track)
        {
            if (view.Kind == Kind.Artists && grid.CursorIndex < shownArtists.Count)
            {
                ArtistMarks.Current.Toggle(shownArtists[grid.CursorIndex].Name);
                Host.ShowToast(Named("toast.", ArtistNoun, "artist", ArtistMarks.Current.IsFavorite(shownArtists[grid.CursorIndex].Name) ? "_favorited" : "_unfavorited"));
            }
            else if (view.Kind is Kind.Albums or Kind.ArtistAlbums) ToggleFavoriteAlbumSelected();
            return;
        }
        track.Favorite = !track.Favorite;
        if (track.Favorite) track.Banned = false;
        Host.SetFavorite(track.Url, track.Favorite);
        grid.RefreshItem(grid.CursorIndex);
    }

    private void ToggleBanSelected()
    {
        if (SelectedTrack() is not LibTrack track) return;
        track.Banned = !track.Banned;
        if (track.Banned) track.Favorite = false;
        Host.SetBan(track.Url, track.Banned);
        grid.RefreshItem(grid.CursorIndex);
    }

    /// <summary>Os nomes (título, artista, álbum) do item selecionado, para editar a romanização.</summary>
    private List<string> SelectedNames()
    {
        List<string> names = new();
        if (SelectedTrack() is LibTrack track)
        {
            names.Add(track.DisplayTitle);
            names.Add(track.Artist);
            names.Add(track.Album);
        }
        else if (view.Kind == Kind.Artists && grid.CursorIndex < shownArtists.Count)
        {
            names.Add(shownArtists[grid.CursorIndex].Name);
        }
        else if (view.Kind is Kind.Albums or Kind.ArtistAlbums && AlbumAt(grid.CursorIndex) is not null)
        {
            AlbumInfo album = AlbumAt(grid.CursorIndex)!;
            names.Add(album.Title);
            names.Add(album.Artist);
        }
        return names;
    }

    // ---- the "Videos" button on an artist's page, for the controller: ↑ from the albums' top row; A opens; ↓ or B goes back
    private bool videosFocused;

    /// <summary>The artist whose page is open (null: not on an artist's page).</summary>
    public string? ArtistOnPage => view.Kind == Kind.ArtistAlbums ? view.Artist?.Name : null;

    private void SetVideosFocus(bool on)
    {
        videosFocused = on;
        ScreenTheme style = Host.Style;
        videosButton.BorderThickness = new Thickness(2);
        videosButton.BorderBrush = on ? style.FrameBrush : Brushes.Transparent;
        videosButton.Background = new SolidColorBrush(Color.FromArgb(on ? (byte)0x33 : (byte)0x1A, 255, 255, 255));
        grid.Opacity = on ? 0.7 : 1;   // the albums step back while the button is chosen
    }

    public override bool HandleAction(InputAction action)
    {
        if (videosFocused)
        {
            if (view.Kind != Kind.ArtistAlbums || videosButton.Visibility != Visibility.Visible) SetVideosFocus(false);
            else switch (action)
            {
                case InputAction.Accept:
                    SetVideosFocus(false);
                    if (view.Artist is ArtistEntry a) Host.OpenArtistVideos(a.Name);
                    return true;
                case InputAction.Right:
                case InputAction.Back:
                    SetVideosFocus(false);
                    return true;
                case InputAction.Up:
                case InputAction.Down:
                case InputAction.Left:
                    return true;
                default:
                    SetVideosFocus(false);
                    break;
            }
        }
        if (headerZone != HeaderZone.None && HandleHeader(action)) return true;
        bool otherRecordings = WorkPage && recordingSections.Count > 1;
        switch (action)
        {
            case InputAction.PrevTrack when VersionPage: ChooseVersion(VersionIndex() - 1); return true;
            case InputAction.NextTrack when VersionPage: ChooseVersion(VersionIndex() + 1); return true;
            case InputAction.Up: MoveVertical(-1); return true;
            case InputAction.Down: MoveVertical(1); return true;
            case InputAction.Left when otherRecordings:
                if (recording > 0) ChooseRecording(recording - 1);
                return true;
            case InputAction.Right when otherRecordings:
                if (recording < recordingSections.Count - 1) ChooseRecording(recording + 1);
                return true;
            case InputAction.Left when shelves != null: return MoveShelf(-1);
            case InputAction.Right when shelves != null: return MoveShelf(1);
            case InputAction.PrevTrack when otherRecordings: ChooseRecording((recording - 1 + recordingSections.Count) % recordingSections.Count); return true;
            case InputAction.NextTrack when otherRecordings: ChooseRecording((recording + 1) % recordingSections.Count); return true;
            case InputAction.Left:
                // the artist's page: ← with nothing more to the left reaches the button to the artist's videos (beside the albums)
                if (!grid.Move(-1, 0) && view.Kind == Kind.ArtistAlbums && videosButton.Visibility == Visibility.Visible) SetVideosFocus(true);
                return true;
            case InputAction.Right: grid.Move(1, 0); return true;
            case InputAction.LyricsScrollUp:
                if (view.Kind == Kind.ArtistAlbums) SmoothScroll.By(detailBioScroll, -70);   // o direcional direito rola a biografia
                else grid.PageBy(-3);
                return true;
            case InputAction.LyricsScrollDown:
                if (view.Kind == Kind.ArtistAlbums) SmoothScroll.By(detailBioScroll, 70);
                else grid.PageBy(3);
                return true;
            case InputAction.PrevTrack: SwitchTab(tab - 1); return true;
            case InputAction.NextTrack: SwitchTab(tab + 1); return true;
            case InputAction.Accept: Activate(grid.CursorIndex); return true;
            case InputAction.TrackOptions: OpenTrackOptions(); return true;
            case InputAction.Search: OpenSearch(); return true;
            case InputAction.SeekBack:
                if (CategoriesShown && Host.Config.LibraryTriggers != "letters") SwitchCategory(-1);
                else JumpLetter(-1);
                return true;
            case InputAction.SeekForward:
                if (AlbumPageBooklet) { Host.OpenBooklet(view.Album!); return true; }   // the album's page: its booklet
                // an artist's page: their pictures (the gallery), right from here
                if (view.Kind == Kind.ArtistAlbums && view.Artist is { Kind: not ("genre" or "genre_all" or "franchise") } who)
                {
                    Host.ChooseArtistPicture(who.Name);
                    return true;
                }
                if (CategoriesShown && Host.Config.LibraryTriggers != "letters") SwitchCategory(1);
                else JumpLetter(1);
                return true;
            case InputAction.ToggleFavorite: ToggleFavoriteSelected(); return true;
            case InputAction.ToggleFavoriteAlbum: ToggleFavoriteAlbumSelected(); return true;
            case InputAction.ToggleBan: ToggleBanSelected(); return true;
            case InputAction.QueueAdd:
                {
                    List<string> urls = SelectedUrls();
                    if (urls.Count > 0) Host.AddToQueue(urls);
                    return true;
                }
            case InputAction.PlayNext:
                {
                    List<string> urls = SelectedUrls();
                    if (urls.Count > 0) Host.QueueWith(QueueMode.Next, urls);
                    return true;
                }
            case InputAction.Options:
                OpenOptions();
                return true;
            case InputAction.ToggleLyrics:    // triângulo / Y: atalho para o "Tocando agora"
            case InputAction.RemoveItem:
                Host.Navigate(ScreenId.NowPlaying);
                return true;
            case InputAction.Back:
                // the album opened from the home screen: Back goes back there (and the library is as it was)
                if (beforeJump is { } before && trail.Count == before.Depth && view.Kind == Kind.AlbumTracks)
                {
                    RestoreBeforeJump(before);
                    return false;
                }
                if (trail.Count > 0)
                {
                    (ViewState state, int cursor) = trail.Pop();
                    view = state;
                    ShowView(cursor, center: true);
                    return true;
                }
                if (Searching)
                {
                    SetQuery("");   // o primeiro voltar limpa a busca; o segundo sai da tela
                    return true;
                }
                return false;
        }
        return false;
    }

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            bool tracks = view.Kind is Kind.Tracks or Kind.AlbumTracks or Kind.PlaylistTracks;
            List<(InputAction, string)> hints = new()
            {
                (InputAction.Accept, tracks ? "hint.play" : "hint.open"),
            };
            if (view.Kind == Kind.Playlists) hints.Add((InputAction.TrackOptions, "hint.playlist_options"));
            else
            {
                string noun = view.Kind switch
                {
                    Kind.Artists => ArtistNoun,
                    Kind.Albums or Kind.ArtistAlbums => CursorAlbumNoun,
                    _ => TrackNoun,
                };
                string fallback = view.Kind switch { Kind.Artists => "artist", Kind.Albums or Kind.ArtistAlbums => "album", _ => "track" };
                hints.Add((InputAction.TrackOptions, Host.Loc.Has("hint." + noun + "_options") ? "hint." + noun + "_options" : "hint." + fallback + "_options"));
                hints.Add((InputAction.Options, "hint.view_options"));
                if (trail.Count == 0) hints.Add((InputAction.Search, "hint.search"));
            }
            if (headerZone != HeaderZone.None) hints[0] = (InputAction.Accept, headerZone == HeaderZone.Recordings ? "hint.choose_recording" : "hint.choose");
            if (VersionPage) hints.Add((InputAction.NextTrack, "hint.other_version"));
            else if (WorkPage && recordingSections.Count > 1) hints.Add((InputAction.NextTrack, "hint.other_recording"));
            else if (trail.Count == 0)
            {
                hints.Add((InputAction.PrevTrack, "hint.prev_tab"));
                hints.Add((InputAction.NextTrack, "hint.next_tab"));
            }
            if (AlbumPageBooklet) hints.Add((InputAction.SeekForward, "booklet.open"));
            else if (view.Kind == Kind.ArtistAlbums && view.Artist is { Kind: not ("genre" or "genre_all" or "franchise") })
                hints.Add((InputAction.SeekForward, "library.choose_picture_artist"));
            else if (CategoriesShown && Host.Config.LibraryTriggers != "letters") hints.Add((InputAction.SeekForward, "hint.category"));
            else if (KeyAt(grid.CursorIndex) != null) hints.Add((InputAction.SeekForward, "hint.letter_jump"));
            hints.Add((InputAction.ToggleLyrics, "hint.now_playing"));
            hints.Add((InputAction.Back, "hint.back"));
            return hints;
        }
    }
}
