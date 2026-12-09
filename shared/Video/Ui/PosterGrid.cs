using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HtpcVideo.Ui;

/// <summary>One thing shown in the library grid: a movie, an episode, a show, a collection, a tag or an action.</summary>
public enum TileKind { Item, Show, Collection, Tag, AddFolder, Set, Artist, Season, Extras }

public sealed class Tile
{
    public TileKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string? Sub { get; init; }
    public string? Poster { get; init; }
    public string? Fanart { get; init; }
    public VideoItem? Item { get; init; }
    public string? Key { get; init; }      // show name, collection name, tag
    public string? Badge { get; init; }    // "DVD", "Blu-ray", "2 parts"
    public double Progress { get; init; }  // 0..1 where it stopped
    public bool Watched { get; init; }
    public bool Offline { get; init; }
    public int Count { get; init; }
    public int Season { get; init; }      // a season's tile: its number (the show is the Key)
    public bool Selected { get; init; }   // picked in "Select several"
    public bool Favorite { get; init; }
    public double? Shape { get; init; }        // a fixed frame (height / width), the picture filling it; null: the picture's own shape
    public string? TitleRoman { get; init; }   // the title's romanization (artists in Japanese, Korean...), shown smaller beside it
    public string? SubLead { get; init; }      // the start of the sub line that has a romanization (the artist)...
    public string? SubLeadRoman { get; init; } // ...and that romanization (the rest of Sub follows)
}

