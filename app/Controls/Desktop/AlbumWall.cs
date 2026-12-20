using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfPath = System.Windows.Shapes.Path;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The albums as a wall of covers (as in Eole): a click opens the album right under its row (its songs, with a notch
/// pointing at it), a click again closes it; a double click, or the play button over the cover, plays it; a right click
/// gives its menu. Only the covers on screen are made; they are reused while scrolling.
/// </summary>
public sealed class AlbumWall : DeskScroller
{
    private const double Pad = 20, Side = 24, DetailGap = 16;

    // the captions under a cover: title, (its type,) artist · year
    private double Caption => CaptionType ? 62 : 46;

    /// <summary>The space between covers (Settings › Library › Album spacing).</summary>
    public double Gap { get; set; } = 22;

    // how far the open album is open (0 to 1): it unfolds and folds, the rows below sliding with it
    private double openness = 1;
    private double opennessTarget = 1;
    private bool unfolding;
    private Action? afterFold;

    private readonly CoverCache covers;
    private DesktopLook look;
    private IReadOnlyList<AlbumInfo> albums = Array.Empty<AlbumInfo>();
    private readonly Dictionary<int, AlbumCell> live = new();
    private readonly Stack<AlbumCell> pool = new();
    // the arrow over the opened album: filled in the card's color, outlined as the card (its two sides only, so it opens into it)
    private readonly WpfPath notch = new() { Data = NotchShape(), Width = 24, Height = 16, StrokeThickness = 1, IsHitTestVisible = false };

    /// <summary>The arrow: its two sides outlined; its foot reaches 3 pixels into the card, unoutlined, over the card's top line.</summary>
    private static Geometry NotchShape()
    {
        PathFigure f = new() { StartPoint = new Point(0, 13), IsClosed = false, IsFilled = true };
        f.Segments.Add(new LineSegment(new Point(12, 1), true));
        f.Segments.Add(new LineSegment(new Point(24, 13), true));
        f.Segments.Add(new LineSegment(new Point(24, 16), false));
        f.Segments.Add(new LineSegment(new Point(0, 16), false));
        PathGeometry g = new();
        g.Figures.Add(f);
        g.Freeze();
        return g;
    }

    private int columns = 1;
    private double cellW = 180, cellH = 226;
    private int expanded = -1;
    private FrameworkElement? detail;
    private double detailHeight;
    private double measuredFor = -1;

    /// <summary>Makes the opened album's panel (its songs) for this width.</summary>
    public Func<AlbumInfo, FrameworkElement>? MakeDetail { get; set; }

    public event Action<AlbumInfo>? PlayAlbum;
    public event Action<AlbumInfo, UIElement>? AlbumMenu;

    /// <summary>The song playing's album is marked.</summary>
    public string? PlayingUrl { get; private set; }

    public double MinCellWidth { get; set; } = 168;

    /// <summary>A click plays the album (a double click opens it); else the other way round.</summary>
    public bool ClickPlays { get; set; }

    /// <summary>The album playing: its title in the accent.</summary>
    public bool ShowPlayingMark { get; set; } = true;

    // ---- the keyboard's cursor (the arrows move it; Enter opens; Page Up/Down jump by letter)
    private int focused = -1;

    /// <summary>The letter an album files under (its artist, its title...: as sorted), for the letter jumps and the letter bar.</summary>
    public Func<AlbumInfo, string>? LetterOf { get; set; }

    /// <summary>
    /// The group an album belongs to (its release type: Albums, EPs, Singles…), or null for no groups. With groups, each
    /// one starts on a row of its own, under a heading.
    /// </summary>
    public Func<AlbumInfo, string>? GroupOf { get; set; }

    // where each album sits with the groups in the way, and which row each heading is above
    private readonly List<(int Row, int Col)> places = new();
    private readonly List<int> firstOfRow = new();
    private readonly Dictionary<int, string> headings = new();
    private readonly Dictionary<int, TextBlock> headingBlocks = new();
    private int laidOutFor = -1;
    private object? laidOutGroups;

    private const double HeadingHeight = 38;

    /// <summary>Works out each album's row and column, and where the headings go (once per layout).</summary>
    private void LayOutGroups()
    {
        if (laidOutFor == columns && ReferenceEquals(laidOutGroups, GroupOf) && places.Count == albums.Count) return;
        laidOutFor = columns;
        laidOutGroups = GroupOf;
        places.Clear();
        firstOfRow.Clear();
        headings.Clear();
        int row = 0, col = 0;
        string group = "";
        for (int i = 0; i < albums.Count; i++)
        {
            if (GroupOf != null)
            {
                string mine = GroupOf(albums[i]);
                if (i == 0 || !string.Equals(mine, group, StringComparison.CurrentCultureIgnoreCase))
                {
                    group = mine;
                    if (i > 0 && col > 0) { row++; col = 0; }   // (the group before it ends its row)
                    headings[row] = mine;
                }
            }
            while (firstOfRow.Count <= row) firstOfRow.Add(i);
            places.Add((row, col));
            if (++col >= columns) { col = 0; row++; }
        }
        while (firstOfRow.Count <= (albums.Count > 0 ? places[^1].Row : 0)) firstOfRow.Add(Math.Max(0, albums.Count - 1));
    }

    public AlbumInfo? FocusedAlbum => focused >= 0 && focused < albums.Count ? albums[focused] : null;

    /// <summary>The marks (loved) drawn again on the albums shown.</summary>
    public void RefreshMarks()
    {
        foreach (AlbumCell c in live.Values) c.RefreshMark();
    }

    /// <summary>The first album at least partly in view.</summary>
    private int FirstInView()
    {
        if (albums.Count == 0) return -1;
        for (int row = 0; row < Rows; row++)
            if (RowTop(row) + cellH >= offsetNow) return Math.Min(albums.Count - 1, row * columns);
        return 0;
    }

    private double offsetNow => Offset;

    /// <summary>The cursor moved by the arrows (dx: left/right, dy: rows); it starts on the first album in view.</summary>
    public void MoveFocus(int dx, int dy)
    {
        if (albums.Count == 0) return;
        ComputeGeometry();
        if (focused < 0 || focused >= albums.Count) { SetFocus(FirstInView()); return; }
        int to = focused + dx + dy * columns;
        if (dy != 0 && (to < 0 || to >= albums.Count)) to = Math.Clamp(to, 0, albums.Count - 1);
        SetFocus(Math.Clamp(to, 0, albums.Count - 1));
    }

    public void SetFocus(int index, bool toTop = false)
    {
        if (index < 0 || index >= albums.Count) return;
        focused = index;
        foreach (AlbumCell c in live.Values) c.Focused = c.Index == focused;
        int row = index / Math.Max(1, columns);
        if (toTop) ScrollTo(RowTop(row) - 12, animate: true);
        else Reveal(RowTop(row), RowTop(row) + cellH, 16);
    }

    // ---- several albums chosen (Ctrl/Shift + click), to act on together (edit their tags, play, queue...)
    private readonly HashSet<int> chosen = new();
    private int chosenAnchor = -1;

    /// <summary>The albums chosen with Ctrl/Shift + click, in the wall's order.</summary>
    public IReadOnlyList<AlbumInfo> ChosenAlbums => chosen.Where(i => i < albums.Count).OrderBy(i => i).Select(i => albums[i]).ToList();

    public bool IsChosen(AlbumInfo album) => chosen.Any(i => i < albums.Count && ReferenceEquals(albums[i], album));

    private void Choose(int index, ModifierKeys mods)
    {
        if ((mods & ModifierKeys.Shift) != 0 && chosenAnchor >= 0)
        {
            for (int i = Math.Min(chosenAnchor, index); i <= Math.Max(chosenAnchor, index); i++) chosen.Add(i);
        }
        else
        {
            if (!chosen.Remove(index)) chosen.Add(index);
            chosenAnchor = index;
        }
        foreach ((int i, AlbumCell c) in live) c.Chosen = chosen.Contains(i);
    }

    public void ClearChosen()
    {
        chosen.Clear();
        chosenAnchor = -1;
        foreach (AlbumCell c in live.Values) c.Chosen = false;
    }

    /// <summary>The album with the keyboard cursor is the one open.</summary>
    public bool FocusedIsOpen => focused >= 0 && focused == expanded && detail != null;

    /// <summary>Enter: the album under the cursor opens (or closes); Shift+Enter plays it.</summary>
    public void ActivateFocus(bool play)
    {
        if (FocusedAlbum is not AlbumInfo a) return;
        if (play) PlayAlbum?.Invoke(a);
        else
        {
            Toggle(focused);
            if (detail is AlbumDetail opened && expanded == focused) opened.ArmKeys();
        }
    }

    private string Letter(int i) => i < 0 || i >= albums.Count ? "" : LetterBar.LetterFor(LetterOf?.Invoke(albums[i]) ?? albums[i].Artist);

    /// <summary>Page Down: the first album of the next letter; Page Up: the start of this letter, or of the one before.</summary>
    public void JumpLetter(int direction)
    {
        if (albums.Count == 0) return;
        ComputeGeometry();
        int at = focused >= 0 && focused < albums.Count ? focused : FirstInView();
        string here = Letter(at);
        int to = at;
        if (direction > 0)
        {
            while (to < albums.Count && Letter(to) == here) to++;
            if (to >= albums.Count) to = albums.Count - 1;
        }
        else
        {
            while (to > 0 && Letter(to - 1) == here) to--;
            if (to == at && to > 0)
            {
                string before = Letter(to - 1);
                to--;
                while (to > 0 && Letter(to - 1) == before) to--;
            }
        }
        SetFocus(to, toTop: true);
    }

    /// <summary>The letters there are (in order) and where each starts.</summary>
    public IReadOnlyList<(string Letter, int Index)> Letters()
    {
        List<(string, int)> list = new();
        string last = "\0";
        for (int i = 0; i < albums.Count; i++)
        {
            string l = Letter(i);
            if (l != last) { list.Add((l, i)); last = l; }
        }
        return list;
    }

    /// <summary>The letter bar's click: the first album filed under that letter, at the top.</summary>
    public void JumpTo(string letter)
    {
        for (int i = 0; i < albums.Count; i++)
            if (Letter(i) == letter) { ComputeGeometry(); SetFocus(i, toTop: true); return; }
    }

    /// <summary>Under a cover: the artist, then the year and the release type when asked.</summary>
    public bool CaptionYear { get; set; } = true;
    public bool CaptionType { get; set; }

    public AlbumWall(CoverCache covers, DesktopLook look)
    {
        this.covers = covers;
        this.look = look;
        Content.Children.Add(notch);
        Panel.SetZIndex(notch, 100);   // (over the card: its foot hides the card's top line under it)
        notch.Visibility = Visibility.Collapsed;
    }

    public IReadOnlyList<AlbumInfo> Albums => albums;
    /// <summary>The opened album's card (null: none open).</summary>
    public FrameworkElement? OpenDetail => detail;

    public AlbumInfo? ExpandedAlbum => expanded >= 0 && expanded < albums.Count ? albums[expanded] : null;

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        notch.Fill = (detail as AlbumDetail)?.NotchBrush ?? look.PanelBrush;
        SetBarBrush(look.SecondaryBrush);
        // (bound again: the captions follow the settings at once)
        foreach (AlbumCell c in live.Values)
        {
            c.Restyle(look);
            Recycle(c);
        }
        live.Clear();
        measuredFor = -1;
        foreach (AlbumCell c in pool) c.Restyle(look);
        if (ExpandedAlbum is AlbumInfo a) Open(a, scroll: false);
        else Layout();
    }

    /// <summary>New albums (another category, filter, search or sort): the opened one stays open if it is still there.</summary>
    public void SetAlbums(IReadOnlyList<AlbumInfo> list, bool keepOffset, bool keepIfSame = false)
    {
        // the same albums, in the same order (another tab of the left panel chosen, nothing filtered): nothing is made
        // again — the open album, its lyrics and the covers stay as they are, without a flash
        if (keepIfSame && SameAlbums(list))
        {
            if (!ReferenceEquals(albums, list)) albums = list;
            return;
        }
        afterFold = null;
        opennessTarget = openness = 1;
        AlbumInfo? open = ExpandedAlbum;
        AlbumInfo? had = FocusedAlbum;
        albums = list;
        laidOutFor = -1;   // the rows and the groups' headings worked out again for this list
        chosen.Clear();
        chosenAnchor = -1;
        focused = had == null ? -1 : IndexOf(had);
        foreach (AlbumCell c in live.Values) Recycle(c);
        live.Clear();
        expanded = -1;
        RemoveDetail();
        if (open != null)
        {
            int at = IndexOf(open);
            if (at >= 0) OpenAt(at, scroll: false);
        }
        if (!keepOffset) ScrollTo(0, animate: false);
        ClampTarget();
        Layout();
    }

    private bool SameAlbums(IReadOnlyList<AlbumInfo> list)
    {
        if (albums == null || albums.Count != list.Count || albums.Count == 0) return false;
        for (int i = 0; i < list.Count; i++)
        {
            AlbumInfo a = albums[i], b = list[i];
            if (ReferenceEquals(a, b)) continue;
            if (a.Key != b.Key || a.Tracks.Count != b.Tracks.Count || a.Title != b.Title) return false;
        }
        return true;
    }

    private int IndexOf(AlbumInfo album)
    {
        for (int i = 0; i < albums.Count; i++) if (ReferenceEquals(albums[i], album)) return i;
        for (int i = 0; i < albums.Count; i++) if (albums[i].Key == album.Key) return i;
        return -1;
    }

    /// <summary>The album open now (its panel), or null.</summary>
    public AlbumInfo? OpenAlbum => expanded >= 0 && expanded < albums.Count && detail != null ? albums[expanded] : null;

    /// <summary>Opens an album (closing the one open), scrolled into view.</summary>
    public void Open(AlbumInfo album, bool scroll = true)
    {
        int at = IndexOf(album);
        if (at >= 0) OpenAt(at, scroll);
    }

    public void Close()
    {
        if (expanded < 0) return;
        Fold(() =>
        {
            expanded = -1;
            RemoveDetail();
            ClampTarget();
            Layout();
        });
    }

    /// <summary>The open album folds away, then <paramref name="then"/>.</summary>
    private void Fold(Action then)
    {
        afterFold = then;
        Animate(0);
    }

    private void Animate(double to)
    {
        opennessTarget = to;
        if (unfolding) return;
        unfolding = true;
        CompositionTarget.Rendering += Unfold;
    }

    private void Unfold(object? sender, EventArgs e)
    {
        double diff = opennessTarget - openness;
        if (Math.Abs(diff) < 0.01 || !IsVisible)
        {
            openness = opennessTarget;
            unfolding = false;
            CompositionTarget.Rendering -= Unfold;
            Layout();
            if (openness <= 0 && afterFold is Action then)
            {
                afterFold = null;
                then();
                openness = 1;
            }
            return;
        }
        openness += diff * 0.24;
        Layout();
    }

    /// <summary>The open album made again (a booklet saved for it, say), in place.</summary>
    public void RebuildDetail()
    {
        if (expanded >= 0 && expanded < albums.Count && detail != null) OpenAt(expanded, scroll: false);
    }

    private AlbumInfo? versionOf;
    private int versionIndex = -1;

    /// <summary>Another version of the open album (its version buttons): the panel shows it, in place.</summary>
    /// <summary>The version chosen in the open card of this album (its tile shows that one's cover and edition), else null.</summary>
    private AlbumInfo? ShownVersionOf(int i) =>
        i == versionIndex && versionOf != null && i < albums.Count && albums[i].Versions?.Contains(versionOf) == true ? versionOf : null;

    public void ShowVersion(AlbumInfo version)
    {
        if (expanded < 0) return;
        versionOf = version;
        versionIndex = expanded;
        if (live.TryGetValue(expanded, out AlbumCell? tile) && tile.Album != null)
            tile.Bind(albums[expanded], expanded, covers, ShowPlayingMark ? PlayingUrl : null, CaptionYear, CaptionType, ShownVersionOf(expanded));
        OpenAt(expanded, scroll: false);
    }

    private void Toggle(int index)
    {
        if (index == expanded) Close();
        else OpenAt(index, scroll: true);
    }

    private void OpenAt(int index, bool scroll)
    {
        afterFold = null;
        bool sameRow = expanded >= 0 && columns > 0 && expanded / columns == index / columns && detail != null;
        RemoveDetail();
        expanded = index;
        // a new row: it unfolds (the same row: the songs just change)
        if (!sameRow && scroll)
        {
            openness = 0;
            Animate(1);
        }
        else if (!unfolding) openness = 1;
        if (MakeDetail != null)
        {
            if (versionIndex != index)
            {
                int was = versionIndex;
                versionOf = null;
                versionIndex = -1;
                if (was >= 0 && was < albums.Count && live.TryGetValue(was, out AlbumCell? old))
                    old.Bind(albums[was], was, covers, ShowPlayingMark ? PlayingUrl : null, CaptionYear, CaptionType);
            }
            AlbumInfo shown = versionOf != null && albums[index].Versions?.Contains(versionOf) == true ? versionOf : albums[index];
            detail = MakeDetail(shown);
            if (detail is AlbumDetail versioned) versioned.VersionChosen += v => ShowVersion(v);
            Content.Children.Add(detail);
            // (it grows or shrinks: a line of lyrics under the song playing): the rows below follow
            FrameworkElement made = detail;
            made.SizeChanged += (_, _) =>
            {
                if (!ReferenceEquals(made, detail)) return;
                measuredFor = -1;
                Layout();
            };
            notch.Fill = (detail as AlbumDetail)?.NotchBrush ?? look.PanelBrush;
            notch.Stroke = (detail as AlbumDetail)?.OutlineBrush;
            if (detail is AlbumDetail madeCard) madeCard.NeedsRebuild += () =>
            {
                if (ReferenceEquals(made, detail) && expanded >= 0) OpenAt(expanded, scroll: false);
            };
            measuredFor = -1;
        }
        ComputeGeometry();
        MeasureDetail();
        Layout();
        if (scroll)
        {
            int row = index / columns;
            double top = RowTop(row);
            double bottom = DetailTop + detailHeight;
            Reveal(top, bottom, 12);
        }
    }

    private void RemoveDetail()
    {
        if (detail != null) Content.Children.Remove(detail);
        detail = null;
        detailHeight = 0;
        notch.Visibility = Visibility.Collapsed;
    }

    /// <summary>The song playing changed: its album's mark (and the songs' marks in the open album).</summary>
    public void SetPlaying(string? url)
    {
        PlayingUrl = url;
        foreach (AlbumCell c in live.Values) c.MarkPlaying(ShowPlayingMark ? url : null);
        (detail as IPlayingAware)?.SetPlaying(url);
    }

    // ------------------------------------------------------------ geometry

    private void ComputeGeometry()
    {
        double width = Math.Max(1, ActualWidth - Side * 2);
        columns = Math.Max(1, (int)((width + Gap) / (MinCellWidth + Gap)));
        cellW = Math.Floor((width - Gap * (columns - 1)) / columns);
        cellH = cellW + Caption;
    }

    private double Pitch => cellH + Gap;
    private int Rows => albums.Count == 0 ? 0 : places.Count == albums.Count ? places[^1].Row + 1 : (albums.Count + columns - 1) / columns;
    private int ExpandedRow => expanded < 0 ? -1 : expanded < places.Count ? places[expanded].Row : expanded / columns;
    private double Extra => expanded < 0 ? 0 : (detailHeight + DetailGap * 2) * Math.Clamp(openness, 0, 1);

    /// <summary>How much the headings above this row push it down.</summary>
    private double HeadingsBefore(int row) => headings.Count == 0 ? 0 : headings.Keys.Count(r => r <= row) * HeadingHeight;

    private double RowTop(int row) => Pad + row * Pitch + HeadingsBefore(row) + (expanded >= 0 && row > ExpandedRow ? Extra : 0);
    private double DetailTop => Pad + ExpandedRow * Pitch + HeadingsBefore(ExpandedRow) + cellH + DetailGap;

    protected override double ExtentHeight => Rows == 0 ? 0 : Pad * 2 + Rows * Pitch - Gap + Extra + HeadingsBefore(Rows - 1);

    private void MeasureDetail()
    {
        if (detail == null) return;
        double width = Math.Max(200, ActualWidth);   // (edge to edge)
        if (Math.Abs(measuredFor - width) < 0.5) return;
        measuredFor = width;
        detail.Width = width;
        detail.Measure(new Size(width, double.PositiveInfinity));
        detailHeight = Math.Ceiling(detail.DesiredSize.Height);
    }

    protected override void Realize(double offset, double viewHeight)
    {
        ComputeGeometry();
        LayOutGroups();
        MeasureDetail();
        int rows = Rows;
        if (rows == 0)
        {
            foreach (AlbumCell c in live.Values) Recycle(c);
            live.Clear();
            return;
        }

        // the rows in view (a row above and below kept ready)
        int first = 0;
        while (first < rows - 1 && RowTop(first) + cellH < offset) first++;
        first = Math.Max(0, first - 1);
        int last = first;
        while (last < rows - 1 && RowTop(last + 1) < offset + viewHeight) last++;
        last = Math.Min(rows - 1, last + 1);
        int firstIndex = first < firstOfRow.Count ? firstOfRow[first] : first * columns;
        int lastIndex = last + 1 < firstOfRow.Count ? firstOfRow[last + 1] - 1 : albums.Count - 1;
        lastIndex = Math.Min(albums.Count - 1, Math.Max(firstIndex, lastIndex));
        // the groups' headings (Albums, EPs, Singles…), each above its first row
        foreach (int r in headingBlocks.Keys.Where(r => r < first || r > last || !headings.ContainsKey(r)).ToList())
        {
            Content.Children.Remove(headingBlocks[r]);
            headingBlocks.Remove(r);
        }
        for (int r = first; r <= last; r++)
        {
            if (!headings.TryGetValue(r, out string? title)) continue;
            if (!headingBlocks.TryGetValue(r, out TextBlock? block))
            {
                block = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.SecondaryBrush };
                headingBlocks[r] = block;
                Content.Children.Add(block);
            }
            block.Text = title;
            Canvas.SetLeft(block, Side);
            Canvas.SetTop(block, RowTop(r) - offset - HeadingHeight + 10);
        }

        foreach (int i in live.Keys.Where(i => i < firstIndex || i > lastIndex).ToList())
        {
            Recycle(live[i]);
            live.Remove(i);
        }
        for (int i = firstIndex; i <= lastIndex; i++)
        {
            if (!live.TryGetValue(i, out AlbumCell? cell))
            {
                cell = pool.Count > 0 ? pool.Pop() : MakeCell();
                cell.Visibility = Visibility.Visible;
                cell.Bind(albums[i], i, covers, ShowPlayingMark ? PlayingUrl : null, CaptionYear, CaptionType, ShownVersionOf(i));
                live[i] = cell;
            }
            cell.Focused = i == focused;
            cell.Chosen = chosen.Contains(i);
            cell.Width = cellW;
            cell.Height = cellH;
            cell.CoverSize = cellW;
            (int row, int col) = i < places.Count ? places[i] : (i / columns, i % columns);
            Canvas.SetLeft(cell, Side + col * (cellW + Gap));
            Canvas.SetTop(cell, RowTop(row) - offset);
        }

        if (detail != null)
        {
            double open = Math.Clamp(openness, 0, 1);
            Canvas.SetLeft(detail, 0);
            Canvas.SetTop(detail, DetailTop - offset - (1 - open) * 18);
            detail.Opacity = open;
            notch.Opacity = open;
            int col = expanded % columns;
            notch.Visibility = Visibility.Visible;
            double notchX = Side + col * (cellW + Gap) + cellW / 2 - 12;
            Canvas.SetLeft(notch, notchX);
            (detail as AlbumDetail)?.SetNotchPlace((notchX + 12) / Math.Max(1, ActualWidth));
            Canvas.SetTop(notch, DetailTop - offset - 12);   // (its foot over the card's top line)
        }
    }

    private AlbumCell MakeCell()
    {
        AlbumCell cell = new(look);
        cell.Clicked += () =>
        {
            // Ctrl+click: chosen or not; Shift+click: every album from the last one chosen; a plain click lets them go
            ModifierKeys mods = Keyboard.Modifiers;
            if ((mods & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
            {
                Choose(cell.Index, mods);
                return;
            }
            if (chosen.Count > 0) ClearChosen();
            if (!ClickPlays)
            {
                // the keyboard follows the click: the cursor on this album, and (opened) ready in its songs
                focused = cell.Index;
                foreach ((int i, AlbumCell c) in live) c.Focused = i == focused;
                Toggle(cell.Index);
                if (detail is AlbumDetail opened && expanded == cell.Index) opened.ArmKeys();
            }
            else if (cell.Album != null) PlayAlbum?.Invoke(cell.Album);
        };
        cell.DoubleClicked += () =>
        {
            if (ClickPlays) Toggle(cell.Index);
            else if (cell.Album != null) PlayAlbum?.Invoke(cell.Album);
        };
        cell.MenuAsked += () => { if (cell.Album != null) AlbumMenu?.Invoke(cell.Album, cell); };
        Content.Children.Add(cell);
        return cell;
    }

    private void Recycle(AlbumCell cell)
    {
        cell.Visibility = Visibility.Collapsed;
        cell.Unbind();
        pool.Push(cell);
    }
}

/// <summary>Something that marks the song playing (the opened album's songs).</summary>
public interface IPlayingAware
{
    void SetPlaying(string? url);
}

/// <summary>A cover of the wall: the picture, the title and the artist (year, type) below; the album playing has its title in the accent.</summary>
public sealed class AlbumCell : Grid
{
    private readonly Border cover = new() { CornerRadius = new CornerRadius(DesktopLook.R(6)), VerticalAlignment = VerticalAlignment.Top };
    private readonly Border shade = new() { CornerRadius = new CornerRadius(DesktopLook.R(6)), VerticalAlignment = VerticalAlignment.Top, Opacity = 0, IsHitTestVisible = false };
    private readonly TextBlock title = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(1, 0, 1, 19) };
    private readonly TextBlock kindText = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(1, 0, 1, 19), Visibility = Visibility.Collapsed };
    private readonly TextBlock artist = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(1, 0, 1, 2) };
    private DesktopLook look;
    private double coverSize;
    private bool playing;

    public AlbumInfo? Album { get; private set; }
    public int Index { get; private set; }

    public event Action? Clicked, DoubleClicked, MenuAsked;

    public AlbumCell(DesktopLook look)
    {
        this.look = look;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        Children.Add(cover);
        Children.Add(shade);
        Children.Add(title);
        Children.Add(kindText);
        Children.Add(artist);

        // under the mouse: the cover a little lighter (eased in and out)
        MouseEnter += (_, _) => shade.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, Motion.DeskMs(140)));
        MouseLeave += (_, _) => shade.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, Motion.DeskMs(220)));
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) DoubleClicked?.Invoke();
            else Clicked?.Invoke();
            e.Handled = true;
        };
        MouseRightButtonUp += (_, e) =>
        {
            MenuAsked?.Invoke();
            e.Handled = true;
        };
        Restyle(look);
    }

    private bool focusedNow;

    /// <summary>The keyboard's cursor on this album: a ring in the accent around the cover.</summary>
    public bool Focused
    {
        set
        {
            if (focusedNow == value) return;
            focusedNow = value;
            PaintRing();
        }
    }

    /// <summary>Chosen with Ctrl/Shift + click: a ring in the accent and the cover lightened, as the cursor's.</summary>
    public bool Chosen
    {
        set
        {
            if (chosenNow == value) return;
            chosenNow = value;
            PaintRing();
        }
    }

    private bool chosenNow;

    private void PaintRing()
    {
        bool on = focusedNow || chosenNow;
        cover.BorderBrush = on ? look.AccentBrush : null;
        cover.BorderThickness = new Thickness(chosenNow ? 3 : on ? 2.5 : 0);
        shade.BeginAnimation(OpacityProperty, null);
        shade.Opacity = on ? 1 : 0;
    }

    public double CoverSize
    {
        set
        {
            if (Math.Abs(coverSize - value) < 0.5) return;
            coverSize = value;
            cover.Height = shade.Height = value;
        }
    }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        artist.Foreground = look.SecondaryBrush;
        kindText.Foreground = look.DimBrush;
        kindText.FontFamily = look.Font;
        title.FontFamily = look.TitleFont;
        artist.FontFamily = look.Font;
        shade.Background = DesktopLook.Frozen(Color.FromArgb(0x26, 255, 255, 255));
        if (cover.Background is not ImageBrush) cover.Background = look.HoverBrush;
        PaintTitle();
    }

    /// <summary>The covers in high resolution (Settings › Library): sharper, more memory.</summary>
    public static bool HighRes { get; set; }

    /// <param name="shown">Another version of the album chosen in its open card: its cover and edition are shown on the tile (the tile stays the album's).</param>
    public void Bind(AlbumInfo album, int index, CoverCache covers, string? playingUrl, bool year, bool type, AlbumInfo? shown = null)
    {
        Album = album;
        AlbumInfo look0 = shown ?? album;
        Index = index;
        title.Text = album.Title.Length > 0 ? album.Title : "—";
        if (look0.EditionNote.Length > 0) title.Inlines.Add(new System.Windows.Documents.Run("\u00A0\u00A0(" + look0.EditionNote + ")") { FontSize = Math.Max(8, title.FontSize * 0.82), FontWeight = FontWeights.Normal, Foreground = Brushes.Gray });
        List<string> parts = new() { album.Artist };
        if (year && album.Year.Length > 0) parts.Add(album.Year.Length >= 4 && album.Year[..4].All(char.IsDigit) ? album.Year[..4] : album.Year);
        // its type on a line of its own, between the title and "artist · year"
        string kind = EditionTags.Title(album.ReleaseType.Length > 0 ? album.ReleaseType : album.Group);
        kindText.Text = kind;
        kindText.Visibility = type ? Visibility.Visible : Visibility.Collapsed;
        title.Margin = new Thickness(1, 0, 1, type ? 35 : 19);
        artist.Text = string.Join(" · ", parts.Where(p => p.Length > 0));
        // (no Windows tooltip: the name is under the cover)
        cover.Tag = null;
        cover.Background = look.HoverBrush;
        MarkPlaying(playingUrl);
        string key = look0.CoverUrl;
        if (key.Length == 0) return;
        // (a cover that isn't square shows whole, the rest see-through; in high resolution, the sharp one replaces the small one)
        covers.Request(key, bmp =>
        {
            if (bmp == null || !ReferenceEquals(Album, album) || cover.Tag is "large") return;
            cover.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
        });
        if (HighRes) covers.RequestMedium(key, bmp =>
        {
            if (bmp == null || !ReferenceEquals(Album, album)) return;
            cover.Tag = "large";
            cover.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
        });
    }

    public void Unbind()
    {
        Album = null;
        cover.Tag = null;
        cover.Background = look.HoverBrush;
        shade.BeginAnimation(OpacityProperty, null);
        shade.Opacity = 0;
        Focused = false;
    }

    public void MarkPlaying(string? url)
    {
        playing = url != null && Album != null && Album.Tracks.Any(t => string.Equals(t.Url, url, StringComparison.OrdinalIgnoreCase));
        PaintTitle();
    }

    public void RefreshMark()
    {
        // (loved albums are marked by the heart in the open album, not in the wall)
    }

    private void PaintTitle()
    {
        title.Foreground = playing ? look.AccentBrush : look.TextBrush;
        title.Effect = playing ? look.Glow : null;
    }
}
