using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's library (as Eole's): the filter column at the left (the category's artists, composers or franchises,
/// or the genres), and the albums as a wall of covers that open in place. The category, the search and the sorting come
/// from the window's top bar.
/// </summary>
public sealed class DesktopLibrary : Grid
{
    private readonly IDesktopHost host;
    private DesktopLook look;

    // ---- the filter column
    private readonly Border filterPane = new();
    private DateTime holdSearchUntil;
    private bool SearchHeld => DeskMenu.AnyOpen || DateTime.UtcNow < holdSearchUntil;
    private readonly ColumnDefinition filterColumn;
    private readonly WrapPanel filterTabs = new() { Margin = new Thickness(18, 16, 12, 10) };
    private readonly FilterList filters;
    private readonly Border filterLine = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };

    // ---- the albums
    private readonly TextBlock heading = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock count = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 4) };
    private readonly StackPanel viewTabs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly DeskButton sortButton;
    private readonly AlbumWall wall;
    private readonly TextBlock status = new() { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed };

    // ---- what is shown
    private string category;
    private string query = "";
    private string? filterName;                     // null: all
    private readonly ContentControl artistCard = new() { Focusable = false };   // the picked artist's card over the albums (Settings › Listening)
    private string? artistCardFor;
    private DeskButton? favOnlyButton;             // the artists list: only the loved ones
    private DeskButton? groupButton;                // the albums in groups by release type (one artist)
    private readonly DispatcherTimer searchDelay = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly DispatcherTimer changedDelay = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool settingCategory;
    private List<AlbumInfo> matching = new();
    private Dictionary<AlbumInfo, List<string>> owners = new(ReferenceEqualityComparer.Instance);

    /// <summary>The category changed here (a song of another one was opened): the top bar follows.</summary>
    public event Action<string>? CategoryChanged;

    private AppConfig Config => host.Config;

    public DesktopLibrary(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        category = Config.DesktopCategory is "classical" or "soundtracks" ? Config.DesktopCategory : "modern";

        filterColumn = new ColumnDefinition { Width = new GridLength(Math.Clamp(Config.DesktopFilterWidth, 160, 480)), MinWidth = 160, MaxWidth = 480 };
        ColumnDefinitions.Add(filterColumn);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ---- filter column: its two tabs, then the list
        filters = new FilterList(look, host) { FadeLength = 0 };   // (no fade at the top and bottom)
        DockPanel filterDock = new();
        // the tabs, with a line under the chosen one that glides to the next one chosen
        Grid tabsBox = new();
        tabsBox.Children.Add(filterTabs);
        tabsBox.Children.Add(tabLineCanvas);
        tabLineCanvas.Children.Add(tabLine);
        filterTabs.LayoutUpdated += (_, _) => { if (!tabGlidePending) PlaceTabLine(animate: false, onlyIfMoved: true); };
        DockPanel.SetDock(tabsBox, Dock.Top);
        filterDock.Children.Add(tabsBox);
        // the panel's own search, under the tabs (Settings › Library): its icon, and the box opening beside it on the same line
        filterSearchRow.Children.Add(filterFind);
        filterSearchRow.Children.Add(filterSearch);
        DockPanel.SetDock(filterSearchRow, Dock.Top);
        filterDock.Children.Add(filterSearchRow);
        filterFind.ToolTip = host.Loc["desktop.filter_search"];
        filterFind.Click += () =>
        {
            bool open = filterSearch.Visibility != Visibility.Visible;
            filterSearch.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open)
            {
                double wide = Math.Max(120, filterPane.ActualWidth - 70);
                filterSearch.Width = wide;
                filterSearch.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(0, wide, Motion.DeskMs(200))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
                    FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop,
                });
                filterSearch.Focus();
                Keyboard.Focus(filterSearch);
            }
            else if (filterSearch.Text.Length > 0) filterSearch.Text = "";
            PaintFilterTabs();
        };
        filterSearch.TextChanged += (_, _) =>
        {
            filterQuery = filterSearch.Text.Trim();
            ShowAll(keepOffset: false);
        };
        filterSearch.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            CloseFilterSearch();
            e.Handled = true;
        };
        // a click anywhere outside the left panel closes its search (clicks on the albums don't move the keyboard focus)
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is Window w && !clickAwayHooked)
            {
                clickAwayHooked = true;
                w.PreviewMouseDown += (_, _) =>
                {
                    // (a right-click menu is a window of its own: clicking in it is not leaving the search)
                    if (filterSearch.Visibility == Visibility.Visible && !filterPane.IsMouseOver && !SearchHeld) CloseFilterSearch();
                };
            }
        };
        // a click away from the left panel (not on the names found) closes the search too
        filterSearch.LostKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is DependencyObject to && filterPane.IsAncestorOf(to)) return;
            Dispatcher.BeginInvoke(new Action(() => { if (!filterPane.IsKeyboardFocusWithin && !filterPane.IsMouseOver && !SearchHeld) CloseFilterSearch(); }), DispatcherPriority.Input);
        };
        artistLetters = new LetterBar(look) { Margin = new Thickness(4, 8, 6, 8) };
        DockPanel.SetDock(artistLetters, Dock.Right);
        filterDock.Children.Add(artistLetters);
        filterDock.Children.Add(filters);
        artistLetters.Chosen += letter =>
        {
            for (int i = 1; i < filters.Items.Count; i++)
                if (LetterBar.LetterFor(filters.Items[i].Name) == letter) { filters.ScrollToRow(i); return; }
        };
        filterPane.Child = filterDock;
        // a right-click on a name of the panel opens a menu (a window of its own): the search stays while it is up
        filterPane.PreviewMouseRightButtonDown += (_, _) => holdSearchUntil = DateTime.UtcNow.AddSeconds(2);
        filterPane.PreviewMouseRightButtonUp += (_, _) => holdSearchUntil = DateTime.UtcNow.AddSeconds(2);
        Children.Add(filterPane);
        filters.Chosen += i =>
        {
            // a genre with sub-genres: chosen, it opens (chosen again, it closes)
            if (i > 0 && filters.Items[i].Children > 0)
            {
                string g = filters.Items[i].Name;
                if (string.Equals(filterName, g, StringComparison.OrdinalIgnoreCase) && expandedGenres.Remove(g)) { }
                else expandedGenres.Add(g);
                bool sameGenre = string.Equals(filterName, g, StringComparison.OrdinalIgnoreCase);
                filterName = g;
                int before = filters.Items.Count;
                List<FilterItem> old = filters.Items.ToList();
                // (the albums stay as they are when they're the same: opening or closing a genre isn't a new list)
                tabSwitching = true;
                try { ShowAll(keepOffset: true); }
                finally { tabSwitching = false; }
                int parent = -1;
                for (int k = 0; k < filters.Items.Count; k++)
                    if (string.Equals(filters.Items[k].Name, g, StringComparison.OrdinalIgnoreCase)) { parent = k; break; }
                if (parent >= 0) filters.AnimateOpened(parent, filters.Items.Count - before, old);
                if (!sameGenre) DeskAnim.SlideIn(wall!, 0, 16);
                return;
            }
            filterName = i <= 0 ? null : filters.Items[i].Name;
            ShowAlbums(keepOffset: false);
            DeskAnim.SlideIn(wall!, 0, 16);   // (their albums rise in)
        };
        filters.Hovered += (i, row) => GenreHover(i, row);
        filters.PreviewMouseWheel += (_, _) => { genreHoverTimer?.Stop(); HideGenreBubble(); };   // (the rows move under the mouse)
        filters.MenuAsked += (i, at) =>
        {
            if (i <= 0) return;
            HideGenreBubble();
            if (FilterKind == "genre")
            {
                GenreMenu(filters.Items[i].Name, at);
                return;
            }
            // soundtracks' kinds (Game, Movie…): renamed in every song's tag
            if (FilterKind == "soundtrack_type")
            {
                string kindName = filters.Items[i].Name;
                List<LibTrack> ofKind = host.Library.AllTracks.Where(t => string.Equals(t.SoundtrackType, kindName, StringComparison.OrdinalIgnoreCase)).ToList();
                DeskMenu.Show(at, look, new List<DeskMenu.Item>
                {
                    new(host.Loc["st.rename_kind"] + "…", () => RenameTag(at, "st_type", kindName, ofKind, (t, v) => t.SoundtrackType = v), "lyrics"),
                });
                return;
            }
            // a tab of people (conductors, orchestras, soloists, performers…): the same actions as an artist's, with the
            // name renamed in that tag only
            if (FilterKind is "conductor" or "orchestra" or "soloists" or "choir" or "composer" or "artist" or "albumartist")
            {
                string who = filters.Items[i].Name;
                string tagField = FilterKind switch { "albumartist" => "album_artist", _ => FilterKind };
                List<LibTrack> theirs = host.Library.AllTracks
                    .Where(t => TrackTags.Value(t, FilterKind).Split(new[] { ';', '/' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Any(v => string.Equals(v, who, StringComparison.CurrentCultureIgnoreCase))).ToList();
                List<string> theirUrls = theirs.Select(t => t.Url).ToList();
                List<DeskMenu.Item> people = new()
                {
                    new(host.Loc["desktop.play"], () => host.PlayTracks(theirUrls, 0), "play"),
                    new(host.Loc["desktop.shuffle"], () => host.QueueWith(QueueMode.Shuffle, theirUrls), "shuffle"),
                    new(host.Loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, theirUrls), "queue_add"),
                    DeskMenu.Item.Line,
                    new(host.Loc["artist.rename"] + "\t…", () => RenameTag(at, tagField, who, theirs, (t, v) =>
                    {
                        switch (FilterKind)
                        {
                            case "conductor": t.Conductor = v; break;
                            case "orchestra": t.Orchestra = v; break;
                            case "soloists": t.Soloists = v; break;
                            case "choir": t.Choir = v; break;
                            case "composer": t.Composer = v; break;
                            case "albumartist": t.AlbumArtist = v; break;
                            default: t.Artist = v; break;
                        }
                    }), "lyrics"),
                    new(host.Loc["roman.edit"] + "\t…", () => DeskPrompt.Show(at, look, host.Loc.Format("roman.edit_prompt", who), host.RomanizationOf(who) ?? "", v => host.SetRomanization(who, v)), "lyrics"),
                    new(host.Loc["artistinfo.menu"], () => host.ShowArtistInfo(who), "book"),
                    new(host.Loc["library.choose_picture_performer"], () => host.ChooseArtistPicture(who), "book"),
                    new(host.Loc["library.choose_background_artist"], () => host.ChooseArtistBackground(who), "book"),
                    new(host.Loc[ArtistMarks.Current.IsFavorite(who) ? "desktop.unlove_name" : "desktop.love_name"], () =>
                    {
                        ArtistMarks.Current.SetFavorite(who, !ArtistMarks.Current.IsFavorite(who));
                        ShowAll(keepOffset: true);
                    }, ArtistMarks.Current.IsFavorite(who) ? "heart_off" : "heart"),
                };
                AddPluginItems(people, PluginContext.FromArtist(who));
                DeskMenu.Show(at, look, people);
                return;
            }
            if (FilterKind != "artists") return;
            string name = filters.Items[i].Name;
            List<string> urls = AlbumsOf(name).SelectMany(a => a.Tracks).Select(t => t.Url).ToList();
            List<DeskMenu.Item> artistItems = new()
            {
                new(host.Loc["artistinfo.menu"], () => host.ShowArtistInfo(name), "book"),
                new(host.Loc["desktop.play"], () => host.PlayTracks(urls, 0), "play"),
                new(host.Loc["desktop.shuffle"], () => host.QueueWith(QueueMode.Shuffle, urls), "shuffle"),
                new(host.Loc["desktop.play_next"], () => host.QueueWith(QueueMode.Next, urls), "queue_next"),
                new(host.Loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, urls), "queue_add"),
                DeskMenu.Item.Line,
                // loved artists, composers and franchises (the same marks as the TV mode's)
                new(host.Loc[ArtistMarks.Current.IsFavorite(name) ? "desktop.unlove_name" : "desktop.love_name"], () =>
                {
                    bool now = !ArtistMarks.Current.IsFavorite(name);
                    ArtistMarks.Current.SetFavorite(name, now);
                    host.ShowToast(host.Loc[now ? "toast.artist_favorited" : "toast.artist_unfavorited"]);
                    ShowAll(keepOffset: true);
                }, ArtistMarks.Current.IsFavorite(name) ? "heart_off" : "heart"),
            };
            artistItems.Add(DeskMenu.Item.Line);
            // the name itself, in every tag of its songs (artist, album artist, composer — each only where it is this name)
            artistItems.Add(new(host.Loc["artist.rename"] + "\t…", () =>
                DeskPrompt.Show(at, look, host.Loc.Format("artist.rename_prompt", name), name, value =>
                {
                    if (host.RenameArtistEverywhere(name, value) == 0) return;
                    if (string.Equals(filterName, name, StringComparison.OrdinalIgnoreCase)) filterName = value.Trim();
                    host.Library.NotifyChanged();
                    ShowAll(keepOffset: true);
                }), "lyrics"));
            // its name in Latin letters, typed (empty: found by itself again)
            artistItems.Add(new(host.Loc["roman.edit"] + "\t…", () => DeskPrompt.Show(at, look, host.Loc.Format("roman.edit_prompt", name), host.RomanizationOf(name) ?? "", value => host.SetRomanization(name, value)), "lyrics"));
            // its picture and its background, found online or picked from a file (as the TV mode does it)
            if (category != "soundtracks")
            {
                artistItems.Add(new(host.Loc["library.choose_picture_artist"], () => host.ChooseArtistPicture(name), "book"));
                artistItems.Add(new(host.Loc["library.choose_background_artist"], () => host.ChooseArtistBackground(name), "book"));
            }
            // its songs, all at once, in the tag editor; and their tags cleaned up
            List<LibTrack> ofArtist = AlbumsOf(name).SelectMany(a => a.Tracks).ToList();
            if (ofArtist.Count > 0)
            {
                artistItems.Add(new(host.Loc["tools.clean"], () =>
                {
                    host.Send(new { cmd = "clean_tags", urls = ofArtist.Select(t => t.Url).ToList() });
                    host.ShowToast(host.Loc.Format("tools.clean_started", ofArtist.Count));
                }, "clear"));
            }
            // soundtracks: a franchise's (or a lone title's) menus, the TV mode's
            if (category == "soundtracks")
            {
                List<LibTrack> songs = AlbumsOf(name).SelectMany(a => a.Tracks).ToList();
                bool isFranchise = songs.Any(t => string.Equals(t.Franchise, name, StringComparison.OrdinalIgnoreCase));
                artistItems.Add(DeskMenu.Item.Line);
                if (isFranchise)
                {
                    artistItems.Add(new(host.Loc["st.rename_franchise"] + "…", () => RenameTag(at, "franchise", name, songs, (t, v) => t.Franchise = v), "lyrics"));
                    artistItems.Add(new(host.Loc["st.find_franchise"], () => host.SoundtrackAction(name, songs, "find"), "search"));
                }
                else artistItems.Add(new(host.Loc["st.find_title"], () => host.SoundtrackAction(name, songs, "find_title"), "search"));
                artistItems.Add(new(host.Loc["st.details"], () => host.SoundtrackAction(name, songs, "details"), "settings"));
                if (isFranchise)
                {
                    artistItems.Add(new(host.Loc["st.franchise_pictures"], () => host.SoundtrackAction(name, songs, "art"), "book"));
                    artistItems.Add(new(host.Loc["st.split_franchise"], () => host.SoundtrackAction(name, songs, "split"), "clear"));
                }
            }
            AddPluginItems(artistItems, PluginContext.FromArtist(name));
            DeskMenu.Show(at, look, artistItems);
        };

        // the line between the columns: dragged, the filter column gets wider or narrower
        GridSplitter splitter = new() { Width = 5, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Cursor = Cursors.SizeWE };
        splitter.DragCompleted += (_, _) =>
        {
            Config.DesktopFilterWidth = Math.Round(filterColumn.ActualWidth);
            host.SaveConfig();
        };
        SetColumn(splitter, 1);
        SetColumn(filterLine, 1);
        Children.Add(filterLine);
        Children.Add(splitter);
        filterSplitter = splitter;

        // ---- the albums: heading (the filter's name, how many), the view tabs (classical), the sorting; then the wall
        wall = new AlbumWall(host.Covers, look) { FadeLength = 0 };
        wall.MakeDetail = a =>
        {
            AlbumDetail d = new(host, this.look, a, wall.PlayingUrl, AlbumMenu, TrackMenu, al => OpenBooklet?.Invoke(al));
            d.ShowFound(FoundLines);
            return d;
        };
        wall.PlayAlbum += a => host.PlayTracks(a.Tracks.Select(t => t.Url).ToList(), 0);
        wall.AlbumMenu += AlbumMenu;
        sortButton = new DeskButton("sort", 15, look.SecondaryBrush, "", host.Loc["desktop.sort"]);
        sortButton.Click += SortMenu;
        // beside it: the albums of one artist in groups by release type (Albums, EPs, Singles…)
        groupButton = new DeskButton("queue", 15, look.SecondaryBrush, "", host.Loc["settings.group_release_type"]);
        groupButton.Click += () =>
        {
            Config.GroupByReleaseType = !Config.GroupByReleaseType;
            host.SaveConfig();
            PaintGroupButton();
            Resorted();
        };
        PaintGroupButton();
        favOnlyButton = new DeskButton("heart", 14, look.SecondaryBrush, "", host.Loc["desktop.fav_artists_only"]);
        favOnlyButton.Margin = new Thickness(0, -2, 0, 2);
        favOnlyButton.Click += () =>
        {
            Config.DesktopFavArtistsOnly = !Config.DesktopFavArtistsOnly;
            host.SaveConfig();
            PaintFavOnly();
            ShowAll(keepOffset: false);
        };

        DockPanel head = new() { Margin = new Thickness(26, 16, 20, 6) };
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(viewTabs);
        right.Children.Add(groupButton);
        right.Children.Add(sortButton);
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        StackPanel names = new() { Orientation = Orientation.Horizontal };
        // the left panel's button: hides it (the albums take the width) or brings it back
        panelButton = new DeskButton("sidebar", 15, look.SecondaryBrush, null, host.Loc["desktop.left_panel"]) { Margin = new Thickness(-8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        panelButton.Click += () =>
        {
            Config.DesktopLeftPanel = !Config.DesktopLeftPanel;
            host.SaveConfig();
            ApplyLeftPanel(animate: true);
        };
        names.Children.Add(panelButton);
        names.Children.Add(heading);
        names.Children.Add(count);
        head.Children.Add(names);

        Grid main = new();
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // (under the heading, over the albums: the card of the artist picked on the left)
        StackPanel top = new();
        top.Children.Add(head);
        top.Children.Add(artistCard);
        SetColumnSpan(top, 2);
        main.Children.Add(top);
        works = new WorksList(host, look) { Visibility = Visibility.Collapsed };
        works.MakeDetail = a =>
        {
            AlbumDetail d = new(host, this.look, a, wall.PlayingUrl, AlbumMenu, TrackMenu, al => OpenBooklet?.Invoke(al));
            d.ShowFound(FoundLines);
            return d;
        };
        works.PlayWork += a => host.PlayTracks(a.Tracks.Select(t => t.Url).ToList(), 0);
        works.WorkMenu += AlbumMenu;
        SetRow(works, 1);
        main.Children.Add(works);
        albumLetters = new LetterBar(look);
        SetRow(albumLetters, 1);
        SetColumn(albumLetters, 1);
        main.Children.Add(albumLetters);
        albumLetters.Chosen += letter => wall.JumpTo(letter);
        wall.LetterOf = a => Config.DesktopSort switch
        {
            string s when s.StartsWith("tag:", StringComparison.Ordinal) => TrackTags.AlbumValue(a, s[4..]) is { Length: > 0 } v ? v : "#",
            "title" => a.Title,
            "year" or "tracks" => "#",
            "type" => a.ReleaseType.Length > 0 ? a.ReleaseType : a.Group,
            _ => a.Artist,
        };
        ApplyGrouping();
        // the tag names the files have, read once in the background: the "+" and the sort menus can then offer them all
        host.AskTagNames();
        SetRow(wall, 1);
        main.Children.Add(wall);
        SetRow(status, 1);
        main.Children.Add(status);
        SetColumn(main, 2);
        Children.Add(main);

        searchDelay.Tick += (_, _) =>
        {
            searchDelay.Stop();
            ShowAll(keepOffset: false);
        };
        changedDelay.Tick += (_, _) =>
        {
            changedDelay.Stop();
            if (IsVisible) ShowAll(keepOffset: true);
            else staleWhileHidden = true;   // (shown again later: read then, not left empty)
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible || !staleWhileHidden) return;
            staleWhileHidden = false;
            ShowAll(keepOffset: true);
        };
        // the lyrics' answers (read by the engine): the albums again
        host.Lyrics.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible || !host.Lyrics.On) return;
            if (query.Length > 0 && host.Lyrics.Query != query) host.Lyrics.Ask(query);
            ShowAll(keepOffset: true);
        }));
        host.Library.Changed += () =>
        {
            if (settingCategory) return;
            // (the library may say so from its loading thread: the timer is the window's)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                changedDelay.Stop();
                changedDelay.Start();   // (several changes in a row while the library loads: one refresh)
            }));
        };

        Restyle(look);
    }

    public string Category => category;
    private bool staleWhileHidden;
    private readonly LetterBar albumLetters, artistLetters;
    private readonly WorksList works;
    private DeskButton panelButton = null!;
    private GridSplitter filterSplitter = null!;

    /// <summary>The left panel shown or hidden (Settings › Library, or its button beside the heading).</summary>
    /// <summary>The left panel's search is open and being typed in (the window's Esc goes to it first).</summary>
    public bool FilterSearchActive => filterSearch.Visibility == Visibility.Visible && filterSearch.IsKeyboardFocusWithin;

    /// <summary>The left panel's search closed: its words cleared, the whole list back, sliding shut.</summary>
    public void CloseFilterSearch()
    {
        if (filterSearch.Visibility != Visibility.Visible) return;
        if (filterSearch.Text.Length > 0) filterSearch.Text = "";
        var shut = new System.Windows.Media.Animation.DoubleAnimation(filterSearch.ActualWidth, 0, Motion.DeskMs(160))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn },
        };
        shut.Completed += (_, _) =>
        {
            filterSearch.BeginAnimation(WidthProperty, null);
            filterSearch.Visibility = Visibility.Collapsed;
            PaintFilterTabs();
        };
        filterSearch.BeginAnimation(WidthProperty, shut);
        if (filterSearch.IsKeyboardFocusWithin)
        {
            Keyboard.ClearFocus();
            Window.GetWindow(this)?.Focus();
            Window.GetWindow(this)?.Focus();
        }
    }

    private bool leftAutoHidden;

    /// <summary>The left panel hidden for now (side panels shown on hover: the mouse went away from it), or back.</summary>
    public void SetLeftAutoHidden(bool hidden)
    {
        if (leftAutoHidden == hidden) return;
        leftAutoHidden = hidden;
        ApplyLeftPanel(animate: true);
    }

    /// <summary>The left panel's width on screen (0: hidden).</summary>
    public double LeftPanelWidth => filterPane.Visibility == Visibility.Visible ? filterColumn.ActualWidth : 0;

    /// <summary>The left panel is open (asked for), whether or not it's hidden for now.</summary>
    public bool LeftPanelWanted => Config.DesktopLeftPanel;

    private bool leftShown = true;   // what the panel is becoming (while it opens or closes)

    /// <summary>The left panel as asked for. Animated: it opens by widening from the edge (the albums making room as it
    /// comes) and closes by narrowing away, fading.</summary>
    private void ApplyLeftPanel(bool animate = false)
    {
        bool on = Config.DesktopLeftPanel && !leftAutoHidden;
        double width = Math.Clamp(Config.DesktopFilterWidth, 160, 480);
        panelButton.SetLook(on ? look.SecondaryBrush : look.AccentBrush, look.HoverBrush);
        bool changing = on != leftShown;
        leftShown = on;
        // (a restyle or a refresh while it opens or closes: the animation goes on — before, it snapped it shut, unfaded)
        if (!changing && DeskAnim.Running(filterColumn)) return;
        if (!animate || !changing || !IsLoaded || !IsVisible)
        {
            DeskAnim.Stop(filterColumn);
            filterPane.BeginAnimation(OpacityProperty, null);
            filterPane.Width = double.NaN;
            filterPane.Visibility = filterLine.Visibility = filterSplitter.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            filterColumn.MinWidth = on ? 160 : 0;
            filterColumn.Width = on ? new GridLength(width) : new GridLength(0);
            return;
        }
        double from = filterPane.Visibility == Visibility.Visible ? filterColumn.ActualWidth : 0;
        filterColumn.MinWidth = 0;
        filterPane.Width = width;   // (its contents keep their width while the column narrows or widens over them)
        filterPane.HorizontalAlignment = HorizontalAlignment.Right;
        if (on)
        {
            filterPane.Visibility = filterLine.Visibility = Visibility.Visible;
            filterSplitter.Visibility = Visibility.Collapsed;
            filterPane.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(filterPane.Opacity < 1 ? filterPane.Opacity : 0, 1, Motion.DeskMs(200)));
            DeskAnim.Column(filterColumn, from, width, 260, () =>
            {
                filterPane.Width = double.NaN;
                filterPane.HorizontalAlignment = HorizontalAlignment.Stretch;
                filterSplitter.Visibility = Visibility.Visible;
                filterColumn.MinWidth = 160;
                filterColumn.Width = new GridLength(width);
            });
        }
        else
        {
            filterSplitter.Visibility = Visibility.Collapsed;
            DeskAnim.FadeOut(filterPane, 200);
            DeskAnim.Column(filterColumn, from, 0, 240, () =>
            {
                filterPane.Visibility = filterLine.Visibility = Visibility.Collapsed;
                filterPane.BeginAnimation(OpacityProperty, null);
                filterPane.Opacity = 1;
                filterPane.Width = double.NaN;
                filterPane.HorizontalAlignment = HorizontalAlignment.Stretch;
                filterColumn.Width = new GridLength(0);
            });
        }
    }
    private Dictionary<string, string>? genreParents;
    private readonly Dictionary<string, HashSet<string>> genreFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> expandedGenres = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A genre with all its sub-genres (for the filter).</summary>
    private HashSet<string> GenreFamily(string genre)
    {
        if (!genreFamilies.TryGetValue(genre, out HashSet<string>? set))
            genreFamilies[genre] = set = genreParents == null ? new(StringComparer.OrdinalIgnoreCase) { genre } : GenreTree.WithDescendants(genre, genreParents);
        return set;
    }

    /// <summary>A genre's menu: put it under another genre, at the top level, or back to the guess.</summary>
    // ---- a genre's description: a bubble beside it, a moment after the mouse stops on it (from Wikipedia, or written)

    private System.Windows.Controls.Primitives.Popup? genreBubble;
    private DispatcherTimer? genreHoverTimer;
    private (int Index, UIElement Row)? genreHovered;

    private void GenreHover(int index, UIElement row)
    {
        genreHoverTimer ??= NewGenreTimer();
        genreHoverTimer.Stop();
        bool wanted = FilterKind is "genre" or "period" or "soundtrack_type" ? Config.DesktopGenreInfo : FilterKind == "artists" && Config.DesktopArtistBio;
        if (index <= 0 || !wanted)
        {
            genreHovered = null;
            HideGenreBubble();
            return;
        }
        genreHovered = (index, row);
        genreHoverTimer.Start();
    }

    private DispatcherTimer NewGenreTimer()
    {
        DispatcherTimer t = new() { Interval = TimeSpan.FromMilliseconds(650) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (genreHovered is (int i, UIElement row) && i < filters.Items.Count && row.IsMouseOver)
            {
                if (FilterKind == "artists") ShowArtistBubble(filters.Items[i].Name, row);
                else if (FilterKind == "soundtrack_type") ShowKindBubble(filters.Items[i].Name, row);
                else ShowGenreBubble(filters.Items[i].Name, row);   // (a genre, or a classical period: Wikipedia has both)
            }
        };
        return t;
    }

    private void HideGenreBubble()
    {
        if (genreBubble != null) genreBubble.IsOpen = false;
    }

    /// <summary>An artist's biography (the same as Now Playing's), its first lines, in the bubble.</summary>
    private void ShowArtistBubble(string artist, UIElement row) => ShowBubble(artist, row, async () =>
    {
        string? bio = await host.ArtistBioAsync(artist);
        if (string.IsNullOrWhiteSpace(bio)) return ("", "");
        bio = bio.Trim();
        if (bio.Length > 520)
        {
            int cut = bio.LastIndexOf(". ", 520, StringComparison.Ordinal);
            bio = cut > 160 ? bio[..(cut + 1)] : bio[..520].TrimEnd() + "…";
        }
        return (bio, "");
    }, host.Loc["desktop.artist_bio_none"], "");

    private void ShowGenreBubble(string genre, UIElement row)
    {
        string? known = GenreInfo.Known(genre) is GenreInfo.Entry k && k.Text.Length > 0 ? k.Text : null;
        ShowBubble(genre, row, async () =>
        {
            GenreInfo.Entry? e = await GenreInfo.GetAsync(genre, host.Loc.Language);
            if (e == null || e.Text.Length == 0) return ("", "");
            return (e.Text, e.Custom ? host.Loc["desktop.genre_info_yours"] : "Wikipedia");
        }, host.Loc["desktop.genre_info_none"], host.Loc["desktop.genre_info_hint"], known);
    }

    /// <summary>What a kind of soundtrack is (games, films, series, anime): a few written lines.</summary>
    private void ShowKindBubble(string kind, UIElement row)
    {
        string k = kind.Trim().ToLowerInvariant();
        string key = k.Contains("game") || k.Contains("jogo") || k.Contains("juego") ? "game"
            : k.Contains("anim") ? "anime"
            : k.Contains("tv") || k.Contains("serie") || k.Contains("série") || k.Contains("show") ? "series"
            : k.Contains("movie") || k.Contains("film") || k.Contains("cine") ? "film" : "";
        string text = key.Length > 0 ? host.Loc["desktop.st_kind_" + key] : "";
        ShowBubble(kind, row, () => Task.FromResult((text, "")), host.Loc["desktop.genre_info_none"], "", text.Length > 0 ? text : null);
    }

    /// <summary>The bubble beside a row of the left panel: a name, a text (looked for while it shows), where it's from.</summary>
    private async void ShowBubble(string name, UIElement row, Func<Task<(string Text, string Source)>> load, string none, string noneHint, string? known = null)
    {
        HideGenreBubble();
        TextBlock title = new() { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush };
        TextBlock text = new() { FontSize = 12.5, FontFamily = look.Font, Foreground = look.SecondaryBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), LineHeight = 18 };
        TextBlock source = new() { FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 8, 0, 0) };
        StackPanel inside = new() { Margin = new Thickness(14, 11, 14, 12), Width = 320 };
        inside.Children.Add(title);
        inside.Children.Add(text);
        inside.Children.Add(source);
        // frosted glass behind the text (what's under it, blurred), darkened, so it reads over anything
        double cornerRadius = DesktopLook.R(10);
        Grid body = new();
        Border card = new()
        {
            Child = body, CornerRadius = new CornerRadius(cornerRadius),
            BorderBrush = look.DividerBrush, BorderThickness = new Thickness(1), Opacity = 0, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.4, Color = Colors.Black },
        };
        // (on top of the glass's own tone: a little more, so the text reads over bright covers)
        Color tint = look.Light ? Color.FromArgb(0x70, 0xF6, 0xF6, 0xF8) : Color.FromArgb(0x78, 0x0C, 0x0D, 0x10);
        if (Window.GetWindow(this) is DesktopWindow glassWindow)
            body.Children.Add(new DeskGlass(glassWindow.Scene, card, look, cornerRadius, 26));
        else tint = look.Light ? Color.FromRgb(0xF6, 0xF6, 0xF8) : Color.FromRgb(0x18, 0x19, 0x1E);
        body.Children.Add(new Border { Background = DesktopLook.Frozen(tint), CornerRadius = new CornerRadius(cornerRadius) });
        body.Children.Add(inside);
        System.Windows.Controls.Primitives.Popup bubble = new()
        {
            PlacementTarget = row, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, HorizontalOffset = 10,
            AllowsTransparency = true, StaysOpen = true, Child = card, IsHitTestVisible = false,
        };
        genreBubble = bubble;
        text.Text = known ?? host.Loc["desktop.genre_info_looking"];
        source.Visibility = Visibility.Collapsed;
        bubble.IsOpen = true;
        card.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.DeskMs(160)));
        (string found, string from) = ("", "");
        try { (found, from) = await load(); }
        catch (Exception ex) { CrashLog.Mark("left panel bubble: " + ex.Message); }
        if (genreBubble != bubble || !bubble.IsOpen) return;
        if (found.Length == 0)
        {
            text.Text = none;
            source.Text = noneHint;
        }
        else
        {
            text.Text = found;
            source.Text = from;
        }
        source.Visibility = source.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A genre's description: written by hand, or searched again (the right-click menu).</summary>
    private List<DeskMenu.Item> GenreInfoItems(string genre, UIElement at) => new()
    {
        new(host.Loc["desktop.genre_info_edit"], () =>
            DeskPrompt.Show(at, look, host.Loc["desktop.genre_info_edit"], GenreInfo.Known(genre)?.Text ?? "", text =>
            {
                GenreInfo.SetCustom(genre, text);
                host.ShowToast(host.Loc["desktop.genre_info_saved"]);
            }, wide: true), "book"),
        new(host.Loc["desktop.genre_info_again"], async () =>
        {
            GenreInfo.SetCustom(genre, "");   // (a written one goes: the search's comes)
            GenreInfo.Entry? e = await GenreInfo.GetAsync(genre, host.Loc.Language, again: true);
            host.ShowToast(e is { Text.Length: > 0 } ? host.Loc["desktop.genre_info_found"] : host.Loc["desktop.genre_info_none"]);
        }, "search"),
    };

    /// <summary>A tag's value renamed in these songs (a franchise, a soundtrack's kind): typed, then written (undoable).</summary>
    private void RenameTag(UIElement at, string tag, string from, List<LibTrack> songs, Action<LibTrack, string> setHere)
    {
        DeskPrompt.Show(at, look, host.Loc.Format("genres.rename_prompt", from), from, name =>
        {
            string to = name.Trim();
            if (to.Length == 0 || to == from || songs.Count == 0) return;
            host.Send(new { cmd = "set_tags", urls = songs.Select(t => t.Url).ToList(), tags = new Dictionary<string, string> { [tag] = to } });
            foreach (LibTrack t in songs) setHere(t, to);
            if (string.Equals(filterName, from, StringComparison.OrdinalIgnoreCase)) filterName = to;
            host.Library.NotifyChanged();
            ShowAll(keepOffset: true);
        });
    }

    /// <summary>A genre renamed in every song's genre tag (and where it sits in the genre tree).</summary>
    private DeskMenu.Item RenameGenreItem(string genre, UIElement at) => new(host.Loc["genres.rename"] + "…", () =>
        DeskPrompt.Show(at, look, host.Loc.Format("genres.rename_prompt", genre), genre, name =>
        {
            string to = name.Trim();
            if (to.Length == 0 || to == genre) return;
            if (host.ApplyGenreRenames(new Dictionary<string, string> { [genre] = to }) == 0) return;
            // (the tree: what was under it stays under it; where it was put stays)
            foreach (string child in Config.GenreParents.Where(kv => string.Equals(kv.Value, genre, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
                Config.GenreParents[child] = to;
            if (Config.GenreParents.TryGetValue(genre, out string? parent)) { Config.GenreParents.Remove(genre); Config.GenreParents[to] = parent; }
            if (string.Equals(filterName, genre, StringComparison.OrdinalIgnoreCase)) filterName = to;
            host.SaveConfig();
            ShowAll(keepOffset: true);
        }), "lyrics");

    private void GenreMenu(string genre, UIElement at)
    {
        if (genreParents == null)
        {
            List<DeskMenu.Item> few = new() { RenameGenreItem(genre, at) };
            if (Config.DesktopGenreInfo) { few.Add(DeskMenu.Item.Line); few.AddRange(GenreInfoItems(genre, at)); }
            DeskMenu.Show(at, look, few);
            return;
        }
        void Set(string? parent)
        {
            // (any earlier choice for it goes first, however it was spelled — "At the top level" included — so the new one
            // is the only one)
            foreach (string old in Config.GenreParents.Keys.Where(k => string.Equals(k, genre, StringComparison.OrdinalIgnoreCase)).ToList())
                Config.GenreParents.Remove(old);
            if (parent != null) Config.GenreParents[genre] = parent;
            host.SaveConfig();
            ShowAll(keepOffset: true);
        }
        HashSet<string> mine = GenreTree.WithDescendants(genre, genreParents);
        List<DeskMenu.Item> menu = new()
        {
            RenameGenreItem(genre, at),
            new(host.Loc["desktop.genre_put_under"], () =>
            {
                // (a long list: it scrolls, and typing narrows it)
                List<string> parents = AllGenres().Where(g => !mine.Contains(g))
                    .OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (parents.Count > 0) DeskPicker.Show(at, look, host.Loc["desktop.genre_put_under"], parents, g => Set(g));
            }, "group"),
            new(host.Loc["desktop.genre_top"], () => Set(""), "up"),
            new(host.Loc["desktop.genre_guess"], () => Set(null), "repeat"),
            new(host.Loc["desktop.genre_new_parent"], () =>
            {
                DeskPrompt.Show(at, look, host.Loc["desktop.genre_new_parent"], "", name =>
                {
                    if (string.IsNullOrWhiteSpace(name)) return;
                    // a genre that already exists (spelled in any case): put under that one, not a second of the same name
                    string wanted = name.Trim();
                    string? same = AllGenres().FirstOrDefault(g => string.Equals(g, wanted, StringComparison.CurrentCultureIgnoreCase));
                    if (same != null && mine.Contains(same)) return;   // (not under itself or one of its own)
                    Set(same ?? wanted);
                });
            }, "queue_add"),
        };
        if (Config.DesktopGenreInfo)
        {
            menu.Add(DeskMenu.Item.Line);
            menu.AddRange(GenreInfoItems(genre, at));
        }
        DeskMenu.Show(at, look, menu);
    }

    /// <summary>Every genre known: the library's, and the parents the person made (which may have no album of their own).</summary>
    private IEnumerable<string> AllGenres()
    {
        if (genreParents == null) return Array.Empty<string>();
        return genreParents.Keys.Concat(genreParents.Values).Concat(Config.GenreParents.Values)
            .Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.CurrentCultureIgnoreCase);
    }

    /// <summary>The letter bars: beside the albums, beside the artists' panel, or none (Settings › Library); their letters.</summary>
    private void PaintLetters()
    {
        string where = Config.DesktopLetterBar;
        albumLetters.Visibility = where == "albums" ? Visibility.Visible : Visibility.Collapsed;
        artistLetters.Visibility = where == "artists" ? Visibility.Visible : Visibility.Collapsed;
        // the scroll bar exactly halfway between the rows' edge and the letter bar: rows end 14 px before the list's
        // edge, the 6 px bar sits 2 px from it, the letters start 4 px after it (9 px on each side of the bar's middle)
        bool letters = artistLetters.Visibility == Visibility.Visible;
        filters.RightInset = letters ? 14 : 6;
        filters.BarRight = letters ? 2 : 3;
        filters.Layout();
        if (where == "albums") albumLetters.SetPresent(wall.Letters().Select(l => l.Letter));
        else if (where == "artists") artistLetters.SetPresent(filters.Items.Skip(1).Select(i => LetterBar.LetterFor(i.Name)));
    }

    /// <summary>The library's keys (desktop window, nothing typed): the arrows move the cursor over the albums, Enter opens
    /// the album (Shift: plays it), Page Up/Down jump to the previous/next letter, Home/End to the first/last album.</summary>
    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (mods != ModifierKeys.None && !(key == Key.Enter && mods == ModifierKeys.Shift)) return false;
        // the open album's songs: Down from the open album goes into them; there Up/Down move, Enter plays from the
        // song (Shift+Enter queues it), Esc, Left or Up past the first go back to the albums
        if (wall.OpenDetail is AlbumDetail open && wall.FocusedIsOpen)
        {
            // (only opened, no song chosen yet: Left/Right still move between the albums)
            if (open.KeysInSongs && !open.KeysChosen && key is Key.Left or Key.Right) open.LeaveKeys();
            if (open.KeysInSongs)
            {
                switch (key)
                {
                    case Key.Down: open.MoveKey(1); return true;
                    case Key.Up:
                        // up past the first song: back to the albums, the album closing
                        if (!open.MoveKey(-1)) wall.Close();
                        return true;
                    case Key.PageDown: open.MoveKey(10); return true;
                    case Key.PageUp: open.MoveKey(-10); return true;
                    case Key.Enter:
                        if (open.KeysChosen) open.PlayKey(queue: mods == ModifierKeys.Shift);
                        else wall.ActivateFocus(play: mods == ModifierKeys.Shift);
                        return true;
                    case Key.Escape:
                        open.LeaveKeys();
                        wall.Close();
                        return true;
                    case Key.Left or Key.Back: open.LeaveKeys(); return true;
                    case Key.Right: return true;
                }
            }
            else if (key == Key.Down && mods == ModifierKeys.None)
            {
                open.MoveKey(1);
                return true;
            }
        }
        switch (key)
        {
            case Key.Left: wall.MoveFocus(-1, 0); return true;
            case Key.Right: wall.MoveFocus(1, 0); return true;
            case Key.Up: wall.MoveFocus(0, -1); return true;
            case Key.Down: wall.MoveFocus(0, 1); return true;
            case Key.PageDown: wall.JumpLetter(1); return true;
            case Key.PageUp: wall.JumpLetter(-1); return true;
            case Key.Home: wall.SetFocus(0, toTop: true); return true;
            case Key.End: wall.SetFocus(Math.Max(0, matchingShown - 1), toTop: true); return true;
            case Key.Enter: wall.ActivateFocus(play: mods == ModifierKeys.Shift); return true;
            case Key.Delete: return RemoveKey();
            default: return false;
        }
    }

    private int matchingShown;

    /// <summary>Delete: the remove menu for what is chosen — the open album's chosen songs, else the chosen albums, else the album under the cursor.</summary>
    private bool RemoveKey()
    {
        if (!host.CanOrganize) return false;
        List<string> urls = new();
        string title = "";
        if (wall.OpenDetail is AlbumDetail open && open.SelectedTracks.Count > 0)
        {
            urls = open.SelectedTracks.Select(t => t.Url).ToList();
            title = open.SelectedTracks.Count == 1 ? open.SelectedTracks[0].DisplayTitle : host.Loc.Format("remove.songs", urls.Count);
        }
        else if (wall.ChosenAlbums.Count > 0)
        {
            urls = wall.ChosenAlbums.SelectMany(a => a.Tracks).Select(t => t.Url).ToList();
            title = wall.ChosenAlbums.Count == 1 ? wall.ChosenAlbums[0].Title : host.Loc.Format("desktop.albums_chosen", wall.ChosenAlbums.Count);
        }
        else if (wall.FocusedAlbum is AlbumInfo focus)
        {
            urls = focus.Tracks.Select(t => t.Url).ToList();
            title = focus.Title;
        }
        if (urls.Count == 0) return false;
        List<DeskMenu.Item> items = new() { new(host.Loc.Format("remove.title", title), null), DeskMenu.Item.Line };
        foreach ((string how, string label, string detail) in host.RemoveWays)
        {
            string h = how;
            items.Add(new(label + "  ·  " + detail, () => host.RemoveAlbums(urls, title, h), h == "delete" ? "clear" : h == "move" ? "queue" : "ban"));
        }
        DeskMenu.Show(wall, look, items);
        return true;
    }

    /// <summary>Opens the tag editor: songs, the whole album or not, the heading.</summary>
    public Action<IReadOnlyList<LibTrack>, bool, string>? EditTags { get; set; }

    /// <summary>Opens an album's booklet.</summary>
    public Action<AlbumInfo>? OpenBooklet { get; set; }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        filterPane.Background = look.PanelBrush;
        filterLine.Background = look.Line;
        filterLine.Visibility = Config.DesktopLines ? Visibility.Visible : Visibility.Collapsed;
        heading.Foreground = look.TextBrush;
        heading.FontFamily = look.TitleFont;
        count.Foreground = look.DimBrush;
        count.FontFamily = look.Font;
        status.Foreground = look.SecondaryBrush;
        status.FontFamily = look.Font;
        sortButton.SetLook(look.SecondaryBrush, look.HoverBrush);
        ApplyFilterLook();
        filters.Restyle(look);
        // the wall's settings (Settings › Library)
        wall.MinCellWidth = CoverWidth;
        wall.ClickPlays = Config.DesktopAlbumClick == "play";
        wall.ShowPlayingMark = Config.DesktopPlayingMark;
        wall.CaptionYear = Config.DesktopCaptionYear;
        wall.CaptionType = Config.DesktopCaptionType;
        AlbumCell.HighRes = Config.DesktopHighRes;
        wall.Gap = Config.DesktopAlbumGap switch { "tight" => 12, "wide" => 36, _ => 22 };
        wall.Restyle(look);
        PaintFilterTabs();
        PaintViewTabs();
        ApplyLeftPanel();
        albumLetters.Restyle(look);
        artistLetters.Restyle(look);
        works.Restyle(look);
        PaintLetters();
    }

    // ================================================================ what the top bar asks

    /// <summary>Where each category was left (its chosen artist or genre, and how far its lists were scrolled): coming
    /// back to it comes back there.</summary>
    private readonly Dictionary<string, (string? Filter, double Wall, double Filters, string? Open)> places = new();

    public void SetCategory(string value)
    {
        if (value == category) return;
        places[category] = (filterName, wall.Offset, filters.Offset, wall.OpenAlbum?.Key);
        category = value;
        Config.DesktopCategory = value;
        bool known = places.TryGetValue(value, out var place);
        filterName = known ? place.Filter : null;
        host.SaveConfig();
        ShowAll(keepOffset: false);
        if (known)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                filters.ScrollTo(place.Filters, animate: false);
                // (the album that was open there opens again, without scrolling to it)
                if (place.Open != null && wall.Albums.FirstOrDefault(a => a.Key == place.Open) is AlbumInfo open) wall.Open(open, scroll: false);
                wall.ScrollTo(place.Wall, animate: false);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        SlideIn(wall, 10);
        SlideIn(filters, 8);
    }

    public void SetQuery(string text)
    {
        if (text == query) return;
        query = text;
        searchDelay.Stop();
        searchDelay.Start();
    }

    /// <summary>The artist of a song (Now playing's artist): its category first, then its albums.</summary>
    public void ShowArtistOf(string url, string name)
    {
        LibTrack? t = host.Library.Find(url);
        if (t != null && t.Category != category && host.Library.Categories.Contains(t.Category))
        {
            category = t.Category;
            Config.DesktopCategory = category;
            CategoryChanged?.Invoke(category);
        }
        // the name the library lists it under (a composer, a franchise), when the song's artist isn't listed
        string listed = t == null ? name : category switch
        {
            "classical" when t.Composer.Length > 0 => t.Composer,
            "soundtracks" when t.Franchise.Length > 0 => t.Franchise,
            _ => t.ArtistKey.Length > 0 ? t.ArtistKey : name,
        };
        ShowArtist(listed);
    }

    /// <summary>Opens the album of a song (the playback bar's song): its category, no filter, no search.</summary>
    public void OpenSong(string url)
    {
        LibraryService lib = host.Library;
        LibTrack? t = lib.Find(url);
        if (t == null) return;
        bool changed = false;
        if (t.Category != category && lib.Categories.Contains(t.Category))
        {
            category = t.Category;
            Config.DesktopCategory = category;
            CategoryChanged?.Invoke(category);
            changed = true;
        }
        if (filterName != null || query.Length > 0) changed = true;
        filterName = null;
        if (query.Length > 0)
        {
            query = "";
            CategoryChanged?.Invoke(category);   // (the top bar empties its search box too)
        }
        if (changed) ShowAll(keepOffset: false);
        AlbumInfo? album = wall.Albums.FirstOrDefault(a => a.Tracks.Any(x => string.Equals(x.Url, url, StringComparison.OrdinalIgnoreCase)));
        if (album != null) wall.Open(album);
    }

    public string Query => query;

    /// <summary>Searching the music ↔ the lyrics (the search's switch): the same words, looked for again.</summary>
    public void LyricsModeChanged() => ShowAll(keepOffset: false);

    public void SetPlaying(string? url) => wall.SetPlaying(url);

    // ---- typing a name's first letters jumps to it ("c", "a": Carly Rae Jepsen)
    private string typed = "";
    private long typedAt;

    /// <summary>Typing jumps to the first album (as the wall is sorted) of the first artist whose name starts with it, opened.</summary>
    private bool JumpToArtistsAlbum(string want)
    {
        static string Key(string name) => SearchText.Normalize(name).Replace(" ", "");
        static string Bare(string name) => name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
        // the artists in name order; then that artist's first album in the wall
        string? artist = wall.Albums.Select(a => a.Artist).Where(a => a.Length > 0).Distinct()
            .Where(a => Key(a).StartsWith(want, StringComparison.Ordinal) || Key(Bare(a)).StartsWith(want, StringComparison.Ordinal))
            .OrderBy(a => Key(a), StringComparer.Ordinal).FirstOrDefault();
        if (artist == null) return typed.Length > 1;
        AlbumInfo album = wall.Albums.First(a => a.Artist == artist);
        if (!ReferenceEquals(wall.ExpandedAlbum, album)) wall.Open(album);
        return true;
    }

    /// <summary>Typing jumps to an album (Settings › Library): the first album shown whose title starts with it, opened.</summary>
    private bool JumpToAlbum(string want)
    {
        static string Key(string name) => SearchText.Normalize(name).Replace(" ", "");
        AlbumInfo? album = wall.Albums.FirstOrDefault(a => Key(a.Title).StartsWith(want, StringComparison.Ordinal))
            ?? wall.Albums.FirstOrDefault(a => a.Title.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && Key(a.Title[4..]).StartsWith(want, StringComparison.Ordinal));
        if (album == null) return typed.Length > 1;
        if (!ReferenceEquals(wall.ExpandedAlbum, album)) wall.Open(album);
        return true;
    }

    /// <summary>A letter typed: the filter column's first name starting with what was typed (a pause starts over). True: one was found.</summary>
    public bool TypeAhead(char c)
    {
        long now = Environment.TickCount64;
        typed = now - typedAt > 1000 ? c.ToString() : typed + c;
        typedAt = now;
        string want = SearchText.Normalize(typed).Replace(" ", "");
        if (want.Length == 0) return false;
        IReadOnlyList<FilterItem> items = filters.Items;
        int found = -1;
        for (int i = 1; i < items.Count && found < 0; i++)
            if (Key(items[i].Name).StartsWith(want, StringComparison.Ordinal)) found = i;
        // ("The Beatles" under B too)
        for (int i = 1; i < items.Count && found < 0; i++)
        {
            string name = items[i].Name;
            if (name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && Key(name[4..]).StartsWith(want, StringComparison.Ordinal)) found = i;
        }
        if (Config.DesktopTypeJump == "album") return JumpToAlbum(want);
        if (Config.DesktopTypeJump == "artist_album") return JumpToArtistsAlbum(want);
        if (found < 0) return typed.Length == 1 ? false : true;
        if (found != filters.Selected)
        {
            filterName = items[found].Name;
            filters.Select(found, reveal: true);
            ShowAlbums(keepOffset: false);
        }
        return true;

        static string Key(string name) => SearchText.Normalize(name).Replace(" ", "");
    }

    /// <summary>10 times a second: the line sung, under the song playing in the opened album.</summary>
    public void Tick()
    {
        if (wall.OpenDetail is AlbumDetail d) d.ShowLyric(host.CurrentLyrics, host.PositionMs);
    }

    /// <summary>Shows the library (the window opened): read again.</summary>
    public void OnShown() => ShowAll(keepOffset: true);

    // ================================================================ reading the library

    /// <summary>Drawn again where it is (the albums' videos moved, ...).</summary>
    public void Refresh() => ShowAll(keepOffset: true);

    /// <summary>The covers' width: the setting's size, times the zoom (Ctrl + / Ctrl −).</summary>
    private double CoverWidth => Config.DesktopCoverSize switch { "small" => 138, "large" => 220, _ => 168 } * Math.Clamp(Config.DesktopZoom, 0.6, 1.8);

    /// <summary>The zoom changed: the wall lays its covers out again at the new size, the open album and the place kept.</summary>
    public void ApplyZoom()
    {
        if (wall == null) return;
        wall.MinCellWidth = CoverWidth;
        wall.Layout();
    }

    /// <summary>The open album drawn again (its booklet link, after a booklet was saved).</summary>
    public void RefreshOpenAlbum() => wall.RebuildDetail();

    private void ShowAll(bool keepOffset, [System.Runtime.CompilerServices.CallerLineNumber] int askedAt = 0)
    {
        LibraryService lib = host.Library;
        if (!lib.Loaded)
        {
            host.EnsureLibrary();
            status.Text = lib.TotalCount > 0 ? host.Loc.Format("library.loading", lib.LoadedCount, lib.TotalCount) : host.Loc["desktop.loading"];
            status.Visibility = Visibility.Visible;
            wall.SetAlbums(Array.Empty<AlbumInfo>(), keepOffset: false);
            filters.SetItems(Array.Empty<FilterItem>(), 0, keepOffset: false);
            heading.Text = "";
            count.Text = "";
            return;
        }

        if (!lib.Categories.Contains(category)) category = "modern";
        if (lib.Category != category)
        {
            settingCategory = true;
            try { lib.SetCategory(category); }
            finally { settingCategory = false; }
        }

        // classical: the composers' years (their periods) and the works' details come from the engine, once each
        // (asked here too: before, only the TV mode's library asked, so the desktop mode had none until it was visited)
        if (category == "classical") AskClassicalInfo(lib);

        // classical: the albums (recordings) or the works
        bool works = category == "classical" && Config.DesktopClassicalWorks;
        lib.UseSources("main", category == "classical" && !works ? "second" : "main");
        List<AlbumInfo> albums = lib.GetAlbums(Config.DesktopSort, Config.DesktopSortDesc, Config.DesktopSort2, Config.DesktopSort2Desc).ToList();
        lib.UseSources("main", "main");
        IReadOnlyList<ArtistEntry> artists = lib.GetArtists("name", false);
        // composers' periods (from their years), for the Period tab
        composerPeriods.Clear();
        foreach (ArtistEntry a in artists)
            if (a.Period.Length > 0) composerPeriods[a.Name] = a.Period;
        if (category == "soundtracks")
            artists = artists.Where(a => a.Albums.Count == 0 || !a.Albums.All(al => lib.TitleInfoOf(al.Title)?.NoFranchise == true)).ToList();

        // who each album belongs to (for the filter): its artist (composer, franchise) entries, else its songs' names
        owners = new Dictionary<AlbumInfo, List<string>>(ReferenceEqualityComparer.Instance);
        foreach (ArtistEntry a in artists)
            foreach (AlbumInfo al in a.Albums)
            {
                if (!owners.TryGetValue(al, out List<string>? list)) owners[al] = list = new List<string>();
                list.Add(a.Name);
            }
        HashSet<string> known = new(artists.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        foreach (AlbumInfo al in albums)
        {
            if (owners.ContainsKey(al)) continue;
            List<string> names = al.Tracks
                .SelectMany(t => category == "classical" ? new[] { t.Composer, t.ArtistKey } : category == "soundtracks" ? new[] { t.Franchise } : new[] { t.ArtistKey })
                .Where(n => !string.IsNullOrWhiteSpace(n) && known.Contains(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            owners[al] = names;
        }

        // the search: in the names, or (searching the lyrics) the albums with songs whose lyrics have the words
        string[] words = SearchText.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        LyricSearch lyrics = host.Lyrics;
        bool inLyrics = lyrics.On && words.Length > 0;
        if (inLyrics) lyrics.Ask(query);
        // (an open album shows the lines found under its songs)
        if (wall.OpenDetail is AlbumDetail open) open.ShowFound(inLyrics ? lyrics.LineOf : null);
        matching = words.Length == 0 ? albums
            : inLyrics ? albums.Where(a => a.Tracks.Any(t => lyrics.Has(t.Url))).ToList()
            : albums.Where(a => Matches(a, words)).ToList();

        // the filter's list: with a search, only the names that have albums found
        List<FilterItem> items = new();
        string kind = FilterKind;
        if (kind != "artists")
        {
            // a tag's values (genre, year, the game or series...), each with how many albums have it
            Dictionary<string, (int Count, string Cover)> values = new(StringComparer.OrdinalIgnoreCase);
            int without = 0;
            string withoutCover = "";
            foreach (AlbumInfo a in matching)
            {
                bool any = false;
                foreach (string v in TagValues(a, kind))
                {
                    any = true;
                    if (values.TryGetValue(v, out var x)) values[v] = (x.Count + 1, x.Cover);
                    else values[v] = (1, a.CoverUrl);
                }
                // the albums with nothing in this tag: their own row, last (Settings › Library)
                if (!any) { without++; if (withoutCover.Length == 0) withoutCover = a.CoverUrl; }
            }
            items.Add(new FilterItem(host.Loc.Format("desktop.all_tag", TagName(kind, host.Loc)), matching.Count, "", "all"));
            genreParents = null;
            genreFamilies.Clear();
            if (kind == "genre" && Config.DesktopGenreTree && values.Count > 0)
            {
                // genres and sub-genres: each genre counts its sub-genres' albums too; an open genre shows them under it
                genreParents = GenreTree.Parents(values.Keys, Config.GenreParents);
                foreach (string parent in genreParents.Values.Where(p => p.Length > 0 && !genreParents.ContainsKey(p)).ToList()) genreParents[parent] = "";
                Dictionary<string, (int Count, string Cover)> totals = new(StringComparer.OrdinalIgnoreCase);
                foreach (AlbumInfo a in matching)
                {
                    HashSet<string> under = new(StringComparer.OrdinalIgnoreCase);
                    foreach (string g in TagValues(a, "genre"))
                        for (string? step = g; !string.IsNullOrEmpty(step) && under.Add(step); step = genreParents.GetValueOrDefault(step)) { }
                    foreach (string g in under)
                        totals[g] = totals.TryGetValue(g, out var sum) ? (sum.Count + 1, sum.Cover) : (1, a.CoverUrl);
                }
                void AddLevel(string parent, int depth)
                {
                    foreach (string g in genreParents.Where(kv => string.Equals(kv.Value, parent, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key)
                                 .Where(totals.ContainsKey).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
                    {
                        int children = genreParents.Count(kv => string.Equals(kv.Value, g, StringComparison.OrdinalIgnoreCase) && totals.ContainsKey(kv.Key));
                        bool isOpen = children > 0 && expandedGenres.Contains(g);
                        items.Add(new FilterItem(g, totals[g].Count, totals[g].Cover, "tag", depth, children, isOpen));
                        if (isOpen) AddLevel(g, depth + 1);
                    }
                }
                AddLevel("", 0);
                values.Clear();   // (listed already)
            }
            IEnumerable<KeyValuePair<string, (int Count, string Cover)>> ordered = kind is "year" or "decade"
                ? values.OrderByDescending(v => v.Key, StringComparer.Ordinal)
                : kind == "period"
                    ? values.OrderBy(v => Array.FindIndex(PeriodOrder, p => host.Loc["period." + p] == v.Key))
                    : values.OrderBy(v => v.Key, StringComparer.CurrentCultureIgnoreCase);
            items.AddRange(ordered.Select(v => new FilterItem(v.Key, v.Value.Count, v.Value.Cover, "tag")));
            if (without > 0 && Config.DesktopTagNothing) items.Add(new FilterItem(NothingKey, without, withoutCover, "tag"));
        }
        else
        {
            Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
            foreach (AlbumInfo a in matching)
                if (owners.TryGetValue(a, out List<string>? names))
                    foreach (string n in names) counts[n] = counts.GetValueOrDefault(n) + 1;
            items.Add(new FilterItem(host.Loc[AllKey()], matching.Count, "", "all"));
            string pictureKind = category switch { "classical" => "composer", "soundtracks" => "franchise", _ => "artist" };
            List<FilterItem> named = artists.Where(a => counts.ContainsKey(a.Name) && (!Config.DesktopFavArtistsOnly || ArtistMarks.Current.IsFavorite(a.Name))).Select(a => new FilterItem(
                a.Name, counts[a.Name], a.Albums.FirstOrDefault()?.CoverUrl ?? a.CoverUrl, a.Kind == "franchise" ? "franchise" : pictureKind)).ToList();
            items.AddRange(named);
        }
        if (filterQuery.Length > 0)
        {
            string[] want = SearchText.Normalize(filterQuery).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // (a name in another script is found by its romanization too: "Utada" finds 宇多田ヒカル)
            string Searchable(string name) => SearchText.Normalize(name) + " "
                + (Romanizer.NeedsRomanization(name) && host.Romanizer.TryGet(name) is { Length: > 0 } roman ? SearchText.Normalize(roman) : "");
            items = items.Where((it, i) => i == 0 || want.All(w => Searchable(it.Name).Contains(w))).ToList();
        }
        ApplyFilterLook();
        int selected = filterName == null ? 0 : items.FindIndex(i => string.Equals(i.Name, filterName, StringComparison.OrdinalIgnoreCase));
        if (selected < 0)
        {
            selected = 0;
            filterName = null;
        }
        filters.SetItems(items, selected, keepOffset);
        // (askedAt: the line that asked — the same view was shown two or three times in a row, to find by whom)
        CrashLog.Mark($"desktop: library shown ({category}, {matching.Count} albums, {items.Count} filters, from {askedAt})");
        PaintFilterTabs();
        PaintViewTabs();
        ShowAlbums(keepOffset);
    }

    private void ShowAlbums(bool keepOffset)
    {
        IReadOnlyList<AlbumInfo> shown = filterName == null ? matching : matching.Where(a => InFilter(a, filterName)).ToList();
        ApplyGrouping();
        PaintGroupButton();
        // grouped by release type: the groups in their usual order (Albums, EPs, Singles…), each group sorted as chosen
        if (wall.GroupOf is { } groupOf && shown.Count > 1)
            shown = shown.OrderBy(a => TrackTags.ReleaseTypeRank(groupOf(a)))
                         .ThenBy(groupOf, StringComparer.CurrentCultureIgnoreCase).ToList();
        // classical's Works view: a text list grouped by composer (Settings › Library), else the wall of covers
        bool worksList = category == "classical" && Config.DesktopClassicalWorks && Config.DesktopWorksList;
        works.Visibility = worksList ? Visibility.Visible : Visibility.Collapsed;
        wall.Visibility = worksList ? Visibility.Collapsed : Visibility.Visible;
        if (worksList) works.SetWorks(shown);
        wall.SetAlbums(worksList ? Array.Empty<AlbumInfo>() : shown, keepOffset, keepIfSame: tabSwitching);
        matchingShown = shown.Count;
        PaintLetters();
        heading.Text = filterName ?? host.Loc["category." + category];
        count.Text = host.Loc.Format("desktop.albums_count", shown.Count);
        PaintArtistCard(shown);
        sortButton.Text = SortName(Config.DesktopSort) + (Config.DesktopSortDesc ? " ↓" : "")
            + (Config.DesktopSort2 != "none" ? " · " + SortName(Config.DesktopSort2) + (Config.DesktopSort2Desc ? " ↓" : "") : "");
        status.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        status.Text = query.Length > 0 ? host.Loc.Format("desktop.nothing_found", query) : host.Loc["desktop.empty"];
        // searching the lyrics: still reading them (the first time, every song's)
        LyricSearch lyrics = host.Lyrics;
        if (lyrics.On && query.Length > 0 && lyrics.Busy)
        {
            status.Visibility = Visibility.Visible;
            status.Text = lyrics.Progress.Length > 0 ? host.Loc.Format("search.lyrics_reading", lyrics.Progress) : host.Loc["search.lyrics_searching"];
        }
    }

    /// <summary>The card over the albums while one artist is picked (made once for that artist; gone for none).</summary>
    private void PaintArtistCard(IReadOnlyList<AlbumInfo> shown)
    {
        bool want = Config.DesktopArtistHeader && FilterKind == "artists" && !string.IsNullOrEmpty(filterName) && query.Length == 0 && shown.Count > 0 && category != "soundtracks";
        if (!want)
        {
            artistCard.Content = null;
            artistCardFor = null;
            return;
        }
        string key = category + "|" + filterName + "|" + shown.Count;
        if (artistCardFor == key && artistCard.Content != null) return;
        artistCardFor = key;
        artistCard.Content = ArtistHeaderView.Build(host, look, filterName!, shown);
    }

    private string AllKey() => category switch
    {
        "classical" => "desktop.all_composers",
        "soundtracks" => "desktop.all_franchises",
        _ => "desktop.all_artists",
    };

    private bool InFilter(AlbumInfo album, string name) =>
        name == NothingKey ? !TagValues(album, FilterKind).Any()
        : FilterKind == "genre" && genreParents != null
            ? TagValues(album, "genre").Any(g => GenreFamily(name).Contains(g))
        : FilterKind != "artists"
            ? TagValues(album, FilterKind).Any(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase))
            : owners.TryGetValue(album, out List<string>? names) && names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The "Nothing" row's name (the albums with nothing in the tab's tag).</summary>
    public const string NothingKey = "\u0001nothing";

    // ---- the tags a tab can list (Settings: the "+" beside the filter column's tabs)
    public static readonly string[] Tags = TrackTags.All;

    /// <summary>The tab shown in this category: "artists", or one of the tags added.</summary>
    private string FilterKind => KindHere != "artists" && TabsHere.Contains(KindHere) ? KindHere : "artists";

    /// <summary>This category's own tabs (each category has its own; at first, the ones added before 2.5).</summary>
    private List<string> TabsHere
    {
        get
        {
            if (!Config.DesktopFilterTabsBy.TryGetValue(category, out List<string>? list))
            {
                Config.DesktopFilterTabsBy[category] = list = new List<string>(Config.DesktopFilterTabs);
                if (category == "classical" && !list.Contains("work")) list.Add("work");   // (classical: its works, from the start)
            }
            return list;
        }
    }

    /// <summary>The tab shown in this category.</summary>
    private string KindHere
    {
        get => Config.DesktopFilterKindBy.TryGetValue(category, out string? k) ? k : Config.DesktopFilterKind;
        set => Config.DesktopFilterKindBy[category] = value;
    }

    /// <summary>An album's values of a tag (several when its songs differ, or a value lists several: "Rock; Pop").</summary>
    /// <summary>The lyrics search's line for a song, while searching the lyrics (null otherwise).</summary>
    private Func<string, string>? FoundLines => host.Lyrics.On && query.Trim().Length > 0 ? host.Lyrics.LineOf : null;

    private readonly HashSet<string> askedComposers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> askedWorks = new(StringComparer.OrdinalIgnoreCase);

    private void AskClassicalInfo(LibraryService lib)
    {
        List<string> names = lib.ComposersWithoutYears.Where(n => askedComposers.Add(n)).Take(200).ToList();
        if (names.Count > 0) host.Send(new { cmd = "composer_info", names });
        lib.UseSources("main", "main");
        var workList = lib.Albums.Where(a => a.IsWork && !lib.HasDetails(a) && askedWorks.Add(a.Artist + "\u0001" + a.Title))
            .Take(400).Select(a => new { composer = a.Artist, work = a.Title }).ToList();
        if (workList.Count > 0) host.Send(new { cmd = "work_info", works = workList });
    }

    private readonly Dictionary<string, string> composerPeriods = new(StringComparer.OrdinalIgnoreCase);   // composer → period id

    /// <summary>The periods in their order in time (the Period tab lists them so, not by name).</summary>
    private static readonly string[] PeriodOrder = { "renaissance", "baroque", "classical", "romantic", "modern20", "contemporary" };

    /// <summary>The composers' periods of an album's songs (by the composers' years; their names in the app's language).</summary>
    private IEnumerable<string> PeriodsOf(AlbumInfo album) => album.Tracks
        .SelectMany(t => (t.Composer.Length > 0 ? t.Composer : t.Artist).Split(new[] { ';', '/' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Select(c => composerPeriods.TryGetValue(c, out string? p) ? host.Loc["period." + p] : "")
        .Where(v => v.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase);

    private IEnumerable<string> TagValues(AlbumInfo album, string tag)
    {
        if (tag == "period") return PeriodsOf(album);
        IEnumerable<string> raw = album.Tracks.Select(t => TrackTags.Value(t, tag));
        bool split = tag is "genre" or "composer" or "albumartist" or "artist" or "soloists";
        // a genre tag with several genres (commas, semicolons, slashes): each is listed — or only the first, the album's
        // main genre (Settings › Library › Only the first genre)
        if (tag == "genre")
            return raw.SelectMany(v => Config.DesktopGenreFirstOnly ? new[] { GenreTree.Primary(v) } : GenreTree.All(v))
                .Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
        return raw.SelectMany(v => split ? v.Split(new[] { ';', '/' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : new[] { v.Trim() })
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The albums in groups by their release type, with a heading each (Albums, EPs, Singles, Live…) — only while one
    /// artist is picked, where it's the point of it. Off: one plain wall.
    /// </summary>
    /// <summary>The grouping button: lit while the groups are on, and only there while one artist is picked.</summary>
    private void PaintGroupButton()
    {
        if (groupButton == null) return;
        groupButton.Visibility = FilterKind == "artists" && !string.IsNullOrEmpty(filterName) ? Visibility.Visible : Visibility.Collapsed;
        groupButton.SetKind("queue", Config.GroupByReleaseType ? look.AccentBrush : look.SecondaryBrush);
    }

    private void ApplyGrouping()
    {
        bool oneArtist = FilterKind == "artists" && !string.IsNullOrEmpty(filterName);
        wall.GroupOf = Config.GroupByReleaseType && oneArtist
            ? a => a.ReleaseType.Length > 0 ? a.ReleaseType : host.Loc["desktop.type_other"]
            : null;
    }

    private static string YearOf(string year) => TrackTags.YearOf(year);

    /// <summary>The filter column's pictures, sizes and counts (Settings › Library); no pictures for a tag's values.</summary>
    private void ApplyFilterLook()
    {
        bool pictures = Config.DesktopArtistPics && FilterKind == "artists";
        double size = Config.DesktopArtistPicSize switch { "small" => 26, "large" => 54, _ => 38 };
        ShapeKind shape = Config.DesktopArtistShape == "squircle" ? ShapeKind.Squircle : ShapeKind.Circle;
        bool changed = filters.ShowPictures != pictures || Math.Abs(filters.PictureSize - size) > 0.1 || filters.PictureShape != shape || filters.ShowCounts != Config.DesktopFilterCounts;
        filters.ShowPictures = pictures;
        filters.PictureSize = size;
        filters.PictureShape = shape;
        filters.ShowCounts = Config.DesktopFilterCounts;
        if (changed) filters.Restyle(look);
    }

    private IEnumerable<AlbumInfo> AlbumsOf(string name) => matching.Where(a => InFilter(a, name));


    private static bool Matches(AlbumInfo album, string[] words)
    {
        string key = album.SearchKey;
        if (words.All(w => key.Contains(w, StringComparison.Ordinal))) return true;
        // a song of it: its title, artist...
        foreach (LibTrack t in album.Tracks)
        {
            string tk = t.SearchKey;
            if (words.All(w => tk.Contains(w, StringComparison.Ordinal) || key.Contains(w, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    // ================================================================ the filter's tabs, the views, the sorting

    private void SetFilterKind(string kind)
    {
        if (KindHere == kind) return;
        // (the new list comes in from the side of its tab: from the right when it's after the old one, else the left)
        List<string> order = new List<string> { "artists" }.Concat(TabsHere).ToList();
        int from = order.IndexOf(FilterKind), to = order.IndexOf(kind);
        KindHere = kind;
        bool hadFilter = filterName != null;
        filterName = null;
        host.SaveConfig();
        // (the albums don't change when nothing was filtered: they stay, the open one and its lyrics too)
        tabSwitching = !hadFilter;
        try { ShowAll(keepOffset: hadFilter ? false : true); }
        finally { tabSwitching = false; }
        SlideSideways(filters, to >= from ? 26 : -26);
        // (the tabs are made again: the line glides once they're placed)
        tabGlidePending = true;
        Dispatcher.BeginInvoke(new Action(() => { tabGlidePending = false; PlaceTabLine(animate: true, onlyIfMoved: false); }), DispatcherPriority.Loaded);
    }

    private bool tabGlidePending;
    private bool tabSwitching;
    private bool clickAwayHooked;

    private readonly Canvas tabLineCanvas = new() { IsHitTestVisible = false };
    private readonly Border tabLine = new() { Height = 2, CornerRadius = new CornerRadius(1), Width = 0 };
    private Rect tabLineAt = Rect.Empty;

    /// <summary>The line under the chosen tab: where it is (gliding there from the last one, when animated).</summary>
    private void PlaceTabLine(bool animate, bool onlyIfMoved)
    {
        FrameworkElement? chosen = filterTabs.Children.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, FilterKind));
        if (chosen == null || !chosen.IsLoaded || chosen.ActualWidth <= 0)
        {
            tabLine.Visibility = Visibility.Collapsed;
            return;
        }
        Point p = chosen.TranslatePoint(new Point(0, 0), tabLineCanvas);
        Rect at = new(p.X, p.Y + chosen.ActualHeight + 1, chosen.ActualWidth, 2);
        if (onlyIfMoved && tabLineAt == at) return;
        tabLine.Background = look.AccentBrush;
        tabLine.Visibility = Visibility.Visible;
        Canvas.SetTop(tabLine, at.Y);
        bool glide = animate && !tabLineAt.IsEmpty && Math.Abs(tabLineAt.Y - at.Y) < 1;
        tabLineAt = at;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        TimeSpan time = TimeSpan.FromMilliseconds(glide ? 280 : 0);
        if (!glide)
        {
            tabLine.BeginAnimation(Canvas.LeftProperty, null);
            tabLine.BeginAnimation(WidthProperty, null);
            Canvas.SetLeft(tabLine, at.X);
            tabLine.Width = at.Width;
            return;
        }
        tabLine.BeginAnimation(Canvas.LeftProperty, new System.Windows.Media.Animation.DoubleAnimation(at.X, time) { EasingFunction = ease });
        tabLine.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(at.Width, time) { EasingFunction = ease });
    }

    /// <summary>A list coming in sideways (another tab), fading in.</summary>
    private static void SlideSideways(FrameworkElement e, double from)
    {
        TranslateTransform move = new(from, 0);
        e.RenderTransform = move;
        TimeSpan time = TimeSpan.FromMilliseconds(260);
        System.Windows.Media.Animation.CubicEase ease = new() { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        e.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(from, 0, time) { EasingFunction = ease });
    }

    /// <summary>A part shown anew (another category, another list): fades in and rises a little (short; never blocks).</summary>
    private static void SlideIn(FrameworkElement e, double rise)
    {
        TranslateTransform move = new(0, rise);
        e.RenderTransform = move;
        TimeSpan time = TimeSpan.FromMilliseconds(220);
        System.Windows.Media.Animation.CubicEase ease = new() { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        e.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(rise, 0, time) { EasingFunction = ease });
    }

    private void PaintFavOnly() =>
        favOnlyButton?.SetKind(Config.DesktopFavArtistsOnly ? "heart" : "heart_off", Config.DesktopFavArtistsOnly ? look.AccentBrush : look.SecondaryBrush);

    private void PaintFilterTabs()
    {
        filterTabs.Children.Clear();
        string shown = FilterKind;
        void Tab(string key, string text, bool removable)
        {
            bool on = shown == key;
            TextBlock tab = new()
            {
                Text = look.Tab(text),
                FontSize = 13,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 16, 4),
                Foreground = on ? look.TextBrush : look.DimBrush,
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                FontFamily = look.TitleFont,
                Effect = on ? look.Glow : null,
            };
            tab.Tag = key;
            tab.MouseLeftButtonUp += (_, _) => SetFilterKind(key);
            if (removable)
            {
                tab.ToolTip = host.Loc["desktop.tab_remove_hint"];
                tab.MouseRightButtonUp += (_, e) =>
                {
                    DeskMenu.Show(tab, look, new List<DeskMenu.Item> { new(host.Loc["desktop.tab_remove"], () => RemoveTab(key), "clear") });
                    e.Handled = true;
                };
            }
            filterTabs.Children.Add(tab);
        }
        Tab("artists", host.Loc[category switch { "classical" => "desktop.composers", "soundtracks" => "desktop.franchises", _ => "desktop.artists" }], false);
        foreach (string tag in TabsHere) Tab(tag, TagName(tag, host.Loc), true);
        // "+": another tab, listing one of the library's tags
        TextBlock add = new() { Text = "+", FontSize = 15, Cursor = Cursors.Hand, Foreground = look.DimBrush, FontFamily = look.Font, Margin = new Thickness(0, -2, 0, 4), ToolTip = host.Loc["desktop.tab_add"] };
        add.MouseLeftButtonUp += (_, _) =>
        {
            // every tag, with a box to find one by typing: the ones Lyra knows, then every other tag the files have
            Dictionary<string, string> byName = TagChoices();
            if (byName.Count > 0)
                DeskPicker.Show(add, look, host.Loc["desktop.tab_add"], byName.Keys.ToList(), name => AddTab(TagKeyOf(byName, name)), beside: filterPane);
        };
        filterTabs.Children.Add(add);
        if (shown == "artists" && favOnlyButton != null)
        {
            filterTabs.Children.Add(favOnlyButton);
            PaintFavOnly();
        }
        filterSearchRow.Visibility = Config.DesktopFilterSearch ? Visibility.Visible : Visibility.Collapsed;
        filterFind.SetLook(filterSearch.Visibility == Visibility.Visible ? look.AccentBrush : look.DimBrush, look.HoverBrush);
        filterSearch.Foreground = look.TextBrush;
        filterSearch.CaretBrush = look.TextBrush;
        filterSearch.Background = look.HoverBrush;
        filterSearch.FontFamily = look.Font;
    }

    private readonly TextBox filterSearch = new()
    {
        Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4), FontSize = 13, BorderThickness = new Thickness(0),
        VerticalContentAlignment = VerticalAlignment.Center, Template = RoundBox(),
    };
    private readonly StackPanel filterSearchRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, -2, 12, 0) };
    private readonly DeskButton filterFind = new("search", 13, Brushes.Gray, null, null, 5);

    /// <summary>A text box with well-rounded corners (a pill).</summary>
    private static ControlTemplate RoundBox()
    {
        ControlTemplate t = new(typeof(TextBox));
        FrameworkElementFactory border = new(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        FrameworkElementFactory host = new(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        host.SetValue(ScrollViewer.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(host);
        t.VisualTree = border;
        return t;
    }
    private string filterQuery = "";

    private void AddTab(string tag)
    {
        if (!TabsHere.Contains(tag)) TabsHere.Add(tag);
        SetFilterKind(tag);
        PaintFilterTabs();
    }

    private void RemoveTab(string tag)
    {
        TabsHere.Remove(tag);
        if (KindHere == tag) KindHere = "artists";
        filterName = null;
        host.SaveConfig();
        ShowAll(keepOffset: false);
    }

    private void PaintViewTabs()
    {
        viewTabs.Children.Clear();
        if (category != "classical") return;
        foreach ((string key, bool works) in new[] { ("desktop.view_albums", false), ("desktop.view_works", true) })
        {
            bool on = Config.DesktopClassicalWorks == works;
            Border tab = new()
            {
                Padding = new Thickness(12, 5, 12, 5),
                CornerRadius = new CornerRadius(DesktopLook.R(5)),
                Background = on ? look.HoverBrush : Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = look.Tab(host.Loc[key]), FontSize = 12.5, FontFamily = look.Font, Foreground = on ? look.TextBrush : look.SecondaryBrush, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal },
            };
            tab.MouseLeftButtonUp += (_, _) =>
            {
                if (Config.DesktopClassicalWorks == works) return;
                Config.DesktopClassicalWorks = works;
                host.SaveConfig();
                ShowAll(keepOffset: false);
                // (the works come in from the right, the albums from the left: the tabs' order)
                FrameworkElement now = this.works.Visibility == Visibility.Visible ? this.works : wall!;
                DeskAnim.SlideIn(now, works ? 40 : -40, 0, 260);
            };
            viewTabs.Children.Add(tab);
        }
    }

    /// <summary>The albums in their new order: they fade and rise in (a new order, not a jump).</summary>
    private void Resorted()
    {
        ShowAll(keepOffset: false);
        DeskAnim.SlideIn(wall!, 0, 18, 280);
    }

    /// <summary>A sort's name: "Year", or a tag's ("Conductor") when sorted by a tag.</summary>
    private string SortName(string field) => field.StartsWith("tag:", StringComparison.Ordinal)
        ? TagName(field[4..], host.Loc)
        : host.Loc[field == "none" ? "desktop.sort_none" : "desktop.sort_" + field];

    /// <summary>A tag's name as shown: the app's word for it, or the name it has in the files (a custom one).</summary>
    public static string TagName(string tag, Localizer? loc = null) => tag.StartsWith("x_", StringComparison.Ordinal)
        ? Core.Local.TagIO.CustomNames.TryGetValue(tag, out string? own) ? own : tag[2..].ToUpperInvariant()
        : loc?[("desktop.tag_" + tag)] ?? tag;

    /// <summary>The list of every tag, with a search box: the albums sorted by the one picked (first, or then by).</summary>
    /// <summary>
    /// Every tag that can be picked, by the name shown: the ones Lyra knows, then every other tag the files have (those
    /// start with "· ", and are read from the files once picked).
    /// </summary>
    private Dictionary<string, string> TagChoices(bool forTab = true)
    {
        Dictionary<string, string> byName = new(StringComparer.CurrentCultureIgnoreCase);
        foreach (string t in Tags.Where(t => (!forTab || !TabsHere.Contains(t)) && (forTab || t != "period")))
            byName.TryAdd(host.Loc["desktop.tag_" + t], t);
        // the custom tags already read (MOOD…), then the rest found in the files
        foreach (string name in Config.CustomTags) byName.TryAdd(name, Core.Local.TagIO.CustomKeyOf(name));
        foreach (string name in host.TagNames) byName.TryAdd("·  " + name, "?" + name);
        return byName;
    }

    /// <summary>A picked name's tag key; a tag that was only in the files is set up for reading first.</summary>
    private string TagKeyOf(Dictionary<string, string> byName, string name)
    {
        string key = byName.TryGetValue(name, out string? k) ? k : name;
        return key.StartsWith("?", StringComparison.Ordinal) ? host.UseCustomTag(key[1..]) : key;
    }

    private void PickSortTag(bool then)
    {
        Dictionary<string, string> byName = TagChoices(forTab: false);
        DeskPicker.Show(sortButton, look, host.Loc[then ? "desktop.sort_then_tag" : "desktop.sort_tag"], byName.Keys.ToList(), name =>
        {
            string picked = TagKeyOf(byName, name);
            if (then) Config.DesktopSort2 = "tag:" + picked;
            else Config.DesktopSort = "tag:" + picked;
            host.SaveConfig();
            Resorted();
        });
    }

    private void SortMenu()
    {
        List<DeskMenu.Item> items = new();
        foreach (string field in new[] { "artist", "title", "year", "type", "tracks" })
        {
            string text = host.Loc["desktop.sort_" + field] + (Config.DesktopSort == field ? "  ✓" : "");
            items.Add(new DeskMenu.Item(text, () =>
            {
                Config.DesktopSort = field;
                host.SaveConfig();
                Resorted();
            }));
        }
        bool byTag = Config.DesktopSort.StartsWith("tag:", StringComparison.Ordinal);
        items.Add(new DeskMenu.Item((byTag ? SortName(Config.DesktopSort) + "  ✓" : host.Loc["desktop.sort_tag"]) + "\t…", () => PickSortTag(then: false)));
        items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["desktop.sort_desc"] + (Config.DesktopSortDesc ? "  ✓" : ""), () =>
        {
            Config.DesktopSortDesc = !Config.DesktopSortDesc;
            host.SaveConfig();
            Resorted();
        }));
        // then by: the albums the first sort leaves together (same artist, same year...) in this order
        items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["desktop.sort_then"], null));
        foreach (string field in new[] { "none", "artist", "title", "year", "type", "tracks" })
        {
            if (field == Config.DesktopSort) continue;
            string text = host.Loc[field == "none" ? "desktop.sort_none" : "desktop.sort_" + field] + (Config.DesktopSort2 == field ? "  ✓" : "");
            items.Add(new DeskMenu.Item(text, () =>
            {
                Config.DesktopSort2 = field;
                host.SaveConfig();
                Resorted();
            }));
        }
        bool thenTag = Config.DesktopSort2.StartsWith("tag:", StringComparison.Ordinal);
        items.Add(new DeskMenu.Item((thenTag ? SortName(Config.DesktopSort2) + "  ✓" : host.Loc["desktop.sort_tag"]) + "\t…", () => PickSortTag(then: true)));
        if (Config.DesktopSort2 != "none")
            items.Add(new DeskMenu.Item(host.Loc["desktop.sort_then_desc"] + (Config.DesktopSort2Desc ? "  ✓" : ""), () =>
            {
                Config.DesktopSort2Desc = !Config.DesktopSort2Desc;
                host.SaveConfig();
                Resorted();
            }));
        DeskMenu.Show(sortButton, look, items);
    }

    // ================================================================ menus

    /// <summary>The booklet looked up under other names: the artist and the title as MusicBrainz knows them.</summary>
    private FrameworkElement BookletNamesPanel(AlbumInfo album, List<string> urls, Action close)
    {
        StackPanel panel = new() { Width = 260 };
        panel.Children.Add(new TextBlock { Text = host.Loc["booklet.find_as"], FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        TextBox Box(string label, string value)
        {
            panel.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 4, 0, 3) });
            TextBox box = new()
            {
                Text = value, FontSize = 13, FontFamily = look.Font, Padding = new Thickness(7, 4, 7, 4), BorderThickness = new Thickness(0),
                Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = Brushes.Transparent,
            };
            panel.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = look.HoverBrush, Child = box });
            return box;
        }
        TextBox artistBox = Box(host.Loc["booklet.find_as_artist"], album.Artist);
        TextBox albumBox = Box(host.Loc["booklet.find_as_album"], album.Title);
        void Go()
        {
            if (artistBox.Text.Trim().Length == 0 || albumBox.Text.Trim().Length == 0) return;
            close();
            host.Send(new { cmd = "booklets_find", urls, artist = artistBox.Text.Trim(), album = albumBox.Text.Trim() });
        }
        foreach (TextBox b in new[] { artistBox, albumBox })
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } };
        Border find = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 10, 0, 0),
            Background = look.AccentBrush, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = host.Loc["booklet.find_go"], FontSize = 13, FontFamily = look.Font, Foreground = Brushes.White },
        };
        find.MouseLeftButtonUp += (_, e) => { e.Handled = true; Go(); };
        panel.Children.Add(find);
        return panel;
    }

    private void AlbumMenu(AlbumInfo album, UIElement at)
    {
        // several albums chosen (Ctrl/Shift + click) and this one among them: the menu acts on all of them
        IReadOnlyList<AlbumInfo> many = wall.ChosenAlbums;
        CrashLog.Mark($"desktop: album menu for \"{album.Title}\" ({many.Count} chosen, this one among them: {wall.IsChosen(album)})");
        // chosen albums, whether or not the one right-clicked is among them: the menu acts on all of them
        if (many.Count > 1 && !wall.IsChosen(album)) many = many.Append(album).ToList();
        if (many.Count > 1)
        {
            // (a bundled album is all its versions: its first one's songs alone left the others unedited)
            List<LibTrack> songs = many.SelectMany(a => (a.Versions ?? new List<AlbumInfo> { a }).SelectMany(v => v.Tracks))
                .GroupBy(t => t.Url, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            List<string> all = songs.Select(t => t.Url).ToList();
            string heading = host.Loc.Format("desktop.albums_chosen", many.Count);
            List<DeskMenu.Item> manyItems = new()
            {
                new(heading, null),
                DeskMenu.Item.Line,
                new(host.Loc["desktop.edit_albums_tags"], () => EditTags?.Invoke(songs, false, heading), "settings"),
                new(host.Loc["desktop.play"], () => host.PlayTracks(all, 0), "play"),
                new(host.Loc["desktop.shuffle"], () => host.QueueWith(QueueMode.Shuffle, all), "shuffle"),
                new(host.Loc["desktop.play_next"], () => host.QueueWith(QueueMode.Next, all), "queue_next"),
                new(host.Loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, all), "queue_add"),
                new(host.Loc["playlist.add_to"], () => PlaylistMenu(all, at), "queue_add", Side: close => PlaylistPanel(all, close)),
                new(host.Loc["desktop.love_album"], () =>
                {
                    foreach (AlbumInfo a in many) AlbumMarks.Current.SetFavorite(a, true);
                    host.ShowToast(host.Loc["desktop.album_loved"]);
                }, "heart"),
            };
            if (host.CanOrganize) manyItems.Add(new(host.Loc["desktop.organize_album"], () => host.OrganizeAsk(all), "queue_add"));
            if (host.CanOrganize) manyItems.Add(new(host.Loc["review.retag"], () => host.RetagAlbums(all), "search"));
            if (host.CanOrganize) manyItems.Add(new(host.Loc["lyr.find_many"], () => host.DownloadLyrics(all), "lyrics"));
            if (host.CanOrganize) manyItems.Add(new(host.Loc["convert.menu"], null, "queue_add", Side: close => ConvertMenu.Panel(host, look, all, close)));
            if (host.CanOrganize) manyItems.Add(new(host.Loc["remove.menu"], null, "clear", Side: close => RemovePanel(all, heading, close)));
            manyItems.Add(DeskMenu.Item.Line);
            manyItems.Add(new(host.Loc["desktop.clear_chosen"], wall.ClearChosen, "clear"));
            DeskMenu.Show(at, look, manyItems);
            return;
        }
        List<string> urls = album.Tracks.Select(t => t.Url).ToList();
        List<DeskMenu.Item> items = new()
        {
            new(host.Loc["desktop.play"], () => host.PlayTracks(urls, 0), "play"),
            new(host.Loc["desktop.shuffle"], () => host.QueueWith(QueueMode.Shuffle, urls), "shuffle"),
            new(host.Loc["desktop.play_next"], () => host.QueueWith(QueueMode.Next, urls), "queue_next"),
            new(host.Loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, urls), "queue_add"),
            DeskMenu.Item.Line,
            new(host.Loc[AlbumMarks.Current.IsFavorite(album) ? "desktop.unlove_album" : "desktop.love_album"], () =>
            {
                bool now = !AlbumMarks.Current.IsFavorite(album);
                AlbumMarks.Current.SetFavorite(album, now);
                host.ShowToast(host.Loc[now ? "desktop.album_loved" : "desktop.album_unloved"]);
                wall.RefreshMarks();
            }, AlbumMarks.Current.IsFavorite(album) ? "heart_off" : "heart"),
            new(host.Loc["desktop.edit_album_tags"], () => EditTags?.Invoke(album.Tracks, true, album.Title), "settings"),
            new(host.Loc["desktop.open_folder"], () => OpenFolder(album.Tracks.FirstOrDefault()?.Url), "queue"),
        };
        // another album made a version of this one's (Japanese release, deluxe, vinyl…): picked from a list, then "join as"
        if (host.CanOrganize) items.Insert(items.Count - 1, new(host.Loc["version.join"] + "…", () => JoinWithAnother(album, at), "queue_add"));
        // its songs added to a playlist (or to a new one)
        items.Add(new(host.Loc["playlist.add_to"], () => PlaylistMenu(urls, at), "queue_add", Side: close => PlaylistPanel(urls, close)));
        // its songs moved into place by the folder patterns (after a question with the new places)
        if (host.CanOrganize) items.Add(new(host.Loc["desktop.organize_album"], () => host.OrganizeAsk(urls), "queue_add"));
        if (host.CanOrganize)
        {
            // ("Download Tags" is in the tag editor now)
            items.Add(new(host.Loc["lyr.find_many"], () => host.DownloadLyrics(urls), "lyrics"));
            items.Add(new(host.Loc["convert.menu"], null, "queue_add", Side: close => ConvertMenu.Panel(host, look, urls, close)));
            items.Add(DeskMenu.Item.Line);
            items.Add(new(host.Loc["remove.menu"], null, "clear", Side: close => RemovePanel(urls, album.Title, close)));
        }
        List<string> favorites = album.Tracks.Where(t => t.Favorite).Select(t => t.Url).ToList();
        if (favorites.Count > 0)
        {
            items.Insert(4, new(host.Loc["desktop.queue_favorites"], () => host.QueueWith(QueueMode.Last, favorites), "queue_add"));
            items.Insert(4, new(host.Loc["desktop.play_favorites"], () => host.PlayTracks(favorites, 0), "heart"));
        }
        if (Booklets.Has(album)) items.Insert(4, new(host.Loc["booklet.open"], () => OpenBooklet?.Invoke(album), "book"));
        else
        {
            List<string> bookUrls = album.Tracks.Select(t => t.Url).ToList();
            // a click looks for it; beside it, a panel to look for it under other names (a romanized artist, the original
            // title, another edition's name)
            items.Add(new(host.Loc["desktop.booklet_find"], () => host.Send(new { cmd = "booklets_find", urls = bookUrls }), "book",
                Side: close => BookletNamesPanel(album, bookUrls, close)));
        }
        AddPluginItems(items, PluginContext.FromAlbum(album));
        DeskMenu.Show(at, look, items);
    }

    /// <summary>
    /// "Join with another": this album becomes a version of one picked from a list (searched by name, as the quick search
    /// does); then "join as" asks what makes it different (its release version or its media type). Its songs take the other's
    /// album name and artist, and the tag that tells them apart; the bundle's reason is switched on.
    /// </summary>
    private void JoinWithAnother(AlbumInfo album, UIElement at)
    {
        Dictionary<string, AlbumInfo> byName = new(StringComparer.CurrentCultureIgnoreCase);
        foreach (AlbumInfo other in host.Library.Albums.Where(a => !a.IsWork && !ReferenceEquals(a, album) && a.Versions?.Contains(album) != true))
        {
            string label = other.Title + "  —  " + other.Artist + (other.Year.Length >= 4 ? "  (" + other.Year[..4] + ")" : "");
            for (int n = 2; byName.ContainsKey(label); n++) label = other.Title + "  —  " + other.Artist + " (" + n + ")";
            byName[label] = other;
        }
        DeskPicker.Show(at, look, host.Loc["version.join_pick"], byName.Keys.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList(), name =>
        {
            if (!byName.TryGetValue(name, out AlbumInfo? target)) return;
            void Join(string key, string value)
            {
                string artist = target.Tracks.Select(t => t.AlbumArtist).FirstOrDefault(a => a.Length > 0) ?? target.Artist;
                List<string> urls = album.Tracks.Select(t => t.Url).ToList();
                Dictionary<string, string> tags = new() { ["album"] = target.Title, ["album_artist"] = artist, [key] = value.Trim() };
                host.Send(new { cmd = "set_tags", urls, tags });
                host.Library.ApplyTagChanges(urls, tags);
                // (the reason is on, else the two stay apart)
                AppConfig c = host.Config;
                if (key == "release_version") c.BundleByVersion = true; else c.BundleByMedia = true;
                host.SaveConfig();
                host.Library.SetBundles(c.BundleByVersion, c.BundleByMedia, c.BundleByFormat);
                host.ShowToast(host.Loc.Format("version.joined", album.Title, target.Title));
            }
            List<DeskMenu.Item> how = new() { new(host.Loc["version.join_as"], null), DeskMenu.Item.Line };
            // the editions already in the library first, then the usual ones not yet used
            List<string> presets = host.Library.Tracks.Select(t => t.ReleaseVersion.Trim()).Where(v => v.Length > 0)
                .Concat(new[] { host.Loc["version.standard"], "Deluxe", "Japanese", "Remaster", "Limited" })
                .Distinct(StringComparer.CurrentCultureIgnoreCase).Take(12).ToList();
            foreach (string preset in presets)
                how.Add(new(host.Loc["version.as_version"] + ": " + preset, () => Join("release_version", preset), "queue_add"));
            how.Add(new(host.Loc["version.as_version"] + "…", () => DeskPrompt.Show(at, look, host.Loc["version.as_version"], "", v => { if (v.Trim().Length > 0) Join("release_version", v); }), "settings"));
            how.Add(new(host.Loc["version.as_media"] + "…", () => DeskPrompt.Show(at, look, host.Loc["version.as_media"], "", v => { if (v.Trim().Length > 0) Join("media_type", v); }), "settings"));
            DeskMenu.Show(at, look, how);
        });
    }

    /// <summary>The plugins' actions for this album or artist (Find on Soulseek...), under a line.</summary>
    private void AddPluginItems(List<DeskMenu.Item> items, PluginContext context)
    {
        List<PopupItem> plugins = host.PluginItems(context);
        if (plugins.Count == 0) return;
        items.Add(DeskMenu.Item.Line);
        foreach (PopupItem p in plugins) items.Add(new DeskMenu.Item(p.Label, p.Activate, "search"));
    }

    /// <summary>"Remove from library" as a panel beside the menu row: hide, move out, or delete (to the Recycle Bin).</summary>
    private FrameworkElement RemovePanel(IReadOnlyList<string> urls, string title, Action close)
    {
        StackPanel panel = new() { Width = 300 };
        panel.Children.Add(new TextBlock
        {
            Text = host.Loc.Format("remove.title", title), FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font,
            Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8),
        });
        foreach ((string how, string label, string detail) in host.RemoveWays)
        {
            string h = how;
            StackPanel text = new();
            text.Children.Add(new TextBlock { Text = label, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush });
            text.Children.Add(new TextBlock { Text = detail, FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap });
            Border row = new() { Child = text, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; close(); host.RemoveAlbums(urls, title, h); };
            panel.Children.Add(row);
        }
        return panel;
    }

    /// <summary>One song's lyrics, as a panel beside the menu row: download, download again, upload, and the tag.</summary>
    private FrameworkElement LyricsPanel(LibTrack track, Action close)
    {
        StackPanel panel = new() { Width = 260 };
        panel.Children.Add(new TextBlock
        {
            Text = host.Loc["lyr.menu"], FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font,
            Foreground = look.TextBrush, Margin = new Thickness(0, 0, 0, 8),
        });
        void Row(string text, Action run, bool ticked = false)
        {
            DockPanel line = new() { LastChildFill = true };
            if (ticked)
            {
                TextBlock tick = new() { Text = "✓", FontSize = 13, FontFamily = look.Font, Foreground = look.AccentBrush, Margin = new Thickness(10, 0, 0, 0) };
                DockPanel.SetDock(tick, Dock.Right);
                line.Children.Add(tick);
            }
            line.Children.Add(new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            Border row = new()
            {
                Child = line, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(DesktopLook.R(5)),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; close(); run(); };
            panel.Children.Add(row);
        }
        Row(host.Loc["lyr.find_many"], () => host.DownloadLyrics(new[] { track.Url }));
        Row(host.Loc["lyr.share"], () => host.ShareLyrics(track.Url));
        Row(host.Loc["lyr.none_mark"], () => host.SetNoLyrics(track.Url, !NoLyricsMarks.Has(track.Url)), NoLyricsMarks.Has(track.Url));
        return panel;
    }

    /// <summary>
    /// "Add to playlist" as a panel beside the row: each playlist, and a new one (its name typed) — the menu stays put.
    /// </summary>
    private FrameworkElement PlaylistPanel(IReadOnlyList<string> urls, Action close)
    {
        if (host.Playlists.Count == 0) host.Send(new { cmd = "get_playlists" });
        StackPanel panel = new() { Width = 250 };
        panel.Children.Add(new TextBlock
        {
            Text = host.Loc["playlist.add_to"], FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font,
            Foreground = look.TextBrush, Margin = new Thickness(0, 0, 0, 8),
        });
        Border Row(string text, Action run)
        {
            Border row = new()
            {
                Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis },
                Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(DesktopLook.R(5)),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; close(); run(); };
            return row;
        }
        // a new playlist: its name typed right here
        TextBox name = new()
        {
            FontSize = 13, FontFamily = look.Font, Padding = new Thickness(7, 4, 7, 4), BorderThickness = new Thickness(0),
            Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = Brushes.Transparent,
        };
        name.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || name.Text.Trim().Length == 0) return;
            e.Handled = true;
            string typed = name.Text.Trim();
            close();
            host.Send(new { cmd = "playlist_create", name = typed, urls });
            host.Send(new { cmd = "get_playlists" });
            host.ShowToast(host.Loc.Format("playlist.added", urls.Count, typed));
        };
        panel.Children.Add(new TextBlock { Text = host.Loc["playlist.new"], FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 0, 0, 3) });
        panel.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = look.HoverBrush, Child = name, Margin = new Thickness(0, 0, 0, 8) });
        foreach (PlaylistInfo p in host.Playlists)
        {
            PlaylistInfo list = p;
            panel.Children.Add(Row(list.Name, () =>
            {
                host.Send(new { cmd = "playlist_add", url = list.Url, urls });
                host.ShowToast(host.Loc.Format("playlist.added", urls.Count, list.Name));
            }));
        }
        return panel;
    }

    /// <summary>"Add to playlist": the playlists, and a new one (its name typed).</summary>
    public void PlaylistMenu(IReadOnlyList<string> urls, UIElement at)
    {
        List<DeskMenu.Item> items = new()
        {
            new(host.Loc["playlist.new"], () => DeskPrompt.Show(at, look, host.Loc["playlist.new"], "", name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return;
                host.Send(new { cmd = "playlist_create", name = name.Trim(), urls });
                host.Send(new { cmd = "get_playlists" });
                host.ShowToast(host.Loc.Format("playlist.added", urls.Count, name.Trim()));
            }), "queue_add"),
        };
        if (host.Playlists.Count > 0) items.Add(DeskMenu.Item.Line);
        foreach (PlaylistInfo p in host.Playlists)
            items.Add(new(p.Name, () =>
            {
                host.Send(new { cmd = "playlist_add", url = p.Url, urls });
                host.ShowToast(host.Loc.Format("playlist.added", urls.Count, p.Name));
            }, "queue"));
        if (host.Playlists.Count == 0) host.Send(new { cmd = "get_playlists" });
        DeskMenu.Show(at, look, items);
    }

    /// <summary>The file's folder in Explorer, the file chosen in it.</summary>
    private void OpenFolder(string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        try
        {
            if (System.IO.File.Exists(url))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{url}\"") { UseShellExecute = true });
            else if (System.IO.Path.GetDirectoryName(url) is string dir && System.IO.Directory.Exists(dir))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            else host.ShowToast(host.Loc["desktop.folder_missing"]);
        }
        catch (Exception ex)
        {
            CrashLog.Write("desktop: open folder", ex);
        }
    }

    private IEnumerable<DeskMenu.Item> OtherVersionItems(LibTrack track, UIElement at)
    {
        List<LibTrack> others = SongVersions.Others(track, host.Library.Tracks);
        if (others.Count == 0) yield break;
        // a sub menu beside the row: each version (and which kind), played when chosen
        yield return new(host.Loc["version.others"], null, "queue", Side: close =>
        {
            StackPanel panel = new() { Width = 320 };
            foreach (LibTrack o in others.Take(20))
            {
                LibTrack song = o;
                string kind = SongVersions.KindLabel(song, k => host.Loc[k]);
                StackPanel text = new();
                text.Children.Add(new TextBlock { Text = song.Title, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock
                {
                    Text = song.Artist + (kind.Length > 0 ? "  ·  " + kind : ""), FontSize = 11.5, FontFamily = look.Font,
                    Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis,
                });
                Border row = new() { Child = text, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (_, e) => { e.Handled = true; close(); host.PlayTracks(new List<string> { song.Url }, 0); };
                panel.Children.Add(row);
            }
            return panel;
        });
    }

    private void TrackMenu(LibTrack track, int index, UIElement at)
    {
        AlbumInfo? album = wall.ExpandedAlbum;
        List<string> urls = album?.Tracks.Select(t => t.Url).ToList() ?? new List<string> { track.Url };
        // several songs chosen (Ctrl/Shift+click): the menu acts on all of them
        IReadOnlyList<LibTrack> chosen = (wall.OpenDetail as AlbumDetail)?.SelectedTracks ?? Array.Empty<LibTrack>();
        if (chosen.Count > 1 && chosen.Contains(track))
        {
            List<string> some = chosen.Select(t => t.Url).ToList();
            List<DeskMenu.Item> several = new()
            {
                new(host.Loc.Format("desktop.play_these", chosen.Count), () => host.PlayTracks(some, 0), "play"),
                new(host.Loc["desktop.play_next"], () => host.QueueWith(QueueMode.Next, some), "queue_next"),
                new(host.Loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, some), "queue_add"),
                new(host.Loc["playlist.add_to"], () => PlaylistMenu(some, at), "queue_add", Side: close => PlaylistPanel(some, close)),
                DeskMenu.Item.Line,
                new(host.Loc.Format("desktop.edit_these_tags", chosen.Count), () => EditTags?.Invoke(chosen, false, host.Loc.Format("desktop.songs_count", chosen.Count)), "settings"),
                new(host.Loc["desktop.open_folder"], () => OpenFolder(track.Url), "queue"),
            };
            if (host.CanOrganize) several.Add(new(host.Loc["convert.menu"], null, "queue_add", Side: close => ConvertMenu.Panel(host, look, some, close)));
            DeskMenu.Show(at, look, several);
            return;
        }
        List<DeskMenu.Item> menu = new()
        {
            new(host.Loc["desktop.play_from"], () => host.PlayTracks(urls, index), "play"),
            new(host.Loc["desktop.play_next"], () => host.QueueWith(QueueMode.Next, new[] { track.Url }), "queue_next"),
            new(host.Loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, new[] { track.Url }), "queue_add"),
            new(host.Loc["playlist.add_to"], () => PlaylistMenu(new[] { track.Url }, at), "queue_add", Side: close => PlaylistPanel(new[] { track.Url }, close)),
            DeskMenu.Item.Line,
            new(host.Loc[track.Favorite ? "desktop.unlove" : "desktop.love"], () =>
            {
                host.SetFavorite(track.Url, !track.Favorite);
                track.Favorite = !track.Favorite;
                if (album != null) wall.Open(album, scroll: false);   // its heart drawn again
            }, track.Favorite ? "heart_off" : "heart"),
            // banned: skipped whenever it comes (a stop sign beside it); unbanned the same way
            new(host.Loc[track.Banned ? "desktop.unban" : "desktop.ban"], () =>
            {
                host.SetBan(track.Url, !track.Banned);
                track.Banned = !track.Banned;
                if (track.Banned) track.Favorite = false;
                if (album != null) wall.Open(album, scroll: false);
            }, "ban"),
            new(host.Loc["desktop.edit_tags"], () => EditTags?.Invoke(new[] { track }, false, track.DisplayTitle), "settings"),
            // everything about this song's lyrics, in a panel of its own beside the row
            new(host.Loc["lyr.menu"], null, "lyrics", Side: close => LyricsPanel(track, close)),
            new(host.Loc["desktop.open_folder"], () => OpenFolder(track.Url), "queue"),
        };
        if (host.CanOrganize) menu.Add(new(host.Loc["convert.menu"], null, "queue_add", Side: close => ConvertMenu.Panel(host, look, new[] { track.Url }, close)));
        if (host.CanWatchVideos)
            menu.Insert(4, new DeskMenu.Item(host.Loc["desktop.music_video"], () => host.WatchMusicVideo(PluginContext.FromTrack(track)), "film"));
        // its remixes, instrumentals, live takes and covers (by the tags, else by the titles)
        int editAt = menu.FindIndex(x => x.Text == host.Loc["desktop.edit_tags"]);
        foreach (DeskMenu.Item other in OtherVersionItems(track, at)) menu.Insert(editAt + 1, other);
        DeskMenu.Show(at, look, menu);
    }

    /// <summary>The filter set to this artist (composer, franchise): its albums only.</summary>
    public void ShowArtist(string name)
    {
        if (KindHere != "artists")
        {
            KindHere = "artists";
            host.SaveConfig();
        }
        filterName = name;
        // (a name with no albums in the list, as a song's artist that isn't the album's: the whole category instead)
        if (query.Length > 0)
        {
            query = "";
            CategoryChanged?.Invoke(category);
        }
        ShowAll(keepOffset: false);
        filters.Select(filters.Selected, reveal: true);
    }
}