/// <summary>A cell of the grid: a poster with the title under it, or (in list mode) a wide row.</summary>
internal sealed class PosterCell : Border
{
    private readonly Grid root = new();
    private readonly Border imageBox = new() { ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) };
    private readonly Image image = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock placeholder = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10), Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255)) };
    private readonly TextBlock title = new() { FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock sub = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border badge = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6), Background = new SolidColorBrush(Color.FromArgb(0xD0, 0, 0, 0)) };
    private readonly TextBlock badgeText = new() { FontSize = 11, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock heart = new() { Text = "♥", FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 8), Visibility = Visibility.Collapsed,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8 } };
    private readonly TextBlock check = new() { Text = "✓", FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 7, 0), FontWeight = FontWeights.Bold };
    private readonly Rectangle progressBack = new() { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Fill = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)) };
    private readonly Rectangle progress = new() { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border frame = new() { BorderThickness = new Thickness(3), IsHitTestVisible = false };
    private readonly Border pickMark = new() { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7), Visibility = Visibility.Collapsed,
        Child = new TextBlock { Text = "✓", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    private readonly StackPanel captions = new();
    private string? loadedPath;
    private bool rowMode;
    private double boxW, boxH;   // the space for the picture (grid mode)

    // the shape of each picture once known: a cell that shows it again takes the right frame at once (no jump)
    private static readonly Dictionary<string, double> KnownAspect = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The picture's frame takes the picture's own shape (square cover, DVD case, wide still), inside its space.</summary>
    private void FitTo(double aspect)
    {
        if (rowMode || boxW <= 0 || boxH <= 0 || aspect <= 0 || double.IsNaN(aspect))
        {
            ResetFit();
            return;
        }
        double w = boxW, h = boxW * aspect;
        if (h > boxH)
        {
            h = boxH;
            w = boxH / aspect;
        }
        foreach (FrameworkElement e in new FrameworkElement[] { imageBox, frame })
        {
            e.Width = w + (e == frame ? 8 : 0);
            e.Height = h + (e == frame ? 8 : 0);
            e.HorizontalAlignment = HorizontalAlignment.Center;
            e.VerticalAlignment = VerticalAlignment.Bottom;   // all the pictures stand on the same line, over their titles
        }
    }

    private void ResetFit()
    {
        foreach (FrameworkElement e in new FrameworkElement[] { imageBox, frame })
        {
            e.Width = double.NaN;
            e.Height = double.NaN;
            e.HorizontalAlignment = HorizontalAlignment.Stretch;
            e.VerticalAlignment = VerticalAlignment.Stretch;
        }
    }

    public int Index { get; set; } = -1;

    public PosterCell()
    {
        Grid pic = new();
        pic.Children.Add(placeholder);
        pic.Children.Add(image);
        pic.Children.Add(progressBack);
        pic.Children.Add(progress);
        badge.Child = badgeText;
        pic.Children.Add(badge);
        pic.Children.Add(check);
        pic.Children.Add(heart);
        pic.Children.Add(pickMark);
        imageBox.Child = pic;
        captions.Children.Add(title);
        captions.Children.Add(sub);
        root.Children.Add(imageBox);
        root.Children.Add(captions);
        root.Children.Add(frame);
        Child = root;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new ScaleTransform(1, 1);
    }

    public void SetMode(bool list, double width, double height, VideoStyle style)
    {
        rowMode = list;
        root.ColumnDefinitions.Clear();
        root.RowDefinitions.Clear();
        if (list)
        {
            double picW = (height - 8) * 16 / 9;
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(picW) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(captions, 0);
            Grid.SetColumn(captions, 1);
            Grid.SetColumnSpan(frame, 2);
            Grid.SetRowSpan(frame, 1);
            captions.Margin = new Thickness(16, 0, 10, 0);
            captions.VerticalAlignment = VerticalAlignment.Center;
            imageBox.Margin = new Thickness(4);
            title.FontSize = 18;
            sub.FontSize = 14;
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        else
        {
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(20, height - 52)) });
            boxW = width;
            boxH = Math.Max(20, height - 52);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(captions, 0);
            Grid.SetRow(captions, 1);
            Grid.SetRowSpan(frame, 1);
            Grid.SetColumnSpan(frame, 1);
            captions.Margin = new Thickness(2, 7, 2, 0);
            captions.VerticalAlignment = VerticalAlignment.Top;
            imageBox.Margin = new Thickness(0);
            title.FontSize = 15;
            sub.FontSize = 12.5;
        }
        image.Stretch = Stretch.Uniform;   // the whole cover, never cut at the sides
        imageBox.CornerRadius = new CornerRadius(style.PosterRadius);
        frame.CornerRadius = new CornerRadius(style.PosterRadius + 2);
        frame.Margin = list ? new Thickness(0) : new Thickness(-4);
        Width = width;
        Height = height;
        title.FontFamily = sub.FontFamily = style.Font;
        title.Foreground = style.Text;
        sub.Foreground = style.Secondary;
        progress.Fill = style.AccentBrush;
    }

    /// <summary>
    /// A name with its romanization beside it, smaller and fainter, like the music library's artist tab
    /// ("名前  ·  Namae" or "名前 (Namae)", as the app's option says); then the rest of the line.
    /// </summary>
    private static void SetText(TextBlock block, string text, string? roman, string? rest, VideoStyle style)
    {
        if (string.IsNullOrEmpty(roman) || string.Equals(roman, text, StringComparison.OrdinalIgnoreCase))
        {
            block.Text = text + rest;
            return;
        }
        block.Inlines.Clear();
        block.Inlines.Add(new System.Windows.Documents.Run(text));
        Color c = style.SecondaryColor;
        block.Inlines.Add(new System.Windows.Documents.Run(style.RomanParens ? " (" + roman + ")" : "  ·  " + roman)
        {
            FontSize = Math.Max(9, block.FontSize * 0.72),
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(Color.FromArgb((byte)(c.A * 0.62), c.R, c.G, c.B)),
        });
        if (!string.IsNullOrEmpty(rest)) block.Inlines.Add(new System.Windows.Documents.Run(rest));
    }

    private double? currentShape;

    public void Bind(Tile t, bool cursor, VideoStyle style, double width)
    {
        currentShape = rowMode ? null : t.Shape;
        SetText(title, t.Title, t.TitleRoman, null, style);
        if (t.SubLead != null && t.SubLeadRoman != null && t.Sub != null && t.Sub.StartsWith(t.SubLead, StringComparison.Ordinal))
            SetText(sub, t.SubLead, t.SubLeadRoman, t.Sub[t.SubLead.Length..], style);
        else sub.Text = t.Sub ?? "";
        heart.Visibility = t.Favorite ? Visibility.Visible : Visibility.Collapsed;
        heart.Foreground = style.AccentBrush;
        sub.Visibility = string.IsNullOrEmpty(t.Sub) ? Visibility.Collapsed : Visibility.Visible;
        placeholder.Text = t.Kind == TileKind.AddFolder ? "＋" : t.Title;
        placeholder.FontSize = t.Kind == TileKind.AddFolder ? 48 : 15;
        badgeText.Text = t.Badge ?? "";
        badge.Visibility = string.IsNullOrEmpty(t.Badge) ? Visibility.Collapsed : Visibility.Visible;
        check.Visibility = t.Watched ? Visibility.Visible : Visibility.Collapsed;
        bool showProgress = t.Progress > 0.01 && !t.Watched;
        progress.Visibility = progressBack.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
        progress.Width = Math.Max(2, (rowMode ? (Height - 8) * 16 / 9 : width) * Math.Clamp(t.Progress, 0, 1));
        Opacity = t.Offline ? 0.45 : 1;

        pickMark.Visibility = t.Selected ? Visibility.Visible : Visibility.Collapsed;
        pickMark.Background = style.AccentBrush;
        image.Opacity = t.Selected ? 0.7 : 1;
        // (the poster under the cursor: framed with the host's moving accent when it has one — the music library's
        // selection motion — else the plain accent)
        frame.BorderBrush = cursor ? PosterGrid.CursorFrame?.Invoke() ?? style.AccentBrush : t.Selected ? style.AccentBrush : Brushes.Transparent;
        frame.BorderThickness = new Thickness(t.Selected && !cursor ? 2 : 3);
        Background = cursor && rowMode ? style.Highlight : Brushes.Transparent;
        double scale = cursor && !rowMode ? 1.04 : 1;
        ((ScaleTransform)RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, TimeSpan.FromMilliseconds(120)));
        ((ScaleTransform)RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, TimeSpan.FromMilliseconds(120)));
        Panel.SetZIndex(this, cursor ? 10 : 0);

        // the list: an artist's row shows the artist's picture, other rows the backdrop; both fill their box. The box takes
        // the chosen shape (square, 16:9, DVD case); "the picture's own shape" is a square for artists, 16:9 for videos.
        bool squareRow = rowMode && t.Kind == TileKind.Artist;
        if (rowMode && root.ColumnDefinitions.Count > 0)
        {
            double rowShape = t.Shape ?? (squareRow ? 1.0 : 9.0 / 16);   // height / width
            root.ColumnDefinitions[0].Width = new GridLength(Math.Max(20, (Height - 8) / rowShape));
        }
        image.Stretch = rowMode || t.Shape != null ? Stretch.UniformToFill : Stretch.Uniform;
        // a tall or square box in the list shows the cover; a wide one the backdrop
        bool coverInRow = squareRow || (t.Shape is double rs && rs >= 0.99);
        string? path = rowMode ? (coverInRow ? t.Poster ?? t.Fanart : t.Fanart ?? t.Poster) : t.Poster;
        // the frame every time (a cell is reused for other tiles, and the shape can be changed): fixed, or the picture's own
        if (t.Shape is double fixedShape && !rowMode) FitTo(fixedShape);
        else if (path == loadedPath && path != null && KnownAspect.TryGetValue(path, out double ownShape)) FitTo(ownShape);
        if (path != loadedPath)
        {
            loadedPath = path;
            image.Source = null;
            if (t.Shape is double shape && !rowMode) FitTo(shape);
            else if (path != null && KnownAspect.TryGetValue(path, out double known)) FitTo(known);
            else ResetFit();
            if (path != null)
            {
                int decode = rowMode ? 360 : (int)Math.Max(160, width * 1.4);
                ImageLoader.LoadAsync(path, decode, this, bmp =>
                {
                    if (loadedPath != path) return;
                    image.Source = bmp;
                    if (bmp != null && bmp.PixelWidth > 0)
                    {
                        double aspect = bmp.PixelHeight / (double)bmp.PixelWidth;
                        KnownAspect[path] = aspect;
                        if (currentShape == null) FitTo(aspect);
                    }
                });
            }
        }
    }
}

