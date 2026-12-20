using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>One name of the filter column: how many albums it has, a song's url for its cover, and what it is (artist,
/// composer, franchise, a tag's value, or "all").</summary>
/// <param name="Depth">How far in it sits (a sub-genre under its genre: 1...).</param>
/// <param name="Children">How many sit under it (a genre's sub-genres); <paramref name="Open"/>: shown under it.</param>
public sealed record FilterItem(string Name, int Count, string CoverUrl = "", string Kind = "", int Depth = 0, int Children = 0, bool Open = false);

/// <summary>
/// The filter column's list (artists, composers, franchises, or a tag's values; also the playlists): each name, with its
/// picture (the artist's photo, the franchise's picture, else a cover) in a circle or a squircle, and how many albums it
/// has when asked. A click chooses one; the chosen one is marked by a bar in the accent (and a glow, and the app's
/// selection motion, when asked). Only the rows on screen are made.
/// </summary>
public sealed class FilterList : DeskScroller
{
    private const double Pad = 6;

    /// <summary>Room at the right of the rows (6; more with a letter bar beside the list, so the scroll bar sits halfway
    /// between the rows and the letters).</summary>
    public double RightInset { get; set; } = 6;

    internal readonly IDesktopHost? host;
    private DesktopLook look;
    private IReadOnlyList<FilterItem> items = Array.Empty<FilterItem>();
    private readonly Dictionary<int, Row> live = new();
    private readonly Stack<Row> pool = new();

    public int Selected { get; private set; }
    public event Action<int>? Chosen;
    public event Action<int, UIElement>? MenuAsked;
    /// <summary>The mouse came onto a row (its index), or left one (-1).</summary>
    public event Action<int, UIElement>? Hovered;

    /// <summary>Pictures beside the names (their size, their shape), and the counts.</summary>
    public bool ShowPictures { get; set; }
    public double PictureSize { get; set; } = 38;
    public ShapeKind PictureShape { get; set; } = ShapeKind.Circle;
    public bool ShowCounts { get; set; }

    private double RowHeight => ShowPictures ? Math.Max(34, PictureSize + 12) : 34;

    public FilterList(DesktopLook look, IDesktopHost? host = null)
    {
        this.look = look;
        this.host = host;
    }

