using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

// The home screen's other looks (Settings › Appearance › Main Menu › Home style):
//   hub   — big tiles (Now Playing, Library, Search, Videos, Queue, Settings) over shelves of albums;
//   shelf — the menu across the top; the "top shelf" under it shows what is in the item you are on (Library: the categories).
// "list" is the classic menu (MainMenuScreen.cs). The entries, their shortcuts and what they open are the same in all three.
public sealed partial class MainMenuScreen
{
    private sealed record HomeAlbum(string Title, string Artist, string Category, string CoverKey, List<string> Urls);

    /// <summary>One thing that can be chosen on the hub or the top shelf: a tile, an album, a category card, the review line.</summary>
    private sealed class Spot
    {
        public required Border Host { get; init; }
        public required Action Activate { get; init; }
        public int Entry { get; init; } = -1;        // the menu entry it stands for (tiles and the top shelf's menu)
        public ScrollViewer? Row { get; init; }      // the row that scrolls sideways to show it
        public Action? Open { get; init; }           // X / Square (an album): its page in the library
    }

    private string HomeStyle => Host.Config.HomeStyle is "hub" or "shelf" ? Host.Config.HomeStyle : "list";

    private Grid listRoot = null!;
    private readonly Grid hubRoot = new() { Margin = new Thickness(110, 60, 110, 96), Visibility = Visibility.Collapsed };
    private readonly Grid shelfRoot = new() { Margin = new Thickness(110, 54, 110, 96), Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer progressTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private HtpcVideo.VideoItem? shownVideo;

    // the whole look scrolls up and down; each row of tiles or albums sideways (all follow the choice)
    private readonly ScrollViewer hubScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly ScrollViewer shelfScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    // the zones (rows) of the look shown: each a list of spots; zone 0 is the tiles / the menu
    private readonly List<List<Spot>> zones = new();
    private int zone, spot;
    private readonly Dictionary<int, int> spotInZone = new();

    // Now Playing's own parts on the hub and the top shelf
    private readonly Image npCover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock npLabel = new() { FontSize = 15, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock npTitle = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock npArtist = new() { FontSize = 18, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border npTrack = new() { Height = 5, CornerRadius = new CornerRadius(2.5) };
    private readonly Border npFill = new() { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly TextBlock npTimes = new() { FontSize = 14 };

    private List<HomeAlbum> allAlbums = new();
    private int shelfEntry;   // top shelf: the menu item the shelf shows

    private static readonly Dictionary<string, string> EntryIcons = new()
    {
        ["menu.now_playing"] = "M9 18V5l12-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM21 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z",
        ["menu.library"] = "M4 19V5M9 19V5M14 19l4-14 3 1-4 14z",
        ["menu.search"] = "M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM21 21l-5-5",
        ["menu.videos"] = "M4 6h12v12H4zM16 10l5-3v10l-5-3z",
        ["menu.youtube"] = "M6 5h12a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3V8a3 3 0 0 1 3-3zM10 9v6l5-3z",
        ["menu.queue"] = "M4 6h16M4 12h16M4 18h10",
        ["menu.find_music"] = "M12 3v12M7 10l5 5 5-5M5 20h14",
        ["menu.review"] = "M12 3l2.6 5.6 6.1.7-4.5 4.2 1.2 6L12 16.6 6.6 19.5l1.2-6L3.3 9.3l6.1-.7z",
        ["menu.settings"] = "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM4 12h2M18 12h2M12 4v2M12 18v2M6.3 6.3l1.4 1.4M16.3 16.3l1.4 1.4M6.3 17.7l1.4-1.4M16.3 7.7l1.4-1.4",
        ["menu.exit"] = "M10 4H5v16h5M14 8l4 4-4 4M18 12H9",
        ["menu.movies_library"] = "M4 6h12v12H4zM16 10l5-3v10l-5-3z",
    };

    private static readonly Color TileFill = Color.FromArgb(0x16, 255, 255, 255);
    private static readonly Color TileFillOn = Color.FromArgb(0x26, 255, 255, 255);

    /// <summary>Called once by the constructor: the two other looks are made (hidden) next to the list.</summary>
    private void BuildStyles(Grid classicRoot)
    {
        listRoot = classicRoot;
        hubRoot.Children.Add(hubScroll);
        shelfRoot.Children.Add(shelfScroll);
        EdgeFade.Attach(hubScroll);     // the top and bottom edges fade where something is hidden
        EdgeFade.Attach(shelfScroll);
        Children.Add(hubRoot);
        Children.Add(shelfRoot);
        progressTimer.Tick += (_, _) =>
        {
            // a video opened or closed since: the panel's texts and picture again
            HtpcVideo.VideoItem? now = Host.PlayingVideo;
            if (!ReferenceEquals(now, shownVideo))
            {
                shownVideo = now;
                RefreshStyledNowPlaying();
            }
            RefreshProgress();
        };
    }

    private static System.Windows.Shapes.Path Icon(string key, Brush brush, double size) => new()
    {
        Data = Geometry.Parse(EntryIcons.GetValueOrDefault(key, EntryIcons["menu.library"])),
        Stroke = brush,
        StrokeThickness = 1.8,
        StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
    };

    /// <summary>A row that scrolls sideways (its bar hidden); the mouse wheel over it scrolls the whole look up and down.</summary>
    private static ScrollViewer SideRow(UIElement content, ScrollViewer page)
    {
        ScrollViewer row = new()
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Padding = new Thickness(0, 4, 0, 4),
        };
        row.PreviewMouseWheel += (_, e) =>
        {
            page.ScrollToVerticalOffset(page.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        EdgeFade.AttachSideways(row);   // and the left and right edges
        return row;
    }

    /// <summary>Scrolls a row sideways just enough to show the element (with a margin).</summary>
    private static void RevealSideways(ScrollViewer row, FrameworkElement element)
    {
        if (row.Content is not FrameworkElement content) return;
        row.UpdateLayout();
        double left;
        try { left = element.TransformToAncestor(content).Transform(new Point(0, 0)).X; }
        catch { return; }   // not laid out yet
        double width = element.ActualWidth, view = row.ViewportWidth, margin = 80;
        if (view <= 0 || double.IsNaN(left)) return;
        if (left - margin < row.HorizontalOffset) row.ScrollToHorizontalOffset(Math.Max(0, left - margin));
        else if (left + width + margin > row.HorizontalOffset + view) row.ScrollToHorizontalOffset(left + width + margin - view);
    }

    /// <summary>The chosen spot in view: its row sideways, the look up or down.</summary>
    private void RevealSpot()
    {
        if (zones.Count == 0 || zone >= zones.Count || spot >= zones[zone].Count) return;
        Spot s = zones[zone][spot];
        ScrollViewer page = HomeStyle == "shelf" ? shelfScroll : hubScroll;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try
            {
                if (s.Row != null) RevealSideways(s.Row, s.Host);
                if (page.Content is FrameworkElement content)
                {
                    if (zone == 0) page.ScrollToVerticalOffset(0);   // the first row: back to the top (the title shows)
                    else SmoothScroll.Reveal(page, (FrameworkElement?)s.Row ?? s.Host, content);
                }
            }
            catch (Exception ex) { CrashLog.Mark("início: rolagem: " + ex.Message); }
        }));
    }

    /// <summary>The look chosen: which root shows, and (hub, shelf) its content again.</summary>
    private void ApplyHomeStyle()
    {
        string look = HomeStyle;
        listRoot.Visibility = look == "list" ? Visibility.Visible : Visibility.Collapsed;
        hubRoot.Visibility = look == "hub" ? Visibility.Visible : Visibility.Collapsed;
        shelfRoot.Visibility = look == "shelf" ? Visibility.Visible : Visibility.Collapsed;
        if (look == "list") { progressTimer.Stop(); return; }
        // the shelves need the library: it is loaded now (not only when the Library is opened); DataChanged fills them then
        if (!Host.Library.Loaded && visible) Host.EnsureLibrary();
        if (allAlbums.Count == 0) allAlbums = CollectAlbums();
        if (look == "hub") BuildHub();
        else BuildShelf();
        if (visible) progressTimer.Start();
    }

    // ------------------------------------------------------------ albums for the shelves

    private List<HomeAlbum> CollectAlbums()
    {
        if (!Host.Library.Loaded) return new();
        return Host.Library.AllTracks
            .Where(t => t.Album.Trim().Length > 0)
            .GroupBy(t => (t.Album.Trim().ToLowerInvariant(), (t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist).Trim().ToLowerInvariant()))
            .Select(g =>
            {
                List<LibTrack> songs = g.OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ToList();
                LibTrack first = songs[0];
                string who = first.Category == "classical" && first.Composer.Length > 0 ? first.Composer : first.AlbumArtist.Length > 0 ? first.AlbumArtist : first.Artist;
                return new HomeAlbum(first.Album.Trim(), who, first.Category, first.Url, songs.Select(t => t.Url).ToList());
            })
            .ToList();
    }

    /// <summary>Today's picks: the same all day, new ones tomorrow.</summary>
    private List<HomeAlbum> Picks(int count)
    {
        Random seeded = new(DateTime.Today.Year * 400 + DateTime.Today.DayOfYear);
        return allAlbums.OrderBy(_ => seeded.Next()).Take(count).ToList();
    }

    /// <summary>The albums with the most favorite songs, or (none) the best rated.</summary>
    private (string TitleKey, List<HomeAlbum> Albums) Favorites(int count)
    {
        HashSet<string> favorite = Host.Library.AllTracks.Where(t => t.Favorite).Select(t => t.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<HomeAlbum> fav = allAlbums.Where(a => a.Urls.Any(favorite.Contains)).OrderByDescending(a => a.Urls.Count(favorite.Contains)).Take(count).ToList();
        if (fav.Count >= 3) return ("home.favorites", fav);
        Dictionary<string, double> rating = Host.Library.AllTracks.Where(t => t.Rating > 0).GroupBy(t => t.Url, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Rating, StringComparer.OrdinalIgnoreCase);
        List<HomeAlbum> rated = allAlbums.Where(a => a.Urls.Any(rating.ContainsKey))
            .OrderByDescending(a => a.Urls.Where(rating.ContainsKey).Average(u => rating[u])).Take(count).ToList();
        return ("home.top_rated", rated);
    }

    private void PlayAlbum(HomeAlbum album) => Host.PlayTracks(album.Urls, 0);

    /// <summary>X / Square on an album of the picks or favorites: its page in the library (in its category).</summary>
    private void OpenAlbum(HomeAlbum album) => Host.OpenAlbumInLibrary(album.Artist, album.Title, album.Category, album.Urls.FirstOrDefault() ?? "");

    // ------------------------------------------------------------ shared parts

    private Border AlbumTile(HomeAlbum album, double size, bool caption)
    {
        Image image = new() { Stretch = Stretch.UniformToFill };
        Border cover = new()
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = new SolidColorBrush(TileFill),
            Child = image,
        };
        Host.Covers.Request(album.CoverKey, bitmap => image.Source = bitmap);
        StackPanel stack = new() { Width = size };
        stack.Children.Add(cover);
        if (caption)
        {
            stack.Children.Add(new TextBlock
            {
                Text = album.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Host.Style.TextBrush, FontFamily = Host.Style.Font,
            });
            stack.Children.Add(new TextBlock
            {
                Text = L("category." + album.Category) + " · " + album.Artist, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Host.Config.CategoryTextColors ? new SolidColorBrush(LibraryScreen.CategoryColor(album.Category)) : Host.Style.SecondaryBrush, FontFamily = Host.Style.Font,
            });
        }
        return new Border
        {
            Child = stack,
            Padding = new Thickness(4),
            BorderThickness = new Thickness(3),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
    }

    private TextBlock ShelfTitle(string text) => new()
    {
        Text = Host.MenuText(text),
        FontSize = 21,
        FontWeight = FontWeights.SemiBold,
        FontFamily = Host.Style.TitleFont,
        Foreground = Host.Style.TextBrush,
        Margin = new Thickness(4, 0, 0, 10),
    };

    /// <summary>Clicks and the mouse on a spot: the mouse chooses it, a click opens it (its place is looked up then, as zones can move).</summary>
    private void Wire(Spot s)
    {
        bool Locate()
        {
            for (int z = 0; z < zones.Count; z++)
            {
                int i = zones[z].IndexOf(s);
                if (i < 0) continue;
                zone = z;
                spot = i;
                return true;
            }
            return false;
        }
        s.Host.MouseMove += (_, e) =>
        {
            if (!MouseNav.Hover(e) || (zones.Count > zone && zones[zone].IndexOf(s) == spot)) return;
            if (!Locate()) return;
            if (HomeStyle == "shelf" && zone == 0) ShowShelfOf(s.Entry);
            MarkSpots();
        };
        s.Host.MouseLeftButtonUp += (_, _) =>
        {
            if (!Locate()) return;
            MarkSpots();
            s.Activate();
        };
    }

    private void AddZone(List<Spot> list)
    {
        if (list.Count == 0) return;
        foreach (Spot s in list) Wire(s);
        zones.Add(list);
    }

    /// <summary>The chosen spot gets the accent ring; the others none.</summary>
    private void MarkSpots()
    {
        if (zones.Count == 0) return;
        zone = Math.Clamp(zone, 0, zones.Count - 1);
        spot = Math.Clamp(spot, 0, zones[zone].Count - 1);
        for (int z = 0; z < zones.Count; z++)
            for (int i = 0; i < zones[z].Count; i++)
            {
                bool on = z == zone && i == spot;
                Border host = zones[z][i].Host;
                host.BorderBrush = on ? Host.Style.FrameBrush : Brushes.Transparent;
                if (host.Tag is "tile") host.Background = new SolidColorBrush(on ? TileFillOn : TileFill);
            }
        if (HomeStyle == "shelf") MarkShelfMenu();
        RevealSpot();
    }

    private void ActivateEntry(int entry)
    {
        selected = entry;
        Activate();
    }

    /// <summary>The Now Playing panel's texts and cover (hub tile, top shelf card).</summary>
    private void RefreshStyledNowPlaying()
    {
        if (HomeStyle == "list") return;
        ScreenTheme style = Host.Style;
        TrackInfo? track = Host.CurrentTrack;
        npLabel.Text = Host.MenuText(L("menu.now_playing"));
        npLabel.Foreground = style.AccentBrush;
        npLabel.FontFamily = style.TitleFont;
        npTitle.Foreground = style.TextBrush;
        npTitle.FontFamily = style.TitleFont;
        npArtist.Foreground = style.SecondaryBrush;
        npArtist.FontFamily = style.Font;
        npTimes.Foreground = style.DimBrush;
        npTrack.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        npFill.Background = style.TextBrush;
        HtpcVideo.VideoItem? video = Host.PlayingVideo;
        if (video != null)
        {
            // a video open (watched or playing behind): its title, its artist or show (and year), its picture
            NameText.Set(npTitle, Host.VideoTitle(video), RomanPlace.NowPlaying, Host, 0.6);
            string sub = video.Show ?? video.Artist ?? video.Director ?? "";
            if (video.Year is int y) sub = sub.Length > 0 ? sub + " · " + y : y.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (video.Season is int se && video.Episode is int ep) sub += (sub.Length > 0 ? " · " : "") + $"S{se:00}E{ep:00}";
            NameText.Set(npArtist, sub, RomanPlace.NowPlaying, Host, 0.8);
            npCover.Source = Host.ThemeCover;
        }
        else if (track == null)
        {
            npTitle.Text = L("home.nothing_playing");
            npArtist.Text = L("home.nothing_playing_hint");
            npCover.Source = null;
        }
        else
        {
            NameText.Set(npTitle, string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.Url) : track.Title, RomanPlace.NowPlaying, Host, 0.6);
            NameText.Set(npArtist, track.Artist, RomanPlace.NowPlaying, Host, 0.8);
            npCover.Source = Host.CurrentCover;
        }
        RefreshProgress();
    }

    private void RefreshProgress()
    {
        double duration = Host.DurationMs, position = Host.PositionMs;
        bool video = Host.PlayingVideo != null && Host.BackgroundVideo is BackgroundVideoState;
        if (Host.PlayingVideo != null && Host.BackgroundVideo is BackgroundVideoState bg)
        {
            duration = bg.DurationMs;
            position = bg.PositionMs;
        }
        double width = npTrack.ActualWidth;
        npFill.Width = duration > 0 && width > 0 ? Math.Clamp(position / duration, 0, 1) * width : 0;
        static string Time(double ms) => TimeSpan.FromMilliseconds(Math.Max(0, ms)).ToString(ms >= 3_600_000 ? @"h\:mm\:ss" : @"m\:ss");
        npTimes.Text = (Host.CurrentTrack == null && !video) || duration <= 0 ? "" : Time(position) + "  /  " + Time(duration);
    }

    /// <summary>The Now Playing panel: the cover, then the texts and the progress (detached from where it was).</summary>
    private Grid NowPlayingPanel(double coverSize, double gap)
    {
        foreach (FrameworkElement part in new FrameworkElement[] { npCover, npLabel, npTitle, npArtist, npTrack, npFill, npTimes })
            if (part.Parent is Panel p) p.Children.Remove(part);
            else if (part.Parent is Decorator d) d.Child = null;

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Border cover = new() { Width = coverSize, Height = coverSize, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = new SolidColorBrush(TileFill), Child = npCover };
        grid.Children.Add(cover);

        Grid progress = new() { Margin = new Thickness(0, 12, 0, 0) };
        progress.Children.Add(npTrack);
        progress.Children.Add(npFill);
        StackPanel texts = new() { Margin = new Thickness(gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(npLabel);
        npTitle.Margin = new Thickness(0, 8, 0, 0);
        texts.Children.Add(npTitle);
        texts.Children.Add(npArtist);
        texts.Children.Add(progress);
        npTimes.Margin = new Thickness(0, 6, 0, 0);
        texts.Children.Add(npTimes);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        return grid;
    }

    // ------------------------------------------------------------ hub

    private void BuildHub()
    {
        ScreenTheme style = Host.Style;
        int keepZone = zone, keepSpot = spot;
        zones.Clear();
        StackPanel hubPage = new();
        hubScroll.Content = hubPage;

        TextBlock title = new()
        {
            Text = Host.MenuText(TitleText()), FontSize = 30, FontWeight = FontWeights.Bold, FontFamily = style.TitleFont,
            Foreground = style.TextBrush, Margin = new Thickness(4, 0, 0, 22),
            Visibility = Host.Config.MenuTitle == "hidden" ? Visibility.Collapsed : Visibility.Visible,
        };
        hubPage.Children.Add(title);

        // the tiles: Now Playing (wide), then the other entries
        StackPanel tiles = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0) };
        ScrollViewer tilesRow = SideRow(tiles, hubScroll);
        List<Spot> tileSpots = new();
        for (int i = 0; i < entries.Count; i++)
        {
            if (!EntryVisible(i)) continue;
            int entry = i;
            bool now = entries[i].TitleKey == "menu.now_playing";
            Border tile = new()
            {
                Tag = "tile",
                Width = now ? 470 : 172,
                Height = 236,
                Margin = new Thickness(0, 0, 18, 0),
                Padding = new Thickness(20),
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(3),
                BorderBrush = Brushes.Transparent,
                Background = new SolidColorBrush(TileFill),
                Cursor = Cursors.Hand,
            };
            if (now) tile.Child = NowPlayingPanel(170, 20);
            else
            {
                DockPanel dock = new() { LastChildFill = false };
                System.Windows.Shapes.Path icon = Icon(entries[i].TitleKey, style.TextBrush, 36);
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                DockPanel.SetDock(icon, Dock.Top);
                dock.Children.Add(icon);
                StackPanel words = new();
                words.Children.Add(new TextBlock
                {
                    Text = Host.MenuText(L(entries[i].TitleKey)), FontSize = 21, FontWeight = FontWeights.SemiBold, FontFamily = style.TitleFont,
                    Foreground = style.TextBrush, TextWrapping = TextWrapping.Wrap,
                });
                string meta = TileMeta(entries[i]);
                if (meta.Length > 0) words.Children.Add(new TextBlock { Text = meta, FontSize = 14, Foreground = style.DimBrush, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
                DockPanel.SetDock(words, Dock.Bottom);
                dock.Children.Add(words);
                tile.Child = dock;
            }
            tiles.Children.Add(tile);
            tileSpots.Add(new Spot { Host = tile, Entry = entry, Row = tilesRow, Activate = () => ActivateEntry(entry) });
        }
        hubPage.Children.Add(tilesRow);
        AddZone(tileSpots);

        // the shelves: today's picks, and the favorites (or the best rated)
        StackPanel shelves = new() { Margin = new Thickness(0, 34, 0, 0) };
        AddAlbumShelf(shelves, L("home.picks"), Picks(16));
        (string favKey, List<HomeAlbum> fav) = Favorites(16);
        AddAlbumShelf(shelves, L(favKey), fav);
        hubPage.Children.Add(shelves);

        // new music waiting in the review
        if (Host.ReviewItems().FirstOrDefault() is PopupItem review && review.Value?.Invoke() is { Length: > 0 } waiting)
        {
            Border line = new()
            {
                Tag = "tile",
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(18, 12, 18, 12),
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(3),
                BorderBrush = Brushes.Transparent,
                Background = new SolidColorBrush(TileFill),
                HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = review.Label + "  ·  " + waiting, FontSize = 18, Foreground = style.TextBrush, FontFamily = style.Font },
            };
            line.Margin = new Thickness(4, 10, 0, 12);
            hubPage.Children.Add(line);
            AddZone(new List<Spot> { new() { Host = line, Activate = () => review.Activate?.Invoke() } });
        }

        zone = keepZone;
        spot = keepSpot;
        RefreshStyledNowPlaying();
        MarkSpots();
    }

    private string TileMeta(Entry entry) => entry.TitleKey switch
    {
        "menu.library" when Host.Library.Loaded => Host.Loc.Format("home.songs", Host.Library.AllTracks.Count().ToString("N0", System.Globalization.CultureInfo.CurrentCulture)),
        "menu.search" => L("home.search_meta"),
        "menu.youtube" => L("home.youtube_meta"),
        "menu.find_music" => L("home.find_music_meta"),
        "menu.review" => L("home.review_meta"),
        _ => "",
    };

    private void AddAlbumShelf(StackPanel shelves, string title, List<HomeAlbum> albums)
    {
        if (albums.Count == 0) return;
        StackPanel shelf = new() { Margin = new Thickness(0, 0, 0, 22) };
        shelf.Children.Add(ShelfTitle(title));
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        ScrollViewer side = SideRow(row, hubScroll);
        List<Spot> spots = new();
        foreach (HomeAlbum album in albums)
        {
            Border tile = AlbumTile(album, 150, caption: true);
            tile.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(tile);
            HomeAlbum a = album;
            spots.Add(new Spot { Host = tile, Row = side, Activate = () => PlayAlbum(a), Open = () => OpenAlbum(a) });
        }
        shelf.Children.Add(side);
        shelves.Children.Add(shelf);
        AddZone(spots);
    }

    // ------------------------------------------------------------ top shelf

    private readonly List<(int Entry, TextBlock Text, Border Line)> shelfMenu = new();
    private Border shelfArea = new();

    private void BuildShelf()
    {
        ScreenTheme style = Host.Style;
        int keepZone = zone, keepSpot = spot;
        zones.Clear();
        shelfMenu.Clear();
        StackPanel shelfPage = new();
        shelfScroll.Content = shelfPage;

        // the menu across the top
        StackPanel menu = new() { Orientation = Orientation.Horizontal };
        ScrollViewer menuRow = SideRow(menu, shelfScroll);
        menuRow.Margin = new Thickness(0, 0, 0, 26);
        List<Spot> menuSpots = new();
        for (int i = 0; i < entries.Count; i++)
        {
            if (!EntryVisible(i)) continue;
            int entry = i;
            TextBlock text = new() { Text = Host.MenuText(L(entries[i].TitleKey)), FontSize = 27, FontWeight = FontWeights.SemiBold, FontFamily = style.TitleFont };
            Border line = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 0, 0) };
            StackPanel item = new();
            item.Children.Add(text);
            item.Children.Add(line);
            Border host = new() { Child = item, Margin = new Thickness(0, 0, 40, 0), Padding = new Thickness(2, 4, 2, 0), BorderThickness = new Thickness(0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            menu.Children.Add(host);
            shelfMenu.Add((entry, text, line));
            menuSpots.Add(new Spot { Host = host, Entry = entry, Row = menuRow, Activate = () => ActivateEntry(entry) });
        }
        shelfPage.Children.Add(menuRow);
        AddZone(menuSpots);
        if (!menuSpots.Any(s => s.Entry == shelfEntry)) shelfEntry = menuSpots.FirstOrDefault()?.Entry ?? 0;

        // the shelf of the item chosen
        shelfArea = new Border { MinHeight = 300, Margin = new Thickness(0, 0, 0, 30) };
        shelfPage.Children.Add(shelfArea);
        FillShelfArea();

        // today's picks, always under it
        List<HomeAlbum> picks = Picks(20);
        if (picks.Count > 0)
        {
            StackPanel bottom = new();
            bottom.Children.Add(ShelfTitle(L("home.picks")));
            StackPanel row = new() { Orientation = Orientation.Horizontal };
            ScrollViewer side = SideRow(row, shelfScroll);
            List<Spot> spots = new();
            foreach (HomeAlbum album in picks)
            {
                Border tile = AlbumTile(album, 122, caption: false);
                tile.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(tile);
                HomeAlbum a = album;
                spots.Add(new Spot { Host = tile, Row = side, Activate = () => PlayAlbum(a), Open = () => OpenAlbum(a) });
            }
            bottom.Children.Add(side);
            shelfPage.Children.Add(bottom);
            AddZone(spots);
        }

        zone = keepZone;
        spot = keepSpot;
        RefreshStyledNowPlaying();
        MarkSpots();
    }

    /// <summary>The menu item the shelf shows is white and underlined in the accent; the others dim.</summary>
    private void MarkShelfMenu()
    {
        foreach ((int entry, TextBlock text, Border line) in shelfMenu)
        {
            bool shown = entry == shelfEntry;
            bool focus = shown && zone == 0;
            text.Foreground = shown ? Host.Style.TextBrush : Host.Style.DimBrush;
            line.Background = shown ? (focus ? Host.Style.AccentBrush : Host.Style.SecondaryBrush) : Brushes.Transparent;
        }
    }

    /// <summary>What the shelf shows: Now Playing's card, the Library's categories, or a line about the item.</summary>
    private void FillShelfArea()
    {
        ScreenTheme style = Host.Style;
        // the category cards are a zone of their own (between the menu and the picks)
        int cardsZone = zones.FindIndex(z => z.Count > 0 && z[0].Host.Tag is "category");
        if (cardsZone > 0) zones.RemoveAt(cardsZone);

        string key = shelfEntry >= 0 && shelfEntry < entries.Count ? entries[shelfEntry].TitleKey : "";
        if (key == "menu.now_playing")
        {
            shelfArea.Child = NowPlayingPanel(300, 34);
            RefreshStyledNowPlaying();
            return;
        }
        if (key == "menu.library" && Host.Library.Loaded)
        {
            StackPanel cards = new() { Orientation = Orientation.Horizontal };
            ScrollViewer side = SideRow(cards, shelfScroll);
            List<Spot> spots = new();
            foreach (string category in Host.Library.Categories)
            {
                List<HomeAlbum> its = allAlbums.Where(a => a.Category == category).ToList();
                if (its.Count == 0) continue;
                cards.Children.Add(CategoryCard(category, its, out Border host));
                string c = category;
                spots.Add(new Spot { Host = host, Row = side, Activate = () => OpenCategory(c) });
            }
            shelfArea.Child = side;
            if (spots.Count > 0)
            {
                foreach (Spot s in spots) Wire(s);
                zones.Insert(1, spots);   // between the menu and the picks
            }
            return;
        }
        StackPanel about = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        about.Children.Add(Icon(key, style.SecondaryBrush, 64));
        about.Children.Add(new TextBlock
        {
            Text = L(key.Replace("menu.", "home.about_")), FontSize = 24, Foreground = style.SecondaryBrush, FontFamily = style.Font,
            Margin = new Thickness(28, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900,
        });
        shelfArea.Child = about;
    }

    private FrameworkElement CategoryCard(string category, List<HomeAlbum> albums, out Border host)
    {
        ScreenTheme style = Host.Style;
        StackPanel covers = new() { Orientation = Orientation.Horizontal };
        foreach (HomeAlbum album in albums.Take(3))
        {
            Image image = new() { Stretch = Stretch.UniformToFill };
            covers.Children.Add(new Border { Width = 128, Height = 128, CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 10, 0), Background = new SolidColorBrush(TileFill), Child = image });
            Host.Covers.Request(album.CoverKey, bitmap => image.Source = bitmap);
        }
        int songs = albums.Sum(a => a.Urls.Count);
        StackPanel stack = new();
        stack.Children.Add(covers);
        stack.Children.Add(new TextBlock
        {
            Text = Host.Config.CategoryCaps ? L("category." + category).ToUpper(System.Globalization.CultureInfo.CurrentCulture) : L("category." + category),
            FontSize = 32, FontWeight = FontWeights.Bold, FontFamily = style.TitleFont,
            Foreground = Host.Config.CategoryTextColors ? new SolidColorBrush(LibraryScreen.CategoryColor(category)) : Host.Style.TextBrush, Margin = new Thickness(0, 18, 0, 0),
        });
        stack.Children.Add(new TextBlock
        {
            Text = Host.Loc.Format("home.cat_counts", albums.Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), songs.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)),
            FontSize = 16, Foreground = style.SecondaryBrush, FontFamily = style.Font, Margin = new Thickness(0, 4, 0, 0),
        });
        host = new Border
        {
            Tag = "category",
            Child = stack,
            Padding = new Thickness(22),
            Margin = new Thickness(0, 0, 22, 0),
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(3),
            BorderBrush = Brushes.Transparent,
            Background = new SolidColorBrush(TileFill),
            Cursor = Cursors.Hand,
        };
        return host;
    }

    private void OpenCategory(string category)
    {
        Host.Library.SetCategory(category);
        Host.Config.LibraryCategory = category;
        Host.Navigate(ScreenId.Library);
    }

    // ------------------------------------------------------------ input (hub and top shelf)

    private bool HandleStyledAction(InputAction action)
    {
        if (zones.Count == 0) ApplyHomeStyle();
        if (zones.Count == 0) return false;
        bool shelf = HomeStyle == "shelf";
        switch (action)
        {
            case InputAction.Left:
            case InputAction.Right:
            {
                int d = action == InputAction.Left ? -1 : 1;
                int count = zones[zone].Count;
                spot = zone == 0 ? ((spot + d) % count + count) % count : Math.Clamp(spot + d, 0, count - 1);
                if (shelf && zone == 0) ShowShelfOf(zones[0][spot].Entry);
                MarkSpots();
                return true;
            }
            case InputAction.PrevTrack when shelf:
            case InputAction.NextTrack when shelf:
            {
                // LB / RB: the menu, wherever the focus is
                int count = zones[0].Count;
                int at = zones[0].FindIndex(s => s.Entry == shelfEntry);
                int next = ((at + (action == InputAction.PrevTrack ? -1 : 1)) % count + count) % count;
                zone = 0;
                spot = next;
                ShowShelfOf(zones[0][next].Entry);
                MarkSpots();
                return true;
            }
            case InputAction.Up:
            case InputAction.Down:
            {
                int to = Math.Clamp(zone + (action == InputAction.Up ? -1 : 1), 0, zones.Count - 1);
                if (to == zone) return true;
                spotInZone[zone] = spot;
                zone = to;
                spot = zone == 0 && shelf ? Math.Max(0, zones[0].FindIndex(s => s.Entry == shelfEntry)) : spotInZone.GetValueOrDefault(to);
                MarkSpots();
                return true;
            }
            case InputAction.Accept:
                zones[zone][Math.Clamp(spot, 0, zones[zone].Count - 1)].Activate();
                return true;
            case InputAction.TrackOptions when zones[zone][Math.Clamp(spot, 0, zones[zone].Count - 1)].Open is Action open:
                open();
                return true;
            case InputAction.ToggleLyrics:
                Host.Navigate(AppMode.Movies ? ScreenId.Videos : ScreenId.NowPlaying);
                return true;
        }
        return false;
    }

    /// <summary>Top shelf: the shelf shows another menu item.</summary>
    private void ShowShelfOf(int entry)
    {
        if (entry == shelfEntry) return;
        shelfEntry = entry;
        FillShelfArea();
    }
}