/// <summary>
/// A scrolling grid that only creates the cells that are on screen (libraries can have thousands of entries).
/// Arrows move the selection; the view scrolls to keep it visible.
/// </summary>
public sealed class PosterGrid : Grid
{
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly Canvas canvas = new();
    private readonly Dictionary<int, PosterCell> live = new();
    private readonly Stack<PosterCell> pool = new();
    private IReadOnlyList<Tile> tiles = Array.Empty<Tile>();
    private VideoStyle style = new();
    private double cellW = 180, cellH = 320;
    private bool layoutDirty = true;

    public int Columns { get; private set; } = 1;
    public int CursorIndex { get; private set; }
    public bool ListMode { get; private set; }
    public double PosterWidth { get; set; } = 190;

    /// <summary>Height of a poster for its width: 1.5 for movie posters, 1 for album and DVD covers (nothing cut off).</summary>
    public double PosterRatio { get; set; } = 1.5;

    /// <summary>The app's top and bottom fade (the same as the music library's), set by the app.</summary>
    public static Action<ScrollViewer>? AttachFade { get; set; }

    /// <summary>The frame of the poster under the cursor (the host's selection motion: pulse, wave, sweep), or null for the accent.</summary>
    public static Func<Brush?>? CursorFrame { get; set; }
    public double RowHeight { get; set; } = 92;
    public double Gap { get; set; } = 26;

