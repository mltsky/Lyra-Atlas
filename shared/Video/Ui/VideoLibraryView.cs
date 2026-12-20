using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HtpcVideo.Ui;

/// <summary>
/// The video library: tabs (Continue watching, Movies, TV shows, Discs, Collections, Categories, Other), a poster grid, and the
/// details of the selected entry with its backdrop behind. A plays (or asks: resume / start over / which part);
/// the options button has everything else (choose a part or DVD title, the disc's own menu, fix the match, categories...);
/// the info button has the library's own menu (folders, rescan, sort, settings, open a file or disc).
/// </summary>
public sealed class VideoLibraryView : Grid
{
    private enum Tab { Continue, Movies, Shows, Anime, Discs, Collections, Tags, Other, MusicVideos, Live, MusicDvds, Artists, Favorites }

    private sealed class Level
    {
        public Tab Tab;
        public TileKind? Kind;     // inside a show / collection / tag
        public string? Key;
        public int Season;          // inside a season: its number (Key is the show)
        public string Title = "";
        public int Cursor;
    }

    private readonly IVideoUiHost host;
    private readonly Image backdrop = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly Border backdropShade = new();
    private readonly TextBlock heading = new() { FontSize = 40 };
    private readonly TextBlock status = new() { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel tabsPanel = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 18) };
    private readonly PosterGrid grid = new();
    private readonly TextBlock emptyText = new() { FontSize = 20, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, MaxWidth = 700 };

    // details of the selected entry
    // (a fixed height: a longer story or a second line never moves the posters above it; the full text is one button away)
    private readonly StackPanel details = new() { Margin = new Thickness(0, 14, 0, 0), Height = 132, ClipToBounds = true };
    private readonly TextBlock detailTitle = new() { FontSize = 26, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock detailMeta = new() { FontSize = 15, Margin = new Thickness(0, 4, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock detailPlot = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 60, LineHeight = 20 };

    // the full information (Y / triangle): over the library, the whole story, cast, director...
    private readonly Border infoLayer = new() { Visibility = Visibility.Collapsed };
    private readonly ScrollViewer infoScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel infoBody = new() { MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };

    private readonly List<Level> levels = new();
    private readonly Dictionary<Tab, int> tabCursor = new();
    private readonly DispatcherTimer backdropTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly DispatcherTimer driveTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private List<Tile> tiles = new();
    private Tab tab = Tab.Movies;
    private string? backdropPath;
    private bool hideWatched;
    private bool onlyFavorites;
    private readonly HashSet<string> picked = new(StringComparer.Ordinal);
    private bool selecting;
    private string query = "";

    /// <summary>"Select several" is on: A picks videos, the options button edits all the picked ones.</summary>
    public bool Selecting => selecting;
    public int PickedCount => picked.Count;
    public bool Searching => query.Length > 0;
    public bool AtTop => Inside == null;
    public bool CurrentIsVideo => grid.Current?.Item != null;
    public bool HasCurrent => grid.Current is { Kind: not TileKind.AddFolder };
    private bool shown;

    private static readonly Tab[] MovieTabOrder = { Tab.Continue, Tab.Favorites, Tab.Movies, Tab.Shows, Tab.Anime, Tab.Discs, Tab.Collections, Tab.Tags, Tab.Other };

    /// <summary>The tabs in use: Media Center leaves out the ones turned off in the settings (never all of them).</summary>
    private Tab[] TabOrder
    {
        get
        {
            if (Lib.Mode == LibraryMode.Music) return new[] { Tab.MusicVideos, Tab.Live, Tab.MusicDvds };
            // a tab turned off here but opened from the home screen stays in the row while it is open
            Tab[] on = MovieTabOrder.Where(t => !S.HiddenTabs.Contains(TabId(t)) || t == openedHidden).ToArray();
            return on.Length > 0 ? on : MovieTabOrder;
        }
    }

    private Tab? openedHidden;

    private static string TabId(Tab t) => t == Tab.Tags ? "tags" : t.ToString().ToLowerInvariant();

    /// <summary>Media Center' library tabs, as (id, name): the ids are the ones <see cref="OpenTab"/> takes.</summary>
    public static IReadOnlyList<(string Id, string Name)> MovieTabs() => MovieTabOrder.Select(t => (TabId(t), TabName(t))).ToList();

    /// <summary>A tab turned off in the settings: the library moves to the first one still on.</summary>
    private void KeepTabValid()
    {
        Tab[] order = TabOrder;
        if (Array.IndexOf(order, tab) < 0) tab = order[0];
    }

    private bool Music => Lib.Mode == LibraryMode.Music;

    /// <summary>The title as the settings ask (translated, or in its own language: 日本語, 한국어...).</summary>
    private string TitleOf(VideoItem i) => i.TitleFor(S.Titles);

    private VideoLibrary Lib => host.Library;
    private VideoSettings S => host.Library.Settings;

    public VideoLibraryView(IVideoUiHost host)
    {
        IsVisibleChanged += OnVisibleChanged;
        this.host = host;
        grid.PosterRatio = Music ? 1.0 : 1.5;   // album and DVD covers are square-ish: shown whole
        Children.Add(backdrop);
        Children.Add(backdropShade);

        Grid content = new();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid head = new();
        head.Children.Add(heading);
        head.Children.Add(status);
        content.Children.Add(head);
        Grid.SetRow(tabsPanel, 1);
        content.Children.Add(tabsPanel);
        Grid.SetRow(grid, 2);
        content.Children.Add(grid);
        Grid.SetRow(emptyText, 2);
        content.Children.Add(emptyText);
        details.Children.Add(detailTitle);
        details.Children.Add(detailMeta);
        details.Children.Add(detailPlot);
        Grid.SetRow(details, 3);
        content.Children.Add(details);
        Children.Add(content);
        Content = content;
        infoScroll.Content = infoBody;
        infoLayer.Child = infoScroll;
        infoLayer.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseFullInfo(); };
        Children.Add(infoLayer);

        grid.Activated += _ => Accept();
        grid.ContextRequested += _ => ItemOptions();
        grid.CursorChanged += _ => ShowDetails();
        backdropTimer.Tick += (_, _) =>
        {
            backdropTimer.Stop();
            LoadBackdrop();
        };
        driveTimer.Tick += (_, _) => Task.Run(() => Lib.RefreshDrives());
        Lib.Changed += () => { if (shown) Refresh(); };
        Lib.Progress += text => status.Text = text;
        tab = Lib.Mode == LibraryMode.Music ? Tab.MusicVideos : Lib.Items.Any(i => i.InProgress) ? Tab.Continue : Tab.Movies;
    }

    /// <summary>The part that holds the header, tabs, grid and details (the app sets its margin).</summary>
    public Grid Content { get; }

    public void SetStyle(VideoStyle s)
    {
        heading.FontFamily = s.TitleFont;
        heading.FontSize = s.TitleSize;
        heading.Foreground = s.Text;
        status.Foreground = s.Dim;
        status.FontFamily = s.Font;
        emptyText.Foreground = s.Secondary;
        emptyText.FontFamily = s.Font;
        detailTitle.Foreground = s.Text;
        detailTitle.FontFamily = s.TitleFont;
        detailMeta.Foreground = s.Secondary;
        detailPlot.Foreground = s.Secondary;
        TextElement.SetFontFamily(details, s.Font);
        backdropShade.Background = new LinearGradientBrush(
            new GradientStopCollection { new(Color.FromArgb(0xD8, 0, 0, 0), 0), new(Color.FromArgb(0xA0, 0, 0, 0), 0.5), new(Color.FromArgb(0xE8, 0, 0, 0), 1) },
            new Point(0, 0), new Point(0, 1));
        grid.SetStyle(s);
        if (shown) Refresh();
    }

    public void OnShow()
    {
        shown = true;
        driveTimer.Start();
        Task.Run(() => Lib.RefreshDrives());
        Refresh();
        if (Lib.Settings.Folders.Count > 0 && Lib.Items.Count == 0 && !Lib.IsScanning) _ = Lib.ScanAsync();
    }

    public void OnHide()
    {
        shown = false;
        driveTimer.Stop();
    }

    // ================================================================ building the tiles

    private Level? Inside => levels.Count > 0 ? levels[^1] : null;

    /// <summary>The order chosen by hand (Change the order), when there is one; the rest keep their usual order, after.</summary>
    private static IEnumerable<VideoItem> ByHand(IEnumerable<VideoItem> items, Func<VideoItem, int?> place)
    {
        List<VideoItem> list = items.ToList();
        return list.Any(i => place(i) != null) ? list.OrderBy(i => place(i) ?? int.MaxValue) : list;   // OrderBy is stable
    }

    // ================================================================ the order inside a collection or a set, by hand

    private bool reordering;
    private string? reorderTitle;

    /// <summary>"Change the order" is on: the arrows move the chosen video; A or Back puts it down.</summary>
    public bool Reordering => reordering;

    private bool CanReorder => !outsideMenu && Inside is { Kind: TileKind.Collection or TileKind.Set } && !selecting && query.Length == 0;
    private bool outsideMenu;   // the options were opened from outside the library (the home screen): no "change the order" there

    private void StartReorder()
    {
        if (!CanReorder || tiles.Count < 2)
        {
            host.Toast(VideoText.T("vid.reorder_cant", "The order can be changed inside a collection or a set with two or more videos"));
            return;
        }
        reordering = true;
        reorderTitle = grid.Current?.Title;
        status.Text = VideoText.F("vid.reordering", "Moving: {0}", reorderTitle ?? "");
        host.Toast(VideoText.T("vid.reorder_help", "The arrows move it · A or Back puts it there"));
    }

    private void MoveInOrder(int delta)
    {
        int from = grid.CursorIndex;
        int to = Math.Clamp(from + delta, 0, tiles.Count - 1);
        if (from == to || from >= tiles.Count) return;
        Tile moved = tiles[from];
        tiles.RemoveAt(from);
        tiles.Insert(to, moved);
        grid.SetTiles(tiles, to, grid.ListMode);
    }

    /// <summary>Saves the new order: each video's place in the collection (or set), the hidden ones (filters) after them.</summary>
    private void FinishReorder()
    {
        reordering = false;
        status.Text = "";
        Level? inside = Inside;
        if (inside?.Key == null) { Refresh(); return; }
        bool set = inside.Kind == TileKind.Set;
        HashSet<VideoItem> placed = new();
        int index = 0;
        foreach (Tile t in tiles)
        {
            foreach (VideoItem v in VideosOf(t))
            {
                if (!placed.Add(v)) continue;
                if (set) v.SetOrder = index; else v.CollectionOrder = index;
            }
            index++;
        }
        IEnumerable<VideoItem> members = set
            ? Lib.SetMembers(inside.Key)
            : Lib.Items.Where(i => string.Equals(i.Collection, inside.Key, StringComparison.OrdinalIgnoreCase));
        foreach (VideoItem v in members)
        {
            if (!placed.Add(v)) continue;
            if (set) v.SetOrder = index++; else v.CollectionOrder = index++;
        }
        Lib.Save();
        Refresh();
        host.Toast(VideoText.T("vid.reorder_saved", "Order saved"));
    }

    /// <summary>Back to the usual order (by year) for this collection or set.</summary>
    private void ResetOrder()
    {
        Level? inside = Inside;
        if (inside?.Key == null) return;
        bool set = inside.Kind == TileKind.Set;
        IEnumerable<VideoItem> members = set
            ? Lib.SetMembers(inside.Key)
            : Lib.Items.Where(i => string.Equals(i.Collection, inside.Key, StringComparison.OrdinalIgnoreCase));
        foreach (VideoItem v in members)
        {
            if (set) v.SetOrder = null; else v.CollectionOrder = null;
        }
        Lib.Save();
        Refresh();
    }

    private bool HasHandOrder()
    {
        Level? inside = Inside;
        if (inside?.Key == null) return false;
        return inside.Kind == TileKind.Set
            ? Lib.SetMembers(inside.Key).Any(v => v.SetOrder != null)
            : Lib.Items.Any(i => string.Equals(i.Collection, inside.Key, StringComparison.OrdinalIgnoreCase) && i.CollectionOrder != null);
    }

    /// <summary>The order rows for the options menus (inside a collection or a set).</summary>
    private IEnumerable<MenuEntry> OrderEntries()
    {
        if (!CanReorder) yield break;
        yield return MenuEntry.Act(VideoText.T("vid.reorder", "Change the order…"), StartReorder, VideoText.T("vid.reorder_sub", "Move this one with the arrows"));
        if (HasHandOrder()) yield return MenuEntry.Act(VideoText.T("vid.reorder_reset", "Back to the usual order"), ResetOrder);
    }

    // ---- for the Media Center home screen

    /// <summary>Opens a tab (continue, movies, shows, anime, discs, collections, tags, other); "" keeps the one open.</summary>
    public void OpenTab(string name)
    {
        Tab? wanted = name switch
        {
            "continue" => Tab.Continue,
            "favorites" => Tab.Favorites,
            "movies" => Tab.Movies,
            "shows" => Tab.Shows,
            "anime" => Tab.Anime,
            "discs" => Tab.Discs,
            "collections" => Tab.Collections,
            "tags" => Tab.Tags,
            "other" => Tab.Other,
            _ => null,
        };
        if (wanted is not Tab t) return;
        openedHidden = Lib.Mode != LibraryMode.Music && S.HiddenTabs.Contains(TabId(t)) ? t : null;
        bool wasInside = Inside != null;
        levels.Clear();
        if (t != tab) SwitchTab(t);
        else if (wasInside)
        {
            tiles = new List<Tile>();
            grid.SetTiles(tiles, 0, false);
            Refresh();
        }
    }

    /// <summary>Plays (or asks: resume / start over / which part), as A on its poster.</summary>
    public void PlayItem(VideoItem item) => PlayOrAsk(item);

    /// <summary>The video's options, as the options button on its poster.</summary>
    public void ItemMenu(VideoItem item)
    {
        outsideMenu = true;
        VideoOptions(item);
    }

    public void Refresh()
    {
        if (reordering) return;   // the order being changed stays on screen until it is put down
        IReadOnlyList<VideoItem> all = Lib.Items;
        romanize = null;
        IEnumerable<VideoItem> visible = all.Where(i => !(i.Missing && i.Parts.Any(p => p.Source == SourceKind.Drive)));
        if (hideWatched) visible = visible.Where(i => !i.Watched);
        if (onlyFavorites) visible = visible.Where(i => i.Favorite);
        if (query.Length > 0)
        {
            string[] words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            visible = visible.Where(i =>
            {
                string text = string.Join(" ", i.Title, i.Artist, i.Artist != null ? Roman(i.Artist) : null, i.Show, i.OriginalTitle, i.EpisodeTitle, i.SetName, Path.GetFileName(i.Parts[0].Path)).ToLowerInvariant();
                return words.All(text.Contains);
            });
        }
        List<VideoItem> list = visible.ToList();

        Level? inside = Inside;
        List<Tile> next;
        bool listMode = false;
        if (inside == null) KeepTabValid();
        // a show's extras (OVAs, openings, trailers...) are listed inside the show, not with the films
        if (inside == null && query.Length == 0) list = list.Where(i => i.Extra == null).ToList();
        if (inside != null)
        {
            IEnumerable<VideoItem> members = inside.Kind switch
            {
                TileKind.Show => list.Where(i => i.IsSeries && string.Equals(i.Show, inside.Key, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.Season ?? 0).ThenBy(i => i.Episode ?? 0),
                TileKind.Season => list.Where(i => i.IsSeries && string.Equals(i.Show, inside.Key, StringComparison.OrdinalIgnoreCase) && (i.Season ?? 0) == inside.Season).OrderBy(i => i.Episode ?? 0),
                TileKind.Collection => ByHand(Sorted(list.Where(i => string.Equals(i.Collection, inside.Key, StringComparison.OrdinalIgnoreCase))).OrderBy(i => i.Year ?? 9999), i => i.CollectionOrder),
                TileKind.Tag => Sorted(list.Where(i => i.Tags.Contains(inside.Key ?? "", StringComparer.OrdinalIgnoreCase))),
                TileKind.Artist => Sorted(MusicTabItems(inside.Tab, list).Where(i => string.Equals(ArtistOf(i), inside.Key, StringComparison.OrdinalIgnoreCase))),
                TileKind.Set => ByHand(list.Where(i => string.Equals(i.SetName, inside.Key, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.Year ?? 0).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase), i => i.SetOrder),
                TileKind.Extras => ExtrasOf(list, inside.Key, inside.Season),
                _ => list,
            };
            List<VideoItem> memberList = members.ToList();
            if (inside.Kind is TileKind.Show or TileKind.Season && !Music)
            {
                string showKey = inside.Key!;
                List<VideoItem> extras = list.Where(i => i.Extra != null && string.Equals(i.Show, showKey, StringComparison.OrdinalIgnoreCase)).ToList();
                bool ovas = extras.Any(i => i.Extra == "ova");
                if (inside.Kind == TileKind.Show && GroupsSeasons(memberList, extras))
                {
                    // the seasons (each with its own cover and its extras inside), then the OVAs and the extras of no season
                    List<int> seasons = memberList.Select(i => i.Season ?? 0)
                        .Concat(extras.Where(i => i.Extra != "ova" && i.Season != null).Select(i => i.Season!.Value)).Distinct()
                        .OrderBy(n => n == 0 ? int.MaxValue : n).ToList();
                    next = seasons.Select(n => SeasonTile(showKey, n, memberList.Where(i => (i.Season ?? 0) == n).ToList())).ToList();
                    if (ovas) next.Add(ExtrasTile(showKey, ExtrasOvas, extras));
                    if (extras.Any(i => i.Extra != "ova" && i.Season == null)) next.Add(ExtrasTile(showKey, ExtrasNoSeason, extras));
                    listMode = false;
                }
                else
                {
                    next = memberList.Select(ItemTile).ToList();
                    if (inside.Kind == TileKind.Season)
                    {
                        if (extras.Any(i => i.Extra != "ova" && i.Season == inside.Season)) next.Add(ExtrasTile(showKey, inside.Season, extras));
                    }
                    else
                    {
                        if (extras.Any(i => i.Extra != "ova")) next.Add(ExtrasTile(showKey, ExtrasAll, extras));
                        if (ovas) next.Add(ExtrasTile(showKey, ExtrasOvas, extras));
                    }
                    listMode = true;
                }
            }
            else
            {
                next = inside.Kind is TileKind.Show or TileKind.Season or TileKind.Set or TileKind.Extras ? memberList.Select(ItemTile).ToList() : Collapse(memberList);
                listMode = inside.Kind is TileKind.Show or TileKind.Season or TileKind.Extras;
            }
            // an artist's name in another script: its romanization after it, smaller and fainter (as the library does it)
            if (inside.Kind == TileKind.Artist && Roman(inside.Title) is string r && r.Length > 0)
            {
                heading.Inlines.Clear();
                heading.Inlines.Add(new System.Windows.Documents.Run(inside.Title));
                Color sc = host.Style.SecondaryColor;
                heading.Inlines.Add(new System.Windows.Documents.Run(host.Style.RomanParens ? " (" + r + ")" : "  ·  " + r)
                {
                    FontSize = Math.Max(11, heading.FontSize * 0.62),
                    FontWeight = FontWeights.Light,
                    Foreground = new SolidColorBrush(Color.FromArgb((byte)(sc.A * 0.6), sc.R, sc.G, sc.B)),
                });
            }
            else heading.Text = inside.Title;
        }
        else
        {
            heading.Text = query.Length > 0 ? VideoText.F("vid.search_heading", "Search: {0}", query)
                : Music ? VideoText.T("vid.title", "Videos") : VideoText.T("vid.title_movies", "Library");
            switch (tab)
            {
                case Tab.Continue:
                    next = list.Where(i => i.InProgress).OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue).Select(ItemTile).ToList();
                    next.AddRange(NextEpisodes(list).Select(ItemTile));
                    next.AddRange(list.Where(i => !i.InProgress && !i.Watched && i.EffectiveKind != VideoKind.Other && !i.IsSeries)
                        .OrderByDescending(i => i.Added).Take(24).Select(ItemTile));
                    next = next.GroupBy(t => t.Item!.Id).Select(g => g.First()).ToList();
                    break;
                case Tab.Movies:
                    next = Collapse(Sorted(list.Where(i => i.EffectiveKind is VideoKind.Movie or VideoKind.Disc || (i.EffectiveKind == VideoKind.Episode && !i.IsSeries))));
                    break;
                case Tab.Favorites:
                    // the favorite films (and other videos), then the shows with a favorite episode (one tile per show)
                    next = Collapse(Sorted(list.Where(i => i.Favorite && !i.IsSeries)));
                    next.AddRange(list.Where(i => i.Favorite && i.IsSeries)
                        .GroupBy(i => i.Show!, StringComparer.OrdinalIgnoreCase)
                        .Select(g => ShowTile(g.Key, list.Where(i => i.IsSeries && string.Equals(i.Show, g.Key, StringComparison.OrdinalIgnoreCase)).ToList()))
                        .OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase));
                    break;
                case Tab.Shows:
                    next = list.Where(i => i.EffectiveKind == VideoKind.Episode && i.IsSeries)
                        .GroupBy(i => i.Show!, StringComparer.OrdinalIgnoreCase)
                        .Select(g => ShowTile(g.Key, g.ToList()))
                        .OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                    break;
                case Tab.Anime:
                    // series (grouped by show) first, then anime movies
                    next = list.Where(i => i.EffectiveKind == VideoKind.Anime && i.IsSeries)
                        .GroupBy(i => i.Show!, StringComparer.OrdinalIgnoreCase)
                        .Select(g => ShowTile(g.Key, g.ToList()))
                        .OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                    next.AddRange(Collapse(Sorted(list.Where(i => i.EffectiveKind == VideoKind.Anime && !i.IsSeries))));
                    break;
                case Tab.Artists:
                    next = list.Where(i => i.IsMusic && ArtistOf(i).Length > 0)
                        .GroupBy(ArtistOf, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                        .Select(g => ArtistTile(g.Key, g.ToList())).ToList();
                    break;
                case Tab.MusicVideos:
                case Tab.Live:
                case Tab.MusicDvds:
                    next = S.GroupByArtist ? ArtistTiles(MusicTabItems(tab, list)) : Collapse(Sorted(MusicTabItems(tab, list)));
                    break;
                case Tab.Discs:
                    next = Collapse(Sorted(list.Where(i => i.HasDisc)));
                    break;
                case Tab.Collections:
                    next = list.Where(i => !string.IsNullOrWhiteSpace(i.Collection))
                        .GroupBy(i => i.Collection!, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                        .Select(g => GroupTile(TileKind.Collection, g.Key, g.ToList())).ToList();
                    break;
                case Tab.Tags:
                    next = Lib.AllTags().Select(t => GroupTile(TileKind.Tag, t, list.Where(i => i.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList()))
                        .Where(t => t.Count > 0).ToList();
                    break;
                default:
                    next = Collapse(Sorted(list.Where(i => i.EffectiveKind == VideoKind.Other)));
                    break;
            }
            if (S.Folders.Count == 0 && tab is Tab.Movies or Tab.Continue or Tab.MusicVideos)
                next.Insert(0, new Tile { Kind = TileKind.AddFolder, Title = VideoText.T("vid.add_folder", "Add a video folder"), Sub = VideoText.T("vid.add_folder_sub", "Where your movies, shows and DVDs are") });
            listMode = S.LibraryView == "list";
        }

        static string? TileId(Tile? t) => t == null ? null : t.Item?.Id ?? (t.Kind is TileKind.Season or TileKind.Extras ? t.Kind + t.Key + "\u0001" + t.Season : t.Key);
        string? keepId = TileId(grid.Current);
        tiles = next;
        int cursor = inside?.Cursor ?? (tabCursor.TryGetValue(tab, out int c) ? c : 0);
        if (keepId != null)
        {
            int at = tiles.FindIndex(t => TileId(t) == keepId);
            if (at >= 0) cursor = at;
        }
        grid.PosterWidth = S.PosterWidth;   // the size of the covers (View options)
        grid.SetTiles(tiles, cursor, listMode);
        emptyText.Visibility = tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        emptyText.Text = EmptyMessage();
        BuildTabs();
        ShowDetails();
        host.HintsChanged();
    }

    private string EmptyMessage()
    {
        if (Lib.IsScanning) return VideoText.T("vid.scanning", "Looking through your folders…");
        if (Inside != null) return VideoText.T("vid.empty", "Nothing here");
        return tab switch
        {
            Tab.Continue => VideoText.T("vid.empty_continue", "Nothing in progress. Videos you stop in the middle show up here."),
            Tab.Favorites => VideoText.T("vid.empty_favorites", "No favorites yet. Press the options button on a video and choose \"Add to favorites\"."),
            Tab.Artists => VideoText.T("vid.empty_artists", "No artists yet. Music videos, live performances and DVDs are grouped here by artist (from the file names or the linked songs)."),
            Tab.Anime => VideoText.T("vid.empty_anime", "No anime yet. Add a folder and choose \"Anime\" for it: names like \"[Group] Show - 05\" are understood."),
            Tab.MusicVideos => VideoText.T("vid.empty_musicvideos", "No music videos yet. Add a folder and choose \"Music videos\": names like \"Artist - Title\" are linked to your songs."),
            Tab.Live => VideoText.T("vid.empty_live", "No live performances yet. Add a folder and choose \"Live performances\", or change a video's category."),
            Tab.MusicDvds => VideoText.T("vid.empty_musicdvds", "No DVDs yet. Add a folder of concert DVDs (VIDEO_TS folders, .iso images) and choose \"DVDs\". Discs in the drive show up here too."),
            Tab.Shows => VideoText.T("vid.empty_shows", "No TV episodes found. Files named like \"Show S01E02\" show up here."),
            Tab.Discs => VideoText.T("vid.empty_discs", "No DVDs or Blu-rays found. DVD folders (VIDEO_TS), Blu-ray folders (BDMV), .iso images and discs in the drive show up here."),
            Tab.Collections => VideoText.T("vid.empty_collections", "No collections yet. They come from TMDB (with an API key) or from .nfo files."),
            Tab.Tags => VideoText.T("vid.empty_tags", "No groups yet. Use Options → Your groups on a video to put it in one (Kids, Favorites, Christmas...)."),
            _ => VideoText.T("vid.empty", "Nothing here"),
        };
    }

    private IEnumerable<VideoItem> NextEpisodes(List<VideoItem> list)
    {
        // the episode after the last one watched, for shows that were watched recently
        foreach (var g in list.Where(i => i.IsSeries).GroupBy(i => i.Show!, StringComparer.OrdinalIgnoreCase))
        {
            List<VideoItem> eps = g.OrderBy(i => i.Season ?? 0).ThenBy(i => i.Episode ?? 0).ToList();
            int last = eps.FindLastIndex(i => i.Watched);
            if (last < 0 || last + 1 >= eps.Count) continue;
            if (eps[last].LastPlayed is DateTime lastTime && lastTime > DateTime.Now.AddDays(-45) && !eps[last + 1].Watched) yield return eps[last + 1];
        }
    }

    private IEnumerable<VideoItem> Sorted(IEnumerable<VideoItem> items) => S.Sort switch
    {
        "artist" => items.OrderBy(i => SortTitle(ArtistOf(i)), StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Year ?? 0).ThenBy(i => SortTitle(i.Title), StringComparer.CurrentCultureIgnoreCase),
        "year" => items.OrderByDescending(i => i.Year ?? 0).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
        "added" => items.OrderByDescending(i => i.Added),
        "rating" => items.OrderByDescending(i => i.Rating ?? 0),
        "played" => items.OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue),
        _ => items.OrderBy(i => SortTitle(i.Title), StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Year ?? 0),
    };

    private static string SortTitle(string t)
    {
        foreach (string article in new[] { "The ", "A ", "An ", "O ", "Os ", "A ", "As ", "El ", "La ", "Los ", "Las " })
            if (t.StartsWith(article, StringComparison.OrdinalIgnoreCase) && t.Length > article.Length) return t[article.Length..];
        return t;
    }

    private Tile ItemTile(VideoItem i)
    {
        string? badge = i.Parts.Count > 1 ? VideoText.F("vid.parts_badge", "{0} parts", i.Parts.Count)
            : i.Parts[0].Source switch
            {
                SourceKind.DvdFolder => "DVD",
                SourceKind.BluRayFolder => "Blu-ray",
                SourceKind.Iso => "ISO",
                SourceKind.Drive => "💿 " + i.Parts[0].Label,
                _ => null,
            };
        VideoShow? show = i.IsSeries || i.Extra != null ? Lib.ShowOf(i) : null;
        bool episode = i.IsSeries;
        bool inShow = Inside?.Kind is TileKind.Show or TileKind.Season;
        string title = episode && inShow
            ? EpisodeText(i)
            : episode ? (ShowName(show, i.Show!) + "  " + (i.Season is int s2 && s2 > 0 ? $"S{s2:00}E{i.Episode:00}" : $"#{i.Episode}"))
            : TitleOf(i);
        string? sub = i.Extra != null ? ExtraName(i.Extra) + (i.Season is int xs && xs > 0 ? "  ·  " + VideoText.F("vid.season_n", "Season {0}", xs) : "")
            : episode && inShow ? Short(i.Plot, 140)
            : i.IsMusic ? i.Artist + (i.Year != null ? "  ·  " + i.Year : "") + (i.Songs.Count > 0 ? "  ♪" : "")
            : i.Year?.ToString() + (i.Rating != null ? "  ★ " + i.Rating.Value.ToString("0.0") : "");
        long length = i.RuntimeMin is int rt ? rt * 60_000L : 0;
        return new Tile
        {
            Kind = TileKind.Item,
            Item = i,
            Shape = Music ? ShapeRatio(S.VideoShape) : null,
            Title = title,
            TitleRoman = Roman(title),
            Sub = string.IsNullOrWhiteSpace(sub) ? null : sub,
            Poster = i.Poster ?? show?.Poster,
            Fanart = i.Fanart ?? show?.Fanart,
            Badge = badge,
            Watched = i.Watched && S.WatchedMarks,
            Favorite = i.Favorite,
            SubLead = i.IsMusic && !(episode && Inside?.Kind == TileKind.Show) ? i.Artist : null,
            SubLeadRoman = i.IsMusic && !string.IsNullOrWhiteSpace(i.Artist) ? Roman(i.Artist!) : null,
            Offline = i.Missing,
            Selected = picked.Contains(i.Id),
            Progress = i.InProgress && length > 0 && i.Parts.Count == 1 ? (double)i.ResumeMs / length : i.InProgress ? 0.05 : 0,
        };
    }

    /// <summary>An episode inside its show or season, numbered as the settings ask (1x01, Episode 1 - Title, E01, EP1, 1.).</summary>
    private string EpisodeText(VideoItem i)
    {
        string? name = i.EpisodeTitle != null ? VideoSettings.Combine(i.EpisodeTitle, i.OriginalTitle, S.Titles) : null;
        int ep = i.Episode ?? 0;
        string Named(string lead) => name != null ? lead + "  " + name : lead;
        return S.EpisodeLabel switch
        {
            "episode" => VideoText.F("vid.episode_n", "Episode {0}", ep) + (name != null ? " - " + name : ""),
            "e" => Named($"E{ep:00}"),
            "ep" => Named($"EP{ep}"),
            "dot" => Named($"{ep}."),
            _ => (i.Season is int sn && sn > 0 ? $"{sn}x{ep:00}" : $"#{ep}") + "  " + (name ?? VideoText.F("vid.episode_n", "Episode {0}", ep)),
        };
    }

    /// <summary>A season's name: its own (edited), or "Season 2" / "Specials".</summary>
    private string SeasonName(VideoShow? show, int season) =>
        show != null && show.SeasonNames.TryGetValue(season, out string? own) && !string.IsNullOrWhiteSpace(own) ? own
        : season == 0 ? VideoText.T("vid.specials", "Specials") : VideoText.F("vid.season_n", "Season {0}", season);

    // the "Extras" tiles of a show: a season's (its number), the ones of no season, the OVAs, or all but the OVAs
    private const int ExtrasNoSeason = -1, ExtrasOvas = -2, ExtrasAll = -3;

    /// <summary>Seasons first: always, never, or when the show has several (or extras to put in them).</summary>
    private bool GroupsSeasons(List<VideoItem> episodes, List<VideoItem> extras) => S.SeasonGroups switch
    {
        "always" => true,
        "off" => false,
        _ => episodes.Select(i => i.Season ?? 0).Distinct().Count() > 1
             || extras.Any(i => i.Extra != "ova" && i.Season != null && episodes.Any(e => (e.Season ?? 0) != i.Season)),
    };

    private static IEnumerable<VideoItem> ExtrasOf(List<VideoItem> list, string? showKey, int code) =>
        list.Where(i => i.Extra != null && string.Equals(i.Show, showKey, StringComparison.OrdinalIgnoreCase) && code switch
        {
            ExtrasOvas => i.Extra == "ova",
            ExtrasNoSeason => i.Extra != "ova" && i.Season == null,
            ExtrasAll => i.Extra != "ova",
            _ => i.Extra != "ova" && i.Season == code,
        })
        .OrderBy(i => i.Season ?? 0).ThenBy(i => ExtraOrder(i.Extra)).ThenBy(i => Path.GetFileName(i.Parts[0].Path), StringComparer.CurrentCultureIgnoreCase);

    private static int ExtraOrder(string? kind) => kind switch { "special" => 0, "ova" => 1, "op" => 2, "ed" => 3, "pv" => 4, _ => 5 };

    public static string ExtraName(string? kind) => kind switch
    {
        "ova" => VideoText.T("vid.extra_ova", "OVA"),
        "special" => VideoText.T("vid.extra_special", "Special"),
        "op" => VideoText.T("vid.extra_op", "Opening"),
        "ed" => VideoText.T("vid.extra_ed", "Ending"),
        "pv" => VideoText.T("vid.extra_pv", "Trailer / promo"),
        _ => VideoText.T("vid.extra_extra", "Extra"),
    };

    private Tile ExtrasTile(string showKey, int code, List<VideoItem> extras)
    {
        List<VideoItem> mine = ExtrasOf(extras, showKey, code).ToList();
        VideoShow? show = Lib.Shows.GetValueOrDefault(showKey);
        string? seasonPoster = code >= 0 && show != null && show.SeasonPosters.TryGetValue(code, out string? sp) ? sp : null;
        return new Tile
        {
            Kind = TileKind.Extras,
            Key = showKey,
            Season = code,
            Title = code == ExtrasOvas ? VideoText.T("vid.ovas", "OVAs") : VideoText.T("vid.extras", "Extras"),
            Sub = VideoText.F("vid.n_videos", "{0} videos", mine.Count) + "  ·  " + string.Join(", ", mine.Select(i => ExtraName(i.Extra)).Distinct().Take(3)),
            Poster = seasonPoster ?? show?.Poster ?? mine.Select(i => i.Poster).FirstOrDefault(x => x != null),
            Fanart = show?.Fanart,
            Count = mine.Count,
            Watched = mine.Count > 0 && mine.All(i => i.Watched) && S.WatchedMarks,
        };
    }

    private Tile SeasonTile(string showKey, int season, List<VideoItem> eps)
    {
        VideoShow? show = eps.Count > 0 ? Lib.ShowOf(eps[0]) : Lib.Shows.GetValueOrDefault(showKey);
        int unwatched = eps.Count(e => !e.Watched);
        string? own = show != null && show.SeasonPosters.TryGetValue(season, out string? p) && !string.IsNullOrEmpty(p) ? p : null;
        return new Tile
        {
            Kind = TileKind.Season,
            Key = showKey,
            Season = season,
            Title = SeasonName(show, season),
            Sub = eps.Count > 0 ? VideoText.F("vid.n_episodes", "{0} episodes", eps.Count) : VideoText.T("vid.extras", "Extras"),
            Poster = own ?? show?.Poster ?? eps.Select(e => e.Poster).FirstOrDefault(x => x != null),
            Fanart = show?.Fanart,
            Badge = unwatched > 0 ? unwatched.ToString() : null,
            Watched = eps.Count > 0 && unwatched == 0 && S.WatchedMarks,
            Favorite = eps.Any(e => e.Favorite),
            Count = eps.Count,
        };
    }

    private Tile ShowTile(string name, List<VideoItem> eps)
    {
        VideoShow? show = Lib.ShowOf(eps[0]);
        int unwatched = eps.Count(e => !e.Watched);
        int seasons = eps.Select(e => e.Season ?? 0).Distinct().Count();
        return new Tile
        {
            Kind = TileKind.Show,
            Key = name,
            Title = ShowName(show, name),
            TitleRoman = Roman(ShowName(show, name)),
            Sub = VideoText.F("vid.show_sub", "{0} seasons · {1} episodes", seasons, eps.Count),
            Poster = show?.Poster ?? eps.Select(e => e.Poster).FirstOrDefault(p => p != null),
            Fanart = show?.Fanart,
            Badge = unwatched > 0 ? unwatched.ToString() : null,
            Watched = unwatched == 0 && S.WatchedMarks,
            Favorite = eps.Any(e => e.Favorite),
            Count = eps.Count,
        };
    }

    /// <summary>Videos joined into a set show as one tile (where the first of them would be); the others are inside it.</summary>
    private List<Tile> Collapse(IEnumerable<VideoItem> items)
    {
        List<Tile> result = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<VideoItem> all = items.ToList();
        foreach (VideoItem i in all)
        {
            if (i.SetName == null)
            {
                result.Add(ItemTile(i));
                continue;
            }
            if (!seen.Add(i.SetName)) continue;
            List<VideoItem> members = Lib.SetMembers(i.SetName);
            result.Add(SetTile(i.SetName, members.Count > 0 ? members : new List<VideoItem> { i }));
        }
        return result;
    }

    private Tile SetTile(string name, List<VideoItem> members) => new()
    {
        Shape = Music ? ShapeRatio(S.VideoShape) : null,
        Selected = members.Count > 0 && members.All(m => picked.Contains(m.Id)),
        Kind = TileKind.Set,
        Key = name,
        Title = name,
        TitleRoman = Roman(name),
        Sub = VideoText.F("vid.n_videos", "{0} videos", members.Count),
        Poster = members.Select(m => m.Poster).FirstOrDefault(p => p != null),
        Fanart = members.Select(m => m.Fanart).FirstOrDefault(p => p != null),
        Badge = "▣ " + members.Count,
        Watched = members.All(m => m.Watched) && S.WatchedMarks,
        Favorite = members.Any(m => m.Favorite),
        Count = members.Count,
    };

    /// <summary>The videos of a music tab (music videos, live performances or DVDs).</summary>
    private static IEnumerable<VideoItem> MusicTabItems(Tab t, IEnumerable<VideoItem> list) => t switch
    {
        Tab.MusicVideos => list.Where(i => i.EffectiveKind == VideoKind.MusicVideo),
        Tab.Live => list.Where(i => i.EffectiveKind == VideoKind.Live),
        Tab.MusicDvds => list.Where(i => i.EffectiveKind == VideoKind.MusicDvd),
        _ => list.Where(i => i.IsMusic),
    };

    /// <summary>"Group by artist": one tile per artist (videos without an artist stay on their own, after the artists).</summary>
    private List<Tile> ArtistTiles(IEnumerable<VideoItem> items)
    {
        List<VideoItem> all = items.ToList();
        var groups = all.Where(i => ArtistOf(i).Length > 0).GroupBy(ArtistOf, StringComparer.OrdinalIgnoreCase);
        IEnumerable<IGrouping<string, VideoItem>> ordered = S.Sort switch
        {
            "added" => groups.OrderByDescending(g => g.Max(i => i.Added)),
            "played" => groups.OrderByDescending(g => g.Max(i => i.LastPlayed ?? DateTime.MinValue)),
            "year" => groups.OrderByDescending(g => g.Max(i => i.Year ?? 0)),
            _ => groups.OrderBy(g => SortTitle(g.Key), StringComparer.CurrentCultureIgnoreCase),
        };
        List<Tile> tiles = ordered.Select(g => ArtistTile(g.Key, g.ToList())).ToList();
        tiles.AddRange(Collapse(Sorted(all.Where(i => ArtistOf(i).Length == 0))));
        return tiles;
    }

    /// <summary>The artist a music video belongs to: its own, or the one of its first linked song.</summary>
    private static string ArtistOf(VideoItem i) => (i.Artist ?? i.Songs.FirstOrDefault()?.Artist ?? "").Trim();

    private Tile ArtistTile(string name, List<VideoItem> videos)
    {
        VideoArtist? info = Lib.ArtistInfo(name);
        // videos joined into a set (a DVD in several files, a concert in parts) count as one
        int Count(VideoKind k) => videos.Where(v => v.EffectiveKind == k).Select(v => v.SetName ?? v.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int videosCount = Count(VideoKind.MusicVideo);
        int live = Count(VideoKind.Live);
        int dvds = Count(VideoKind.MusicDvd);
        List<string> parts = new();
        if (videosCount > 0) parts.Add(VideoText.F("vid.n_musicvideos", "{0} music videos", videosCount));
        if (live > 0) parts.Add(VideoText.F("vid.n_live", "{0} live", live));
        if (dvds > 0) parts.Add(VideoText.F("vid.n_dvds", "{0} DVDs", dvds));
        return new Tile
        {
            Kind = TileKind.Artist,
            Key = name,
            Title = name,
            TitleRoman = Roman(name),
            Shape = ShapeRatio(S.ArtistShape),
            Favorite = videos.Any(v => v.Favorite),
            Sub = string.Join(" · ", parts),
            // its own picture, then the music library's photo of the artist (the same one the other modes show), then a cover
            Poster = info?.Thumb ?? host.ArtistPictureFile(name, false) ?? videos.Select(v => v.Poster).FirstOrDefault(p => p != null),
            Fanart = info?.Fanart ?? host.ArtistPictureFile(name, true) ?? videos.Select(v => v.Fanart).FirstOrDefault(p => p != null),
            Watched = videos.All(v => v.Watched) && S.WatchedMarks,
            Count = videos.Select(v => v.SetName ?? v.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            Selected = videos.Count > 0 && videos.All(v => picked.Contains(v.Id)),
        };
    }

    private Func<string, string?>? romanize;

    /// <summary>The frame of artists' pictures (height / width): square, 16:9, a DVD case; null: each picture's own shape.</summary>
    private static double? ShapeRatio(string shape) => shape switch
    {
        "square" => 1.0,
        "wide" => 9.0 / 16,
        "dvd" => 190.0 / 135,   // a DVD case: 135 × 190 mm
        _ => null,
    };

    private static readonly string[] ArtistShapes = { "auto", "square", "wide", "dvd" };

    private static string ArtistShapeName(string s) => s switch
    {
        "square" => VideoText.T("vid.shape_square", "Square"),
        "wide" => VideoText.T("vid.shape_wide", "16:9"),
        "dvd" => VideoText.T("vid.shape_dvd", "DVD case"),
        _ => VideoText.T("vid.shape_auto", "The picture's own shape"),
    };

    /// <summary>A name's romanization as the music library shows it (null: none, or the option is off).</summary>
    private string? Roman(string name)
    {
        try
        {
            romanize ??= host.Style.Romanize ?? (_ => null);   // (the style is made once per refresh, not per tile)
            return romanize(name);
        }
        catch { return null; }
    }

    /// <summary>A show's name: the one the sites use (English, or the original when the settings ask for it), else the folder's.</summary>
    private string ShowName(VideoShow? show, string name) =>
        VideoSettings.Combine(!string.IsNullOrWhiteSpace(show?.DisplayName) ? show!.DisplayName! : name, show?.OriginalName, S.Titles);

    private Tile GroupTile(TileKind kind, string key, List<VideoItem> members) => new()
    {
        Kind = kind,
        Key = key,
        Title = key,
        TitleRoman = Roman(key),
        Sub = VideoText.F("vid.n_videos", "{0} videos", members.Count),
        Poster = members.OrderBy(m => m.Year ?? 9999).Select(m => m.Poster).FirstOrDefault(p => p != null),
        Fanart = members.Select(m => m.Fanart).FirstOrDefault(p => p != null),
        Count = members.Count,
    };

    private static string? Short(string? text, int max) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length <= max ? text : text[..max].TrimEnd() + "…";

    private void BuildTabs()
    {
        tabsPanel.Children.Clear();
        if (Inside != null)
        {
            tabsPanel.Children.Add(new TextBlock { Text = "‹  " + TabName(Inside.Tab), FontSize = 17, Foreground = host.Style.Secondary, FontFamily = host.Style.Font });
            return;
        }
        foreach (Tab t in TabOrder)
        {
            bool on = t == tab;
            TextBlock label = new()
            {
                Text = TabName(t),
                FontSize = 19,
                FontFamily = host.Style.Font,
                Foreground = on ? host.Style.Text : host.Style.Dim,
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            // the width of the bold text is always kept, so the tabs do not shift when the current one changes
            TextBlock widthKeeper = new() { Text = TabName(t), FontSize = 19, FontFamily = host.Style.Font, FontWeight = FontWeights.SemiBold, Visibility = Visibility.Hidden };
            Grid labelBox = new();
            labelBox.Children.Add(widthKeeper);
            labelBox.Children.Add(label);
            Border underline = new() { Height = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 5, 0, 0), Background = on ? host.Style.AccentBrush : Brushes.Transparent };
            StackPanel stack = new() { Margin = new Thickness(0, 0, 30, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            stack.Children.Add(labelBox);
            stack.Children.Add(underline);
            Tab target = t;
            stack.MouseLeftButtonUp += (_, _) => SwitchTab(target);
            tabsPanel.Children.Add(stack);
        }
    }

    private static string TabName(Tab t) => t switch
    {
        Tab.Continue => VideoText.T("vid.tab_continue", "Continue"),
        Tab.Favorites => VideoText.T("vid.tab_favorites", "Favorites"),
        Tab.Movies => VideoText.T("vid.tab_movies", "Movies"),
        Tab.Shows => VideoText.T("vid.tab_shows", "TV shows"),
        Tab.Discs => VideoText.T("vid.tab_discs", "Discs"),
        Tab.Collections => VideoText.T("vid.tab_collections", "Collections"),
        Tab.Tags => VideoText.T("vid.tab_tags", "Groups"),
        Tab.Anime => VideoText.T("vid.tab_anime", "Anime"),
        Tab.MusicVideos => VideoText.T("vid.tab_musicvideos", "Music videos"),
        Tab.Artists => VideoText.T("vid.tab_artists", "Artists"),
        Tab.Live => VideoText.T("vid.tab_live", "Live"),
        Tab.MusicDvds => VideoText.T("vid.tab_dvds", "DVDs"),
        _ => VideoText.T("vid.tab_other", "Other videos"),
    };

    private void SwitchTab(Tab t)
    {
        returnFromArtist = null;   // moved on to the Videos page's own tabs
        if (Inside != null)
        {
            levels.Clear();   // LB/RB inside an artist or a set: out of it, onto the other tab
        }
        else
        {
            if (t == tab) return;
            tabCursor[tab] = grid.CursorIndex;
        }
        if (openedHidden != null && t != openedHidden) openedHidden = null;
        int tabIndexBefore = Array.IndexOf(TabOrder, tab);
        tab = t;
        tiles = new List<Tile>();
        grid.SetTiles(tiles, 0, false);
        Refresh();
        // the new tab's posters fade in (no flash of half-laid-out tiles)
        SlideGrid(Array.IndexOf(TabOrder, t) >= tabIndexBefore ? 1 : -1);
    }

    /// <summary>The posters sliding in: from the right (going in, the next tab), or the left (back, the previous tab).</summary>
    private void SlideGrid(int dir)
    {
        System.Windows.Media.TranslateTransform move = new(dir * 30, 0);
        grid.RenderTransform = move;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        grid.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)));
        move.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(dir * 30, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
    }

    private void StepTab(int d)
    {
        Tab[] order = TabOrder;
        int i = Array.IndexOf(order, tab);
        if (i < 0) { SwitchTab(order[0]); return; }
        SwitchTab(order[(i + d + order.Length) % order.Length]);
    }

    // ================================================================ details and backdrop

    private void ShowDetails()
    {
        Tile? t = grid.Current;
        if (t == null)
        {
            details.Visibility = Visibility.Hidden;
            SetBackdrop(null);
            return;
        }
        details.Visibility = Visibility.Visible;
        VideoItem? i = t.Item;
        if (i == null)
        {
            detailTitle.Text = t.Title;
            detailMeta.Text = t.Sub ?? "";
            VideoShow? named = !Music && t.Kind is TileKind.Show && t.Key != null ? Lib.Shows.GetValueOrDefault(t.Key) : null;
            if (named != null)
            {
                (string main, string? second) = VideoSettings.TitleParts(!string.IsNullOrWhiteSpace(named.DisplayName) ? named.DisplayName! : t.Key!, named.OriginalName, S.Titles);
                TitleRuns.Fill(detailTitle, main, second, S.ShowsInfo("year") ? named.Year : null, detailTitle.FontSize);
            }
            VideoShow? show = t.Kind is TileKind.Show or TileKind.Season ? Lib.Shows.GetValueOrDefault(t.Key ?? "") : null;
            detailPlot.Text = !S.ShowsInfo("plot") ? "" : show?.Plot
                ?? (t.Kind == TileKind.Artist ? Lib.ArtistInfo(t.Key ?? "")?.Bio : null)
                ?? (t.Kind == TileKind.Set ? string.Join("  ·  ", Lib.SetMembers(t.Key ?? "").Select(m => m.DisplayTitle)) : null)
                ?? "";
            if (show != null)
                detailMeta.Text = string.Join("   ·   ", new[]
                {
                    S.ShowsInfo("year") && named == null ? show.Year?.ToString() : null,
                    S.ShowsInfo("rating") && show.Rating != null ? "★ " + show.Rating.Value.ToString("0.0") : null,
                    S.ShowsInfo("genres") && show.Genres.Count > 0 ? string.Join(", ", show.Genres.Take(3)) : null,
                    S.ShowsInfo("episode") ? t.Sub : null,
                }.Where(x => !string.IsNullOrEmpty(x)));
            SetBackdrop(t.Fanart);
            return;
        }

        detailTitle.Text = i.IsSeries && i.Show != null
            ? ShowName(Lib.ShowOf(i), i.Show) + "  ·  " + (i.Season is int ds && ds > 0 ? $"S{ds:00}E{i.Episode:00}" : $"#{i.Episode}")
              + (i.EpisodeTitle != null ? "  " + VideoSettings.Combine(i.EpisodeTitle, i.OriginalTitle, S.Titles) : "")
            : i.IsMusic ? i.DisplayTitle : TitleOf(i) + (i.Year != null && S.ShowsInfo("year") ? $" ({i.Year})" : "");
        if (!i.IsSeries && !i.IsMusic)
        {
            // 幻の光 · Maborosi · 1995: the other name and the year smaller
            (string main, string? second) = VideoSettings.TitleParts(i.Title, i.OriginalTitle, S.Titles);
            TitleRuns.Fill(detailTitle, main, second, S.ShowsInfo("year") ? i.Year : null, detailTitle.FontSize);
        }
        List<string> meta = new();
        // the other name under the title (none when the title already shows both)
        string? otherTitle = S.Titles switch
        {
            "original" => i.OriginalTitle != null ? i.Title : null,
            "translated" => i.OriginalTitle,
            _ => null,
        };
        if (S.ShowsInfo("other_title") && !string.IsNullOrWhiteSpace(otherTitle) && otherTitle != detailTitle.Text && !i.IsSeries) meta.Add(otherTitle!);
        if (i.Songs.Count > 0) meta.Add("♪ " + string.Join(", ", i.Songs.Take(2).Select(x => x.Label)) + (i.Songs.Count > 2 ? "…" : ""));
        if (S.ShowsInfo("kind") && !Music && !i.IsSeries) meta.Add(KindName(i.EffectiveKind));
        if (S.ShowsInfo("runtime") && i.RuntimeMin != null) meta.Add(VideoText.F("vid.minutes", "{0} min", i.RuntimeMin));
        if (S.ShowsInfo("rating") && i.Rating != null) meta.Add("★ " + i.Rating.Value.ToString("0.0") + (i.RatingSource != null ? " " + i.RatingSource : ""));
        if (S.ShowsInfo("genres") && i.Genres.Count > 0) meta.Add(string.Join(", ", i.Genres.Take(3)));
        if (S.ShowsInfo("director") && i.Director != null) meta.Add(i.Director);
        if (S.ShowsInfo("file")) meta.Add(i.Parts.Count > 1 ? string.Join(" + ", i.Parts.Select(p => p.Label)) : i.Parts[0].Label);
        if (S.ShowsInfo("progress") && i.InProgress) meta.Add(VideoText.F("vid.stopped_at", "Stopped at {0}", VideoEngine.FormatTime(i.ResumeMs)) + (i.Parts.Count > 1 ? " (" + i.Parts[Math.Min(i.ResumePart, i.Parts.Count - 1)].Label + ")" : ""));
        if (S.ShowsInfo("watched") && i.Watched) meta.Add(VideoText.T("vid.watched", "Watched"));
        if (i.Missing) meta.Add(VideoText.T("vid.offline", "Not available now"));
        detailMeta.Text = string.Join("   ·   ", meta);
        detailPlot.Text = !S.ShowsInfo("plot") ? "" : i.Plot ?? i.Tagline ?? (i.Scraped ? "" : VideoText.T("vid.no_info_yet", "No information yet."));
        SetBackdrop(t.Fanart ?? t.Poster);
    }

    private void SetBackdrop(string? path)
    {
        if (path == backdropPath) return;
        backdropPath = path;
        backdropTimer.Stop();
        backdropTimer.Start();
    }

    private void LoadBackdrop()
    {
        string? path = backdropPath;
        if (path == null)
        {
            backdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
            return;
        }
        ImageLoader.LoadAsync(path, 1280, this, bmp =>
        {
            if (path != backdropPath) return;
            backdrop.Source = bmp;
            backdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(380)));
        });
    }

    // ================================================================ actions

    private void Accept()
    {
        Tile? t = grid.Current;
        if (t == null)
        {
            if (S.Folders.Count == 0) AddFolder();
            return;
        }
        switch (t.Kind)
        {
            case TileKind.AddFolder:
                AddFolder();
                return;
            case TileKind.Show:
            case TileKind.Season:
            case TileKind.Extras:
            case TileKind.Collection:
            case TileKind.Tag:
            case TileKind.Set:
            case TileKind.Artist:
                if (Inside == null) tabCursor[tab] = grid.CursorIndex;
                else Inside.Cursor = grid.CursorIndex;
                levels.Add(new Level { Tab = tab, Kind = t.Kind, Key = t.Key, Season = t.Season, Title = t.Kind is TileKind.Season or TileKind.Extras && Inside != null ? Inside.Title + "  ·  " + t.Title : t.Title });
                tiles = new List<Tile>();
                grid.SetTiles(tiles, 0, false);
                Refresh();
                SlideGrid(1);   // (inside: the posters come in from the right)
                return;
        }
        if (t.Item is VideoItem item) PlayOrAsk(item);
    }

    private void PlayOrAsk(VideoItem item)
    {
        if (item.Missing)
        {
            host.Toast(VideoText.T("vid.offline_toast", "This video is not available now (the drive or network folder is not connected)."));
            return;
        }
        bool several = item.Parts.Count > 1 || item.HasDisc;
        if (item.InProgress && S.ResumeAsk)
        {
            List<MenuEntry> rows = new()
            {
                MenuEntry.Act(VideoText.F("vid.resume_from", "Resume from {0}", VideoEngine.FormatTime(item.ResumeMs)), () => host.Play(item, item.ResumePart, item.ResumeTitle, true),
                    item.Parts.Count > 1 ? item.Parts[Math.Min(item.ResumePart, item.Parts.Count - 1)].Label : null),
                MenuEntry.Act(VideoText.T("vid.start_over", "Start from the beginning"), () => host.Play(item, 0, -1, false)),
            };
            if (several) rows.Add(MenuEntry.Act(ChoosePartLabel(item), () => ChoosePart(item)));
            host.ShowMenu(item.DisplayTitle, rows);
            return;
        }
        if (item.InProgress) host.Play(item, item.ResumePart, item.ResumeTitle, true);
        // a disc: its own menu, or straight to the film (Settings › Videos › Open the DVD menu)
        else if (item.HasDisc && item.Parts.Count == 1 && S.DvdMenu) host.Play(item, 0, PlayerRequest.AskTitle, false);
        else host.Play(item, 0, -1, false);
    }

    private static string ChoosePartLabel(VideoItem item) =>
        item.Parts.Count > 1 ? VideoText.T("vid.choose_part", "Choose a part") : VideoText.T("vid.choose_title", "Choose a title (part of the disc)");

    /// <summary>Several files / discs: the list of parts. A single disc: the player opens and lists the disc's titles.</summary>
    private void ChoosePart(VideoItem item, Action? back = null)
    {
        if (item.Parts.Count == 1)
        {
            host.Play(item, 0, PlayerRequest.AskTitle, false);
            return;
        }
        List<MenuEntry> rows = item.Parts.Select((p, i) => MenuEntry.Act(p.Label, () => host.Play(item, i, p.IsDisc ? PlayerRequest.AskTitle : -1, false),
            p.IsDisc ? VideoLibrary.KindLabel(p.Source) + " · " + Path.GetFileName(p.Path.TrimEnd('\\')) : Path.GetFileName(p.Path),
            item.InProgress && item.ResumePart == i)).ToList();
        if (back != null) ShowSub(ChoosePartLabel(item), rows, back);
        else host.ShowMenu(ChoosePartLabel(item), rows);
    }

    /// <summary>Options of the selected entry.</summary>
    private void ItemOptions()
    {
        outsideMenu = false;
        Tile? t = grid.Current;
        if (t == null || t.Kind == TileKind.AddFolder)
        {
            ViewOptions();
            return;
        }
        if (t.Item == null)
        {
            GroupOptions(t);
            return;
        }

        VideoItem item = t.Item;
        VideoOptions(item);
    }

    /// <summary>A sub-menu with "‹ Back" at the end (Back on the controller returns too), like the rest of the player.</summary>
    /// <summary>
    /// Removing videos: forget them (a rescan brings them back), keep them out for good, or delete their files (to the
    /// Recycle Bin). Asked each time, with Cancel first.
    /// </summary>
    private void RemoveAsk(List<VideoItem> videos, Action back)
    {
        if (videos.Count == 0) return;
        string what = videos.Count == 1 ? videos[0].Title : VideoText.F("vid.remove_count", "{0} videos", videos.Count);
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.cancel", "Cancel"), back),
            MenuEntry.Act(VideoText.T("vid.remove_forget", "Forget it for now"), () =>
            {
                foreach (VideoItem v in videos) Lib.Remove(v);
                levels.Clear();
                Refresh();
            }, VideoText.T("vid.remove_sub", "The files stay; a rescan adds it back")),
            MenuEntry.Act(VideoText.T("vid.remove_hide", "Hide it for good"), () =>
            {
                foreach (VideoItem v in videos) Lib.Remove(v, forGood: true);
                levels.Clear();
                Refresh();
            }, VideoText.T("vid.remove_hide_sub", "The files stay, but a rescan leaves it out")),
            MenuEntry.Act(VideoText.T("vid.remove_files", "Delete its files"), () =>
            {
                int gone = videos.Sum(Lib.DeleteFiles);
                levels.Clear();
                Refresh();
                host.Toast(VideoText.F("vid.removed_files", "{0} files to the Recycle Bin", gone));
            }, VideoText.T("vid.remove_files_sub", "They go to the Recycle Bin")),
        };
        ShowSub(VideoText.T("vid.remove", "Remove from the library") + " · " + what, rows, back);
    }

    private void ShowSub(string title, List<MenuEntry> rows, Action back, int selected = 0)
    {
        rows.Add(new MenuEntry { Label = "‹  " + VideoText.T("vid.h_back", "Back"), Activate = back, IsBack = true });
        host.ShowMenu(title.TrimEnd('…'), rows.Where(r => !r.Hidden).ToList(), selected);
    }

    // ================================================================ options menus (a video, a show, a season...)

    /// <summary>What a video is, for its menu's header ("Movie options", "Episode options", "Anime options"...).</summary>
    private static string KindId(VideoItem i) =>
        i.Extra != null ? "extra"
        : i.IsSeries ? "episode"
        : i.EffectiveKind switch
        {
            VideoKind.Movie => "movie",
            VideoKind.Anime => "anime_film",
            VideoKind.Disc => "disc",
            VideoKind.MusicVideo => "musicvideo",
            VideoKind.Live => "live",
            VideoKind.MusicDvd => "dvd",
            VideoKind.Episode => "episode",
            _ => "video",
        };

    private string KindId(Tile t) => t.Kind switch
    {
        TileKind.Show => VideosOf(t).Any(v => v.EffectiveKind == VideoKind.Anime) ? "anime" : "show",
        TileKind.Season => "season",
        TileKind.Extras => t.Season == ExtrasOvas ? "ovas" : "extras",
        TileKind.Collection => "collection",
        TileKind.Tag => "group",
        TileKind.Set => "set",
        TileKind.Artist => "artist",
        _ => "video",
    };

    private static readonly Dictionary<string, string> KindNames = new()
    {
        ["movie"] = "Movie", ["episode"] = "Episode", ["anime_film"] = "Anime film", ["disc"] = "Disc", ["musicvideo"] = "Music video",
        ["live"] = "Live performance", ["dvd"] = "DVD", ["video"] = "Video", ["extra"] = "Extra", ["show"] = "Show", ["anime"] = "Anime",
        ["season"] = "Season", ["extras"] = "Extras", ["ovas"] = "OVAs", ["collection"] = "Collection", ["group"] = "Group", ["set"] = "Set",
        ["artist"] = "Artist",
    };

    /// <summary>The menu's header, as the settings ask: the kind ("Show options") or the item's name.</summary>
    private string Header(string kindId, string name)
    {
        string english = KindNames.GetValueOrDefault(kindId, "Video");
        string kind = host.OptionsWord ? VideoText.T("vid.opt_" + kindId, english + " options") : VideoText.T("vid.kindname_" + kindId, english);
        return host.MenuHeaderKind ? kind : name;
    }

    /// <summary>The options of a video: playing, watched, favorite, then its sub-menus (Title, Pictures, Information, Organize).</summary>
    private void VideoOptions(VideoItem item)
    {
        fromSettings = false;
        Action back = () => VideoOptions(item);
        string name = item.IsSeries ? EpisodeText(item) : TitleOf(item);
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(item.InProgress ? VideoText.F("vid.resume_from", "Resume from {0}", VideoEngine.FormatTime(item.ResumeMs)) : VideoText.T("vid.play", "Play"),
                () => { if (item.InProgress) host.Play(item, item.ResumePart, item.ResumeTitle, true); else host.Play(item, 0, -1, false); }),
        };
        if (item.InProgress) rows.Add(MenuEntry.Act(VideoText.T("vid.start_over", "Start from the beginning"), () => host.Play(item, 0, -1, false)));
        if (item.HasDisc) rows.Add(MenuEntry.Act(VideoText.T("vid.disc_menu", "Play with the disc's own menu"), () => host.Play(item, 0, PlayerRequest.DiscMenu, false)));
        if (item.Parts.Count > 1 || item.HasDisc) rows.Add(MenuEntry.Group(ChoosePartLabel(item), () => ChoosePart(item, back)));
        rows.Add(MenuEntry.Act(item.Watched ? VideoText.T("vid.mark_unwatched", "Mark as not watched") : VideoText.T("vid.mark_watched", "Mark as watched"), () => Lib.MarkWatched(item, !item.Watched)));
        rows.Add(MenuEntry.Act(item.Favorite ? VideoText.T("vid.fav_remove", "Remove from favorites") : VideoText.T("vid.fav_add", "Add to favorites"), () => SetFavorite(new List<VideoItem> { item }, !item.Favorite)));

        rows.Add(MenuEntry.Group(VideoText.T("vid.g_title", "Title"), () => TitleMenu(item, back), name));
        rows.Add(MenuEntry.Group(VideoText.T("vid.g_pictures_item", "Pictures"), () => PicturesMenu(item, back), VideoText.T("vid.g_pictures_item_sub", "Cover, backdrop")));
        rows.Add(MenuEntry.Group(VideoText.T("vid.g_information", "Information"), () => InformationMenu(item, back), item.MetaSource));
        rows.Add(MenuEntry.Group(VideoText.T("vid.m_organize", "Organize"), () => OrganizeMenu(item, back),
            KindName(item.EffectiveKind) + (item.SetName != null ? "  ·  ▣ " + item.SetName : "") + (item.Songs.Count > 0 ? "  ·  ♪" : "")));
        rows.AddRange(OrderEntries());
        host.ShowMenu(Header(KindId(item), name), rows);
    }

    /// <summary>
    /// A title and its translation, like the romanized names of the music player: the title in its own language, and the
    /// translated one (shown as the "Titles" setting asks: translated, original, or both).
    /// </summary>
    private IEnumerable<MenuEntry> TitleRows(string native, string? translated, Action<string, string?> apply)
    {
        yield return MenuEntry.Act(VideoText.T("vid.title_main", "Title"), () => host.ShowTextEntry(VideoText.T("vid.title_main", "Title"), native, text =>
        {
            if (text.Trim().Length > 0) apply(text.Trim(), translated);
        }), native);
        yield return MenuEntry.Act(VideoText.T("vid.title_translated", "Translated title"), () => host.ShowTextEntry(VideoText.T("vid.title_translated", "Translated title"), translated ?? "", text =>
            apply(native, text.Trim().Length == 0 ? null : text.Trim())), translated ?? VideoText.T("vid.no_translation", "None"));
    }

    /// <summary>A video's title (an episode's: its own, and its show's names), and the artist for music videos.</summary>
    private void TitleMenu(VideoItem item, Action back)
    {
        Action here = () => TitleMenu(item, back);
        List<MenuEntry> rows = new();
        void Done()
        {
            item.Locked = true;
            Lib.Save();
            Refresh();
            here();
        }
        if (item.IsSeries)
        {
            string native = item.OriginalTitle ?? item.EpisodeTitle ?? "";
            string? translated = item.OriginalTitle != null ? item.EpisodeTitle : null;
            rows.AddRange(TitleRows(native, translated, (n, t) =>
            {
                if (t == null) { item.EpisodeTitle = n; item.OriginalTitle = null; }
                else { item.EpisodeTitle = t; item.OriginalTitle = n; }
                Done();
            }));
            if (item.Show != null)
                rows.Add(MenuEntry.Group(VideoText.T("vid.show_names", "The show's names"), () => ShowNamesMenu(item.Show!, here), ShowName(Lib.ShowOf(item), item.Show)));
        }
        else
        {
            string native = item.OriginalTitle ?? item.Title;
            string? translated = item.OriginalTitle != null ? item.Title : null;
            rows.AddRange(TitleRows(native, translated, (n, t) =>
            {
                if (t == null) { item.Title = n; item.OriginalTitle = null; }
                else { item.Title = t; item.OriginalTitle = n; }
                Done();
            }));
        }
        if (Music)
        {
            rows.Add(MenuEntry.Act(VideoText.T("vid.change_artist", "Change the artist"), () => AskArtist(new List<VideoItem> { item }, here), item.Artist));
            if (item.Artist != null && NeedsRoman(item.Artist))
                rows.Add(MenuEntry.Act(VideoText.T("vid.romanization_artist", "Romanization of the artist…"), () => host.EditRomanization(item.Artist!), Roman(item.Artist) ?? "—"));
        }
        ShowSub(VideoText.T("vid.g_title", "Title"), rows, back);
    }

    private void PicturesMenu(VideoItem item, Action back)
    {
        Action here = () => PicturesMenu(item, back);
        ShowSub(VideoText.T("vid.g_pictures_item", "Pictures"), new List<MenuEntry>
        {
            MenuEntry.Group(VideoText.T("vid.choose_cover", "Choose a cover…"), () => ChooseCover(item, wide: false, here), VideoText.T("vid.choose_cover_sub", "Search the internet or use a picture file")),
            MenuEntry.Group(VideoText.T("vid.choose_backdrop", "Choose a backdrop…"), () => ChooseCover(item, wide: true, here)),
        }, back);
    }

    private void InformationMenu(VideoItem item, Action back)
    {
        Action here = () => InformationMenu(item, back);
        ShowSub(VideoText.T("vid.g_information", "Information"), new List<MenuEntry>
        {
            MenuEntry.Group(VideoText.T("vid.m_details", "Details"), () => ShowInfo(item, here), item.MetaSource),
            new MenuEntry
            {
                Label = item.IsSeries ? VideoText.T("vid.fix_match", "Fix the match (wrong show)") : VideoText.T("vid.fix_match_movie", "Fix the match (wrong movie)"),
                Hidden = Music || item.Extra != null, Sub = true,
                Activate = () => FixMatch(item, tv: item.IsSeries),
            },
            MenuEntry.Act(VideoText.T("vid.refresh_info", "Download the information again"), () =>
            {
                host.Toast(VideoText.T("vid.getting_info", "Getting information…"));
                item.Locked = false;
                _ = Lib.Metadata.ScrapeAsync(item, force: true).ContinueWith(_ => Lib.Save());
            }),
            MenuEntry.Group(VideoText.T("vid.forget", "Delete the information…"), () => ForgetMenu(new List<VideoItem> { item }, here),
                VideoText.T("vid.forget_sub", "Plot, rating, pictures... what was downloaded or written")),
        }, back);
    }

    /// <summary>
    /// The options of a show, a season, the extras, a collection, a group, a set or an artist: the same order and the
    /// same sub-menus as a single video's, for all of its videos.
    /// </summary>
    private void GroupOptions(Tile t)
    {
        Action back = ItemOptions;
        List<VideoItem> videos = VideosOf(t);
        List<MenuEntry> rows = new() { MenuEntry.Act(VideoText.T("vid.open", "Open"), Accept) };
        if (t.Kind == TileKind.Set && t.Key is string firstSet && Lib.SetMembers(firstSet) is { Count: > 0 } members)
            rows.Insert(0, MenuEntry.Act(VideoText.T("vid.play_first", "Play the first one"), () => PlayOrAsk(members[0]), members[0].DisplayTitle));
        if (videos.Count > 0)
        {
            bool allWatched = videos.All(v => v.Watched), allFav = videos.All(v => v.Favorite);
            rows.Add(MenuEntry.Act(allWatched ? VideoText.T("vid.mark_unwatched", "Mark as not watched") : VideoText.T("vid.mark_watched", "Mark as watched"), () =>
            {
                foreach (VideoItem v in videos) Lib.MarkWatched(v, !allWatched, save: false);
                Lib.Save();
                Refresh();
            }, VideoText.F("vid.n_videos", "{0} videos", videos.Count)));
            rows.Add(MenuEntry.Act(allFav ? VideoText.T("vid.fav_remove", "Remove from favorites") : VideoText.T("vid.fav_add", "Add to favorites"), () => SetFavorite(videos, !allFav)));
        }

        // ---- Title
        List<MenuEntry> title = new();
        if (t.Kind == TileKind.Show && t.Key is string showKey)
            title.AddRange(ShowTitleRows(showKey, () => GroupOptions(t)));
        if (t.Kind == TileKind.Season && t.Key is string seasonShow)
        {
            int season = t.Season;
            VideoShow show = Lib.GetOrAddShow(seasonShow);
            title.Add(MenuEntry.Act(VideoText.T("vid.title_main", "Title"), () => host.ShowTextEntry(VideoText.T("vid.season_rename", "Rename this season"), SeasonName(show, season), text =>
            {
                if (text.Trim().Length == 0) show.SeasonNames.Remove(season);
                else show.SeasonNames[season] = text.Trim();
                Lib.Save();
                Refresh();
            }), SeasonName(show, season)));
        }
        if (t.Kind == TileKind.Set && t.Key is string setName)
            title.Add(MenuEntry.Act(VideoText.T("vid.title_main", "Title"), () => host.ShowTextEntry(VideoText.T("vid.set_rename", "Rename this set"), setName, text =>
            {
                if (text.Trim().Length > 0) Lib.RenameSet(setName, text.Trim());
            }), setName));
        if (t.Kind == TileKind.Collection && t.Key is string collection)
            title.Add(MenuEntry.Act(VideoText.T("vid.title_main", "Title"), () => host.ShowTextEntry(VideoText.T("vid.collection_rename", "Rename this collection"), collection, text =>
            {
                if (text.Trim().Length == 0) return;
                foreach (VideoItem v in videos) v.Collection = text.Trim();
                Lib.Save();
                Refresh();
            }), collection));
        if (t.Kind == TileKind.Artist && t.Key is string artist && NeedsRoman(artist))
            title.Add(MenuEntry.Act(VideoText.T("vid.romanization", "Romanization…"), () => host.EditRomanization(artist), Roman(artist) ?? "—"));
        if (title.Count > 0) rows.Add(MenuEntry.Group(VideoText.T("vid.g_title", "Title"), () => ShowSub(VideoText.T("vid.g_title", "Title"), title.ToList(), () => GroupOptions(t)), t.Title));

        // ---- Pictures
        List<MenuEntry> pictures = new();
        if (t.Kind == TileKind.Show && t.Key is string ps)
        {
            pictures.Add(MenuEntry.Group(VideoText.T("vid.choose_cover", "Choose a cover…"), () => ChooseShowPicture(ps, wide: false, () => GroupOptions(t)),
                VideoText.T("vid.show_cover_sub", "The show's picture (all its episodes keep theirs)")));
            pictures.Add(MenuEntry.Group(VideoText.T("vid.choose_backdrop", "Choose a backdrop…"), () => ChooseShowPicture(ps, wide: true, () => GroupOptions(t))));
        }
        if (t.Kind == TileKind.Season && t.Key is string pss)
            pictures.Add(MenuEntry.Group(VideoText.T("vid.choose_cover", "Choose a cover…"), () => ChooseShowPicture(pss, wide: false, () => GroupOptions(t), t.Season),
                VideoText.T("vid.season_cover_sub", "This season's own picture")));
        if (t.Kind == TileKind.Artist && t.Key is string pa)
            pictures.Add(MenuEntry.Group(VideoText.T("vid.artist_picture", "Artist picture…"), () => ArtistPictureMenu(pa, () => GroupOptions(t)),
                Lib.ArtistInfo(pa)?.Thumb != null ? VideoText.T("vid.artist_picture_own", "Its own picture") : VideoText.T("vid.artist_picture_auto", "A video's cover")));
        if (pictures.Count > 0) rows.Add(MenuEntry.Group(VideoText.T("vid.g_pictures_item", "Pictures"), () => ShowSub(VideoText.T("vid.g_pictures_item", "Pictures"), pictures.ToList(), () => GroupOptions(t))));

        // ---- Information
        List<MenuEntry> info = new();
        if (t.Kind == TileKind.Artist && t.Key is string ab && Lib.ArtistInfo(ab)?.Bio is string bio)
            info.Add(new MenuEntry { Label = VideoText.T("vid.biography", "Biography"), Detail = bio.Length > 160 ? bio[..160] + "…" : bio });
        if (t.Kind == TileKind.Show && videos.FirstOrDefault(v => v.IsSeries) is VideoItem sample)
            info.Add(MenuEntry.Group(VideoText.T("vid.fix_match", "Fix the match (wrong show)"), () => FixMatch(sample, tv: true)));
        if (videos.Count > 0 && t.Kind != TileKind.Extras)
        {
            info.Add(MenuEntry.Act(VideoText.T("vid.refresh_info", "Download the information again"), () =>
            {
                host.Toast(VideoText.T("vid.getting_info", "Getting information…"));
                foreach (string name in videos.Where(v => v.Show != null).Select(v => v.Show!).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (Lib.Shows.GetValueOrDefault(name) is VideoShow sh) sh.Scraped = false;
                _ = Task.Run(async () =>
                {
                    foreach (VideoItem v in videos)
                    {
                        v.Locked = false;
                        await Lib.Metadata.ScrapeAsync(v, force: true);
                    }
                    Lib.Save();
                });
            }));
            info.Add(MenuEntry.Group(VideoText.T("vid.forget", "Delete the information…"), () => ForgetMenu(videos, () => GroupOptions(t)),
                VideoText.T("vid.forget_sub", "Plot, rating, pictures... what was downloaded or written")));
        }
        if (info.Count > 0) rows.Add(MenuEntry.Group(VideoText.T("vid.g_information", "Information"), () => ShowSub(VideoText.T("vid.g_information", "Information"), info.ToList(), () => GroupOptions(t))));

        // ---- Organize
        List<MenuEntry> organize = new();
        if (videos.Count > 0)
        {
            organize.Add(MenuEntry.Group(VideoText.T("vid.kind", "Category…"), () => ChooseKind(videos, () => GroupOptions(t))));
            organize.Add(MenuEntry.Group(VideoText.T("vid.organize_files", "Organize the files…"), () => OrganizeFiles(videos, () => GroupOptions(t)),
                Music ? VideoText.T("vid.organize_files_sub", "Move them into folders by category, artist and release") : VideoText.T("vid.organize_files_sub_movies", "Move them into folders by category and title")));
        }
        if (t.Kind == TileKind.Set && t.Key is string os)
        {
            organize.Add(MenuEntry.Group(VideoText.T("vid.set_add", "Add another video to this set…"), () => JoinWith(Lib.SetMembers(os).FirstOrDefault())));
            organize.Add(MenuEntry.Act(VideoText.T("vid.set_break", "Separate the videos again"), () =>
            {
                Lib.BreakSet(os);
                host.Toast(VideoText.T("vid.set_broken", "The videos are separate again"));
            }));
        }
        if (t.Kind == TileKind.Show && t.Key is string js)
        {
            organize.Add(MenuEntry.Group(VideoText.T("vid.show_join", "Join with another show…"), () => JoinShowMenu(t, js),
                VideoText.T("vid.show_join_sub", "The same show in two places, or with two names: one show")));
            IReadOnlyList<string> joined = Lib.JoinedInto(js);
            if (joined.Count > 0)
                organize.Add(MenuEntry.Act(VideoText.T("vid.show_separate", "Separate the joined shows"), () =>
                {
                    Lib.SeparateShows(js);
                    levels.Clear();
                    Refresh();
                    host.Toast(VideoText.T("vid.set_broken", "The videos are separate again"));
                }, string.Join(", ", joined)));
        }
        if (t.Kind == TileKind.Collection && Inside == null)
            organize.Add(MenuEntry.Act(VideoText.T("vid.reorder_open", "Change the order of its videos…"), () =>
            {
                Accept();
                if (tiles.Count > 1) StartReorder();
            }));
        organize.AddRange(OrderEntries());
        organize.Add(MenuEntry.Act(VideoText.T("vid.select_several", "Select several…"), () => StartSelecting(t)));
        if (videos.Count > 0)
            organize.Add(MenuEntry.Act(VideoText.T("vid.remove", "Remove from the library"), () => RemoveAsk(videos, () => GroupOptions(t)),
                VideoText.T("vid.remove_sub2", "Forget it, hide it for good, or delete its files")));
        rows.Add(MenuEntry.Group(VideoText.T("vid.m_organize", "Organize"), () => ShowSub(VideoText.T("vid.m_organize", "Organize"), organize.ToList(), () => GroupOptions(t))));

        host.ShowMenu(Header(KindId(t), t.Title), rows);
    }

    private static string PosterSizeName(string size) => size switch
    {
        "tiny" => VideoText.T("vid.size_tiny", "Tiny"),
        "smaller" => VideoText.T("vid.size_smaller", "Very small"),
        "small" => VideoText.T("vid.size_small", "Small"),
        "large" => VideoText.T("vid.size_large", "Large"),
        "larger" => VideoText.T("vid.size_larger", "Larger"),
        "huge" => VideoText.T("vid.size_huge", "Very large"),
        "giant" => VideoText.T("vid.size_giant", "Huge"),
        _ => VideoText.T("vid.size_medium", "Medium"),
    } + "  (" + (Array.IndexOf(VideoSettings.PosterSizes, size) + 1) + "/" + VideoSettings.PosterSizes.Length + ")";

    private void CyclePosterSize(int d)
    {
        string[] all = VideoSettings.PosterSizes;
        int i = Array.IndexOf(all, S.PosterSize);
        S.PosterSize = all[((i < 0 ? 1 : i) + (d < 0 ? -1 : 1) + all.Length) % all.Length];
        Lib.SaveSettings();
        Refresh();
    }

    public static string InfoFieldName(string field) => field switch
    {
        "year" => VideoText.T("vid.f_year", "Year"),
        "kind" => VideoText.T("vid.f_kind", "Category (film, video...)"),
        "episode" => VideoText.T("vid.f_episode", "Episode, seasons and episodes"),
        "runtime" => VideoText.T("vid.f_runtime", "Length"),
        "rating" => VideoText.T("vid.f_rating", "Rating (★)"),
        "genres" => VideoText.T("vid.f_genres", "Genres"),
        "director" => VideoText.T("vid.f_director", "Director"),
        "file" => VideoText.T("vid.f_file", "File (its type, parts)"),
        "progress" => VideoText.T("vid.f_progress", "Where you stopped"),
        "watched" => VideoText.T("vid.f_watched", "Watched"),
        "other_title" => VideoText.T("vid.f_other_title", "The other title"),
        "plot" => VideoText.T("vid.f_plot", "Story"),
        _ => field,
    };

    /// <summary>Each piece of the information under a title, on or off (the library's details and the home screen).</summary>
    private void InfoFieldsMenu(Action back)
    {
        List<MenuEntry> rows = VideoSettings.InfoFields.Select(f => new MenuEntry
        {
            Label = InfoFieldName(f),
            Value = () => OnOff(S.ShowsInfo(f)),
            KeepOpen = true,
            Change = _ => ToggleInfo(f),
            Activate = () => ToggleInfo(f),
        }).ToList();
        ShowSub(VideoText.T("vid.info_fields", "What the information shows"), rows, back);

        void ToggleInfo(string f)
        {
            if (!S.InfoHidden.Remove(f)) S.InfoHidden.Add(f);
            Lib.SaveSettings();
            Refresh();
        }
    }

    /// <summary>
    /// The other shows to join this one with: those with the same name first (the same show found twice), then the others
    /// of the same category, by name.
    /// </summary>
    private void JoinShowMenu(Tile t, string showKey)
    {
        List<VideoItem> all = Lib.Items.Where(i => i.IsSeries && !i.Missing).ToList();
        string mine = Comparable(ShowName(Lib.Shows.GetValueOrDefault(showKey), showKey));
        bool anime = all.Any(i => string.Equals(i.Show, showKey, StringComparison.OrdinalIgnoreCase) && i.EffectiveKind == VideoKind.Anime);
        var others = all.Where(i => !string.Equals(i.Show, showKey, StringComparison.OrdinalIgnoreCase))
            .GroupBy(i => i.Show!, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                string name = ShowName(Lib.Shows.GetValueOrDefault(g.Key), g.Key);
                bool same = Comparable(name) == mine || Comparable(g.Key) == mine;
                bool sameKind = g.Any(i => i.EffectiveKind == VideoKind.Anime) == anime;
                return (Key: g.Key, Name: name, Same: same, SameKind: sameKind, Count: g.Count(), Folder: g.First().Folder);
            })
            .OrderByDescending(o => o.Same).ThenByDescending(o => o.SameKind).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (others.Count == 0)
        {
            host.Toast(VideoText.T("vid.join_none", "There are no other videos to join"));
            return;
        }
        ShowSub(VideoText.F("vid.show_join_with", "Join \"{0}\" with…", t.Title), others.Select(o => MenuEntry.Act(
            (o.Same ? "★ " : "") + o.Name,
            () =>
            {
                Lib.JoinShows(o.Key, showKey);
                levels.Clear();
                Refresh();
                host.Toast(VideoText.F("vid.joined", "Joined in \"{0}\"", t.Title));
            },
            VideoText.F("vid.n_videos", "{0} videos", o.Count) + "  ·  " + o.Folder)).ToList(), () => GroupOptions(t));

        static string Comparable(string name) => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    /// <summary>A show's title in its own language and its translation (the names the sites gave it, kept once edited).</summary>
    private IEnumerable<MenuEntry> ShowTitleRows(string showKey, Action after)
    {
        VideoShow show = Lib.GetOrAddShow(showKey);
        string current = !string.IsNullOrWhiteSpace(show.DisplayName) ? show.DisplayName! : showKey;
        string native = show.OriginalName ?? current;
        string? translated = show.OriginalName != null ? current : null;
        return TitleRows(native, translated, (n, t) =>
        {
            if (t == null) { show.DisplayName = n; show.OriginalName = null; }
            else { show.DisplayName = t; show.OriginalName = n; }
            show.NamesByHand = true;   // a download keeps them
            Lib.Save();
            Refresh();
            after();
        });
    }

    private void OrganizeMenu(VideoItem item, Action back)
    {
        Action here = () => OrganizeMenu(item, back);
        List<MenuEntry> rows = new()
        {
            new MenuEntry
            {
                Label = VideoText.F("vid.separate_parts", "Separate its {0} parts into videos", item.Parts.Count), Hidden = item.Parts.Count < 2,
                Detail = VideoText.T("vid.separate_parts_sub", "Files named Part 1 / Disc 2 in its folder are never joined again"),
                Activate = async () =>
                {
                    host.Toast(VideoText.T("vid.rescanning", "Reading the folder again…"));
                    await Lib.SeparatePartsAsync(item);
                    levels.Clear();
                    Refresh();
                },
            },
            MenuEntry.Act(VideoText.T("vid.kind", "Category…"), () => ChooseKind(new List<VideoItem> { item }, here),
                KindName(item.EffectiveKind) + (item.UserKind == null ? "  (" + VideoText.T("vid.from_folder", "from the folder") + ")" : "")),
            MenuEntry.Act(VideoText.T("vid.join", "Join with another video…"), () => JoinWith(item, here),
                VideoText.T("vid.join_sub", "They become one entry; inside it you pick which one to play")),
        };
        if (item.SetName != null)
            rows.Add(MenuEntry.Act(VideoText.F("vid.set_leave", "Take out of \"{0}\"", item.SetName), () =>
            {
                Lib.LeaveSet(item);
                host.Toast(VideoText.T("vid.set_left", "Taken out of the set"));
            }));
        if (Music && host.CanLinkSongs)
        {
            rows.Add(MenuEntry.Act(VideoText.T("vid.link_song", "Link to a song…"), () => host.LinkSongs(item),
                item.Songs.Count > 0 ? string.Join(", ", item.Songs.Select(x => x.Label)) : VideoText.T("vid.no_song", "Not linked to a song yet")));
            if (item.Songs.Count > 0) rows.Add(MenuEntry.Act(VideoText.T("vid.unlink_song", "Remove a linked song…"), () => UnlinkSongs(item, here)));
        }
        if (!Music) rows.Add(MenuEntry.Act(VideoText.T("vid.categories", "Your groups…"), () => EditTags(item), item.Tags.Count > 0 ? string.Join(", ", item.Tags) : null));
        if (item.Parts.All(p => p.Source != SourceKind.Drive))
            rows.Add(MenuEntry.Act(VideoText.T("vid.organize_files", "Organize the files…"), () => OrganizeFiles(new List<VideoItem> { item }, here),
                (Music ? VideoText.T("vid.organize_files_sub", "Move them into folders by category, artist and release") : VideoText.T("vid.organize_files_sub_movies", "Move them into folders by category and title"))));
        rows.Add(MenuEntry.Act(VideoText.T("vid.select_several", "Select several…"), () => StartSelecting(grid.Current),
            Music ? VideoText.T("vid.select_several_sub", "To change the artist, category... of many videos at once") : VideoText.T("vid.select_several_sub_movies", "To change the category, favorites... of many videos at once")));
        if (item.Kind != VideoKind.Disc) rows.Add(MenuEntry.Act(VideoText.T("vid.open_folder", "Open its folder in Windows"), () => OpenInExplorer(item.Folder)));
        rows.Add(MenuEntry.Act(VideoText.T("vid.remove", "Remove from the library"), () => RemoveAsk(new List<VideoItem> { item }, back),
            VideoText.T("vid.remove_sub2", "Forget it, hide it for good, or delete its files")));
        ShowSub(VideoText.T("vid.m_organize", "Organize"), rows, back);
    }

    /// <summary>Favorites on or off (the heart on the tile; View options → Only favorites).</summary>
    public void SetFavorite(List<VideoItem> items, bool on)
    {
        foreach (VideoItem i in items) i.Favorite = on;
        Lib.Save();
        Refresh();
        host.Toast(on ? VideoText.T("vid.fav_added", "♥ Added to favorites") : VideoText.T("vid.fav_removed", "Removed from favorites"));
    }

    /// <summary>The favorite button (the same as the music's): the video under the cursor, or the picked ones.</summary>
    public void ToggleFavoriteHere()
    {
        List<VideoItem> items = selecting && picked.Count > 0 ? PickedVideos() : grid.Current is Tile t ? VideosOf(t) : new List<VideoItem>();
        if (items.Count == 0) return;
        SetFavorite(items, !items.All(i => i.Favorite));
    }

    /// <summary>
    /// The artist of the videos (one, or all the picked ones): typed, or picked from the music library's artists
    /// (shown with their romanization, like the artist tab), or one already used in the videos.
    /// </summary>
    private void AskArtist(List<VideoItem> items, Action? back = null)
    {
        string initial = items.Select(i => i.Artist ?? "").Distinct().Count() == 1 ? items[0].Artist ?? "" : "";
        void Apply(string? artist)
        {
            foreach (VideoItem i in items)
            {
                i.Artist = artist;
                i.Locked = true;
            }
            Lib.Save();
            Refresh();
            host.Toast(VideoText.F("vid.changed_n", "Changed {0} videos", items.Count));
        }
        void Type() => host.ShowTextEntry(VideoText.T("vid.change_artist", "Change the artist"), initial, text => Apply(text.Trim().Length == 0 ? null : text.Trim()));

        IReadOnlyList<string> library = host.LibraryArtists();
        List<string> fromVideos = Lib.Items.Select(i => i.Artist?.Trim() ?? "").Where(a => a.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(a => !library.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
        if (library.Count == 0 && fromVideos.Count == 0)
        {
            Type();
            return;
        }
        Action here = () => AskArtist(items, back);
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.artist_type", "Type a name…"), Type, initial.Length > 0 ? initial : null),
        };
        if (library.Count > 0)
            rows.Add(MenuEntry.Act(VideoText.T("vid.artist_library", "Pick from the music library…"), () => PickArtist(library, initial, Apply, here),
                VideoText.F("vid.n_artists", "{0} artists", library.Count)));
        if (fromVideos.Count > 0)
            rows.Add(MenuEntry.Act(VideoText.T("vid.artist_videos", "Pick from the videos' artists…"), () => PickArtist(fromVideos.OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase).ToList(), initial, Apply, here),
                VideoText.F("vid.n_artists", "{0} artists", fromVideos.Count)));
        if (items.Any(i => i.Artist != null))
            rows.Add(MenuEntry.Act(VideoText.T("vid.artist_none", "No artist"), () => Apply(null)));
        ShowSub(VideoText.T("vid.change_artist", "Change the artist"), rows, back ?? (() => VideoOptions(items[0])));
    }

    /// <summary>A list of artists to pick from, with their romanization (search: the options button types a filter).</summary>
    private void PickArtist(IReadOnlyList<string> names, string current, Action<string?> picked, Action back, string filter = "")
    {
        string[] words = filter.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<string> shown = names.Where(n => words.Length == 0 || words.All(w => (n + " " + Roman(n)).ToLowerInvariant().Contains(w))).ToList();
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act("🔍  " + (filter.Length > 0 ? VideoText.F("vid.search_heading", "Search: {0}", filter) : VideoText.T("vid.search", "Search")),
                () => host.ShowTextEntry(VideoText.T("vid.search", "Search"), filter, text => PickArtist(names, current, picked, back, text.Trim()))),
        };
        int selected = 0;
        foreach (string name in shown.Take(400))
        {
            string n = name;
            string? roman = Roman(n);
            string label = roman == null ? n : n + (host.Style.RomanParens ? " (" + roman + ")" : "  ·  " + roman);
            bool on = string.Equals(n, current, StringComparison.OrdinalIgnoreCase);
            if (on) selected = rows.Count;
            rows.Add(MenuEntry.Act(label, () => picked(n), null, on));
        }
        ShowSub(VideoText.T("vid.change_artist", "Change the artist"), rows, back, selected);
    }

    // ================================================================ select several

    private void StartSelecting(Tile? first)
    {
        selecting = true;
        picked.Clear();
        if (first != null) Toggle(first);
        Refresh();
        host.Toast(VideoText.T("vid.select_help", "A picks videos · the options button edits them · Back finishes"));
    }

    private void StopSelecting()
    {
        selecting = false;
        picked.Clear();
        Refresh();
    }

    /// <summary>The videos a tile stands for (a set, an artist or a show: all of theirs in this view).</summary>
    private List<VideoItem> VideosOf(Tile t)
    {
        IReadOnlyList<VideoItem> all = Lib.Items;
        return t.Kind switch
        {
            TileKind.Item when t.Item != null => new List<VideoItem> { t.Item },
            TileKind.Set => Lib.SetMembers(t.Key ?? ""),
            TileKind.Artist => (Inside == null ? MusicTabItems(tab, all) : all.Where(i => i.IsMusic)).Where(i => string.Equals(ArtistOf(i), t.Key, StringComparison.OrdinalIgnoreCase)).ToList(),
            TileKind.Show => all.Where(i => string.Equals(i.Show, t.Key, StringComparison.OrdinalIgnoreCase)).ToList(),
            TileKind.Season => all.Where(i => string.Equals(i.Show, t.Key, StringComparison.OrdinalIgnoreCase) && (i.Season ?? 0) == t.Season).ToList(),
            TileKind.Extras => ExtrasOf(all.ToList(), t.Key, t.Season).ToList(),
            TileKind.Collection => all.Where(i => string.Equals(i.Collection, t.Key, StringComparison.OrdinalIgnoreCase)).ToList(),
            TileKind.Tag => all.Where(i => i.Tags.Contains(t.Key ?? "", StringComparer.OrdinalIgnoreCase)).ToList(),
            _ => new List<VideoItem>(),
        };
    }

    private void Toggle(Tile t)
    {
        List<VideoItem> videos = VideosOf(t);
        bool all = videos.Count > 0 && videos.All(v => picked.Contains(v.Id));
        foreach (VideoItem v in videos)
        {
            if (all) picked.Remove(v.Id);
            else picked.Add(v.Id);
        }
    }

    private List<VideoItem> PickedVideos() => Lib.Items.Where(i => picked.Contains(i.Id)).ToList();

    /// <summary>A show's names (from one of its episodes' Title menu).</summary>
    private void ShowNamesMenu(string showKey, Action back) =>
        ShowSub(VideoText.T("vid.show_names", "The show's names"), ShowTitleRows(showKey, () => ShowNamesMenu(showKey, back)).ToList(), back);

    /// <summary>What can be done to all the picked videos at once.</summary>
    private void SelectionMenu()
    {
        List<VideoItem> videos = PickedVideos();
        string title = VideoText.F("vid.n_picked", "{0} videos picked", videos.Count);
        List<MenuEntry> rows = new();
        if (videos.Count > 0)
        {
            rows.Add(new MenuEntry { Label = VideoText.T("vid.change_artist", "Change the artist"), Hidden = !Music, Activate = () => AskArtist(videos, SelectionMenu) });
            rows.Add(MenuEntry.Act(VideoText.T("vid.kind", "Category…"), () => ChooseKind(videos, SelectionMenu)));
            rows.Add(MenuEntry.Act(VideoText.T("vid.covers_edit", "Cover…"), () => CoverMany(videos, false, SelectionMenu)));
            rows.Add(MenuEntry.Act(VideoText.T("vid.backdrops_edit", "Backdrop…"), () => CoverMany(videos, true, SelectionMenu)));
            rows.Add(MenuEntry.Act(VideoText.T("vid.forget", "Delete the information…"), () => ForgetMenu(videos, SelectionMenu)));
            if (videos.Count > 1)
                rows.Add(MenuEntry.Act(VideoText.T("vid.join_picked", "Join them into one entry"), () =>
                {
                    string name = Lib.Join(videos[0], videos[1]);
                    for (int i = 2; i < videos.Count; i++) Lib.Join(videos[0], videos[i]);
                    host.Toast(VideoText.F("vid.joined", "Joined in \"{0}\"", name));
                    StopSelecting();
                }));
            rows.Add(MenuEntry.Act(VideoText.T("vid.mark_watched", "Mark as watched"), () => { foreach (VideoItem v in videos) Lib.MarkWatched(v, true, save: false); Lib.Save(); Refresh(); }));
            rows.Add(MenuEntry.Act(VideoText.T("vid.mark_unwatched", "Mark as not watched"), () => { foreach (VideoItem v in videos) Lib.MarkWatched(v, false, save: false); Lib.Save(); Refresh(); }));
            bool allFav = videos.All(v => v.Favorite);
            rows.Add(MenuEntry.Act(allFav ? VideoText.T("vid.fav_remove", "Remove from favorites") : VideoText.T("vid.fav_add", "Add to favorites"), () => SetFavorite(videos, !allFav)));
            rows.Add(MenuEntry.Act(VideoText.T("vid.organize_files", "Organize the files…"), () => OrganizeFiles(videos, SelectionMenu),
                (Music ? VideoText.T("vid.organize_files_sub", "Move them into folders by category, artist and release") : VideoText.T("vid.organize_files_sub_movies", "Move them into folders by category and title"))));
            rows.Add(MenuEntry.Act(VideoText.T("vid.refresh_info", "Download the information again"), () =>
            {
                host.Toast(VideoText.T("vid.getting_info", "Getting information…"));
                _ = Task.Run(async () => { foreach (VideoItem v in videos) { v.Locked = false; await Lib.Metadata.ScrapeAsync(v, force: true); } Lib.Save(); });
            }));
            rows.Add(MenuEntry.Act(VideoText.T("vid.remove", "Remove from the library"), () =>
            {
                foreach (VideoItem v in videos) Lib.Remove(v);
                StopSelecting();
            }, VideoText.T("vid.remove_sub", "The files stay; a rescan adds it back")));
        }
        rows.Add(MenuEntry.Act(VideoText.T("vid.pick_all", "Pick everything here"), () =>
        {
            foreach (Tile t in tiles) foreach (VideoItem v in VideosOf(t)) picked.Add(v.Id);
            Refresh();
        }));
        rows.Add(MenuEntry.Act(VideoText.T("vid.pick_none", "Pick nothing"), () => { picked.Clear(); Refresh(); }));
        rows.Add(MenuEntry.Act(VideoText.T("vid.pick_done", "Done"), StopSelecting));
        host.ShowMenu(title, rows.Where(r => !r.Hidden).ToList());
    }

    // ================================================================ categories and songs

    public static string KindName(VideoKind kind) => kind switch
    {
        VideoKind.Movie => VideoText.T("vid.k_movie", "Movie"),
        VideoKind.Episode => VideoText.T("vid.k_episode", "TV show"),
        VideoKind.Anime => VideoText.T("vid.k_anime", "Anime"),
        VideoKind.MusicVideo => VideoText.T("vid.k_musicvideo", "Music video"),
        VideoKind.Live => VideoText.T("vid.k_live", "Live performance"),
        VideoKind.MusicDvd => VideoText.T("vid.k_musicdvd", "DVD"),
        VideoKind.Disc => VideoText.T("vid.k_disc", "Disc"),
        _ => VideoText.T("vid.k_other", "Other video"),
    };

    public static string FolderKindName(FolderKind kind) => kind switch
    {
        FolderKind.Movies => VideoText.T("vid.fk_movies", "Movies"),
        FolderKind.Shows => VideoText.T("vid.fk_shows", "TV shows"),
        FolderKind.Anime => VideoText.T("vid.fk_anime", "Anime"),
        FolderKind.MusicVideos => VideoText.T("vid.fk_musicvideos", "Music videos"),
        FolderKind.Live => VideoText.T("vid.fk_live", "Live performances"),
        FolderKind.MusicDvd => VideoText.T("vid.fk_musicdvd", "DVDs and concert films"),
        _ => VideoText.T("vid.fk_auto", "Mixed (decided by the file names)"),
    };

    private VideoKind[] ItemKinds => Music
        ? new[] { VideoKind.MusicVideo, VideoKind.Live, VideoKind.MusicDvd }
        : new[] { VideoKind.Movie, VideoKind.Episode, VideoKind.Anime, VideoKind.Other };

    /// <summary>The category of one video, whatever its folder holds.</summary>
    /// <summary>The category of one or more videos, whatever their folder holds.</summary>
    private void ChooseKind(List<VideoItem> items, Action back)
    {
        VideoKind? common = items.Select(i => i.UserKind).Distinct().Count() == 1 ? items[0].UserKind : null;
        bool allFolder = items.All(i => i.UserKind == null);
        void Apply(VideoKind? k)
        {
            foreach (VideoItem i in items) i.UserKind = k;
            foreach (VideoItem i in items) i.Scraped = false;
            Lib.Save();
            Refresh();
            host.Toast(k == null ? VideoText.T("vid.same_as_folder", "Same as its folder") : VideoText.F("vid.now_kind", "Now in {0}", KindName(k.Value)));
            _ = Lib.Metadata.ScrapeMissingAsync();
        }
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.same_as_folder", "Same as its folder"), () => Apply(null), items.Count == 1 ? KindName(items[0].Kind) : null, allFolder),
        };
        foreach (VideoKind k in ItemKinds)
            rows.Add(MenuEntry.Act(KindName(k), () => Apply(k), null, !allFolder && common == k));
        ShowSub(VideoText.T("vid.kind", "Category"), rows, back);
    }

    // ================================================================ choosing a cover or backdrop by hand

    private static readonly string[] PictureExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tbn" };

    /// <summary>Search the internet (with a text that can be changed), or use a picture file from the PC.</summary>
    private void ChooseCover(VideoItem item, bool wide, Action? back = null)
    {
        string what = wide ? VideoText.T("vid.backdrop", "backdrop") : VideoText.T("vid.cover", "cover");
        string query = item.IsMusic && !string.IsNullOrWhiteSpace(item.Artist) ? item.Artist + " " + item.Title : item.Title + (item.Year != null && S.SearchWithYear ? " " + item.Year : "");
        ShowSub(wide ? VideoText.T("vid.choose_backdrop", "Choose a backdrop") : VideoText.T("vid.choose_cover", "Choose a cover"), new List<MenuEntry>
        {
            MenuEntry.Act(VideoText.F("vid.cover_search", "Search: {0}", query), () => SearchCovers(item, query, wide)),
            MenuEntry.Act(VideoText.T("vid.cover_search_other", "Search for something else…"), () =>
                host.ShowTextEntry(VideoText.T("vid.search_for", "Search for"), query, text => { if (text.Trim().Length > 0) SearchCovers(item, text.Trim(), wide); })),
            MenuEntry.Act(VideoText.T("vid.cover_file", "Use a picture file…"), () =>
                host.Browse(VideoText.F("vid.cover_file_title", "Choose a picture for the {0}", what), true, file => UsePicture(item, file, wide), PictureExtensions)),
            MenuEntry.Act(wide ? VideoText.T("vid.cover_other_wide", "The backdrop of another video…") : VideoText.T("vid.cover_other", "The cover of another video…"),
                () => PickOtherCover(item, wide, () => ChooseCover(item, wide, back)),
                (Music ? VideoText.T("vid.cover_other_sub", "Same artist first · LB / RB jump a letter") : VideoText.T("vid.cover_other_sub_movies", "LB / RB jump a letter"))),
            new MenuEntry
            {
                Label = VideoText.T("vid.cover_frame_play", "Choose a frame while it plays…"),
                Detail = VideoText.T("vid.cover_frame_play_sub", "Opens the video paused: move to the picture you want and press A"),
                Hidden = item.Parts.Count == 0,
                Activate = () => host.PlayToPickFrame(item, wide),
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.cover_frame", "A frame of the video"),
                Detail = item.InProgress ? VideoText.F("vid.cover_frame_at", "Where you stopped ({0})", VideoEngine.FormatTime(item.ResumeMs)) : VideoText.T("vid.cover_frame_sub", "A picture from a fifth of the way in · in the player: More → Use this frame"),
                Hidden = item.Parts.All(p => p.Source == SourceKind.Drive),
                Activate = async () =>
                {
                    host.Toast(VideoText.T("vid.frame_taking", "Taking a picture of the video…"));
                    bool ok = await Lib.Metadata.FrameCoverAsync(item, item.InProgress && item.ResumePart == 0 ? (long?)item.ResumeMs : null, wide, byHand: true);
                    if (!ok)
                    {
                        host.Toast(VideoText.T("vid.frame_failed", "The video could not be read for a picture"));
                        return;
                    }
                    item.Scraped = true;
                    Lib.Save();
                    Refresh();
                    host.Toast(VideoText.T("vid.cover_set", "Picture changed"));
                },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.artist_backdrop", "The artist's background picture"),
                Detail = item.Artist,
                Hidden = !wide || string.IsNullOrWhiteSpace(item.Artist) || !host.IsMusicApp,
                Activate = async () =>
                {
                    host.Toast(VideoText.T("vid.downloading", "Downloading…"));
                    string? file = await host.ArtistBackdropAsync(item.Artist!);
                    if (file == null)
                    {
                        host.Toast(VideoText.F("vid.artist_backdrop_none", "No background picture for {0}", item.Artist!));
                        return;
                    }
                    SetPicture(item, file, wide: true);
                },
            },
            MenuEntry.Act(VideoText.T("vid.cover_remove", "Remove the picture"), () =>
            {
                if (wide) item.Fanart = null; else { item.Poster = null; item.PosterIsFrame = false; }
                Lib.Save();
                Refresh();
            }),
        }, back ?? (() => VideoOptions(item)));
    }

    /// <summary>A TV show's or an anime's own cover or backdrop (the tile of the show; downloads never replace one chosen here).</summary>
    private void ChooseShowPicture(string showKey, bool wide, Action back, int? season = null)
    {
        VideoItem? sample = Lib.Items.FirstOrDefault(i => string.Equals(i.Show, showKey, StringComparison.OrdinalIgnoreCase) && (season == null || (i.Season ?? 0) == season));
        if (sample == null) return;
        VideoShow show = Lib.GetOrAddShow(showKey);
        string name = !string.IsNullOrWhiteSpace(show.DisplayName) ? show.DisplayName! : showKey;
        string query = season is int sn ? name + " " + SeasonName(show, sn) : name + (show.Year != null && S.SearchWithYear ? " " + show.Year : "");
        string what = wide ? VideoText.T("vid.backdrop", "backdrop") : VideoText.T("vid.cover", "cover");
        void Apply(string file)
        {
            if (season is int s && !wide)
            {
                ImageLoader.Forget(show.SeasonPosters.GetValueOrDefault(s));
                show.SeasonPosters[s] = file;
            }
            else if (wide)
            {
                ImageLoader.Forget(show.Fanart);
                show.Fanart = file;
            }
            else
            {
                ImageLoader.Forget(show.Poster);
                show.Poster = file;
            }
            Lib.Save();
            Refresh();
            host.Toast(VideoText.T("vid.cover_set", "Picture changed"));
        }
        Action again = () => ChooseShowPicture(showKey, wide, back, season);
        ShowSub(wide ? VideoText.T("vid.choose_backdrop", "Choose a backdrop") : VideoText.T("vid.choose_cover", "Choose a cover"), new List<MenuEntry>
        {
            MenuEntry.Act(VideoText.F("vid.cover_search", "Search: {0}", query), () => SearchCovers(sample, query, wide, Apply)),
            MenuEntry.Act(VideoText.T("vid.cover_search_other", "Search for something else…"), () =>
                host.ShowTextEntry(VideoText.T("vid.search_for", "Search for"), query, text => { if (text.Trim().Length > 0) SearchCovers(sample, text.Trim(), wide, Apply); })),
            MenuEntry.Act(VideoText.T("vid.cover_file", "Use a picture file…"), () =>
                host.Browse(VideoText.F("vid.cover_file_title", "Choose a picture for the {0}", what), true, file => CopyPicture(sample.Id + "-show", file, wide, Apply), PictureExtensions)),
            new MenuEntry
            {
                Label = VideoText.T("vid.show_cover_episode", "The picture of one of its episodes…"),
                Hidden = wide,
                Activate = () =>
                {
                    List<VideoItem> withPicture = Lib.Items.Where(i => string.Equals(i.Show, showKey, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(i.Poster)
                            && (season == null || (i.Season ?? 0) == season))
                        .OrderBy(i => i.Season ?? 0).ThenBy(i => i.Episode ?? 0).ToList();
                    if (withPicture.Count == 0)
                    {
                        host.Toast(VideoText.T("vid.cover_none_here", "None of its episodes has a picture"));
                        return;
                    }
                    ShowSub(VideoText.T("vid.show_cover_episode", "The picture of one of its episodes…").TrimEnd('…'),
                        withPicture.Select(ep => MenuEntry.Act(ep.DisplayTitle, () => Apply(ep.Poster!))).ToList(), again);
                },
            },
            MenuEntry.Act(VideoText.T("vid.cover_remove", "Remove the picture"), () =>
            {
                if (season is int s && !wide) show.SeasonPosters.Remove(s);
                else if (wide) show.Fanart = null; else show.Poster = null;
                Lib.Save();
                Refresh();
            }, VideoText.T("vid.show_cover_remove_sub", "Back to an episode's picture (a new download fills it again)")),
        }, back);
    }

    /// <summary>A picture file copied into the app's pictures folder, then used.</summary>
    private void CopyPicture(string id, string file, bool wide, Action<string> apply)
    {
        try
        {
            Directory.CreateDirectory(VideoLibrary.ArtDir);
            string copy = Path.Combine(VideoLibrary.ArtDir, id + (wide ? "-fanart-" : "-poster-") + DateTime.Now.Ticks + Path.GetExtension(file));
            File.Copy(file, copy, true);
            apply(copy);
        }
        catch (Exception ex)
        {
            host.Toast(ex.Message);
        }
    }

    private async void SearchCovers(VideoItem item, string query, bool wide, Action<string>? apply = null)
    {
        host.Toast(VideoText.T("vid.searching", "Searching…"));
        List<CoverResult> found;
        try { found = await CoverSearch.SearchAsync(Lib, item, query, wide); }
        catch { found = new List<CoverResult>(); }
        if (found.Count == 0)
        {
            host.Toast(VideoText.T("vid.cover_none", "No pictures found. Try other words."));
            return;
        }

        // the small pictures, in parallel (the slow sites do not hold up the others)
        string tempDir = Path.Combine(VideoLibrary.ArtDir, "search");
        Directory.CreateDirectory(tempDir);
        List<Task<(CoverResult Result, BitmapSource Image)?>> loads = found.Select(r => LoadThumbAsync(r, wide)).ToList();
        List<(CoverResult Item1, BitmapSource Item2)> results = (await Task.WhenAll(loads))
            .Where(x => x != null).Select(x => (x!.Value.Result, x.Value.Image)).ToList();
        if (results.Count == 0)
        {
            host.Toast(VideoText.T("vid.cover_none", "No pictures found. Try other words."));
            return;
        }
        host.ShowImageChoice(wide ? VideoText.T("vid.choose_backdrop", "Choose a backdrop") : VideoText.T("vid.choose_cover", "Choose a cover"),
            results.Select(x => (x.Item1.Source + " · " + x.Item1.Label, x.Item2)).ToList(), async index =>
            {
                if (index < 0 || index >= results.Count) return;
                host.Toast(VideoText.T("vid.downloading", "Downloading…"));
                CoverResult pick = results[index].Item1;
                string? file = await MetadataService.DownloadAsync(pick.FullUrl, item.Id + (wide ? "-fanart-" : "-poster-") + DateTime.Now.Ticks, CancellationToken.None)
                    ?? await MetadataService.DownloadAsync(pick.ThumbUrl, item.Id + (wide ? "-fanart-" : "-poster-") + DateTime.Now.Ticks, CancellationToken.None);
                if (file == null)
                {
                    host.Toast(VideoText.T("vid.cover_failed", "The picture could not be downloaded"));
                    return;
                }
                if (apply != null) apply(file);
                else SetPicture(item, file, wide);
            }, wide);
    }

    private static async Task<(CoverResult Result, BitmapSource Image)?> LoadThumbAsync(CoverResult r, bool wide)
    {
        string? file = await MetadataService.DownloadAsync(r.ThumbUrl, "search/" + VideoLibrary.MakeId(r.ThumbUrl), CancellationToken.None);
        if (file == null) return null;
        BitmapSource? image = await Task.Run(() => ImageLoader.Load(file, wide ? 480 : 260));
        if (image == null) return null;
        return (r, image);
    }

    private void UsePicture(VideoItem item, string file, bool wide, bool quiet = false)
    {
        try
        {
            Directory.CreateDirectory(VideoLibrary.ArtDir);
            string copy = Path.Combine(VideoLibrary.ArtDir, item.Id + (wide ? "-fanart-" : "-poster-") + DateTime.Now.Ticks + Path.GetExtension(file));
            File.Copy(file, copy, true);
            SetPicture(item, copy, wide, quiet);
        }
        catch (Exception ex)
        {
            host.Toast(ex.Message);
        }
    }

    /// <summary>
    /// Deletes what was downloaded or written about the videos: keeping the title and artist you set, or everything (back to
    /// what the file name says). A backup is made first; afterwards the information can be looked up again (or not).
    /// </summary>
    private void ForgetMenu(List<VideoItem> videos, Action back)
    {
        void Run(bool keepEdits, bool lookAgain)
        {
            Lib.Backup("before-deleting-information");
            foreach (VideoItem v in videos) Lib.ForgetInformation(v, keepEdits);
            Refresh();
            host.Toast(VideoText.F("vid.forgot", "Information deleted from {0} videos · a backup was saved", videos.Count));
            if (lookAgain) _ = Lib.Metadata.ScrapeMissingAsync();
            else foreach (VideoItem v in videos) v.Scraped = true;   // nothing is looked up again by itself
            Lib.Save();
        }
        ShowSub(VideoText.T("vid.forget", "Delete the information…").TrimEnd('…'), new List<MenuEntry>
        {
            MenuEntry.Act((Music ? VideoText.T("vid.forget_keep", "Delete it, keep the title and artist") : VideoText.T("vid.forget_keep_movies", "Delete it, keep the title")), () => Run(true, false)),
            MenuEntry.Act(VideoText.T("vid.forget_all", "Delete everything (back to the file name)"), () => Run(false, false)),
            MenuEntry.Act(VideoText.T("vid.forget_again", "Delete it and look it up again"), () => Run(true, true)),
        }, back);
    }

    /// <summary>A name with letters a romanization is made for (Japanese, Korean, Chinese, Cyrillic...).</summary>
    private static bool NeedsRoman(string name) => name.Any(c => c > 0x2E7F || (c >= 0x0400 && c <= 0x04FF) || (c >= 0x0370 && c <= 0x03FF));

    /// <summary>
    /// Another video's cover (or backdrop) for this one: the same artist's videos first, then all the others by name.
    /// The picture is copied, so changing the other one later doesn't change this one.
    /// </summary>
    private void PickOtherCover(VideoItem item, bool wide, Action back, string filter = "") => PickOtherCover(new List<VideoItem> { item }, wide, back, filter);

    /// <summary>Another video's cover (or backdrop) for these videos (one or several); the picture is copied for each.</summary>
    private void PickOtherCover(List<VideoItem> items, bool wide, Action back, string filter = "")
    {
        string? Pic(VideoItem v) => wide ? v.Fanart : v.Poster;
        HashSet<string> ids = new(items.Select(i => i.Id));
        string? artist = items.Select(i => i.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? items[0].Artist : null;
        string[] words = filter.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<VideoItem> others = Lib.Items.Where(v => !ids.Contains(v.Id) && Pic(v) is string f && File.Exists(f))
            .Where(v => words.Length == 0 || words.All(w => (v.DisplayTitle + " " + v.Artist + " " + (v.Artist != null ? Roman(v.Artist) : "")).ToLowerInvariant().Contains(w)))
            .OrderBy(v => artist != null && string.Equals(v.Artist, artist, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(v => v.Artist ?? "", StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(v => v.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act("🔍  " + (filter.Length > 0 ? VideoText.F("vid.search_heading", "Search: {0}", filter) : VideoText.T("vid.search", "Search")),
                () => host.ShowTextEntry(VideoText.T("vid.search", "Search"), filter, text => PickOtherCover(items, wide, back, text.Trim()))),
        };
        foreach (VideoItem v in others.Take(500))
        {
            VideoItem other = v;
            string label = (other.Artist != null ? other.Artist + " – " : "") + other.DisplayTitle;
            rows.Add(MenuEntry.Act(label, () =>
            {
                foreach (VideoItem item in items) UsePicture(item, Pic(other)!, wide, quiet: items.Count > 1);
                if (items.Count > 1) host.Toast(VideoText.F("vid.covers_set_n", "Picture changed for {0} videos", items.Count));
            }, KindName(other.EffectiveKind)));
        }
        ShowSub(wide ? VideoText.T("vid.cover_other_wide", "The backdrop of another video…").TrimEnd('…') : VideoText.T("vid.cover_other", "The cover of another video…").TrimEnd('…'), rows, back, rows.Count > 1 ? 1 : 0);
    }

    /// <summary>
    /// The cover (or backdrop) of several videos at once: one picture file for all, a frame of each video, another video's
    /// picture, looked up again, or removed.
    /// </summary>
    private void CoverMany(List<VideoItem> videos, bool wide, Action back)
    {
        Action here = () => CoverMany(videos, wide, back);
        string what = wide ? VideoText.T("vid.backdrop", "backdrop") : VideoText.T("vid.cover", "cover");
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.cover_file", "Use a picture file…"), () =>
                host.Browse(VideoText.F("vid.cover_file_title", "Choose a picture for the {0}", what), true, file =>
                {
                    foreach (VideoItem v in videos) UsePicture(v, file, wide, quiet: true);
                    host.Toast(VideoText.F("vid.covers_set_n", "Picture changed for {0} videos", videos.Count));
                }, PictureExtensions), VideoText.T("vid.covers_same", "The same picture for all of them")),
            MenuEntry.Act(VideoText.T("vid.covers_frame", "A frame of each video"), async () =>
            {
                int done = 0, failed = 0;
                foreach (VideoItem v in videos.Where(v => v.Parts.Count > 0 && v.Parts.All(p => p.Source != SourceKind.Drive)))
                {
                    host.Toast(VideoText.F("vid.covers_frame_progress", "Taking pictures… {0}/{1}", done + failed + 1, videos.Count));
                    if (await Lib.Metadata.FrameCoverAsync(v, null, wide, byHand: true)) done++;
                    else failed++;
                }
                Lib.Save();
                Refresh();
                host.Toast(VideoText.F("vid.covers_frame_done", "{0} pictures taken, {1} videos could not be read", done, failed));
            }, VideoText.T("vid.cover_frame_sub2", "A picture from a fifth of the way into each one")),
            MenuEntry.Act(wide ? VideoText.T("vid.cover_other_wide", "The backdrop of another video…") : VideoText.T("vid.cover_other", "The cover of another video…"),
                () => PickOtherCover(videos, wide, here)),
            MenuEntry.Act(VideoText.T("vid.covers_again", "Look for them again"), () =>
            {
                foreach (VideoItem v in videos)
                {
                    if (wide) v.Fanart = null;
                    else { v.Poster = null; v.PosterIsFrame = false; v.FrameTried = false; }
                    v.Scraped = false;
                    v.Locked = false;
                }
                Lib.Save();
                Refresh();
                host.Toast(VideoText.T("vid.getting_info", "Getting information…"));
                _ = Lib.Metadata.ScrapeMissingAsync();
            }, VideoText.T("vid.covers_again_sub", "From the picture sites, in your order")),
            MenuEntry.Act(VideoText.T("vid.cover_remove", "Remove the picture"), () =>
            {
                foreach (VideoItem v in videos)
                {
                    if (wide) v.Fanart = null;
                    else { v.Poster = null; v.PosterIsFrame = false; v.FrameTried = true; }   // (no automatic frame either)
                }
                Lib.Save();
                Refresh();
            }),
        };
        ShowSub(VideoText.F(wide ? "vid.backdrops_n" : "vid.covers_n", wide ? "Backdrop of {0} videos" : "Cover of {0} videos", videos.Count), rows, back);
    }

    /// <summary>
    /// The picture on an artist's tile (when the videos are grouped by artist): a file, the music library's photo of the
    /// artist, one of its videos' covers, or automatic (the downloaded photo, or the first video's cover).
    /// </summary>
    private void ArtistPictureMenu(string artist, Action back)
    {
        Action here = () => ArtistPictureMenu(artist, back);
        void Use(string? file)
        {
            VideoArtist info = Lib.GetOrAddArtist(artist);
            ImageLoader.Forget(info.Thumb);
            info.Thumb = file;
            info.Scraped = file != null;   // chosen: a search doesn't replace it; automatic: the photo can be looked up again
            Lib.Save();
            Refresh();
            host.Toast(VideoText.T("vid.cover_set", "Picture changed"));
        }
        List<VideoItem> videos = Lib.Items.Where(i => string.Equals(ArtistOf(i), artist, StringComparison.OrdinalIgnoreCase) && i.Poster is string p && File.Exists(p)).ToList();
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.cover_file", "Use a picture file…"), () =>
                host.Browse(VideoText.T("vid.artist_picture", "Artist picture…").TrimEnd('…'), true, file =>
                {
                    try
                    {
                        Directory.CreateDirectory(VideoLibrary.ArtDir);
                        string copy = Path.Combine(VideoLibrary.ArtDir, "artist-" + VideoLibrary.MakeId(artist) + "-" + DateTime.Now.Ticks + Path.GetExtension(file));
                        File.Copy(file, copy, true);
                        Use(copy);
                    }
                    catch (Exception ex) { host.Toast(ex.Message); }
                }, PictureExtensions)),
            new MenuEntry
            {
                Label = VideoText.T("vid.artist_picture_music", "The music library's photo of the artist"), Hidden = !host.IsMusicApp,
                Activate = async () =>
                {
                    host.Toast(VideoText.T("vid.downloading", "Downloading…"));
                    string? file = await host.ArtistThumbAsync(artist);
                    if (file == null) host.Toast(VideoText.F("vid.artist_picture_none", "No photo of {0}", artist));
                    else Use(file);
                },
            },
        };
        foreach (VideoItem v in videos.Take(40))
        {
            VideoItem video = v;
            rows.Add(MenuEntry.Act(VideoText.F("vid.artist_picture_of", "The cover of {0}", video.DisplayTitle), () => Use(video.Poster)));
        }
        rows.Add(MenuEntry.Act(VideoText.T("vid.artist_picture_reset", "Automatic"), () => Use(null), VideoText.T("vid.artist_picture_auto", "A video's cover")));
        ShowSub(VideoText.F("vid.artist_picture_title", "Picture for {0}", artist), rows, back);
    }

    private void SetPicture(VideoItem item, string file, bool wide, bool quiet = false)
    {
        if (wide)
        {
            ImageLoader.Forget(item.Fanart);
            item.Fanart = file;
        }
        else
        {
            ImageLoader.Forget(item.Poster);
            item.Poster = file;
            item.PosterIsFrame = false;   // chosen by hand: a search never replaces it
        }
        item.Scraped = true;
        Lib.Save();
        Refresh();
        if (!quiet) host.Toast(VideoText.T("vid.cover_set", "Picture changed"));
    }

    /// <summary>
    /// Picks a video to join with this one (the same artist, show or folder first). The two become one entry (a set);
    /// opening it lists them so either can be played. A video already in a set brings the other one into it.
    /// </summary>
    private void JoinWith(VideoItem? item, Action? back = null)
    {
        if (item == null) return;
        string artist = ArtistOf(item);
        int Closeness(VideoItem other)
        {
            int score = 0;
            if (artist.Length > 0 && ArtistOf(other).Equals(artist, StringComparison.OrdinalIgnoreCase)) score += 4;
            if (item.Show != null && string.Equals(other.Show, item.Show, StringComparison.OrdinalIgnoreCase)) score += 4;
            if (other.Folder.Equals(item.Folder, StringComparison.OrdinalIgnoreCase)) score += 3;
            if (other.EffectiveKind == item.EffectiveKind) score += 1;
            string a = item.Title.ToLowerInvariant(), b = other.Title.ToLowerInvariant();
            if (a.Length > 3 && b.Length > 3 && (a.StartsWith(b[..Math.Min(4, b.Length)]) || b.StartsWith(a[..Math.Min(4, a.Length)]))) score += 2;
            return score;
        }
        List<VideoItem> candidates = Lib.Items
            .Where(o => o != item && !o.Missing && (item.SetName == null || !string.Equals(o.SetName, item.SetName, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(Closeness).ThenBy(o => o.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)
            .Take(300).ToList();
        if (candidates.Count == 0)
        {
            host.Toast(VideoText.T("vid.join_none", "There are no other videos to join"));
            return;
        }
        ShowSub(VideoText.F("vid.join_with", "Join \"{0}\" with…", item.DisplayTitle), candidates.Select(o => MenuEntry.Act(o.DisplayTitle, () =>
        {
            string name = Lib.Join(item, o);
            host.Toast(VideoText.F("vid.joined", "Joined in \"{0}\"", name));
        }, (o.SetName != null ? "▣ " + o.SetName + "  ·  " : "") + KindName(o.EffectiveKind) + "  ·  " + Path.GetFileName(o.Parts[0].Path.TrimEnd('\\')))).ToList(),
            back ?? (() => VideoOptions(item)));
    }

    private void UnlinkSongs(VideoItem item, Action back)
    {
        ShowSub(VideoText.T("vid.unlink_song", "Remove a linked song"), item.Songs.Select(link => MenuEntry.Act(link.Label, () =>
        {
            Lib.SetSongs(item, item.Songs.Where(x => x != link).ToList());
            host.Toast(VideoText.T("vid.unlinked", "Link removed"));
        })).ToList(), back);
    }

    private void ShowInfo(VideoItem item, Action back)
    {
        List<MenuEntry> rows = new();
        void Row(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add(new MenuEntry { Label = label, Detail = value });
        }
        Row(VideoText.T("vid.i_title", "Title"), item.DisplayTitle);
        Row(VideoText.T("vid.i_tagline", "Tagline"), item.Tagline);
        Row(VideoText.T("vid.i_plot", "Plot"), item.Plot);
        Row(VideoText.T("vid.i_genres", "Genres"), string.Join(", ", item.Genres));
        Row(VideoText.T("vid.i_director", "Director"), item.Director);
        Row(VideoText.T("vid.i_cast", "Cast"), string.Join(", ", item.Cast.Take(8)));
        Row(VideoText.T("vid.i_collection", "Collection"), item.Collection);
        Row(VideoText.T("vid.i_rating", "Rating"), item.Rating?.ToString("0.0") + (item.RatingSource != null ? " (" + item.RatingSource + ")" : ""));
        Row(VideoText.T("vid.i_source", "Information from"), item.MetaSource);
        Row("IMDb / TMDB", string.Join("  ", new[] { item.ImdbId, item.TmdbId }.Where(x => x != null)));
        for (int p = 0; p < item.Parts.Count; p++) Row(item.Parts[p].Label, item.Parts[p].Path);
        Row(VideoText.T("vid.i_played", "Played"), item.PlayCount > 0 ? item.PlayCount + "×" + (item.LastPlayed != null ? ", " + item.LastPlayed.Value.ToString("g") : "") : null);
        Row(VideoText.T("vid.i_artist", "Artist"), item.Artist);
        Row(VideoText.T("vid.i_songs", "Linked songs"), string.Join(", ", item.Songs.Select(x => x.Label)));
        ShowSub(item.DisplayTitle, rows, back);
    }

    private void EditTags(VideoItem item)
    {
        List<MenuEntry> rows = Lib.AllTags().Select(tag => new MenuEntry
        {
            Label = tag,
            Selected = item.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase),
            Activate = () =>
            {
                List<string> now = item.Tags.ToList();
                if (now.RemoveAll(x => x.Equals(tag, StringComparison.OrdinalIgnoreCase)) == 0) now.Add(tag);
                Lib.SetTags(item, now);
                EditTagsRefresh(item);
            },
        }).ToList();
        rows.Add(MenuEntry.Act(VideoText.T("vid.new_category", "New category…"), () => host.ShowTextEntry(VideoText.T("vid.new_category", "New category"), "", text =>
        {
            if (text.Trim().Length == 0) return;
            Lib.SetTags(item, item.Tags.Append(text.Trim()));
            host.Toast(VideoText.F("vid.added_to", "Added to {0}", text.Trim()));
        })));
        host.ShowMenu(VideoText.T("vid.categories", "Categories"), rows);
    }

    private void EditTagsRefresh(VideoItem item)
    {
        // the menu re-reads the "Selected" marks when it is opened again; a toast confirms the change now
        host.Toast(item.Tags.Count == 0 ? VideoText.T("vid.no_categories", "No categories") : string.Join(", ", item.Tags));
    }

    /// <summary>
    /// Fix the match: search by the translated name, by the original one, or by anything typed. The names come from the
    /// sites (a show's name in English and in its own language) or from the file ("幻之光 (Maborosi)").
    /// </summary>
    private void FixMatch(VideoItem item, bool tv)
    {
        VideoShow? show = tv && item.Show != null ? Lib.ShowOf(item) : null;
        string folderName = tv ? item.Show ?? item.Title : item.Title;
        string translated = tv ? show?.DisplayName ?? Lib.Metadata.TranslatedName(folderName) : Lib.Metadata.TranslatedName(item.Title, item.Folder);
        string original = tv ? show?.OriginalName ?? folderName : item.OriginalTitle ?? item.Title;
        string year = !tv && item.Year != null && S.SearchWithYear ? " " + item.Year : "";
        List<string> names = new() { translated + year };
        if (!string.Equals(original, translated, StringComparison.OrdinalIgnoreCase)) names.Add(original + year);
        if (!names.Any(n => string.Equals(n, folderName + year, StringComparison.OrdinalIgnoreCase))) names.Add(folderName + year);
        if (S.SearchTranslated == false && names.Count > 1) names.Reverse();   // the setting decides which comes first
        List<MenuEntry> rows = names.Select(n => MenuEntry.Act(VideoText.F("vid.cover_search", "Search: {0}", n), () => RunMatchSearch(item, tv, n))).ToList();
        rows.Add(MenuEntry.Act(VideoText.T("vid.cover_search_other", "Search for something else…"), () =>
            host.ShowTextEntry(VideoText.T("vid.search_for", "Search for"), names[0], text => RunMatchSearch(item, tv, text))));
        host.ShowMenu(tv ? VideoText.T("vid.fix_match", "Fix the match (wrong show)") : VideoText.T("vid.fix_match_movie", "Fix the match (wrong movie)"), rows);
    }

    private void RunMatchSearch(VideoItem item, bool tv, string query)
    {
        Action<string> run = async text =>
        {
            text = text.Trim();
            if (text.Length == 0) return;
            int? year = null;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(text, @"\b(19|20)\d{2}$");
            if (m.Success && !tv)
            {
                year = int.Parse(m.Value);
                text = text[..m.Index].Trim();
            }
            host.Toast(VideoText.T("vid.searching", "Searching…"));
            List<MatchCandidate> found = await Lib.Metadata.SearchAsync(text, year, tv);
            if (found.Count == 0)
            {
                host.Toast(VideoText.T("vid.nothing_found", "Nothing found. Without TMDB / OMDb keys only TVmaze (shows) and Wikipedia are searched."));
                return;
            }
            host.ShowMenu(VideoText.T("vid.which_one", "Which one is it?"), found.Select(c => MenuEntry.Act(c.Label, async () =>
            {
                host.Toast(VideoText.T("vid.getting_info", "Getting information…"));
                await Lib.Metadata.ApplyAsync(item, c);
                ImageLoader.Forget(item.Poster);
                Refresh();
            }, (c.Source + (c.Overview != null ? " · " + Short(c.Overview, 110) : "")))).ToList());
        };
        run(query);
    }

    private static void OpenInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true })?.Dispose(); }
        catch { /* ignore */ }
    }

    // ================================================================ library menu and settings

    /// <summary>
    /// The view options (the player's "view options" button, like the music library): how the videos are shown and
    /// ordered, searching, and the library's folders and settings.
    /// </summary>
    public void ViewOptions()
    {
        fromSettings = false;   // opened from the Videos page: its own menus again
        string[] sorts = Music
            ? new[] { "title", "artist", "year", "added", "played" }
            : new[] { "title", "year", "added", "rating", "played" };
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.search", "Search…"), OpenSearch, query.Length > 0 ? query : null),
            new MenuEntry
            {
                Label = VideoText.T("vid.sort", "Sort by"),
                Value = () => SortName(S.Sort),
                KeepOpen = true,
                Change = d =>
                {
                    int i = Array.IndexOf(sorts, S.Sort);
                    S.Sort = sorts[((i < 0 ? 0 : i) + d + sorts.Length) % sorts.Length];
                    Lib.SaveSettings();
                    Refresh();
                },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.group_artist", "Group by artist"),
                Hidden = !Music,
                Value = () => OnOff(S.GroupByArtist),
                KeepOpen = true,
                Change = _ => { S.GroupByArtist = !S.GroupByArtist; Lib.SaveSettings(); Refresh(); },
                Activate = () => { S.GroupByArtist = !S.GroupByArtist; Lib.SaveSettings(); Refresh(); },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.view", "View"),
                Value = () => S.LibraryView == "list" ? VideoText.T("vid.view_list", "List") : VideoText.T("vid.view_posters", "Posters"),
                KeepOpen = true,
                Change = _ => { S.LibraryView = S.LibraryView == "list" ? "posters" : "list"; Lib.SaveSettings(); Refresh(); },
                Activate = () => { S.LibraryView = S.LibraryView == "list" ? "posters" : "list"; Lib.SaveSettings(); Refresh(); },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.hide_watched", "Hide watched"),
                Value = () => OnOff(hideWatched),
                KeepOpen = true,
                Change = _ => { hideWatched = !hideWatched; Refresh(); },
                Activate = () => { hideWatched = !hideWatched; Refresh(); },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.artist_shape", "Artists' pictures"), Hidden = !Music,
                Value = () => ArtistShapeName(S.ArtistShape),
                KeepOpen = true,
                Change = d =>
                {
                    int i = Array.IndexOf(ArtistShapes, S.ArtistShape);
                    S.ArtistShape = ArtistShapes[((i < 0 ? 0 : i) + d + ArtistShapes.Length) % ArtistShapes.Length];
                    Lib.SaveSettings();
                    Refresh();
                },
                Activate = () =>
                {
                    int i = Array.IndexOf(ArtistShapes, S.ArtistShape);
                    S.ArtistShape = ArtistShapes[((i < 0 ? 0 : i) + 1) % ArtistShapes.Length];
                    Lib.SaveSettings();
                    Refresh();
                },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.video_shape", "Videos' pictures"), Hidden = !Music,
                Value = () => ArtistShapeName(S.VideoShape),
                KeepOpen = true,
                Change = d =>
                {
                    int i = Array.IndexOf(ArtistShapes, S.VideoShape);
                    S.VideoShape = ArtistShapes[((i < 0 ? 0 : i) + d + ArtistShapes.Length) % ArtistShapes.Length];
                    Lib.SaveSettings();
                    Refresh();
                },
                Activate = () =>
                {
                    int i = Array.IndexOf(ArtistShapes, S.VideoShape);
                    S.VideoShape = ArtistShapes[((i < 0 ? 0 : i) + 1) % ArtistShapes.Length];
                    Lib.SaveSettings();
                    Refresh();
                },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.poster_size", "Size of the covers"),
                Value = () => PosterSizeName(S.PosterSize),
                KeepOpen = true,
                Change = d => CyclePosterSize(d),
                Activate = () => CyclePosterSize(1),
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.watched_marks", "Watched marks (✓)"),
                Value = () => OnOff(S.WatchedMarks),
                KeepOpen = true,
                Change = _ => { S.WatchedMarks = !S.WatchedMarks; Lib.SaveSettings(); Refresh(); },
                Activate = () => { S.WatchedMarks = !S.WatchedMarks; Lib.SaveSettings(); Refresh(); },
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.only_favorites", "Only favorites (♥)"),
                Value = () => OnOff(onlyFavorites),
                KeepOpen = true,
                Change = _ => { onlyFavorites = !onlyFavorites; Refresh(); },
                Activate = () => { onlyFavorites = !onlyFavorites; Refresh(); },
            },
            TitlesEntry(),
            MenuEntry.Group(VideoText.T("vid.info_fields", "What the information shows"), () => InfoFieldsMenu(ViewOptions), VideoText.T("vid.info_fields_sub", "Year, rating, genres, length...")),
            MenuEntry.Act(VideoText.T("vid.select_several", "Select several…"), () => StartSelecting(grid.Current?.Kind == TileKind.AddFolder ? null : grid.Current)),
            MenuEntry.Act(VideoText.T("vid.library_settings", "Library and settings…").TrimEnd('…') + "…", LibraryAndSettings, VideoText.T("vid.library_settings_sub", "Folders, files, discs in the drive, video settings")),
        };
        host.ShowMenu(VideoText.T("vid.view_options", "View options"), rows.Where(r => !r.Hidden).ToList());
    }

    /// <summary>The folders, scanning and downloading information (a sub-menu of the view options).</summary>
    public void LibraryMenu()
    {
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.add_folder", "Add a video folder"), AddFolder),
            MenuEntry.Act(VideoText.T("vid.folders", "Video folders"), FoldersMenu, string.Join("; ", S.Folders.Take(3).Select(f => f.Label)) + (S.Folders.Count > 3 ? "…" : "")),
            MenuEntry.Act(VideoText.T("vid.why_missing", "Why isn't a file in the library?…"), WhyMissing, VideoText.T("vid.why_missing_sub", "Pick the file: the app says what happened to it")),
            MenuEntry.Act(VideoText.T("vid.rescan", "Look for new videos"), () => { host.Toast(VideoText.T("vid.scanning", "Looking through your folders…")); _ = Lib.ScanAsync(); }),
            MenuEntry.Act(VideoText.T("vid.get_missing", "Download missing information"), () => _ = Lib.Metadata.ScrapeMissingAsync()),
        };
        if (Music && host.CanLinkSongs)
            rows.Add(MenuEntry.Act(VideoText.T("vid.auto_link", "Link videos to songs automatically"), () =>
            {
                int linked = host.AutoLinkSongs(Lib.Items.Where(i => i.Songs.Count == 0 && i.IsMusic).ToList());
                host.Toast(VideoText.F("vid.auto_linked", "{0} videos linked to songs", linked));
            }, VideoText.T("vid.auto_link_sub", "By the artist and title in the file names")));
        ShowSub(VideoText.T("vid.m_library", "Folders and library"), rows, LibraryAndSettings);
    }

    /// <summary>Pick a file the library doesn't show: what the scan did with it (and what to do about it).</summary>
    private void WhyMissing()
    {
        host.Browse(VideoText.T("vid.why_missing", "Why isn't a file in the library?…").TrimEnd('…'), true, file =>
        {
            (string key, string detail) = Lib.Explain(file);
            string[] d = detail.Split('|');
            string answer = key switch
            {
                "found" => VideoText.F("vid.why_found", "It's in the library as \"{0}\" ({1}{2}). Look in that tab, or search for it.", d[0], KindName(Enum.TryParse(d.ElementAtOrDefault(1), out VideoKind k) ? k : VideoKind.Movie), d.ElementAtOrDefault(2) is string a && a.Length > 0 ? ", " + a : ""),
                "part" => VideoText.F("vid.why_part", "It's part {0} of {1} of \"{2}\" (files named Part / Disc are joined). Organize… → Separate its parts makes them separate videos.", d[0], d.ElementAtOrDefault(1) ?? "", d.ElementAtOrDefault(2) ?? ""),
                "outside" => VideoText.T("vid.why_outside", "It isn't inside any of the library's folders. Add its folder (Folders and library → Add a video folder)."),
                "extension" => VideoText.F("vid.why_extension", "Files ending in {0} aren't read as videos.", detail),
                "hidden" => VideoText.T("vid.why_hidden", "The file is hidden (or a system file) in Windows: the scan leaves those out. Untick Hidden in its Properties."),
                "hiddenfolder" => VideoText.F("vid.why_hidden_folder", "It's in a hidden folder (\"{0}\"): the scan leaves those out.", detail),
                "sample" => VideoText.T("vid.why_sample", "Its name has \"sample\" and it's small, so it's taken for a preview clip. Rename it."),
                "skipfolder" => VideoText.F("vid.why_skip_folder", "It's inside a \"{0}\" folder, which the scan doesn't open.", detail),
                "unreadable" => VideoText.F("vid.why_unreadable", "It can't be read: {0}", detail),
                "maybeskipped" => VideoText.F("vid.why_maybe_skipped", "Its category may be left out of the scan ({0}: Video settings → Categories). Otherwise, Look for new videos.", detail),
                _ => VideoText.F("vid.why_notyet", "It's in \"{0}\" but wasn't found yet. Choose Look for new videos.", detail),
            };
            // the answer, a line per row (menu rows are one line each)
            List<MenuEntry> rows = new();
            string line = "";
            foreach (string word in answer.Split(' '))
            {
                if (line.Length + word.Length > 56 && line.Length > 0)
                {
                    rows.Add(new MenuEntry { Label = line });
                    line = "";
                }
                line = line.Length == 0 ? word : line + " " + word;
            }
            if (line.Length > 0) rows.Add(new MenuEntry { Label = line });
            rows.Add(MenuEntry.Act(VideoText.T("vid.rescan", "Look for new videos"), () => { host.Toast(VideoText.T("vid.scanning", "Looking through your folders…")); _ = Lib.ScanAsync(); }));
            ShowSub(Path.GetFileName(file), rows, LibraryMenu, rows.Count - 1);
        });
    }

    /// <summary>Searches the videos of this tab (title, artist, show, file name).</summary>
    public void OpenSearch()
    {
        host.ShowTextEntry(VideoText.T("vid.search_videos", "Search videos"), query, text =>
        {
            query = text.Trim();
            tiles = new List<Tile>();
            grid.SetTiles(tiles, 0, false);
            Refresh();
        });
    }

    private static string SortName(string sort) => sort switch
    {
        "year" => VideoText.T("vid.sort_year", "Year"),
        "added" => VideoText.T("vid.sort_added", "Date added"),
        "rating" => VideoText.T("vid.sort_rating", "Rating"),
        "played" => VideoText.T("vid.sort_played", "Last played"),
        "artist" => VideoText.T("vid.sort_artist", "Artist"),
        _ => VideoText.T("vid.sort_title", "Title"),
    };

    private static string OnOff(bool v) => v ? VideoText.T("vid.on", "On") : VideoText.T("vid.off", "Off");

    /// <summary>
    /// "Join folders into one": for a drive with several library folders, one folder that holds them (their common folder,
    /// or one chosen by hand) replaces them. The videos stay exactly as they are.
    /// </summary>
    private void JoinFoldersMenu(Action back)
    {
        List<MenuEntry> rows = new();
        foreach (var drive in S.Folders.GroupBy(f => Path.GetPathRoot(f.Path) ?? "", StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1 && g.Key.Length > 0))
        {
            List<string> folders = drive.Select(f => f.Path).ToList();
            string common = CommonFolder(folders);
            rows.Add(MenuEntry.Act(VideoText.F("vid.join_drive", "{0}  ({1} folders)", drive.Key.TrimEnd('\\'), folders.Count),
                () => JoinPick(folders, common, () => JoinFoldersMenu(back)), VideoText.F("vid.join_into", "Into {0}", common)));
        }
        ShowSub(VideoText.T("vid.join_folders", "Join folders into one…").TrimEnd('…'), rows, back);
    }

    /// <summary>The deepest folder that holds all of these.</summary>
    private static string CommonFolder(IReadOnlyList<string> folders)
    {
        string[][] parts = folders.Select(f => f.TrimEnd('\\').Split('\\')).ToArray();
        int n = 0;
        while (parts.All(p => p.Length > n) && parts.All(p => string.Equals(p[n], parts[0][n], StringComparison.OrdinalIgnoreCase))) n++;
        string common = string.Join("\\", parts[0].Take(Math.Max(1, n)));
        return common.Length == 2 && common[1] == ':' ? common + "\\" : common;
    }

    private void JoinPick(List<string> folders, string common, Action back)
    {
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.F("vid.join_use", "Use {0}", common), () => JoinConfirm(folders, common, back)),
            MenuEntry.Act(VideoText.T("vid.join_other", "Choose another folder…"), () => host.Browse(VideoText.T("vid.join_other", "Choose another folder…").TrimEnd('…'), false, folder =>
                JoinConfirm(folders, folder, back))),
        };
        foreach (string f in folders) rows.Add(new MenuEntry { Label = "  " + f, Detail = FolderKindName(S.Folders.First(x => x.Path == f).Kind), Activate = () => JoinPick(folders, common, back) });
        ShowSub(VideoText.T("vid.join_folders", "Join folders into one…").TrimEnd('…'), rows, back);
    }

    private void JoinConfirm(List<string> folders, string root, Action back)
    {
        string r = root.TrimEnd('\\');
        List<string> inside = folders.Where(f => f.TrimEnd('\\').Equals(r, StringComparison.OrdinalIgnoreCase)
            || f.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase) || r.Length == 2).ToList();
        if (inside.Count < 2)
        {
            host.Toast(VideoText.T("vid.join_folders_none", "That folder doesn't hold two or more of the library's folders"));
            return;
        }
        int videos = Lib.Items.Count(i => inside.Contains(i.Root, StringComparer.OrdinalIgnoreCase));
        ShowSub(VideoText.F("vid.join_q", "Replace {0} folders with {1}?", inside.Count, root), new List<MenuEntry>
        {
            MenuEntry.Act(VideoText.T("vid.join_yes", "Yes, join them"), () =>
            {
                Lib.MergeFolders(inside, root);
                host.Toast(VideoText.F("vid.join_done", "{0} folders joined into {1} · {2} videos kept as they were · looking for new ones…", inside.Count, root, videos));
                _ = Lib.ScanAsync();
                Refresh();
            }, VideoText.T("vid.join_yes_sub", "A backup is made first; every video keeps its category and information")),
        }.Concat(inside.Select(f => new MenuEntry { Label = "  " + f, Activate = () => JoinConfirm(folders, root, back) })).ToList(), back);
    }

    private void FoldersMenu()
    {
        List<MenuEntry> rows = S.Folders.Select(folder => MenuEntry.Act(folder.Label, () =>
            ShowSub(folder.Label, new List<MenuEntry>
            {
                MenuEntry.Act(VideoText.T("vid.folder_rename", "Name it…"), () => host.ShowTextEntry(VideoText.T("vid.folder_rename", "Name it…").TrimEnd('…'), folder.Name ?? Path.GetFileName(folder.Path.TrimEnd('\\')), text =>
                {
                    folder.Name = text.Trim().Length == 0 ? null : text.Trim();   // empty: its path again
                    Lib.SaveSettings();
                    FoldersMenu();
                }), folder.Name != null ? folder.Path : VideoText.T("vid.folder_rename_sub", "A name for this list (the folder itself isn't renamed)")),
                MenuEntry.Act(VideoText.T("vid.folder_kind", "What this folder holds…"), () => AskFolderKind(folder.Path, folder.Kind, kind =>
                {
                    Lib.SetFolderKind(folder.Path, kind);
                    host.Toast(VideoText.T("vid.rescanning", "Reading the folder again…"));
                    _ = Lib.ScanAsync();
                }), FolderKindName(folder.Kind)),
                MenuEntry.Act(VideoText.T("vid.remove_folder", "Remove this folder from the library"), () =>
                {
                    Lib.RemoveFolder(folder.Path);
                    host.Toast(VideoText.T("vid.folder_removed", "Folder removed"));
                }),
                MenuEntry.Act(VideoText.T("vid.open_folder", "Open its folder in Windows"), () => OpenInExplorer(folder.Path)),
            }, FoldersMenu),
            FolderKindName(folder.Kind) + "  ·  " + (Directory.Exists(folder.Path)
                ? VideoText.F("vid.n_videos", "{0} videos", Lib.Items.Count(i => i.Root.Equals(folder.Path, StringComparison.OrdinalIgnoreCase)))
                : VideoText.T("vid.offline", "Not available now")))).ToList();
        rows.Add(MenuEntry.Act(VideoText.T("vid.add_folder", "Add a video folder"), AddFolder));
        if (S.Folders.GroupBy(f => Path.GetPathRoot(f.Path) ?? "", StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            rows.Add(MenuEntry.Act(VideoText.T("vid.join_folders", "Join folders into one…"), () => JoinFoldersMenu(FoldersMenu),
                VideoText.T("vid.join_folders_sub", "Several folders on one drive become one scanned folder; the library stays as it is")));
        ShowSub(VideoText.T("vid.folders", "Video folders"), rows, LibraryMenu);
    }

    public void AddFolder()
    {
        host.Browse(VideoText.T("vid.choose_folder", "Choose a video folder"), false, folder =>
            AskFolderKind(folder, null, kind =>
            {
                Lib.AddFolder(folder, kind);
                host.Toast(VideoText.F("vid.folder_added", "Added {0}. Looking for videos…", folder));
                _ = Lib.ScanAsync();
            }));
    }

    /// <summary>"What is in this folder?": movies, TV shows or anime (Media Center); music videos, live performances or DVDs (Music Player).</summary>
    private void AskFolderKind(string folder, FolderKind? current, Action<FolderKind> chosen)
    {
        List<MenuEntry> rows = Lib.FolderKinds.Select(k => MenuEntry.Act(FolderKindName(k), () => chosen(k), FolderKindHelp(k), current == k)).ToList();
        host.ShowMenu(VideoText.F("vid.what_in_folder", "What is in {0}?", Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder), rows,
            current != null ? Math.Max(0, Array.IndexOf(Lib.FolderKinds, current.Value)) : 0);
    }

    private static string FolderKindHelp(FolderKind kind) => kind switch
    {
        FolderKind.Movies => VideoText.T("vid.fkh_movies", "Every video is a movie"),
        FolderKind.Shows => VideoText.T("vid.fkh_shows", "\"Show S01E02\", \"Show/Season 1/02\", 第2話, 2화"),
        FolderKind.Anime => VideoText.T("vid.fkh_anime", "\"[Group] Show - 05\"; information from AniList and MyAnimeList"),
        FolderKind.MusicVideos => VideoText.T("vid.fkh_musicvideos", "\"Artist - Title\"; linked to your songs"),
        FolderKind.Live => VideoText.T("vid.fkh_live", "Concerts, TV performances, festival sets"),
        FolderKind.MusicDvd => VideoText.T("vid.fkh_musicdvd", "Concert DVDs and Blu-rays, VIDEO_TS folders, .iso images"),
        _ => VideoText.T("vid.fkh_auto", "Episodes by their names, the rest as movies"),
    };

    private void OpenFile()
    {
        host.Browse(VideoText.T("vid.open_file", "Open a file or disc image"), true, path =>
        {
            VideoItem item = Lib.Items.FirstOrDefault(i => i.Parts.Any(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) ?? VideoLibrary.FromPath(path);
            host.Play(item, Math.Max(0, item.Parts.FindIndex(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase))), -1, false);
        });
    }

    /// <summary>
    /// One kind's sources in order: A turns one on or off, ← → moves it up or down. The first ones are asked first, and the
    /// first picture found is the one taken when information is downloaded.
    /// </summary>
    private void SourceList(string category, int selected)
    {
        List<string> order = S.Sources(category);
        List<MenuEntry> rows = new();
        for (int i = 0; i < order.Count; i++)
        {
            int index = i;
            string id = order[i];
            string? missing = CoverSearch.MissingKey(S, id);
            rows.Add(new MenuEntry
            {
                Label = $"{i + 1}.  {CoverSearch.SourceNames.GetValueOrDefault(id, id)}",
                Value = () => !S.SourceOn(category, id) ? VideoText.T("vid.off", "Off")
                    : missing != null ? VideoText.F("vid.src_needs", "On · needs a {0}", missing) : VideoText.T("vid.on", "On"),
                Activate = () =>
                {
                    string key = category + ":" + id;
                    if (!S.SourcesOff.Remove(key)) S.SourcesOff.Add(key);
                    Lib.SaveSettings();
                    SourceList(category, index);
                },
                Change = d =>
                {
                    int to = Math.Clamp(index + (d < 0 ? -1 : 1), 0, order.Count - 1);
                    if (to == index) return;
                    order.RemoveAt(index);
                    order.Insert(to, id);
                    S.SourceOrder[category] = order;
                    Lib.SaveSettings();
                    SourceList(category, to);
                },
            });
        }
        rows.Add(MenuEntry.Act(VideoText.T("vid.src_reset", "Back to the default order"), () =>
        {
            S.SourceOrder.Remove(category);
            S.SourcesOff.RemoveAll(k => k.StartsWith(category + ":", StringComparison.Ordinal));
            Lib.SaveSettings();
            SourceList(category, 0);
        }));
        ShowSub(CategoryTitle(category) + " · " + VideoText.T("vid.src_help", "A on/off · ← → order"), rows, GroupBack("pictures"), selected);
    }

    /// <summary>A page of the video settings (also shown in the app's Settings screen, under Videos).</summary>
    private static readonly string[] EpisodeLabels = { "sxe", "episode", "e", "ep", "dot" };

    private void CycleSeasonGroups(int d)
    {
        string[] modes = { "several", "always", "off" };
        int i = Math.Max(0, Array.IndexOf(modes, S.SeasonGroups));
        S.SeasonGroups = modes[(i + d + modes.Length) % modes.Length];
        Lib.SaveSettings();
        Refresh();
    }

    private static string EpisodeLabelName(string mode) => mode switch
    {
        "episode" => VideoText.T("vid.eplabel_episode", "Episode 1 - Title"),
        "e" => "E01",
        "ep" => "EP1",
        "dot" => "1.",
        _ => "1x01",
    };

    /// <summary>How an episode is numbered inside its show or season: 1x01, Episode 1 - Title, E01, EP1 or 1.</summary>
    private MenuEntry EpisodeLabelEntry() => new()
    {
        Label = VideoText.T("vid.s_episode_label", "Episode numbers"),
        Hidden = Music,
        KeepOpen = true,
        Value = () => EpisodeLabelName(S.EpisodeLabel),
        Change = d => CycleEpisodeLabel(d),
        Activate = () => CycleEpisodeLabel(1),
    };

    private void CycleEpisodeLabel(int d)
    {
        int i = Math.Max(0, Array.IndexOf(EpisodeLabels, S.EpisodeLabel));
        S.EpisodeLabel = EpisodeLabels[(i + d + EpisodeLabels.Length) % EpisodeLabels.Length];
        Lib.SaveSettings();
        Refresh();
    }

    private static string TitleModeName(string mode) => mode switch
    {
        "original" => VideoText.T("vid.titles_original", "In their own language"),
        "original_translated" => VideoText.T("vid.titles_orig_tr", "Original (translated)"),
        "translated_original" => VideoText.T("vid.titles_tr_orig", "Translated (original)"),
        _ => VideoText.T("vid.titles_translated", "Translated"),
    };

    /// <summary>Titles: translated, in their own language (日本語, 한국어...), or both, as the romanized names of the music player.</summary>
    private MenuEntry TitlesEntry() => new()
    {
        Label = VideoText.T("vid.s_titles", "Titles"),
        Hidden = Music,
        Detail = VideoText.T("vid.s_titles_sub", "千と千尋の神隠し (Spirited Away), Spirited Away (千と千尋の神隠し)..."),
        KeepOpen = true,
        Value = () => TitleModeName(S.Titles),
        Change = d => CycleTitles(d),
        Activate = () => CycleTitles(1),
    };

    private void CycleTitles(int d)
    {
        string[] modes = VideoSettings.TitleModes;
        int i = Math.Max(0, Array.IndexOf(modes, S.Titles));
        S.Titles = modes[(i + d + modes.Length) % modes.Length];
        Lib.SaveSettings();
        Refresh();
    }

    /// <summary>Turns a library tab on or off (Media Center). The last one on stays on.</summary>
    public void SetTabShown(string id, bool on)
    {
        if (on) S.HiddenTabs.Remove(id);
        else if (!S.HiddenTabs.Contains(id) && MovieTabOrder.Count(t => !S.HiddenTabs.Contains(TabId(t))) > 1) S.HiddenTabs.Add(id);
        Lib.SaveSettings();
        if (Inside == null)
        {
            KeepTabValid();
            Refresh();
        }
    }

    public bool TabShown(string id) => !S.HiddenTabs.Contains(id);

    public sealed record SettingsGroup(string Id, string Title, List<MenuEntry> Rows);

    /// <summary>The video settings, page by page.</summary>
    public List<SettingsGroup> SettingsGroups()
    {
        string Key(string k) => k.Length == 0 ? VideoText.T("vid.not_set", "Not set") : k.Length <= 8 ? "••••" : k[..4] + "••••" + k[^4..];
        void EditKey(string title, Func<string> get, Action<string> set) => host.ShowTextEntry(title, get(), text =>
        {
            set(text.Trim());
            Lib.SaveSettings();
            host.Toast(VideoText.T("vid.saved", "Saved"));
        });
        MenuEntry Toggle(string label, Func<bool> get, Action<bool> set, string? detail = null, bool hidden = false) => new()
        {
            Label = label, Detail = detail, Hidden = hidden, Value = () => OnOff(get()), KeepOpen = true,
            Change = _ => { set(!get()); Lib.SaveSettings(); },
            Activate = () => { set(!get()); Lib.SaveSettings(); },
        };
        MenuEntry Lang(string label, Func<string> get, Action<string> set, string empty) => new()
        {
            Label = label, Value = () => get().Length == 0 ? empty : get(),
            Activate = () => host.ShowTextEntry(VideoText.T("vid.s_lang_help", "Language (en, pt, es, ja...)"), get(), t => { set(t.Trim()); Lib.SaveSettings(); }),
        };

        List<SettingsGroup> groups = new();

        // ---- playing
        groups.Add(new SettingsGroup("playback", VideoText.T("vid.g_playback", "Playing videos"), new List<MenuEntry>
        {
            new() { Label = VideoText.T("vid.s_resume_ask", "Ask before resuming"), Value = () => OnOff(S.ResumeAsk), KeepOpen = true,
                Change = _ => { S.ResumeAsk = !S.ResumeAsk; Lib.SaveSettings(); }, Activate = () => { S.ResumeAsk = !S.ResumeAsk; Lib.SaveSettings(); } },
            // a disc: its own menu, or straight to the film
            new() { Label = VideoText.T("vid.s_dvd_menu", "Open the DVD menu"), Value = () => OnOff(S.DvdMenu), KeepOpen = true,
                Change = _ => { S.DvdMenu = !S.DvdMenu; Lib.SaveSettings(); }, Activate = () => { S.DvdMenu = !S.DvdMenu; Lib.SaveSettings(); } },
            Lang(VideoText.T("vid.s_audio_lang", "Preferred audio language"), () => S.AudioLanguage, v => S.AudioLanguage = v, VideoText.T("vid.disc_default", "Disc default")),
            Toggle(VideoText.T("vid.s_hw", "Hardware decoding"), () => S.HardwareDecoding, v => S.HardwareDecoding = v, VideoText.T("vid.s_hw_sub", "Smoother big videos; turn off if the picture breaks up")),
            new() { Label = VideoText.T("vid.s_bg", "Back while a video plays"), KeepOpen = true,
                Detail = Music ? null : VideoText.T("vid.s_bg_sub_movies", "Keeping it playing lets the mini mode show it (hold Back on the home screen)"),
                Value = () => S.KeepPlaying(Lib.Mode) ? VideoText.T("vid.s_bg_keep", "Keeps it playing in the background") : VideoText.T("vid.s_bg_stop", "Stops it"),
                Change = _ => { S.SetKeepPlaying(Lib.Mode, !S.KeepPlaying(Lib.Mode)); Lib.SaveSettings(); },
                Activate = () => { S.SetKeepPlaying(Lib.Mode, !S.KeepPlaying(Lib.Mode)); Lib.SaveSettings(); } },
            new() { Label = VideoText.T("vid.s_bg_picture", "In the background"), KeepOpen = true,
                Value = () => S.MiniVideo ? VideoText.T("vid.bg_picture", "Picture and sound") : VideoText.T("vid.bg_sound", "Sound only"),
                Detail = Music ? VideoText.T("vid.s_bg_picture_sub", "The picture shows in Now Playing and in the mini player")
                    : VideoText.T("vid.s_bg_picture_sub_movies", "The picture shows in the mini mode"),
                Change = _ => { S.MiniVideo = !S.MiniVideo; Lib.SaveSettings(); }, Activate = () => { S.MiniVideo = !S.MiniVideo; Lib.SaveSettings(); } },
        }));

        // ---- discs
        groups.Add(new SettingsGroup("discs", VideoText.T("vid.g_discs", "DVDs and Blu-rays"), new List<MenuEntry>
        {
            new() { Label = VideoText.T("vid.s_disc_start", "When a disc starts"), Value = () => S.DiscStart switch
                {
                    "main" => VideoText.T("vid.s_disc_main", "Play the main movie"),
                    "menu" => VideoText.T("vid.s_disc_menu", "Show the disc menu"),
                    _ => VideoText.T("vid.s_disc_ask", "Simplified menu (choose a part)"),
                },
                KeepOpen = true,
                Change = d =>
                {
                    string[] o = { "menu", "ask", "main" };
                    S.DiscStart = o[(Array.IndexOf(o, S.DiscStart) + d + o.Length) % o.Length];
                    Lib.SaveSettings();
                },
                Activate = () =>
                {
                    string[] o = { "menu", "ask", "main" };
                    S.DiscStart = o[(Array.IndexOf(o, S.DiscStart) + 1) % o.Length];
                    Lib.SaveSettings();
                } },
            new() { Label = VideoText.T("vid.s_min_title", "Hide disc titles shorter than"), Value = () => VideoText.F("vid.seconds", "{0} s", S.MinTitleSeconds),
                Change = d => { S.MinTitleSeconds = Math.Clamp(S.MinTitleSeconds + d * 30, 0, 1800); Lib.SaveSettings(); } },
            Toggle(VideoText.T("vid.s_drives", "Show discs in the drives"), () => S.ScanDrives, v => S.ScanDrives = v),
        }));

        // ---- subtitles
        groups.Add(new SettingsGroup("subtitles", VideoText.T("vid.g_subtitles", "Subtitles"), new List<MenuEntry>
        {
            Lang(VideoText.T("vid.s_sub_lang", "Preferred subtitle language"), () => S.SubtitleLanguage, v => S.SubtitleLanguage = v, VideoText.T("vid.off", "Off")),
            new() { Label = VideoText.T("vid.s_sub_size", "Subtitle size"), Value = () => S.SubtitleScale + "%", Change = d => { S.SubtitleScale = Math.Clamp(S.SubtitleScale + d * 10, 50, 250); Lib.SaveSettings(); } },
            new() { Label = VideoText.T("vid.s_sub_search_lang", "Subtitle search languages"), Value = () => S.SubtitleLanguages,
                Activate = () => host.ShowTextEntry("en, pt-BR, es…", S.SubtitleLanguages, t => { S.SubtitleLanguages = t.Trim(); Lib.SaveSettings(); }) },
            new() { Label = "OpenSubtitles.com API key", Value = () => Key(S.OpenSubtitlesKey),
                Detail = VideoText.T("vid.os_key_sub", "opensubtitles.com (the new site, not .org) → sign in → API consumers → New consumer: its API key"),
                Activate = () => EditKey("OpenSubtitles.com API key", () => S.OpenSubtitlesKey, v => S.OpenSubtitlesKey = v) },
            new() { Label = VideoText.T("vid.s_os_user", "OpenSubtitles.com user (optional)"), Value = () => S.OpenSubtitlesUser.Length == 0 ? VideoText.T("vid.not_set", "Not set") : S.OpenSubtitlesUser,
                Activate = () => EditKey("OpenSubtitles user", () => S.OpenSubtitlesUser, v => S.OpenSubtitlesUser = v) },
            new() { Label = VideoText.T("vid.s_os_password", "OpenSubtitles password"), Value = () => S.OpenSubtitlesPassword.Length == 0 ? VideoText.T("vid.not_set", "Not set") : "••••",
                Activate = () => EditKey("OpenSubtitles password", () => "", v => S.OpenSubtitlesPassword = v) },
        }));

        // ---- information
        groups.Add(new SettingsGroup("info", VideoText.T("vid.g_info", "Information"), new List<MenuEntry>
        {
            Toggle(VideoText.T("vid.s_auto_info", "Download information after a scan"), () => S.AutoScrape, v => S.AutoScrape = v),
            new() { Label = VideoText.T("vid.s_meta_lang", "Information language (TMDB)"), Value = () => S.MetaLanguage, Hidden = Music,
                Activate = () => host.ShowTextEntry("en-US, pt-BR, es-ES…", S.MetaLanguage, t => { if (t.Trim().Length > 0) { S.MetaLanguage = t.Trim(); Lib.SaveSettings(); } }) },
            Toggle(VideoText.T("vid.s_nfo", "Use .nfo files and poster.jpg"), () => S.UseNfo, v => S.UseNfo = v, VideoText.T("vid.s_nfo_sub", "Kodi-style files next to the videos")),
            Toggle("Wikipedia", () => S.UseWikipedia, v => S.UseWikipedia = v, VideoText.T("vid.no_key", "No key needed")),
            Toggle("IMDb", () => S.UseImdb, v => S.UseImdb = v, VideoText.T("vid.imdb_sub", "Its id, year and poster · no key needed (ratings and plots: OMDb)")),
            Toggle("TVmaze", () => S.UseTvmaze, v => S.UseTvmaze = v, VideoText.T("vid.no_key", "No key needed"), hidden: Music),
            Toggle("AniList + MyAnimeList", () => S.UseAniList, v => S.UseAniList = v, VideoText.T("vid.anilist_sub", "Anime and Japanese titles · no key needed"), hidden: Music),
            TitlesEntry(),
            Toggle(VideoText.T("vid.s_search_translated", "Search with translated names"), () => S.SearchTranslated, v => S.SearchTranslated = v,
                VideoText.T("vid.s_search_translated_sub", "幻之光 (Maborosi) is looked up as \"Maborosi\"; shows by the name the sites gave them"), hidden: Music),
            Toggle(VideoText.T("vid.s_search_year", "The year in the searches"), () => S.SearchWithYear, v => S.SearchWithYear = v,
                VideoText.T("vid.s_search_year_sub", "The searches offered for the information and the covers start with \"Title 2015\" (off: just the title)")),
            MenuEntry.Group(VideoText.T("vid.info_fields", "What the information shows"), () => InfoFieldsMenu(() => { }), VideoText.T("vid.info_fields_sub", "Year, rating, genres, length...")),
            new() { Label = VideoText.T("vid.poster_size", "Size of the covers"), Value = () => PosterSizeName(S.PosterSize), KeepOpen = true, Change = d => CyclePosterSize(d), Activate = () => CyclePosterSize(1) },
            Toggle(VideoText.T("vid.s_info_files", "Save the information next to the videos"), () => S.InfoFiles, v => { S.InfoFiles = v; if (v) Lib.Save(); },
                VideoText.T("vid.s_info_files_sub", "A hidden file named after each video: moved or renamed videos keep their information")),
            new() { Label = VideoText.T("vid.s_sources", "Sources in use"), Value = () => Lib.Metadata.SourcesSummary() },
        }));

        // ---- Media Center: TV shows and anime (seasons, how episodes are numbered)
        if (!Music)
        {
            groups.Add(new SettingsGroup("shows", VideoText.T("vid.g_shows", "TV shows and anime"), new List<MenuEntry>
            {
                new MenuEntry
                {
                    Label = VideoText.T("vid.s_group_seasons", "Show the seasons first"), KeepOpen = true,
                    Detail = VideoText.T("vid.s_group_seasons_sub", "Opening a show lists its seasons, each with its own cover and extras"),
                    Value = () => S.SeasonGroups switch
                    {
                        "always" => VideoText.T("vid.seasons_always", "Always (one season too)"),
                        "off" => VideoText.T("vid.seasons_off", "No (the episodes)"),
                        _ => VideoText.T("vid.seasons_several", "When it has several"),
                    },
                    Change = d => CycleSeasonGroups(d),
                    Activate = () => CycleSeasonGroups(1),
                },
                EpisodeLabelEntry(),
            }));
        }

        // ---- Media Center: the library's tabs, each one can be turned off
        if (!Music)
        {
            List<MenuEntry> tabRows = new();
            foreach ((string id, string name) in MovieTabs())
            {
                string tabId = id;
                tabRows.Add(new MenuEntry
                {
                    Label = name, KeepOpen = true,
                    Value = () => OnOff(TabShown(tabId)),
                    Change = _ => SetTabShown(tabId, !TabShown(tabId)),
                    Activate = () => SetTabShown(tabId, !TabShown(tabId)),
                });
            }
            groups.Add(new SettingsGroup("tabs", VideoText.T("vid.g_tabs", "Library tabs"), tabRows));
        }

        // ---- pictures: each kind of video has its own ordered list
        List<MenuEntry> pictures = new();
        foreach (string category in Music ? new[] { "music", "dvd" } : new[] { "movies" })
        {
            string cat = category;
            pictures.Add(MenuEntry.Act(CategoryTitle(cat), () => SourceList(cat, 0),
                string.Join(" · ", S.Sources(cat).Where(id => S.SourceOn(cat, id)).Take(3).Select(id => CoverSearch.SourceNames.GetValueOrDefault(id, id).Split(' ')[0])) + "…"));
        }
        pictures.Add(new MenuEntry
        {
            Label = VideoText.T("vid.s_no_cover", "Videos without a cover"), KeepOpen = true,
            Value = () => S.NoCover == "frame" ? VideoText.T("vid.s_no_cover_frame", "A frame of the video") : VideoText.T("vid.s_no_cover_none", "No picture"),
            Detail = VideoText.T("vid.s_no_cover_sub", "A picture from the video itself, until a real cover is found"),
            Change = _ => ToggleNoCover(),
            Activate = ToggleNoCover,
        });
        void ToggleNoCover()
        {
            S.NoCover = S.NoCover == "frame" ? "none" : "frame";
            Lib.SaveSettings();
            if (S.NoCover == "frame")
            {
                foreach (VideoItem i in Lib.Items) i.FrameTried = false;
                _ = Lib.Metadata.FramesForMissingAsync();
            }
        }
        groups.Add(new SettingsGroup("pictures", VideoText.T("vid.g_pictures", "Picture sources"), pictures));

        // categories: each one can be left out of the scan, or out of the information look-ups
        List<MenuEntry> categories = new();
        VideoKind[] kinds = Music ? new[] { VideoKind.MusicVideo, VideoKind.Live, VideoKind.MusicDvd }
            : new[] { VideoKind.Movie, VideoKind.Episode, VideoKind.Anime, VideoKind.Disc, VideoKind.Other };
        foreach (VideoKind kind in kinds)
        {
            string kn = kind.ToString();
            categories.Add(Toggle(VideoText.F("vid.s_scan_kind", "{0}: in the library", KindName(kind)), () => !S.SkipScanKinds.Contains(kn),
                on => { if (on) S.SkipScanKinds.Remove(kn); else if (!S.SkipScanKinds.Contains(kn)) S.SkipScanKinds.Add(kn); _ = Lib.ScanAsync(scrape: false); },
                VideoText.T("vid.s_scan_kind_sub", "Off: the scan leaves these videos out (their information comes back when it's on again)")));
            categories.Add(Toggle(VideoText.F("vid.s_info_kind", "{0}: look up information", KindName(kind)), () => !S.SkipInfoKinds.Contains(kn),
                on => { if (on) S.SkipInfoKinds.Remove(kn); else if (!S.SkipInfoKinds.Contains(kn)) S.SkipInfoKinds.Add(kn); },
                VideoText.T("vid.s_info_kind_sub", "Off: nothing is downloaded for these (pictures from the video still work)")));
        }
        groups.Add(new SettingsGroup("categories", VideoText.T("vid.g_categories", "Categories"), categories));

        // ---- keys
        groups.Add(new SettingsGroup("keys", VideoText.T("vid.g_keys", "Site keys"), new List<MenuEntry>
        {
            new() { Label = "TMDB", Value = () => Key(S.TmdbKey), Detail = "themoviedb.org → Settings → API (API Key or Read Access Token)",
                Activate = () => host.ShowTextEntry("TMDB API key", S.TmdbKey, async text =>
                {
                    S.TmdbKey = text.Trim();
                    Lib.SaveSettings();
                    host.Toast(await Lib.Metadata.TestTmdbAsync());   // says at once whether TMDB accepts it
                }) },
            new() { Label = "Fanart.tv", Value = () => Key(S.FanartKey), Detail = "fanart.tv/get-an-api-key", Activate = () => EditKey("Fanart.tv API key", () => S.FanartKey, v => S.FanartKey = v) },
            new() { Label = "Discogs", Hidden = !Music, Value = () => Key(S.DiscogsToken), Detail = "discogs.com → Settings → Developers → Generate new token", Activate = () => EditKey("Discogs token", () => S.DiscogsToken, v => S.DiscogsToken = v) },
            new() { Label = "TheAudioDB", Hidden = !Music, Value = () => Key(S.AudioDbKey), Detail = VideoText.T("vid.audiodb_sub", "Artist photos and song details · \"123\" is the free key"),
                Activate = () => EditKey("TheAudioDB API key", () => S.AudioDbKey, v => S.AudioDbKey = v) },
            new() { Label = "OMDb", Hidden = Music, Value = () => Key(S.OmdbKey), Detail = "omdbapi.com/apikey.aspx (IMDb ratings)", Activate = () => EditKey("OMDb API key", () => S.OmdbKey, v => S.OmdbKey = v) },
            new() { Label = "TheTVDB", Value = () => Key(S.TvdbKey), Detail = "thetvdb.com/api-information", Activate = () => EditKey("TheTVDB API key", () => S.TvdbKey, v => S.TvdbKey = v) },
            new() { Label = VideoText.T("vid.tvdb_pin_label", "TheTVDB PIN"), Value = () => Key(S.TvdbPin), Detail = VideoText.T("vid.tvdb_pin", "Only for user-supported keys"),
                Activate = () => EditKey("TheTVDB PIN", () => S.TvdbPin, v => S.TvdbPin = v) },
        }));

        foreach (SettingsGroup g in groups) g.Rows.RemoveAll(r => r.Hidden);
        return groups;
    }

    private static string CategoryTitle(string category) => category switch
    {
        "dvd" => VideoText.T("vid.src_dvd", "DVDs"),
        "music" => VideoText.T("vid.src_music", "Music videos and live"),
        _ => VideoText.T("vid.src_movies", "Movies, shows and anime"),
    };

    /// <summary>The video settings: one page per subject; B goes back a page.</summary>
    public void SettingsMenu() => SettingsMenu(null);

    private void SettingsMenu(Action? back)
    {
        settingsBack = back ?? settingsBack;
        List<MenuEntry> rows = SettingsGroups().Select(g => MenuEntry.Act(g.Title, () => ShowGroup(g.Id))).ToList();
        if (settingsBack != null) ShowSub(VideoText.T("vid.settings_title", "Video settings"), rows, settingsBack);
        else host.ShowMenu(VideoText.T("vid.settings_title", "Video settings"), rows);
    }

    private Action? settingsBack;

    // ---- opened from the app's Settings screen: B there goes straight back to the Settings screen, not up through the
    //      Videos page's own menus (Library and settings → View options), and nothing switches to the Videos page
    private bool fromSettings;

    /// <summary>Opens an artist's page of videos (all its music videos, concerts and DVDs), from the music library.</summary>
    public void OpenArtist(string artist, Action? back = null)
    {
        returnFromArtist = back;
        leaveArtistWhenHidden = false;
        levels.Clear();
        levels.Add(new Level { Tab = Tab.Artists, Kind = TileKind.Artist, Key = artist, Title = artist });
        tiles = new List<Tile>();
        grid.SetTiles(tiles, 0, false);
        Refresh();
        grid.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
    }

    private Action? returnFromArtist;   // B on the artist's videos goes back to the page that opened them
    private bool leaveArtistWhenHidden;

    /// <summary>The page went out of sight after B from an artist's videos: back to the tabs, unseen.</summary>
    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue || !leaveArtistWhenHidden) return;
        leaveArtistWhenHidden = false;
        levels.Clear();
        tiles = new List<Tile>();
        grid.SetTiles(tiles, 0, false);
        Refresh();
    }

    /// <summary>Runs a video setting (or the library menu) from the app's Settings screen.</summary>
    public void RunFromSettings(Action open)
    {
        fromSettings = true;
        open();
    }

    private static void CloseMenu() { }   // B on the top page: the menu closes, the Settings screen is still there

    private Action GroupBack(string id) => fromSettings ? CloseMenu : () => ShowGroup(id);

    private void ShowGroup(string id, int selected = 0)
    {
        SettingsGroup? g = SettingsGroups().FirstOrDefault(x => x.Id == id);
        if (g == null) return;
        ShowSub(g.Title, g.Rows, () => SettingsMenu(null), selected);
    }

    /// <summary>The library, the files and the settings (out of the view options: they have nothing to do with the view).</summary>
    public void LibraryAndSettings()
    {
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.m_library", "Folders and library…"), LibraryMenu, string.Join("; ", S.Folders.Take(2).Select(f => f.Name ?? Path.GetFileName(f.Path.TrimEnd('\\')))) + (S.Folders.Count > 2 ? "…" : "")),
            MenuEntry.Act(VideoText.T("vid.open_file", "Open a file or disc image…"), OpenFile),
        };
        foreach (VideoItem disc in Lib.Items.Where(i => !i.Missing && i.Parts.Any(p => p.Source == SourceKind.Drive)))
            rows.Add(MenuEntry.Act(VideoText.F("vid.play_drive", "Play the disc in {0}", disc.Parts[0].Path.TrimEnd('\\')), () => PlayOrAsk(disc), disc.Title));
        rows.Add(MenuEntry.Act(VideoText.T("vid.kodi", "Import from Kodi…"), KodiMenu, VideoText.T("vid.kodi_sub", "Its information, pictures, watched marks and folders")));
        rows.Add(MenuEntry.Act(VideoText.T("vid.organize_all", "Organize the files…"), () => OrganizeFiles(Lib.Items.Where(i => !i.Missing).ToList(), LibraryAndSettings),
            (Music ? VideoText.T("vid.organize_files_sub", "Move them into folders by category, artist and release") : VideoText.T("vid.organize_files_sub_movies", "Move them into folders by category and title"))));
        rows.Add(MenuEntry.Act(VideoText.T("vid.backups", "Backups of the library…"), BackupsMenu, VideoText.F("vid.n_backups", "{0} saved", Lib.Backups().Count)));
        rows.Add(MenuEntry.Act(VideoText.T("vid.settings", "Video settings…"), () => SettingsMenu(LibraryAndSettings)));
        ShowSub(VideoText.T("vid.library_settings", "Library and settings"), rows, fromSettings ? CloseMenu : ViewOptions);
    }

    // ================================================================ organizing the files

    // where "Organize the files" puts them (kept in the settings):
    //   ""              each video under its own library folder
    //   "drive:<path>"  the same folder on each video's own drive (K:\<path>, D:\<path>...)
    //   "<full path>"   one folder for all of them
    private string OrganizeWhere => S.OrganizeRoot ?? "";

    /// <summary>The folder a video goes under, by the "Where" choice (null: its own library folder).</summary>
    private string? OrganizeBase(VideoItem v)
    {
        string where = OrganizeWhere;
        if (where.Length == 0) return null;
        if (where.StartsWith("drive:", StringComparison.Ordinal))
        {
            string? drive = Path.GetPathRoot(v.Parts[0].Path);
            return string.IsNullOrEmpty(drive) ? null : Path.Combine(drive, where[6..].Trim('\\', '/'));
        }
        return where;
    }

    private string OrganizeWhereLabel()
    {
        string where = OrganizeWhere;
        if (where.Length == 0) return VideoText.T("vid.organize_own", "Each one's library folder");
        if (where.StartsWith("drive:", StringComparison.Ordinal)) return VideoText.F("vid.organize_drive_value", "Each drive: X:\\{0}", where[6..].Trim('\\', '/'));
        return where;
    }

    /// <summary>The "Where" choices: each one's library folder, the same folder on each drive, or one folder for all.</summary>
    private void OrganizeWhereMenu(Action back)
    {
        void Set(string value)
        {
            S.OrganizeRoot = value;
            Lib.SaveSettings();
            back();
        }
        string where = OrganizeWhere;
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.organize_own", "Each one's library folder"), () => Set(""),
                VideoText.T("vid.organize_own_sub", "Each video stays in the folder (and drive) it's in now"), where.Length == 0),
            MenuEntry.Act(VideoText.T("vid.organize_drive", "The same folder on each drive…"), () =>
                host.ShowTextEntry(VideoText.T("vid.organize_drive_q", "Folder on each drive (e.g. Music\\Concerts)"), where.StartsWith("drive:") ? where[6..] : "", text =>
                {
                    string rel = text.Trim().Trim('\\', '/');
                    if (rel.Length >= 2 && rel[1] == ':') rel = rel[2..].Trim('\\', '/');   // "K:\\Music" → "Music"
                    if (rel.Length == 0) return;
                    Set("drive:" + rel);
                }),
                VideoText.T("vid.organize_drive_sub", "A video on K: goes to K:\\folder, one on D: to D:\\folder"), where.StartsWith("drive:")),
            MenuEntry.Act(VideoText.T("vid.organize_one", "One folder for all…"), () => host.Browse(VideoText.T("vid.organize_where", "Where"), false, folder => Set(folder)),
                where.Length > 0 && !where.StartsWith("drive:") ? where : VideoText.T("vid.organize_one_sub", "Everything moves to the same place"), where.Length > 0 && !where.StartsWith("drive:")),
        };
        ShowSub(VideoText.T("vid.organize_where", "Where"), rows, back);
    }

    /// <summary>The category's folder name: the tab's name ("Music videos", "Live", "DVDs", "Movies"...).</summary>
    private string CategoryFolder(VideoItem i) => i.EffectiveKind switch
    {
        VideoKind.MusicVideo => VideoText.T("vid.tab_musicvideos", "Music videos"),
        VideoKind.Live => VideoText.T("vid.tab_live", "Live"),
        VideoKind.MusicDvd => VideoText.T("vid.tab_dvds", "DVDs"),
        VideoKind.Episode => VideoText.T("vid.tab_shows", "TV shows"),
        VideoKind.Anime => VideoText.T("vid.tab_anime", "Anime"),
        VideoKind.Other => VideoText.T("vid.tab_other", "Other videos"),
        _ => Music ? VideoText.T("vid.tab_dvds", "DVDs") : VideoText.T("vid.tab_movies", "Movies"),
    };

    /// <summary>
    /// Moves the videos into folders made from their information (category\artist\release by default; the artist with its
    /// romanization when there is one). Shows where a few of them would go first; nothing moves until "Move them".
    /// </summary>
    private void OrganizeFiles(List<VideoItem> videos, Action back)
    {
        videos = videos.Where(v => v.Parts.Count > 0 && v.Parts.All(p => p.Source != SourceKind.Drive) && !v.Missing).ToList();
        if (videos.Count == 0)
        {
            host.Toast(VideoText.T("vid.organize_nothing", "Nothing to move here"));
            return;
        }
        string pattern = string.IsNullOrWhiteSpace(S.OrganizePattern) ? Organizer.DefaultPattern : S.OrganizePattern;
        Func<string, string?> roman = name => Roman(name);
        // the default layout is planned the smart way (release folders kept whole, artist folders as they're already named)
        HashSet<string> planned = new(videos.Select(v => v.Id), StringComparer.Ordinal);
        List<VideoItem> everything = Lib.Items.ToList();
        bool smart = pattern == Organizer.DefaultPattern;
        List<OrganizeMove> plan = videos.Select(v => smart ? Organizer.PlanSmart(v, OrganizeBase(v), CategoryFolder, roman, planned, everything)
            : Organizer.Plan(v, OrganizeBase(v), pattern, CategoryFolder, roman)).ToList();
        bool InPlace(OrganizeMove m) => string.Equals((m.UnitDir ?? m.Item.Folder).TrimEnd('\\'), m.Target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        int already = plan.Count(InPlace);
        Action here = () => OrganizeFiles(videos, back);

        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.F("vid.organize_go", "Move {0} videos", plan.Count - already), async () =>
            {
                host.Toast(VideoText.T("vid.organize_moving", "Moving the files…"));
                // the new places become library folders when they aren't inside one (so they're scanned too)
                foreach (string root in plan.Select(m => OrganizeBase(m.Item)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!S.Folders.Any(f => root.StartsWith(f.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || root.Equals(f.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                    {
                        Directory.CreateDirectory(root);
                        Lib.AddFolder(root, Lib.FolderKinds.Contains(FolderKind.Auto) ? FolderKind.Auto : FolderKind.MusicDvd);
                    }
                OrganizeResult r = await Organizer.RunAsync(Lib, plan.Where(m => !InPlace(m)).ToList(), text => host.Toast(text));
                StopSelectingQuietly();
                levels.Clear();
                Refresh();
                host.Toast(r.Problems.Count == 0
                    ? VideoText.F("vid.organize_done2", "{0} videos moved · Backups of the library can move them back", r.Moved)
                    : VideoText.F("vid.organize_some", "{0} moved, {1} not: {2}", r.Moved, r.Skipped, r.Problems[0]));
            }, already > 0 ? VideoText.F("vid.organize_already", "{0} are already in place", already) : null),
            new MenuEntry
            {
                Label = VideoText.T("vid.organize_where", "Where"),
                Value = OrganizeWhereLabel,
                Activate = () => OrganizeWhereMenu(here),
            },
            new MenuEntry
            {
                Label = VideoText.T("vid.organize_pattern", "Folders"),
                Value = () => pattern.Replace("{category}", VideoText.T("vid.p_category", "category")).Replace("{artist}", VideoText.T("vid.p_artist", "artist"))
                    .Replace("{release}", VideoText.T("vid.p_release", "release")).Replace("{title}", VideoText.T("vid.p_title", "title")).Replace("{year}", VideoText.T("vid.p_year", "year")).Replace("/", " / "),
                Detail = "{category} {artist} {release} {title} {year}",
                Activate = () => host.ShowTextEntry("{category}/{artist}/{release}", pattern, text =>
                {
                    S.OrganizePattern = text.Trim().Length == 0 ? Organizer.DefaultPattern : text.Trim();
                    Lib.SaveSettings();
                    here();
                }),
            },
        };
        // a few examples of where they go
        // where they go, grouped by folder (a release folder moving whole shows once)
        List<IGrouping<string, OrganizeMove>> byTarget = plan.Where(m => !InPlace(m)).GroupBy(m => m.Relative, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var g in byTarget.Take(8))
            rows.Add(new MenuEntry
            {
                Label = "  " + g.Key,
                Value = () => g.Count() == 1 ? g.First().Item.DisplayTitle : VideoText.F("vid.n_videos", "{0} videos", g.Count()),
                Activate = here,
            });
        if (byTarget.Count > 8) rows.Add(new MenuEntry { Label = "  " + VideoText.F("vid.organize_more", "…and {0} more", byTarget.Count - 8), Activate = here });
        ShowSub(VideoText.F("vid.organize_title", "Organize {0} videos", plan.Count), rows, back);
    }

    private void StopSelectingQuietly()
    {
        selecting = false;
        picked.Clear();
    }

    // ================================================================ Kodi

    /// <summary>
    /// Kodi's library: from Kodi on this PC (its database and its cached pictures), or from a library export (videodb.xml).
    /// Either way the library is backed up first.
    /// </summary>
    private void KodiMenu()
    {
        string? userdata = KodiImport.FindUserdata();
        string? db = userdata != null ? KodiImport.FindDatabase(userdata) : null;
        List<MenuEntry> rows = new();
        if (db != null)
        {
            rows.Add(MenuEntry.Act(VideoText.T("vid.kodi_update", "Update the library with Kodi's"), () => RunKodi(() => KodiImport.ReadDatabase(db), userdata, replace: false),
                VideoText.T("vid.kodi_update_sub", "Matching videos take Kodi's information; Kodi's folders are added")));
            rows.Add(MenuEntry.Act(VideoText.T("vid.kodi_replace", "Replace the library with Kodi's"), () => ConfirmReplace(() => RunKodi(() => KodiImport.ReadDatabase(db), userdata, replace: true)),
                VideoText.T("vid.kodi_replace_sub", "Starts again from Kodi's folders (a backup is made first)")));
        }
        rows.Add(MenuEntry.Act(VideoText.T("vid.kodi_db_file", "Use a Kodi database file…"), () =>
            host.Browse(VideoText.T("vid.kodi_db_file", "Use a Kodi database file…"), true, file =>
            {
                string? data = Path.GetDirectoryName(Path.GetDirectoryName(file));   // userdata/Database/MyVideos.db -> userdata
                RunKodi(() => KodiImport.ReadDatabase(file), data, replace: false);
            }, new[] { ".db" }), db == null ? VideoText.T("vid.kodi_not_found", "Kodi wasn't found on this PC") : Path.GetFileName(db)));
        rows.Add(MenuEntry.Act(VideoText.T("vid.kodi_export", "Use a Kodi library export (videodb.xml)…"), () =>
            host.Browse(VideoText.T("vid.kodi_export", "Use a Kodi library export (videodb.xml)…"), true, file =>
                RunKodi(() => (KodiImport.ReadExport(file), new List<(string, string)>()), Path.GetDirectoryName(file), replace: false), new[] { ".xml" }),
            VideoText.T("vid.kodi_export_sub", "Kodi → Settings → Media → Library → Export library")));
        ShowSub(VideoText.T("vid.kodi_title", "Import from Kodi"), rows, LibraryAndSettings);
    }

    private void ConfirmReplace(Action go) => ShowSub(VideoText.T("vid.kodi_replace_q", "Replace the whole library?"), new List<MenuEntry>
    {
        MenuEntry.Act(VideoText.T("vid.kodi_replace_yes", "Yes, replace it (a backup is made first)"), go),
    }, KodiMenu);

    private async void RunKodi(Func<(List<KodiEntry>, List<(string Path, string Content)>)> read, string? userdata, bool replace)
    {
        host.Toast(VideoText.T("vid.kodi_reading", "Reading Kodi's library…"));
        try
        {
            (List<KodiEntry> entries, List<(string Path, string Content)> folders) = await Task.Run(read);
            if (entries.Count == 0)
            {
                host.Toast(VideoText.T("vid.kodi_empty", "Kodi's library has no videos"));
                return;
            }
            KodiResult r = await KodiImport.ApplyAsync(Lib, entries, folders, userdata, replace, addFolders: true, text => host.Toast(text));
            levels.Clear();
            Refresh();
            host.Toast(VideoText.F("vid.kodi_done", "Kodi: {0} of {1} videos updated, {2} folders added, {3} pictures · backup saved", r.Matched, r.Found, r.FoldersAdded, r.Pictures));
            if (S.AutoScrape) _ = Lib.Metadata.ScrapeMissingAsync();
        }
        catch (Exception ex)
        {
            host.Toast(VideoText.T("vid.kodi_failed", "Kodi's library could not be read") + ": " + ex.Message);
        }
    }

    /// <summary>The library's backups: put one back (the library as it is now is backed up too).</summary>
    private void BackupsMenu()
    {
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(VideoText.T("vid.backup_now", "Back up the library now"), () =>
            {
                Lib.Backup("by-hand");
                host.Toast(VideoText.T("vid.backup_done", "Backup saved"));
                BackupsMenu();
            }),
        };
        foreach (string dir in Lib.Backups().Take(40))
        {
            string d = dir;
            rows.Add(MenuEntry.Act(Path.GetFileName(d), () => BackupPage(d), Organizer.CanUndo(d) ? VideoText.T("vid.backup_has_moves", "Can move the files back") : null));
        }
        if (Lib.Backups().Count > 5)
            rows.Add(MenuEntry.Act(VideoText.T("vid.backup_clean", "Delete all but the 5 newest"), () =>
            {
                foreach (string old in Lib.Backups().Skip(5)) Lib.DeleteBackup(old);
                host.Toast(VideoText.T("vid.backup_deleted", "Backup deleted"));
                BackupsMenu();
            }));
        rows.Add(MenuEntry.Act(VideoText.T("vid.open_backups", "Open the backups folder"), () => OpenInExplorer(VideoLibrary.BackupDir)));
        ShowSub(VideoText.T("vid.backups_title", "Backups of the library"), rows, LibraryAndSettings);
    }

    /// <summary>One backup: put the library back, move the files back (made before organizing), or delete it.</summary>
    private void BackupPage(string d)
    {
        List<MenuEntry> rows = new();
        if (Organizer.CanUndo(d))
        {
            // made before "Organize the files": the files go back to their old folders, and the library with them
            rows.Add(MenuEntry.Act(VideoText.T("vid.backup_undo2", "Move the files back"), async () =>
            {
                host.Toast(VideoText.T("vid.organize_moving", "Moving the files…"));
                (int back, int failed) = await Organizer.UndoAsync(Lib, d);
                levels.Clear();
                Refresh();
                host.Toast(VideoText.F("vid.backup_undone", "{0} moved back to where they were, {1} could not be", back, failed));
            }, VideoText.T("vid.backup_undo_sub", "Before \"Organize the files\": puts the files and the library back")));
        }
        rows.Add(MenuEntry.Act(VideoText.T("vid.backup_restore2", "Put the library back"), () =>
        {
            Lib.Restore(d);
            levels.Clear();
            Refresh();
            host.Toast(VideoText.T("vid.backup_restored", "The library is back as it was"));
        }, Organizer.CanUndo(d) ? VideoText.T("vid.backup_list_only", "Only the library (the files stay where they are)") : null));
        rows.Add(MenuEntry.Act(VideoText.T("vid.backup_delete", "Delete this backup"), () => ShowSub(VideoText.T("vid.backup_delete_q", "Delete this backup?"), new List<MenuEntry>
        {
            MenuEntry.Act(VideoText.T("vid.backup_delete_yes", "Yes, delete it"), () =>
            {
                Lib.DeleteBackup(d);
                host.Toast(VideoText.T("vid.backup_deleted", "Backup deleted"));
                BackupsMenu();
            }, Path.GetFileName(d)),
        }, () => BackupPage(d))));
        ShowSub(Path.GetFileName(d), rows, BackupsMenu);
    }

    // ================================================================ input

    /// <summary>Hints for the app's button bar (the app uses its own words where it has them).</summary>
    public IReadOnlyList<(VCmd Cmd, string Label)> Hints
    {
        get
        {
            List<(VCmd, string)> list = new();
            if (selecting)
            {
                list.Add((VCmd.Accept, VideoText.T("vid.h_pick", "Pick")));
                list.Add((VCmd.Options, VideoText.F("vid.h_edit_picked", "Edit {0}", picked.Count)));
                list.Add((VCmd.Back, VideoText.T("vid.pick_done", "Done")));
                return list;
            }
            list.Add((VCmd.Accept, grid.Current?.Item != null ? VideoText.T("vid.h_play", "Play") : VideoText.T("vid.h_open", "Open")));
            list.Add((VCmd.Options, VideoText.T("vid.h_options", "Options")));
            list.Add((VCmd.Info, VideoText.T("vid.h_view_options", "View options")));
            if (Inside == null) list.Add((VCmd.Search, VideoText.T("vid.h_search", "Search")));
            if (Inside == null) list.Add((VCmd.Next, VideoText.T("vid.h_tabs", "Tabs")));
            list.Add((VCmd.Back, VideoText.T("vid.h_back", "Back")));
            return list;
        }
    }

    public bool FullInfoOpen => infoLayer.Visibility == Visibility.Visible;

    /// <summary>The whole information of the entry under the cursor (its story in full, cast, director...), over the library.</summary>
    public void OpenFullInfo()
    {
        Tile? t = grid.Current;
        if (t == null || t.Kind == TileKind.AddFolder) return;
        VideoStyle s = host.Style;
        infoBody.Children.Clear();
        infoLayer.Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x08, 0x08, 0x0C));
        infoLayer.Padding = Content.Margin;
        TextBlock title = new() { FontSize = 44, FontFamily = s.TitleFont, Foreground = s.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 30, 0, 10) };
        VideoItem? i = t.Item;
        VideoShow? show = t.Kind is TileKind.Show or TileKind.Season && t.Key != null ? Lib.Shows.GetValueOrDefault(t.Key) : i != null && i.IsSeries ? Lib.ShowOf(i) : null;
        if (i != null && !i.IsSeries)
        {
            // here both names, whatever the titles setting (the one it puts first stays first)
            bool originalFirst = S.Titles is "original" or "original_translated";
            (string main, string? second) = VideoSettings.TitleParts(i.Title, i.OriginalTitle, originalFirst ? "original_translated" : "translated_original");
            TitleRuns.Fill(title, main, second, i.Year, title.FontSize);
        }
        else if (show != null)
        {
            (string main, string? second) = VideoSettings.TitleParts(!string.IsNullOrWhiteSpace(show.DisplayName) ? show.DisplayName! : t.Key ?? i?.Show ?? "", show.OriginalName, "original_translated");
            TitleRuns.Fill(title, main, second, show.Year, title.FontSize);
        }
        else title.Text = t.Title;
        infoBody.Children.Add(title);
        if (i != null && i.IsSeries)
            infoBody.Children.Add(Para((i.Season is int sn && sn > 0 ? $"S{sn:00}E{i.Episode:00}" : $"#{i.Episode}") + (i.EpisodeTitle != null ? "  " + i.EpisodeTitle : ""), 22, s.Text, FontWeights.SemiBold));

        List<string> meta = new();
        if (i != null)
        {
            if (!Music) meta.Add(KindName(i.EffectiveKind));
            if (i.RuntimeMin is int min && min > 0) meta.Add(min >= 60 ? $"{min / 60} h {min % 60:00} min" : $"{min} min");
            if (i.Rating != null) meta.Add("★ " + i.Rating.Value.ToString("0.0") + (i.RatingSource != null ? " " + i.RatingSource : ""));
            if (i.Genres.Count > 0) meta.Add(string.Join(", ", i.Genres));
        }
        else if (show != null)
        {
            if (show.Rating != null) meta.Add("★ " + show.Rating.Value.ToString("0.0"));
            if (show.Genres.Count > 0) meta.Add(string.Join(", ", show.Genres));
            if (t.Sub != null) meta.Add(t.Sub);
        }
        else if (t.Sub != null) meta.Add(t.Sub);
        if (meta.Count > 0) infoBody.Children.Add(Para(string.Join("   ·   ", meta), 18, s.Secondary, FontWeights.Normal));

        string? story = i?.Plot ?? i?.Tagline ?? show?.Plot ?? (t.Kind == TileKind.Artist ? Lib.ArtistInfo(t.Key ?? "")?.Bio : null);
        if (!string.IsNullOrWhiteSpace(story)) infoBody.Children.Add(Para(story!, 20, s.Text, FontWeights.Normal, top: 18, lineHeight: 30));
        if (i != null)
        {
            void Row(string label, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                TextBlock row = Para("", 17, s.Secondary, FontWeights.Normal, top: 8);
                row.Inlines.Add(new Run(label + "   ") { Foreground = s.Dim, FontWeight = FontWeights.SemiBold });
                row.Inlines.Add(new Run(value));
                infoBody.Children.Add(row);
            }
            infoBody.Children.Add(new Border { Height = 14 });
            if (i.Tagline != null && i.Plot != null) Row(VideoText.T("vid.i_tagline", "Tagline"), i.Tagline);
            Row(VideoText.T("vid.i_director", "Director"), i.Director);
            Row(VideoText.T("vid.i_cast", "Cast"), string.Join(", ", i.Cast.Take(12)));
            Row(VideoText.T("vid.i_collection", "Collection"), i.Collection);
            Row(VideoText.T("vid.f_progress", "Where you stopped"), i.InProgress ? VideoEngine.FormatTime(i.ResumeMs) : null);
            Row(VideoText.T("vid.f_file", "File (its type, parts)"), string.Join(" + ", i.Parts.Select(p => p.Label)));
            Row(VideoText.T("vid.i_source", "Information from"), i.MetaSource);
        }
        infoBody.Children.Add(new TextBlock
        {
            Text = VideoText.T("vid.info_close", "B, A or Y: close  ·  ▲ ▼: scroll"), FontSize = 14, Foreground = s.Dim, FontFamily = s.Font, Margin = new Thickness(0, 26, 0, 30),
        });
        infoScroll.ScrollToTop();
        infoLayer.Visibility = Visibility.Visible;
        infoLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        host.HintsChanged();

        TextBlock Para(string text, double size, Brush brush, FontWeight weight, double top = 6, double lineHeight = double.NaN) => new()
        {
            Text = text, FontSize = size, Foreground = brush, FontWeight = weight, FontFamily = s.Font, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, top, 0, 0), LineHeight = lineHeight,
        };
    }

    public void CloseFullInfo()
    {
        if (!FullInfoOpen) return;
        infoLayer.Visibility = Visibility.Collapsed;
        host.HintsChanged();
    }

    /// <summary>False when the command was not used (Back at the top level: the app closes the screen).</summary>
    public bool Handle(VCmd cmd)
    {
        if (FullInfoOpen)
        {
            switch (cmd)
            {
                case VCmd.Up: infoScroll.ScrollToVerticalOffset(infoScroll.VerticalOffset - 60); break;
                case VCmd.Down: infoScroll.ScrollToVerticalOffset(infoScroll.VerticalOffset + 60); break;
                case VCmd.PageUp: infoScroll.PageUp(); break;
                case VCmd.PageDown: infoScroll.PageDown(); break;
                case VCmd.Back:
                case VCmd.Accept:
                case VCmd.Details:
                    CloseFullInfo();
                    break;
            }
            return true;
        }
        if (cmd == VCmd.Details)
        {
            OpenFullInfo();
            return true;
        }
        if (reordering)
        {
            switch (cmd)
            {
                case VCmd.Left: MoveInOrder(-1); break;
                case VCmd.Right: MoveInOrder(1); break;
                case VCmd.Up: MoveInOrder(grid.ListMode ? -1 : -Math.Max(1, grid.Columns)); break;
                case VCmd.Down: MoveInOrder(grid.ListMode ? 1 : Math.Max(1, grid.Columns)); break;
                case VCmd.Accept:
                case VCmd.Back:
                case VCmd.Options:
                case VCmd.Info:
                case VCmd.PlayPause:
                    FinishReorder();
                    break;
            }
            return true;
        }
        if (selecting)
        {
            switch (cmd)
            {
                case VCmd.Accept:
                    if (grid.Current is Tile t && t.Kind != TileKind.AddFolder)
                    {
                        Toggle(t);
                        Refresh();
                    }
                    return true;
                case VCmd.Options:
                case VCmd.Info:
                    SelectionMenu();
                    return true;
                case VCmd.Back:
                    StopSelecting();
                    return true;
            }
        }
        switch (cmd)
        {
            case VCmd.Up: grid.Move(0, -1); return true;
            case VCmd.Down: grid.Move(0, 1); return true;
            case VCmd.Left:
                if (!grid.Move(-1, 0) && Inside == null && grid.ListMode) StepTab(-1);
                return true;
            case VCmd.Right:
                if (!grid.Move(1, 0) && Inside == null && grid.ListMode) StepTab(1);
                return true;
            case VCmd.PageUp: grid.Page(-1); return true;
            case VCmd.PageDown: grid.Page(1); return true;
            case VCmd.Prev: StepTab(-1); return true;
            case VCmd.Next: StepTab(1); return true;
            case VCmd.Accept: Accept(); return true;
            case VCmd.PlayPause:
                if (selecting) return true;
                if (grid.Current?.Item is VideoItem item) PlayOrAsk(item);
                else if (grid.Current is { Kind: TileKind.Set, Key: string set } && Lib.SetMembers(set).FirstOrDefault() is VideoItem first) PlayOrAsk(first);
                else Accept();
                return true;
            case VCmd.Options: ItemOptions(); return true;
            case VCmd.Info: ViewOptions(); return true;
            case VCmd.Search: OpenSearch(); return true;
            case VCmd.Back:
                // opened from the music library's artist page: B goes back there
                if (levels.Count == 1 && returnFromArtist is Action goBack)
                {
                    // straight back: the artist's videos stay on screen while the page goes away (no glimpse of the tabs);
                    // they are left (back to the tabs) once the page is out of sight
                    returnFromArtist = null;
                    leaveArtistWhenHidden = true;
                    goBack();
                    return true;
                }
                if (Inside != null)
                {
                    levels.RemoveAt(levels.Count - 1);
                    tiles = new List<Tile>();
                    grid.SetTiles(tiles, 0, false);
                    Refresh();
                    SlideGrid(-1);   // (back: from the left)
                    return true;
                }
                if (query.Length > 0)
                {
                    query = "";   // the first Back clears the search, the next one leaves the screen (like the music library)
                    Refresh();
                    return true;
                }
                return false;
        }
        return false;
    }
}

/// <summary>Special values for the "title" asked of the player.</summary>
public static class PlayerRequest
{
    /// <summary>The setting decides (ask / main movie / disc menu).</summary>
    public const int Default = -1;

    /// <summary>Show the list of the disc's titles.</summary>
    public const int AskTitle = -2;

    /// <summary>Start in the disc's own menu.</summary>
    public const int DiscMenu = -3;

    /// <summary>Start the disc's main movie, never its menu or the list of titles (the mini player: a disc's menu needs
    /// VLC's own window, which the small floating picture can't show).</summary>
    public const int MainTitle = -4;
}
