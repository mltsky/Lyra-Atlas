using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// Classical's Works view in the desktop library: text only, a list grouped by composer (each composer a heading, under it
/// their works with how many recordings). A click on a work opens its recordings and movements under it (as an album opens
/// in the wall); a double click plays it.
/// </summary>
public sealed class WorksList : ScrollViewer
{
    private readonly StackPanel list = new() { Margin = new Thickness(26, 6, 26, 30) };
    private DesktopLook look;
    private readonly IDesktopHost host;
    private AlbumInfo? openWork;
    private FrameworkElement? openDetail;

    public Func<AlbumInfo, FrameworkElement>? MakeDetail { get; set; }
    public event Action<AlbumInfo>? PlayWork;
    public event Action<AlbumInfo, UIElement>? WorkMenu;

    public WorksList(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Content = list;
        Focusable = false;
    }

    public void Restyle(DesktopLook newLook) => look = newLook;

    /// <summary>The composers folded shut (a click on a heading folds and unfolds it; it stays as left).</summary>
    private readonly HashSet<string> shut = new(StringComparer.CurrentCultureIgnoreCase);
    private IReadOnlyList<AlbumInfo> shown = Array.Empty<AlbumInfo>();

    public void SetWorks(IReadOnlyList<AlbumInfo> works)
    {
        shown = works;
        list.Children.Clear();
        openDetail = null;
        // by composer (A–Z), each composer's works by title
        foreach (IGrouping<string, AlbumInfo> composer in works
                     .GroupBy(w => string.IsNullOrWhiteSpace(w.Artist) ? host.Loc["desktop.unknown_composer"] : w.Artist, StringComparer.CurrentCultureIgnoreCase)
                     .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            string who = composer.Key;
            bool folded = shut.Contains(who);
            TextBlock heading = new()
            {
                FontSize = 15.5, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };
            NameText.Set(heading, who, RomanPlace.Artists, host, 0.7);
            // a click on the composer folds their works away (the arrow and how many they have)
            StackPanel line = new() { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock
            {
                Text = folded ? "▸" : "▾", FontSize = 12, Foreground = look.SecondaryBrush, FontFamily = look.Font,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Width = 12,
            });
            line.Children.Add(heading);
            line.Children.Add(new TextBlock
            {
                Text = "  " + host.Loc.Format("library.count_works", composer.Count()), FontSize = 12, FontFamily = look.Font,
                Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center,
            });
            Border head = new()
            {
                Child = line, Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Margin = new Thickness(0, list.Children.Count == 0 ? 4 : 18, 0, 4),
            };
            head.MouseLeftButtonUp += (_, _) =>
            {
                if (!shut.Remove(who)) shut.Add(who);
                SetWorks(shown);
            };
            list.Children.Add(head);
            list.Children.Add(new Border { Height = 1, Background = look.DividerBrush, Margin = new Thickness(0, 0, 0, 4) });
            if (folded) continue;
            foreach (AlbumInfo work in composer.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase))
                list.Children.Add(Row(work));
        }
        if (openWork != null)
        {
            AlbumInfo? again = works.FirstOrDefault(w => w.Title == openWork.Title && w.Artist == openWork.Artist);
            openWork = null;
            if (again != null) Toggle(again);
        }
    }

    private Border Row(AlbumInfo work)
    {
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock title = new() { FontSize = 13.5, FontFamily = look.Font, Foreground = look.SecondaryBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        title.Text = work.Title.Length > 0 ? work.Title : "—";
        TextBlock count = new()
        {
            FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            Text = host.Loc.Format(work.DiscCount == 1 ? "library.recording" : "library.recordings", work.DiscCount),
        };
        Grid.SetColumn(count, 1);
        g.Children.Add(title);
        g.Children.Add(count);
        Border row = new()
        {
            Child = g, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(DesktopLook.R(6)), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, Tag = work,
        };
        row.MouseEnter += (_, _) => { row.Background = look.HoverBrush; title.Foreground = look.TextBrush; };
        row.MouseLeave += (_, _) => { if (!ReferenceEquals(openWork, work)) { row.Background = Brushes.Transparent; title.Foreground = look.SecondaryBrush; } };
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) PlayWork?.Invoke(work);
            else Toggle(work);
            e.Handled = true;
        };
        row.MouseRightButtonUp += (_, e) => { WorkMenu?.Invoke(work, row); e.Handled = true; };
        return row;
    }

    /// <summary>A work's recordings and movements open under it (the one open before closes).</summary>
    private void Toggle(AlbumInfo work)
    {
        if (openDetail != null) list.Children.Remove(openDetail);
        openDetail = null;
        bool same = ReferenceEquals(openWork, work);
        openWork = same ? null : work;
        foreach (Border b in list.Children.OfType<Border>().Where(b => b.Tag is AlbumInfo))
            b.Background = ReferenceEquals(b.Tag, openWork) ? look.HoverBrush : Brushes.Transparent;
        if (same || MakeDetail == null) return;
        int at = list.Children.IndexOf(list.Children.OfType<Border>().First(b => ReferenceEquals(b.Tag, work)));
        openDetail = MakeDetail(work);
        openDetail.Margin = new Thickness(-26, 6, -26, 10);
        list.Children.Insert(at + 1, openDetail);
    }
}