    public event Action<int>? Activated;
    public event Action<int>? CursorChanged;
    public event Action<int>? ContextRequested;

    public PosterGrid()
    {
        scroll.Content = canvas;
        Children.Add(scroll);
        AttachFade?.Invoke(scroll);
        ClipToBounds = false;
        scroll.ScrollChanged += (_, _) => Realize();
        SizeChanged += (_, _) => Relayout();
        scroll.PreviewMouseWheel += (_, e) =>
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * 0.8);
            e.Handled = true;
        };
    }

    public void SetStyle(VideoStyle s)
    {
        style = s;
        foreach (PosterCell c in live.Values) canvas.Children.Remove(c);
        live.Clear();
        pool.Clear();
        Relayout();
    }

    public void SetTiles(IReadOnlyList<Tile> list, int cursor, bool listMode)
    {
        tiles = list;
        if (listMode != ListMode)
        {
            ListMode = listMode;
            foreach (PosterCell c in live.Values) canvas.Children.Remove(c);
            live.Clear();
            pool.Clear();
        }
        CursorIndex = Math.Clamp(cursor, 0, Math.Max(0, list.Count - 1));
        Relayout();
        foreach ((int i, PosterCell c) in live.ToList())
        {
            if (i >= tiles.Count) Recycle(i);
            else BindCell(c, i);
        }
        Realize();
        ScrollToCursor(false);
        CursorChanged?.Invoke(CursorIndex);
    }

    public Tile? Current => CursorIndex < tiles.Count ? tiles[CursorIndex] : null;

    private void Relayout()
    {
        // room at the sides, so the picked tile (a little bigger, with its frame) is never cut at the edges
        double width = Math.Max(100, ActualWidth - SideRoom * 2);
        if (ListMode)
        {
            Columns = 1;
            cellW = width;
            cellH = RowHeight;
        }
        else
        {
            Columns = Math.Max(1, (int)Math.Floor((width + Gap) / (PosterWidth + Gap)));
            cellW = (width - Gap * (Columns - 1)) / Columns;
            cellH = cellW * PosterRatio + 52;
        }
        int rows = (tiles.Count + Columns - 1) / Columns;
        canvas.Height = rows * (cellH + (ListMode ? 6 : Gap)) + 20;
        canvas.Width = width + SideRoom * 2;
        layoutDirty = true;
        Realize();
    }

    private double RowStep => cellH + (ListMode ? 6 : Gap);

    private const double SideRoom = 12;

    private void Realize()
    {
        if (tiles.Count == 0)
        {
            foreach (int i in live.Keys.ToList()) Recycle(i);
            return;
        }
        double top = scroll.VerticalOffset - RowStep, bottom = scroll.VerticalOffset + Math.Max(ActualHeight, 400) + RowStep;
        int firstRow = Math.Max(0, (int)(top / RowStep));
        int lastRow = Math.Max(0, (int)(bottom / RowStep));
        int first = firstRow * Columns, last = Math.Min(tiles.Count - 1, (lastRow + 1) * Columns - 1);

        foreach (int i in live.Keys.Where(i => i < first || i > last || i >= tiles.Count).ToList()) Recycle(i);
        for (int i = first; i <= last; i++)
        {
            if (!live.TryGetValue(i, out PosterCell? cell))
            {
                cell = pool.Count > 0 ? pool.Pop() : MakeCell();
                cell.SetMode(ListMode, cellW, cellH, style);
                live[i] = cell;
                cell.Index = i;
                if (cell.Parent == null) canvas.Children.Add(cell);
                cell.Visibility = Visibility.Visible;
                BindCell(cell, i);
            }
            else if (layoutDirty)
            {
                cell.SetMode(ListMode, cellW, cellH, style);
                BindCell(cell, i);
            }
            Canvas.SetLeft(cell, SideRoom + (i % Columns) * (cellW + Gap));
            Canvas.SetTop(cell, (i / Columns) * RowStep + 8);
        }
        layoutDirty = false;
    }

    private PosterCell MakeCell()
    {
        PosterCell cell = new();
        cell.MouseLeftButtonUp += (_, e) =>
        {
            if (cell.Index < 0) return;
            e.Handled = true;
            SetCursor(cell.Index);
            Activated?.Invoke(cell.Index);
        };
        cell.MouseRightButtonUp += (_, e) =>
        {
            if (cell.Index < 0) return;
            e.Handled = true;
            SetCursor(cell.Index);
            ContextRequested?.Invoke(cell.Index);
        };
        cell.MouseMove += (_, _) =>
        {
            if (cell.Index >= 0 && cell.Index != CursorIndex && Mouse.LeftButton == MouseButtonState.Released) SetCursor(cell.Index, scroll: false);
        };
        return cell;
    }

    private void Recycle(int index)
    {
        if (!live.Remove(index, out PosterCell? cell)) return;
        cell.Index = -1;
        cell.Visibility = Visibility.Collapsed;
        pool.Push(cell);
    }

    private void BindCell(PosterCell cell, int i)
    {
        if (i < tiles.Count) cell.Bind(tiles[i], i == CursorIndex, style, cellW);
    }

    public void SetCursor(int index, bool scroll = true)
    {
        if (tiles.Count == 0) return;
        index = Math.Clamp(index, 0, tiles.Count - 1);
        if (index == CursorIndex) return;
        int old = CursorIndex;
        CursorIndex = index;
        if (live.TryGetValue(old, out PosterCell? a)) BindCell(a, old);
        if (live.TryGetValue(index, out PosterCell? b)) BindCell(b, index);
        if (scroll) ScrollToCursor(true);
        CursorChanged?.Invoke(CursorIndex);
    }

    private void ScrollToCursor(bool animate)
    {
        double y = (CursorIndex / Columns) * RowStep;
        double view = Math.Max(1, scroll.ViewportHeight > 0 ? scroll.ViewportHeight : ActualHeight);
        if (y < scroll.VerticalOffset) scroll.ScrollToVerticalOffset(Math.Max(0, y - 10));
        else if (y + RowStep > scroll.VerticalOffset + view) scroll.ScrollToVerticalOffset(y + RowStep - view + 10);
    }

    public bool Move(int dx, int dy)
    {
        if (tiles.Count == 0) return false;
        int col = CursorIndex % Columns, row = CursorIndex / Columns;
        if (dx != 0)
        {
            int next = CursorIndex + dx;
            if (ListMode || next < 0 || next >= tiles.Count) return false;
            if (next / Columns != row) return false;   // stays on the row (the edge is for the app)
            SetCursor(next);
            return true;
        }
        int target = (row + dy) * Columns + col;
        if (target < 0) return false;
        if (target >= tiles.Count)
        {
            if (row + dy > (tiles.Count - 1) / Columns) return false;
            target = tiles.Count - 1;
        }
        SetCursor(target);
        return true;
    }

    public void Page(int direction)
    {
        int rows = Math.Max(1, (int)(Math.Max(ActualHeight, 300) / RowStep));
        SetCursor(CursorIndex + direction * rows * Columns);
    }

    public void Activate()
    {
        if (CursorIndex < tiles.Count) Activated?.Invoke(CursorIndex);
    }
}