    public IReadOnlyList<FilterItem> Items => items;

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        SetBarBrush(look.SecondaryBrush);
        foreach (Row r in live.Values) Recycle(r);
        live.Clear();
        foreach (Row r in pool) Content.Children.Remove(r);
        pool.Clear();   // (the rows' picture size or shape may have changed: made again)
        Layout();
    }

    public void SetItems(IReadOnlyList<FilterItem> list, int selected, bool keepOffset)
    {
        items = list;
        Selected = Math.Clamp(selected, -1, Math.Max(0, list.Count - 1));   // (-1: none chosen, as the playlists)
        foreach (Row r in live.Values) Recycle(r);
        live.Clear();
        if (!keepOffset) ScrollTo(0, animate: false);
        ClampTarget();
        Layout();
    }

    /// <summary>A genre opened or closed (<paramref name="added"/> rows more, or fewer): opened, its sub-genres drop in
    /// one after another (fading, from a little above) and the rows under them glide down; closed, the sub-genres fade
    /// away where they were while the rows under them glide up over them.</summary>
    public void AnimateOpened(int parent, int added, IReadOnlyList<FilterItem>? before = null)
    {
        if (added == 0) return;
        double h = RowHeight;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (Row r in live.Values)
        {
            if (added > 0 && r.Index > parent && r.Index <= parent + added)
            {
                int n = r.Index - parent;
                TranslateTransform move = new(0, -h * 0.6);
                r.RenderTransform = move;
                r.Opacity = 0;
                TimeSpan delay = TimeSpan.FromMilliseconds(Math.Min(n, 10) * 22);
                r.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { BeginTime = delay });
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-h * 0.6, 0, Motion.DeskMs(240)) { BeginTime = delay, EasingFunction = ease });
            }
            else if (r.Index > parent + Math.Max(0, added))
            {
                // (opened: they were higher by the new rows; closed: lower by the rows that went)
                double from = -added * h;
                TranslateTransform move = new(0, from);
                r.RenderTransform = move;
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, Motion.DeskMs(260)) { EasingFunction = ease });
            }
        }
        if (added < 0 && before != null) FadeClosed(parent, -added, before);
    }

    /// <summary>The sub-genres that went: copies of their rows, fading out where they were (under the rows gliding up).</summary>
    private void FadeClosed(int parent, int count, IReadOnlyList<FilterItem> before)
    {
        double h = RowHeight;
        for (int k = 1; k <= count && k <= 14; k++)
        {
            int index = parent + k;
            if (index >= before.Count) break;
            double top = Pad + index * h - Offset;
            if (top + h < 0 || top > ActualHeight) continue;
            Row ghost = MakeRow();
            ghost.Bind(index, before[index], this);
            ghost.Paint(look, false);
            ghost.IsHitTestVisible = false;
            ghost.Width = Math.Max(0, ActualWidth - 6 - RightInset);
            Canvas.SetLeft(ghost, 6);
            Canvas.SetTop(ghost, top);
            Panel.SetZIndex(ghost, -1);
            DoubleAnimation fade = new(1, 0, TimeSpan.FromMilliseconds(200));
            fade.Completed += (_, _) => RemoveGhost(ghost);
            ghost.BeginAnimation(OpacityProperty, fade);
        }
    }

    public void Select(int index, bool reveal)
    {
        Selected = Math.Clamp(index, -1, Math.Max(0, items.Count - 1));
        foreach (Row r in live.Values) r.Paint(look, r.Index == Selected);
        if (reveal && Selected >= 0) Reveal(Pad + Selected * RowHeight, Pad + (Selected + 1) * RowHeight);
    }

    /// <summary>Scrolls a row to the top (smoothly), without choosing it (the letter bar).</summary>
    public void ScrollToRow(int index)
    {
        if (index < 0 || index >= items.Count) return;
        ScrollTo(Pad + index * RowHeight - Pad, animate: true);
    }

    /// <summary>The first row shown at the top.</summary>
    public int TopRow => Math.Clamp((int)((Offset) / RowHeight), 0, Math.Max(0, items.Count - 1));

    protected override double ExtentHeight => items.Count * RowHeight + Pad * 2;

    protected override void Realize(double offset, double viewHeight)
    {
        double h = RowHeight;
        int first = Math.Max(0, (int)((offset - Pad) / h) - 1);
        int last = Math.Min(items.Count - 1, (int)((offset + viewHeight - Pad) / h) + 1);
        foreach (int i in live.Keys.Where(i => i < first || i > last).ToList())
        {
            Recycle(live[i]);
            live.Remove(i);
        }
        for (int i = first; i <= last; i++)
        {
            if (!live.TryGetValue(i, out Row? row))
            {
                row = pool.Count > 0 ? pool.Pop() : MakeRow();
                row.BeginAnimation(OpacityProperty, null);   // (a row used again mid-animation starts plain)
                row.Opacity = 1;
                row.RenderTransform = null;
                row.Visibility = Visibility.Visible;
                row.Bind(i, items[i], this);
                row.Paint(look, i == Selected);
                live[i] = row;
            }
            row.Width = Math.Max(0, ActualWidth - 6 - RightInset);
            Canvas.SetLeft(row, 6);
            Canvas.SetTop(row, Pad + i * h - offset);
        }
    }

    private Row MakeRow()
    {
        Row row = new(RowHeight, ShowPictures ? PictureSize : 0, PictureShape);
        row.MouseLeftButtonUp += (_, e) =>
        {
            Select(row.Index, reveal: false);
            Chosen?.Invoke(row.Index);
            e.Handled = true;
        };
        row.MouseRightButtonUp += (_, e) =>
        {
            MenuAsked?.Invoke(row.Index, row);
            e.Handled = true;
        };
        row.MouseEnter += (_, _) => { if (row.Index != Selected) row.Background = look.HoverBrush; Hovered?.Invoke(row.Index, row); };
        row.MouseLeave += (_, _) => { row.Paint(look, row.Index == Selected); Hovered?.Invoke(-1, row); };
        Content.Children.Add(row);
        return row;
    }

    private void RemoveGhost(Row ghost) => Content.Children.Remove(ghost);

    private void Recycle(Row row)
    {
        row.Visibility = Visibility.Collapsed;
        pool.Push(row);
    }

    /// <summary>A row's picture: the artist's photo (a composer's too), a franchise's own picture, else the cover.</summary>
    private void LoadPicture(Row row, FilterItem item)
    {
        if (host == null || row.Picture == null || item.Kind is "all" or "") return;
        ShapedImage target = row.Picture;
        string name = item.Name;
        if (item.CoverUrl.Length > 0)
        {
            host.Covers.Request(item.CoverUrl, bmp =>
            {
                if (bmp != null && row.Name == name && target.Source == null) target.Source = bmp;
            });
        }
        if (item.Kind == "franchise")
        {
            _ = CellHelper.ApplyFranchisePictureAsync(item.CoverUrl, (int)(PictureSize * 2), target, () => row.Name == name);
            return;
        }
        if (item.Kind is "artist" or "composer") _ = PhotoAsync(row, target, name);
    }

    private async Task PhotoAsync(Row row, ShapedImage target, string name)
    {
        if (host == null) return;
        try
        {
            string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
            BitmapSource? thumb = await host.Artists.GetThumbAsync(name, language, host.Config.AudioDbKey);
            if (thumb != null && row.Name == name) target.Source = thumb;
        }
        catch
        {
            // no photo: the cover stays
        }
    }

    private sealed class Row : Border
    {
        private readonly Border mark = new() { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock name = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        private readonly TextBlock count = new() { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        public ShapedImage? Picture { get; }
        public int Index { get; private set; }
        public new string Name { get; private set; } = "";

        public Row(double height, double picture, ShapeKind shape)
        {
            Height = height - 2;
            CornerRadius = new CornerRadius(DesktopLook.R(6));
            Cursor = Cursors.Hand;
            BorderThickness = new Thickness(1.2);
            BorderBrush = Brushes.Transparent;
            Grid g = new();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(mark);
            if (picture > 0)
            {
                Picture = new ShapedImage(picture, shape) { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(Picture, 1);
                g.Children.Add(Picture);
            }
            Grid.SetColumn(name, 2);
            Grid.SetColumn(count, 3);
            g.Children.Add(name);
            g.Children.Add(count);
            Child = g;
        }

        public void Bind(int index, FilterItem item, FilterList owner)
        {
            Index = index;
            Name = item.Name;
            // a name in another script: its romanization small after it (Settings › Album › Romanization)
            if (owner.host is IDesktopHost h && item.Kind is not ("all" or "" or "tag") && h.Config.DesktopRoman != "off")
                NameText.Set(name, item.Name, RomanPlace.Artists, h, 0.72);
            // the albums with nothing in this tag: "Nothing", in the fainter color
            else if (item.Name == DesktopLibrary.NothingKey) name.Text = owner.host?.Loc["desktop.tag_nothing"] ?? "—";
            else name.Text = item.Children > 0 ? (item.Open ? "▾  " : "▸  ") + item.Name : item.Name;
            name.FontStyle = item.Name == DesktopLibrary.NothingKey ? FontStyles.Italic : FontStyles.Normal;
            // (a sub-genre: further in, under its genre)
            name.Margin = new Thickness(10 + item.Depth * 16 + (item.Depth > 0 && item.Children == 0 ? 14 : 0), 0, 8, 0);
            count.Text = (item.Kind is not ("all" or "" or "tag") && ArtistMarks.Current.IsFavorite(item.Name) ? "♥ " : "")
                + (owner.ShowCounts && item.Count > 0 ? item.Count.ToString() : "");
            ToolTip = null;   // (no Windows tooltip: the name is in the row)
            if (Picture != null)
            {
                Picture.Source = null;
                Picture.Visibility = item.Kind is "all" or "" ? Visibility.Hidden : Visibility.Visible;
                owner.LoadPicture(this, item);
            }
        }

        public void Paint(DesktopLook look, bool on)
        {
            Background = on ? look.HoverBrush : Brushes.Transparent;
            mark.Background = on ? look.AccentBrush : Brushes.Transparent;
            BorderBrush = on && look.Moving != null ? look.Moving : Brushes.Transparent;
            name.Foreground = on ? look.TextBrush : look.SecondaryBrush;
            name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            name.FontFamily = look.Font;
            name.Effect = on ? look.Glow : null;
            count.Foreground = look.DimBrush;
            count.FontFamily = look.Font;
        }
    }
}
