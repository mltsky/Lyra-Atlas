using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcVideo;
using HtpcVideo.Ui;

namespace HtpcPlayer.Controls;

/// <summary>
/// Media Center' mini mode: the library in the small card. Tabs (Movies, TV shows, Anime, Other videos) over a row of
/// posters; a show opens on its episodes. A plays the video right in the mini mode (the floating video), B goes back
/// (out of a show, then to the main page). ← → move along the row, ▲ ▼ or LB / RB change the tab.
/// </summary>
public sealed class MiniVideoLibraryPage : MiniPage
{
    private const double PosterW = 92, PosterH = 138, Gap = 14;
    private const double WideW = 176, WideH = 99;   // episodes in their own shape (16:9), like the main library's list of episodes
    private const int PosterSlots = 6, WideSlots = 3;
    private int Visible = PosterSlots;

    private sealed record Entry(VideoItem? Item, string? ShowKey, string Title, string Sub, string? Poster, int Unwatched, int? Season = null, string? Group = null);

    // groups opened (an artist, a collection, a set of videos joined into one): each with the place it was opened from
    private readonly Stack<(string Group, string Title, int Index)> groups = new();
    private int GridRows = 2;   // rows in view (posters two by two; 16:9 pictures three across), the name and details under each
    private const double InfoH = 34;   // under each card: its name, and a line of details
    private LinearGradientBrush? edgeFade;
    private int columns = 1;

    private readonly StackPanel tabsRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Canvas stripCanvas = new() { ClipToBounds = false };
    private readonly Border stripBox = new() { ClipToBounds = true };
    private readonly TextBlock path = new() { FontSize = 12, Margin = new Thickness(0, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock meta = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 4) };
    private readonly TextBlock empty = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };

    private readonly List<(string Key, string Label)> tabs = new();
    private readonly List<TextBlock> tabTexts = new();
    private int tab;
    private string? insideShow;
    private int? insideSeason;   // inside a show: one of its seasons (the show lists its seasons first, like the main library)
    private int outsideIndex;
    private int seasonIndex;
    private List<Entry> entries = new();
    private int index;
    private int first;   // the first poster shown in the row
    private int version;

    public override string TitleKey => "mini.m_library";

    public MiniVideoLibraryPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        // the cards take the room there is; the chosen one's name and details at the bottom
        Grid body = new();
        for (int r = 0; r < 5; r++) body.RowDefinitions.Add(new RowDefinition { Height = r == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        Grid.SetRow(tabsRow, 0);
        Grid.SetRow(path, 1);
        Grid.SetRow(stripBox, 2);
        Grid.SetRow(title, 3);
        Grid.SetRow(meta, 4);
        body.Children.Add(tabsRow);
        body.Children.Add(path);
        stripBox.Child = stripCanvas;
        // the rows fade out at the top and the bottom (more above or below)
        LinearGradientBrush fade = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0.07));
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0.93));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        edgeFade = fade;   // (only where there is more above or below: see ShowRow)
        stripBox.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1 || Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 1) ShowRow(); };
        body.Children.Add(stripBox);
        body.Children.Add(title);
        body.Children.Add(meta);
        Children.Add(body);
        Children.Add(empty);

        MouseWheel += (_, e) => Move(e.Delta < 0 ? columns : -columns);
    }

    private VideoLibrary? Lib => Host.MiniVideoLibrary;

    public override void OnEnter(object? argument)
    {
        BuildTabs();
        groups.Clear();
        insideShow = null;
        insideSeason = null;
        Load(keepIndex: false);
        Restyle();
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        foreach (TextBlock t in new[] { path, title, meta, empty }) t.FontFamily = style.Font;
        title.FontFamily = style.TitleFont;
        title.Foreground = style.TextBrush;
        meta.Foreground = style.SecondaryBrush;
        path.Foreground = style.AccentBrush;
        empty.Foreground = style.DimBrush;
        UpdateTabs();
        ShowRow();
    }

    // ---------------------------------------------------------------- what there is

    private void BuildTabs()
    {
        tabs.Clear();
        tabsRow.Children.Clear();
        tabTexts.Clear();
        List<VideoItem> all = Items();
        void Add(string key, string label, bool any)
        {
            if (!any) return;
            tabs.Add((key, label));
        }
        if (!AppMode.Movies)
        {
            // Music Player: its videos are music videos, concerts and music DVDs
            Add("musicvideos", VideoText.T("vid.tab_musicvideos", "Music videos"), all.Any(i => i.EffectiveKind == VideoKind.MusicVideo));
            Add("live", VideoText.T("vid.tab_live", "Live"), all.Any(i => i.EffectiveKind == VideoKind.Live));
            Add("dvds", VideoText.T("vid.tab_dvds", "DVDs"), all.Any(i => i.EffectiveKind == VideoKind.MusicDvd));
            Add("other", VideoText.T("vid.tab_other", "Other videos"), all.Any(i => !i.IsMusic));
        }
        else
        {
        Add("movies", VideoText.T("vid.tab_movies", "Movies"), all.Any(i => i.EffectiveKind == VideoKind.Movie || i.EffectiveKind == VideoKind.Disc));
        Add("shows", VideoText.T("vid.tab_shows", "TV shows"), all.Any(i => i.IsSeries && i.EffectiveKind == VideoKind.Episode));
        Add("anime", VideoText.T("vid.tab_anime", "Anime"), all.Any(i => i.EffectiveKind == VideoKind.Anime));
        Add("other", VideoText.T("vid.tab_other", "Other videos"), all.Any(i => i.EffectiveKind == VideoKind.Other || (i.EffectiveKind == VideoKind.Episode && !i.IsSeries)));
        }
        foreach (var (_, label) in tabs)
        {
            int at = tabTexts.Count;
            TextBlock t = new() { Text = label, FontSize = 13.5, Margin = new Thickness(0, 0, 18, 0), Cursor = Cursors.Hand };
            t.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetTab(at); };
            tabTexts.Add(t);
            tabsRow.Children.Add(t);
        }
        tab = Math.Clamp(tab, 0, Math.Max(0, tabs.Count - 1));
    }

    private List<VideoItem> Items() => Lib?.Items.Where(i => !i.Missing && i.Extra == null && (!AppMode.Movies || !i.IsMusic)).ToList() ?? new List<VideoItem>();

    /// <summary>A music video's name with its artist ("Artist — Song"), a film's title.</summary>
    private string NameOf(VideoItem i) => i.IsMusic && !string.IsNullOrWhiteSpace(i.Artist) ? i.Artist + "  —  " + i.Title : Host.VideoTitle(i);

    private void Load(bool keepIndex)
    {
        List<VideoItem> all = Items();
        entries = new List<Entry>();
        if (insideShow != null)
        {
            List<VideoItem> eps = all.Where(i => i.IsSeries && string.Equals(i.Show, insideShow, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => i.Season ?? 0).ThenBy(i => i.Episode ?? 0).ToList();
            VideoShow? show = Lib?.Shows.GetValueOrDefault(insideShow);
            List<int> seasons = eps.Select(e => e.Season ?? 0).Distinct().OrderBy(n => n == 0 ? int.MaxValue : n).ToList();
            string groups = Lib?.Settings.SeasonGroups ?? "several";
            bool grouped = insideSeason == null && (groups == "always" || (groups != "off" && seasons.Count > 1));
            if (grouped)
            {
                // the show's seasons, each with its own cover and name (as in the main library)
                foreach (int season in seasons)
                {
                    List<VideoItem> mine = eps.Where(e => (e.Season ?? 0) == season).ToList();
                    string name = show != null && show.SeasonNames.TryGetValue(season, out string? own) ? own
                        : season == 0 ? VideoText.T("vid.specials", "Specials") : VideoText.F("vid.season_n", "Season {0}", season);
                    string? cover = show != null && show.SeasonPosters.TryGetValue(season, out string? sp) ? sp : show?.Poster ?? mine.Select(e => e.Poster).FirstOrDefault(p => p != null);
                    entries.Add(new Entry(null, insideShow, name, VideoText.F("vid.n_episodes", "{0} episodes", mine.Count), cover, mine.Count(e => !e.Watched), season));
                }
                if (!keepIndex) index = 0;
                index = Math.Clamp(index, 0, Math.Max(0, entries.Count - 1));
                first = Math.Clamp(index - 1, 0, Math.Max(0, entries.Count - Visible));
                path.Text = "‹  " + ShowName(insideShow);
                path.Visibility = Visibility.Visible;
                ShowRow();
                return;
            }
            foreach (VideoItem e in eps.Where(e => insideSeason == null || (e.Season ?? 0) == insideSeason))
            {
                string number = e.Season is int s && s > 0 ? $"S{s:00}E{e.Episode:00}" : $"#{e.Episode}";
                string name = string.IsNullOrWhiteSpace(e.EpisodeTitle) ? number : number + "  " + e.EpisodeTitle;
                entries.Add(new Entry(e, null, name, Details(e), e.Poster ?? Lib?.ShowOf(e)?.Poster, e.Watched ? 0 : 1));
            }
        }
        else if (tabs.Count > 0 && !AppMode.Movies)
        {
            string key = tabs[tab].Key;
            IEnumerable<VideoItem> chosen = key switch
            {
                "musicvideos" => all.Where(i => i.EffectiveKind == VideoKind.MusicVideo),
                "live" => all.Where(i => i.EffectiveKind == VideoKind.Live),
                "dvds" => all.Where(i => i.EffectiveKind == VideoKind.MusicDvd),
                _ => all.Where(i => !i.IsMusic),
            };
            entries = Grouped(chosen.OrderBy(i => i.Artist ?? "", StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Year ?? 0).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList(), byArtist: true);
        }
        else if (tabs.Count > 0)
        {
            string key = tabs[tab].Key;
            IEnumerable<VideoItem> films = key switch
            {
                "movies" => all.Where(i => !i.IsSeries && i.EffectiveKind is VideoKind.Movie or VideoKind.Disc),
                "other" => all.Where(i => !i.IsSeries && i.EffectiveKind is VideoKind.Other or VideoKind.Episode or VideoKind.Anime),
                "anime" => all.Where(i => !i.IsSeries && i.EffectiveKind == VideoKind.Anime),
                _ => Enumerable.Empty<VideoItem>(),
            };
            if (key == "other") films = films.Where(i => i.EffectiveKind != VideoKind.Anime);
            entries.AddRange(Grouped(films.OrderBy(i => Host.VideoTitle(i), StringComparer.CurrentCultureIgnoreCase).ToList(), byArtist: false));
            if (key is "shows" or "anime" && groups.Count == 0)
            {
                VideoKind kind = key == "anime" ? VideoKind.Anime : VideoKind.Episode;
                foreach (IGrouping<string, VideoItem> show in all.Where(i => i.IsSeries && i.EffectiveKind == kind)
                             .GroupBy(i => i.Show!, StringComparer.OrdinalIgnoreCase))
                {
                    VideoItem sample = show.First();
                    VideoShow? info = Lib?.ShowOf(sample);
                    int seasons = show.Select(e => e.Season ?? 0).Distinct().Count();
                    string sub = VideoText.F("vid.show_sub", "{0} seasons · {1} episodes", seasons, show.Count());
                    if (info?.Year is int y) sub = y.ToString(CultureInfo.InvariantCulture) + "  ·  " + sub;
                    entries.Add(new Entry(null, show.Key, Host.VideoTitle(sample), sub,
                        info?.Poster ?? show.Select(e => e.Poster).FirstOrDefault(p => p != null), show.Count(e => !e.Watched)));
                }
                entries = entries.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }
        if (!keepIndex) index = 0;
        index = Math.Clamp(index, 0, Math.Max(0, entries.Count - 1));
        first = Math.Clamp(index - 1, 0, Math.Max(0, entries.Count - Visible));
        path.Text = insideShow != null ? "‹  " + ShowName(insideShow) + (insideSeason is int ins ? "  ·  " + SeasonLabel(insideShow, ins) : "")
            : groups.Count > 0 ? "‹  " + string.Join("  ·  ", groups.Reverse().Select(g => g.Title)) : "";
        path.Visibility = insideShow != null || groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowRow();
    }

    /// <summary>
    /// Videos as the mini library lists them: at the root, by artist (music) or collection (films), each a card of its own
    /// when it has more than one; inside those (or at the root), the videos joined into one set (a DVD's discs) as one card.
    /// Inside a group: its own videos only.
    /// </summary>
    private List<Entry> Grouped(List<VideoItem> list, bool byArtist)
    {
        if (groups.Count > 0)
        {
            string g = groups.Peek().Group;
            list = g[0] switch
            {
                'a' => list.Where(i => string.Equals("a:" + (i.Artist ?? ""), g, StringComparison.OrdinalIgnoreCase)).ToList(),
                'c' => list.Where(i => string.Equals("c:" + (i.Collection ?? ""), g, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.CollectionOrder ?? i.Year ?? 0).ToList(),
                _ => list.Where(i => string.Equals("s:" + (i.SetName ?? ""), g, StringComparison.OrdinalIgnoreCase)).ToList(),
            };
        }
        string level = groups.Count == 0 ? "root" : groups.Peek().Group[..1];
        List<Entry> result = new();
        HashSet<string> done = new(StringComparer.OrdinalIgnoreCase);
        foreach (VideoItem v in list)
        {
            // the artist's (or the collection's) card, at the root, when there are several
            string? outer = level != "root" ? null
                : byArtist ? (string.IsNullOrWhiteSpace(v.Artist) ? null : "a:" + v.Artist)
                : (string.IsNullOrWhiteSpace(v.Collection) ? null : "c:" + v.Collection);
            if (outer != null)
            {
                List<VideoItem> mine = list.Where(i => string.Equals(byArtist ? "a:" + i.Artist : "c:" + i.Collection, outer, StringComparison.OrdinalIgnoreCase)).ToList();
                // an artist with a single video gets a card of their own too: it opens their page, as the others do
                if (mine.Count >= 1)
                {
                    if (!done.Add(outer)) continue;
                    string name = outer[2..];
                    // the artist's own photo, from what the other modes already saved, before a video's cover
                    string? picture = byArtist
                        ? Lib?.ArtistInfo(name)?.Thumb ?? ArtistService.PictureFile(name) ?? mine.Select(i => i.Poster).FirstOrDefault(p => p != null)
                        : mine.Select(i => i.Poster).FirstOrDefault(p => p != null);
                    string count = mine.Count == 1 ? VideoText.T("vid.one_video", "1 video") : VideoText.F("vid.n_videos", "{0} videos", mine.Count);
                    result.Add(new Entry(null, null, name, count, picture, mine.Count(i => !i.Watched), Group: outer));
                    continue;
                }
            }
            // a set (a DVD's discs, videos joined into one): one card, when not already inside it
            if (level != "s" && !string.IsNullOrWhiteSpace(v.SetName))
            {
                string key = "s:" + v.SetName;
                List<VideoItem> set = list.Where(i => string.Equals(i.SetName, v.SetName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (set.Count > 1)
                {
                    if (!done.Add(key)) continue;
                    result.Add(new Entry(null, null, v.SetName!, VideoText.F("vid.n_videos", "{0} videos", set.Count), set.Select(i => i.Poster).FirstOrDefault(p => p != null), set.Count(i => !i.Watched), Group: key));
                    continue;
                }
            }
            result.Add(new Entry(v, null, level == "a" ? Host.VideoTitle(v) : NameOf(v), Details(v),
                v.Poster ?? Lib?.ArtistInfo(v.Artist ?? "")?.Thumb ?? ArtistService.PictureFile(v.Artist ?? ""), v.Watched ? 0 : 1));
        }
        return result;
    }

    private string SeasonLabel(string show, int season) =>
        Lib?.Shows.GetValueOrDefault(show) is VideoShow s && s.SeasonNames.TryGetValue(season, out string? own) ? own
        : season == 0 ? VideoText.T("vid.specials", "Specials") : VideoText.F("vid.season_n", "Season {0}", season);

    private string ShowName(string key)
    {
        VideoItem? sample = Lib?.Items.FirstOrDefault(i => string.Equals(i.Show, key, StringComparison.OrdinalIgnoreCase));
        return sample != null ? Host.VideoTitle(sample) : key;
    }

    private static string Details(VideoItem i)
    {
        List<string> parts = new();
        if (i.Year is int y) parts.Add(y.ToString(CultureInfo.InvariantCulture));
        if (i.RuntimeMin is int min && min > 0) parts.Add(min >= 60 ? $"{min / 60} h {min % 60:00} min" : $"{min} min");
        if (i.Rating is double r && r > 0) parts.Add("★ " + r.ToString("0.0", CultureInfo.CurrentCulture));
        if (i.InProgress) parts.Add(VideoText.F("vid.stopped_at", "Stopped at {0}", VideoEngine.FormatTime(i.ResumeMs)));
        else if (i.Watched) parts.Add("✓");
        return string.Join("   ·   ", parts);
    }

    // ---------------------------------------------------------------- the row

    private void ShowRow()
    {
        stripCanvas.Children.Clear();
        bool any = entries.Count > 0;
        empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        empty.Text = Lib == null || Lib.Items.Count == 0 ? Host.Loc["mini.m_empty"] : VideoText.T("vid.empty_tab", "Nothing here yet");
        title.Text = any ? entries[index].Title : "";
        meta.Text = any ? entries[index].Sub : "";
        if (!any) return;

        // episodes: wide pictures in their own shape (the setting), fewer to a row
        // (music videos and concerts are wide too: their tab's, grouped by artist or not — a group has no item of its own)
        string tabKey = tabs.Count > 0 && tab >= 0 && tab < tabs.Count ? tabs[tab].Key : "";
        bool wide = (Host.Config.MiniEpisodesWide && entries.All(x => x.Item is { IsSeries: true }))
            || (!AppMode.Movies && (tabKey is "musicvideos" or "live"
                                    || entries.All(x => x.Item is { EffectiveKind: VideoKind.MusicVideo or VideoKind.Live })));
        // the cards as large as the room allows (in their shape), the name and details under each: posters (films,
        // discs) two by two, a little smaller than the room; 16:9 pictures (music videos, live) smaller, three across
        double aspect = wide ? WideW / WideH : PosterW / PosterH;
        double width = stripBox.ActualWidth > 0 ? stripBox.ActualWidth : 2 * (WideW + Gap);
        double height = stripBox.ActualHeight > 0 ? stripBox.ActualHeight : 2 * (PosterH + InfoH + Gap);
        double lift = 0.05;   // (the chosen card grows by 4% from its bottom: room above for it, it was cut off)
        columns = wide ? 3 : 2;
        double cardW = (width - 8 - (columns - 1) * Gap) / columns;
        double cardH = cardW / aspect;
        double roomH = wide ? (height - 16) / 3 - InfoH - Gap : ((height - 16 - Gap) / 2 - InfoH) * 0.9;
        if (cardH > roomH) { cardH = Math.Max(40, roomH); cardW = cardH * aspect; }
        double pitch = cardH * (1 + lift) + InfoH + Gap;
        // (room kept for a part of the row above — the bottom of its pictures and their names — and the top of the row
        // below, fading out: there is more there)
        double topPeek = InfoH + Gap + cardH * 0.22, bottomPeek = cardH * 0.3;
        GridRows = Math.Max(1, (int)((height - 8 - topPeek - bottomPeek) / pitch));
        double left0 = Math.Max(4, (width - (columns * cardW + (columns - 1) * Gap)) / 2);
        double top0 = 8 + cardH * lift;
        stripCanvas.Height = Math.Max(0, stripBox.ActualHeight);
        // (the chosen one's name is under its card now)
        title.Visibility = meta.Visibility = Visibility.Collapsed;
        int row = index / columns;
        int firstRow = first / Math.Max(1, columns);
        if (row < firstRow) firstRow = row;
        if (row >= firstRow + GridRows) firstRow = row - GridRows + 1;
        int lastRow = (entries.Count - 1) / columns;
        firstRow = Math.Clamp(firstRow, 0, Math.Max(0, lastRow - GridRows + 1));
        first = firstRow * columns;
        Visible = columns * GridRows;
        // the edges fade only where there is more to scroll to
        if (edgeFade != null)
        {
            bool more0 = firstRow > 0, more1 = firstRow + GridRows <= lastRow;
            // the rows start lower once there is a row above: its bottom shows, fading (none at the very top)
            if (more0) top0 += topPeek;
            // (measured on the box itself, in pixels: relative to its bounds, the fade stretched over the cards that
            // overflow it, and the edges were cut, not faded)
            edgeFade.MappingMode = BrushMappingMode.Absolute;
            edgeFade.StartPoint = new Point(0, 0);
            edgeFade.EndPoint = new Point(0, Math.Max(1, height));
            edgeFade.GradientStops[1].Offset = Math.Clamp(topPeek / Math.Max(1, height), 0.05, 0.3);
            edgeFade.GradientStops[2].Offset = 1 - Math.Clamp(bottomPeek / Math.Max(1, height), 0.05, 0.25);
            edgeFade.GradientStops[0].Color = more0 ? Colors.Transparent : Colors.Black;
            edgeFade.GradientStops[3].Color = more1 ? Colors.Transparent : Colors.Black;
            stripBox.OpacityMask = more0 || more1 ? edgeFade : null;
        }
        Color accent = Host.Style.Accent;
        int mine = ++version;
        // (half a row more above and below, fading out: there is more)
        int from = Math.Max(0, (firstRow - 1) * columns), to = Math.Min(entries.Count, (firstRow + GridRows + 1) * columns);
        for (int n = from; n < to; n++)
        {
            Entry e = entries[n];
            bool on = n == index;
            int at = n;
            Image picture = new() { Stretch = Stretch.UniformToFill, Width = cardW, Height = cardH };   // (filled, never letterboxed)
            Grid poster = new() { Width = cardW, Height = cardH, Background = wide ? new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) };
            poster.Children.Add(new TextBlock
            {
                Text = e.Title, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Host.Style.SecondaryBrush, FontFamily = Host.Style.Font,
                Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            });
            poster.Children.Add(picture);
            if (e.ShowKey != null && e.Unwatched > 0)
                poster.Children.Add(new Border
                {
                    Background = new SolidColorBrush(accent), CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6),
                    Child = new TextBlock { Text = e.Unwatched.ToString(CultureInfo.InvariantCulture), FontSize = 11, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
                });
            if (e.Item is { InProgress: true } going && going.RuntimeMin is > 0)
            {
                double fraction = Math.Clamp(going.ResumeMs / (going.RuntimeMin.Value * 60_000.0), 0.02, 1);
                poster.Children.Add(new Border { Height = 3, Width = (cardW - 12) * fraction, Background = new SolidColorBrush(accent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 6) });
            }
            Border frame = new()
            {
                Child = poster, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(on ? 2.5 : 0),
                BorderBrush = new SolidColorBrush(accent), Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(on ? 1.04 : 1, on ? 1.04 : 1),
                Opacity = on ? 1 : 0.78,
            };
            poster.Clip = new RectangleGeometry(new Rect(0, 0, cardW, cardH), 5, 5);
            frame.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                if (at == index) Open();
                else { index = at; ShowRow(); }
            };
            if (e.Group != null)   // a group: a little stack of cards behind
                frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 0, ShadowDepth = 4, Direction = 45, Opacity = 0.55, Color = Colors.White };
            Canvas.SetLeft(frame, left0 + (n % columns) * (cardW + Gap));
            Canvas.SetTop(frame, top0 + (n / columns - firstRow) * pitch);
            stripCanvas.Children.Add(frame);
            // under the card: its name, and its details (fainter)
            StackPanel info = new() { Width = cardW, IsHitTestVisible = false };
            info.Children.Add(new TextBlock
            {
                Text = e.Title, FontSize = 12.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = Host.Style.Font,
                Foreground = on ? Host.Style.TextBrush : Host.Style.SecondaryBrush, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            });
            // the name's romanization under it, smaller and fainter (as the library's own lists have)
            if (Romanizer.NeedsRomanization(e.Title) && Host.RomanizationOn(RomanPlace.Artists) && Host.Romanizer.TryGet(e.Title) is { Length: > 0 } roman
                && !string.Equals(roman, e.Title, StringComparison.OrdinalIgnoreCase))
                info.Children.Add(new TextBlock
                {
                    Text = roman, FontSize = 10.5, FontFamily = Host.Style.Font, Foreground = Host.Style.DimBrush, Opacity = 0.85,
                    TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                });
            if (e.Sub.Length > 0)
                info.Children.Add(new TextBlock
                {
                    Text = e.Sub, FontSize = 10.5, FontFamily = Host.Style.Font, Foreground = Host.Style.DimBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 1, 0, 0),
                });
            Canvas.SetLeft(info, left0 + (n % columns) * (cardW + Gap));
            Canvas.SetTop(info, top0 + (n / columns - firstRow) * pitch + cardH + 5);
            stripCanvas.Children.Add(info);
            // an episode's own picture (a still), else the show's backdrop: wide pictures for a wide card
            string? path = wide && e.Item is VideoItem ep ? ep.Poster ?? Lib?.ShowOf(ep)?.Fanart ?? e.Poster : e.Poster;
            ImageLoader.LoadAsync(path, wide ? 480 : 320, this, bitmap =>
            {
                if (mine == version) picture.Source = bitmap;
            });
        }
    }

    private void UpdateTabs()
    {
        ScreenTheme style = Host.Style;
        for (int i = 0; i < tabTexts.Count; i++)
        {
            bool on = i == tab && insideShow == null;
            tabTexts[i].FontFamily = style.Font;
            tabTexts[i].Foreground = i == tab ? style.TextBrush : style.DimBrush;
            tabTexts[i].FontWeight = i == tab ? FontWeights.SemiBold : FontWeights.Normal;
            tabTexts[i].TextDecorations = on ? TextDecorations.Underline : null;
        }
    }

    // ---------------------------------------------------------------- moving and choosing

    private void Move(int d)
    {
        if (entries.Count == 0) return;
        int next = Math.Clamp(index + d, 0, entries.Count - 1);
        if (next == index) return;
        index = next;
        ShowRow();
    }

    private void SetTab(int t)
    {
        if (tabs.Count == 0) return;
        tab = (t + tabs.Count) % tabs.Count;
        groups.Clear();
        insideShow = null;
        insideSeason = null;
        UpdateTabs();
        Load(keepIndex: false);
        MiniMotion.Fade(stripCanvas, 1, Shell.Ms(200), from: 0.3);
    }

    private void Open()
    {
        if (entries.Count == 0) return;
        Entry e = entries[index];
        if (e.Season is int season && e.Item == null)
        {
            seasonIndex = index;
            insideSeason = season;
            Load(keepIndex: false);
            int nextEp = entries.FindIndex(x => x.Item is { Watched: false });
            if (nextEp > 0) { index = nextEp; ShowRow(); }
            MiniMotion.Fade(stripCanvas, 1, Shell.Ms(200), from: 0.3);
            return;
        }
        if (e.ShowKey != null)
        {
            outsideIndex = index;
            insideSeason = null;
            insideShow = e.ShowKey;
            UpdateTabs();
            Load(keepIndex: false);
            // the episode to watch next: the first one not watched
            int next = entries.FindIndex(x => x.Item is { Watched: false });
            if (next > 0) { index = next; ShowRow(); }
            MiniMotion.Fade(stripCanvas, 1, Shell.Ms(200), from: 0.3);
            return;
        }
        if (e.Group != null)
        {
            groups.Push((e.Group, e.Title, index));
            Load(keepIndex: false);
            MiniMotion.Fade(stripCanvas, 1, Shell.Ms(200), from: 0.3);
            return;
        }
        if (e.Item != null) Host.PlayVideoInMini(e.Item);
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Left: Move(-1); return true;
            case InputAction.Right: Move(1); return true;
            case InputAction.Up: Move(-columns); return true;
            case InputAction.Down: Move(columns); return true;
            case InputAction.PrevTrack:
                if (insideShow == null && groups.Count == 0) SetTab(tab - 1);
                return true;
            case InputAction.NextTrack:
                if (insideShow == null && groups.Count == 0) SetTab(tab + 1);
                return true;
            case InputAction.Accept:
            case InputAction.PlayPause:
                Open();
                return true;
            case InputAction.Back:
                if (insideSeason != null)
                {
                    insideSeason = null;
                    Load(keepIndex: false);
                    index = Math.Clamp(seasonIndex, 0, Math.Max(0, entries.Count - 1));
                    ShowRow();
                    return true;
                }
                if (insideShow == null && groups.Count > 0)
                {
                    (_, _, int back) = groups.Pop();
                    Load(keepIndex: false);
                    index = Math.Clamp(back, 0, Math.Max(0, entries.Count - 1));
                    ShowRow();
                    return true;
                }
                if (insideShow != null)
                {
                    insideShow = null;
                    UpdateTabs();
                    Load(keepIndex: false);
                    index = Math.Clamp(outsideIndex, 0, Math.Max(0, entries.Count - 1));
                    ShowRow();
                    return true;
                }
                return false;   // the page before it
        }
        return false;
    }
}
