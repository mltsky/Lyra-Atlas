using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

// Cells of the library's classical and soundtrack pages (see docs/design-conventions.md): composer cards, a composer's
// works grouped by form, and a franchise's titles as shelves of albums. Like the other cells they are reused while
// scrolling, use frozen brushes, and show the cursor the way the rest of the app does (rows: the selection highlight;
// cards and covers: a ring in the selection color).

/// <summary>A heading inside a list (a work's form, a composer's name): drawn like a disc heading on an album's page.</summary>
/// <param name="Folded">null: it doesn't fold. Otherwise whether its rows are folded away (▸) or shown (▾).</param>
public sealed record SectionHeader(string Text, bool? Folded = null);

/// <summary>A franchise's game, movie or show with its albums (a shelf on the franchise's page).</summary>
public sealed record Shelf(string Title, string Medium, string Meta, List<AlbumInfo> Albums, string Cover = "", string About = "", string Kicker = "");   // Kicker: the line above the name, as written (a franchise's kinds)

internal static class CategoryText
{
    /// <summary>"1770–1827 · Classical" (empty when nothing is known).</summary>
    public static string InfoLine(ArtistEntry artist, Localizer loc)
    {
        List<string> parts = new();
        if (artist.Info.Length > 0) parts.Add(artist.Info);
        if (artist.Period.Length > 0) parts.Add(loc["period." + artist.Period]);
        return string.Join(" · ", parts);
    }

    /// <summary>The game, movie or show a soundtrack album is for (else the album's own title).</summary>
    public static string ShelfTitleOf(AlbumInfo album) =>
        album.Tracks.Select(t => t.SoundtrackFor).FirstOrDefault(x => x.Length > 0) ?? album.Title;

    /// <summary>"38 works · 61 recordings", "9 titles · 21 albums", or "4 albums · 52 tracks".</summary>
    public static string CountsLine(ArtistEntry artist, Localizer loc)
    {
        if (artist.Kind == "composer")
        {
            int works = artist.Albums.Count(a => a.IsWork);
            // (the works only: the recordings' count under a composer's name was noise)
            if (works > 0) return loc.Format("library.count_works", works);
        }
        if (artist.Kind == "franchise")
            return loc.Format("library.franchise_counts", artist.Albums.Select(ShelfTitleOf).Distinct(StringComparer.OrdinalIgnoreCase).Count(), artist.Albums.Count);
        return loc.Format("library.artist_counts", artist.Albums.Count, artist.TrackCount);
    }

    /// <summary>How many movements a work has (the songs of its first recording).</summary>
    public static int Movements(AlbumInfo work)
    {
        if (work.Tracks.Count == 0) return 0;
        int first = work.SectionOf(work.Tracks[0]);
        return work.Tracks.Count(t => work.SectionOf(t) == first);
    }

    /// <summary>"Ludwig van Beethoven · Symphony · Op. 67 · composed 1804–1808 · 4 movements · 3 recordings".</summary>
    public static string WorkMeta(AlbumInfo work, IScreenHost host, bool showComposer)
    {
        Localizer loc = host.Loc;
        if (!work.IsWork) return string.Join(" · ", new[] { showComposer ? work.Artist : "", CellHelper.AlbumMeta(work, loc) }.Where(x => x.Length > 0));
        WorkDetails? details = host.Library.DetailsOf(work);
        List<string> parts = new();
        if (showComposer && work.Artist.Length > 0) parts.Add(work.Artist);
        if (work.Group.Length > 0 && work.Group != "other") parts.Add(loc["form." + work.Group]);
        if (details?.Catalog is { Length: > 0 } catalog && !work.Title.Contains(catalog, StringComparison.OrdinalIgnoreCase)) parts.Add(catalog);
        if (details?.Composed is { Length: > 0 } composed) parts.Add(loc.Format("work.composed", composed));
        int movements = Movements(work);
        if (movements > 1) parts.Add(loc.Format("work.movements", movements));
        parts.Add(loc.Format(work.DiscCount == 1 ? "library.recording" : "library.recordings", work.DiscCount));
        if (AlbumMarks.Current.IsFavorite(work)) parts.Add("♥");
        return string.Join(" · ", parts);
    }

    /// <summary>The covers of a work's recordings (or an album's own), different ones first, at most four.</summary>
    public static List<string> CoversOf(AlbumInfo album)
    {
        List<string> keys = new();
        foreach (LibTrack t in album.Tracks)
        {
            string key = t.CoverUrl.Length > 0 ? t.CoverUrl : t.Url;
            if (!keys.Contains(key, StringComparer.OrdinalIgnoreCase)) keys.Add(key);
            if (keys.Count == 4) break;
        }
        return keys;
    }
}

/// <summary>
/// A composer (or performer, franchise...) as a card: the picture on the left, the name, their years and period, and the
/// counts in the category's color. The cards mode of an artists tab.
/// </summary>
public sealed class ArtistCard : Border
{
    private readonly Grid grid = new();
    private readonly TextBlock name = CellHelper.Text(17, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock info = CellHelper.Text(13, Brushes.White);
    private readonly TextBlock counts = CellHelper.Text(13, Brushes.White);
    private readonly StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 8, 0) };
    private ShapedImage? photo;
    private double photoSize;
    private string? key;
    private string? boundName;

    public ArtistCard()
    {
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(2);
        Padding = new Thickness(12);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        texts.Children.Add(name);
        texts.Children.Add(info);
        texts.Children.Add(counts);
        info.Margin = new Thickness(0, 3, 0, 0);
        counts.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        Child = grid;
    }

    private readonly Border box = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Image boxImage = new() { Stretch = Stretch.UniformToFill };

    /// <param name="picture">A picture on disk to show (a franchise's), in place of the cover and photo.</param>
    /// <param name="ratio">Not null: a thing, not a person (a franchise): a picture of this shape (width ÷ height), not the artist shape.</param>
    public void Bind(ArtistEntry artist, bool cursor, IScreenHost host, double height, Color categoryColor, bool pictures, string? picture = null, double? ratio = null, bool fit = false)
    {
        if (ratio is double shape && pictures)
        {
            BindBox(artist, cursor, host, height, categoryColor, picture, shape, fit);
            return;
        }
        box.Visibility = Visibility.Collapsed;
        ScreenTheme style = host.Style;
        Background = CellHelper.Brush(Color.FromArgb(cursor ? (byte)0x24 : (byte)0x12, 255, 255, 255));
        BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;

        double size = Math.Max(36, height - 28);
        double fs = Math.Clamp(height * 0.17, 13, 24);
        name.FontSize = fs;
        info.FontSize = counts.FontSize = fs * 0.78;
        name.FontFamily = style.TitleFont;
        NameText.Set(name, string.IsNullOrWhiteSpace(artist.Name) ? host.Loc["library.unknown_" + (artist.Kind is "composer" or "franchise" ? artist.Kind : "artist")] : artist.Name, RomanPlace.Artists, host, 0.76);
        name.Foreground = style.TextBrush;
        info.Text = CategoryText.InfoLine(artist, host.Loc);
        info.Visibility = info.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        info.Foreground = style.SecondaryBrush;
        counts.Text = CategoryText.CountsLine(artist, host.Loc) + (ArtistMarks.Current.IsFavorite(artist) ? "  ♥" : "");
        counts.Foreground = CellHelper.Brush(categoryColor);
        texts.Margin = new Thickness(pictures ? 14 : 4, 0, 8, 0);

        if (!pictures)
        {
            if (photo != null) grid.Children.Remove(photo);
            photo = null;
            key = boundName = null;
            return;
        }
        if (photo == null || Math.Abs(photoSize - size) > 0.5)
        {
            if (photo != null) grid.Children.Remove(photo);
            photoSize = size;
            photo = new ShapedImage(size, CellHelper.ArtistShape(host)) { VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Insert(0, photo);
            key = null;
        }
        else photo.SetShape(CellHelper.ArtistShape(host));

        if (!string.IsNullOrEmpty(picture) && CellHelper.FileImage(picture) is BitmapSource own)
        {
            boundName = artist.Name;
            key = picture;
            photo.Source = own;
            return;
        }
        string coverKey = artist.CoverUrl;
        if (boundName == artist.Name && key == coverKey && photo.Source != null) return;
        boundName = artist.Name;
        key = coverKey;
        photo.Source = null;
        ShapedImage target = photo;
        string artistName = artist.Name;
        host.Covers.Request(coverKey, bitmap =>
        {
            if (key != coverKey || boundName != artistName || bitmap == null || target.Source != null) return;
            target.Source = bitmap;
        });
        // a franchise is not a person: its own picture (beside its songs) over the cover, when it has one
        if (artist.Kind == "franchise") _ = CellHelper.ApplyFranchisePictureAsync(coverKey, (int)(size * 2), target, () => boundName == artistName);
        else if (artist.Kind != "title") _ = PhotoAsync(host, artistName, target);
    }

    /// <summary>A franchise (or any thing): its picture as a rectangle of the chosen shape, then the same texts.</summary>
    private void BindBox(ArtistEntry artist, bool cursor, IScreenHost host, double height, Color categoryColor, string? picture, double ratio, bool fit)
    {
        ScreenTheme style = host.Style;
        if (photo != null) { grid.Children.Remove(photo); photo = null; key = boundName = null; }
        if (box.Parent == null)
        {
            box.Child = boxImage;
            RenderOptions.SetBitmapScalingMode(boxImage, BitmapScalingMode.LowQuality);
            box.SizeChanged += (_, _) => CellHelper.RoundClip(box, box.CornerRadius.TopLeft);
            grid.Children.Insert(0, box);
        }
        box.Visibility = Visibility.Visible;
        Background = CellHelper.Brush(Color.FromArgb(cursor ? (byte)0x24 : (byte)0x12, 255, 255, 255));
        BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;
        double size = Math.Max(36, height - 28);
        box.Height = size;
        box.Width = Math.Round(size * Math.Max(0.3, ratio));
        box.CornerRadius = new CornerRadius(Math.Min(12, style.Look.CoverRadius));
        box.Background = fit ? Brushes.Transparent : CellHelper.Brush(Color.FromArgb(0x26, 255, 255, 255));
        boxImage.Stretch = fit ? Stretch.Uniform : Stretch.UniformToFill;
        double fs = Math.Clamp(height * 0.17, 13, 24);
        name.FontSize = fs;
        info.FontSize = counts.FontSize = fs * 0.78;
        name.FontFamily = style.TitleFont;
        NameText.Set(name, artist.Name, RomanPlace.Artists, host, 0.76);
        name.Foreground = style.TextBrush;
        info.Text = CategoryText.InfoLine(artist, host.Loc);
        info.Visibility = info.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        info.Foreground = style.SecondaryBrush;
        counts.Text = CategoryText.CountsLine(artist, host.Loc) + (ArtistMarks.Current.IsFavorite(artist) ? "  ♥" : "");
        counts.Foreground = CellHelper.Brush(categoryColor);
        texts.Margin = new Thickness(14, 0, 8, 0);
        string want = picture ?? artist.CoverUrl;
        if (boxKey == want && boxImage.Source != null) return;
        boxKey = want;
        boxImage.Source = null;
        if (!string.IsNullOrEmpty(picture) && CellHelper.FileImage(picture) is BitmapSource own) { boxImage.Source = own; return; }
        string cover = artist.CoverUrl;
        boxKey = cover;
        host.Covers.Request(cover, bitmap => { if (boxKey == cover && bitmap != null) boxImage.Source = bitmap; });
    }

    private string? boxKey;

    private async Task PhotoAsync(IScreenHost host, string artistName, ShapedImage target)
    {
        string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
        BitmapSource? thumb = await host.Artists.GetThumbAsync(artistName, language, host.Config.AudioDbKey);
        if (thumb != null && boundName == artistName) target.Source = thumb;
    }
}

/// <summary>
/// A work in a list (a composer's page, the Works tab): its title, a line about it (form, catalogue number, when it was
/// composed, movements, recordings) and its recordings' covers, stacked, on the right. Or a heading (the form).
/// </summary>
public sealed class WorkRow : Border
{
    private readonly TextBlock header = CellHelper.Text(15, Brushes.White, FontWeights.SemiBold);
    private readonly Grid body = new();
    private readonly TextBlock title = CellHelper.Text(17, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock meta = CellHelper.Text(13, Brushes.White);
    private readonly StackPanel covers = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border bar = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };
    private string coversKey = "";

    public WorkRow()
    {
        Background = Brushes.Transparent;
        header.VerticalAlignment = VerticalAlignment.Bottom;
        header.Margin = new Thickness(18, 0, 0, 8);

        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 8, 0) };
        texts.Children.Add(title);
        texts.Children.Add(meta);
        meta.Margin = new Thickness(0, 2, 0, 0);
        body.Children.Add(texts);
        Grid.SetColumn(covers, 1);
        body.Children.Add(covers);
        body.Children.Add(bar);

        Grid grid = new();
        grid.Children.Add(body);
        grid.Children.Add(header);
        Child = grid;
    }

    public void Bind(object item, bool cursor, IScreenHost host, double rowHeight, bool pictures, bool showComposer)
    {
        ScreenTheme style = host.Style;
        if (item is SectionHeader section)
        {
            body.Visibility = Visibility.Collapsed;
            header.Visibility = Visibility.Visible;
            string text = host.Config.UppercaseTabs ? section.Text.ToUpperInvariant() : section.Text;
            // a group that folds: an arrow before it, and the cursor can rest on it
            header.Text = section.Folded is bool folded ? (folded ? "▸  " : "▾  ") + text : text;
            header.Foreground = style.AccentBrush;
            Background = section.Folded != null && cursor ? CellHelper.Brush(Color.FromArgb(0x24, 255, 255, 255)) : Brushes.Transparent;
            CornerRadius = new CornerRadius(style.Def.RowRadius);
            return;
        }
        header.Visibility = Visibility.Collapsed;
        body.Visibility = Visibility.Visible;
        AlbumInfo work = (AlbumInfo)item;
        CornerRadius = new CornerRadius(style.Def.RowRadius);

        double fs = Math.Clamp(rowHeight * 0.27, 13, 22);
        title.FontSize = fs;
        meta.FontSize = fs * 0.78;
        NameText.Set(title, CellHelper.AlbumName(work, host.Loc), RomanPlace.Albums, host, 0.76);
        title.Foreground = style.TextBrush;
        meta.Text = CategoryText.WorkMeta(work, host, showComposer);
        meta.Foreground = style.SecondaryBrush;
        style.Mark.Apply(this, null, cursor, radius: style.Def.RowRadius);   // the row draws the bar itself: rounded like the menus

        covers.Visibility = pictures ? Visibility.Visible : Visibility.Collapsed;
        if (!pictures) return;
        List<string> keys = CategoryText.CoversOf(work);
        double side = Math.Max(22, Math.Min(44, rowHeight - 20));
        string all = string.Join("|", keys) + "|" + side + "|" + style.Look.CoverRadius;
        if (all == coversKey) return;
        coversKey = all;
        covers.Children.Clear();
        for (int i = 0; i < keys.Count; i++)
        {
            Image image = new() { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
            Border tile = new()
            {
                Width = side, Height = side, Child = image,
                CornerRadius = new CornerRadius(Math.Min(8, style.Look.CoverRadius)),
                Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255)),
                Margin = new Thickness(i == 0 ? 0 : -side * 0.3, 0, 0, 0),
                BorderThickness = new Thickness(2),
                BorderBrush = CellHelper.Brush(Color.FromArgb(0xCC, 0x10, 0x11, 0x15)),
            };
            tile.SizeChanged += (_, _) => CellHelper.RoundClip(tile, Math.Min(8, style.Look.CoverRadius));
            covers.Children.Add(tile);
            string k = keys[i];
            string expected = all;
            host.Covers.Request(k, bitmap =>
            {
                if (coversKey != expected || bitmap == null) return;
                image.Source = bitmap;
            });
        }
    }
}

/// <summary>
/// A franchise's game, movie or show: on the left what it is (Game, Movie, Show), its name and year · composer; on the
/// right its albums, side by side. ← → choose the album; the chosen one has the ring.
/// </summary>
public sealed class ShelfRow : Border
{
    private readonly TextBlock kind = CellHelper.Text(12, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock title = CellHelper.Text(18, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock meta = CellHelper.Text(13, Brushes.White);
    private readonly StackPanel albums = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel left = new() { VerticalAlignment = VerticalAlignment.Center, Width = 230, Margin = new Thickness(18, 0, 14, 0) };
    private readonly Border bar = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };

    private Action<int>? nameChoose;   // a click on the name: chosen = -1

    public ShelfRow()
    {
        left.MouseLeftButtonUp += (_, e) => { e.Handled = true; nameChoose?.Invoke(-1); };
        Background = Brushes.Transparent;
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(kind);
        left.Children.Add(title);
        left.Children.Add(meta);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxHeight = 52;
        title.Margin = new Thickness(0, 3, 0, 0);
        meta.Margin = new Thickness(0, 3, 0, 0);
        grid.Children.Add(left);
        Grid.SetColumn(albums, 1);
        grid.Children.Add(albums);
        grid.Children.Add(bar);
        Child = grid;
    }

    /// <summary>How many albums fit beside the title, at this row height.</summary>
    public static int Fits(double width, double rowHeight) => Math.Max(1, (int)((width - 270) / (Math.Max(40, rowHeight - 50) + 16)));

    public void Bind(Shelf shelf, bool cursor, int chosen, IScreenHost host, double rowHeight, Color categoryColor, bool pictures, Action<int> choose)
    {
        ScreenTheme style = host.Style;
        CornerRadius = new CornerRadius(style.Def.RowRadius);
        style.Mark.Apply(this, null, cursor, radius: style.Def.RowRadius);   // the row draws the bar itself: rounded like the menus
        kind.Text = shelf.Kicker.Length > 0 ? shelf.Kicker.ToUpperInvariant() : shelf.Medium.Length > 0 ? host.Loc["medium." + shelf.Medium].ToUpperInvariant() : "";
        kind.Foreground = CellHelper.Brush(categoryColor);
        kind.Visibility = kind.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        NameText.Set(title, shelf.Title, RomanPlace.Albums, host, 0.76);
        // chosen = -1: the name itself is chosen (a franchise's shelf: A opens the franchise)
        bool nameOn = cursor && chosen < 0;
        title.Foreground = nameOn ? style.AccentBrush : style.TextBrush;
        title.TextDecorations = nameOn ? TextDecorations.Underline : null;
        left.Cursor = System.Windows.Input.Cursors.Hand;
        left.Background = Brushes.Transparent;
        nameChoose = choose;
        meta.Text = shelf.Meta;
        meta.Foreground = style.SecondaryBrush;
        meta.Visibility = shelf.Meta.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        albums.Children.Clear();
        double side = Math.Max(40, rowHeight - 50);
        int fits = Fits(double.IsNaN(Width) ? 1200 : Width, rowHeight);
        int start = Math.Clamp(chosen - fits + 1, 0, Math.Max(0, shelf.Albums.Count - fits));
        if (start > 0) albums.Children.Add(new TextBlock { Text = "‹", FontSize = 26, Foreground = style.DimBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 20) });
        for (int i = start; i < Math.Min(shelf.Albums.Count, start + fits); i++)
        {
            AlbumInfo album = shelf.Albums[i];
            int index = i;
            bool on = cursor && i == chosen;
            Image image = new() { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
            double radius = style.Look.CoverRadius;
            Border art = new() { Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255)), Child = image };
            art.SizeChanged += (_, _) => CellHelper.RoundClip(art, radius);
            Border cover = new()
            {
                Width = side + 6, Height = side + 6, Padding = new Thickness(3),
                BorderThickness = new Thickness(2),
                BorderBrush = on ? style.FrameBrush : Brushes.Transparent,
                CornerRadius = new CornerRadius(radius + 3),
                Child = art,
                Visibility = pictures ? Visibility.Visible : Visibility.Collapsed,
            };
            TextBlock name = CellHelper.Text(12.5, on ? style.TextBrush : style.SecondaryBrush, on ? FontWeights.SemiBold : FontWeights.Normal);
            name.Text = CellHelper.AlbumName(album, host.Loc);
            name.Width = side + 6;
            name.Margin = new Thickness(3, 2, 0, 0);
            if (!pictures) name.FontSize = 15;
            StackPanel tile = new() { Margin = new Thickness(0, 0, 16, 0), Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent };
            tile.Children.Add(cover);
            tile.Children.Add(name);
            tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; choose(index); };
            albums.Children.Add(tile);
            if (pictures)
                host.Covers.Request(album.CoverUrl, bitmap => { if (bitmap != null) image.Source = bitmap; });
        }
        if (start + fits < shelf.Albums.Count)
            albums.Children.Add(new TextBlock { Text = "›  " + (shelf.Albums.Count - start - fits), FontSize = 18, Foreground = style.DimBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 20) });
    }
}

/// <summary>
/// A game, movie or show in the soundtrack tabs (Games, Movies, Shows &amp; anime): its first album's cover with how many
/// albums it has, its name, and year · composer under it. A opens its albums.
/// </summary>
public sealed class TitleTile : Border
{
    public const double Extra = 54;

    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Border art = new();
    private readonly TextBlock badge = CellHelper.Text(12, Brushes.White, FontWeights.SemiBold);
    private readonly Border badgeHost = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 2, 8, 3), CornerRadius = new CornerRadius(4) };
    private readonly Border frame = new() { BorderThickness = new Thickness(3), IsHitTestVisible = false };
    // "original aspect ratio": the picture whole, centered, with the selection's frame around the picture itself
    private readonly Grid fitBox = new();
    private readonly Border fitFrame = new() { BorderThickness = new Thickness(3), IsHitTestVisible = false };
    private bool fitting;
    private readonly TextBlock title = CellHelper.Text(15, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock meta = CellHelper.Text(13, Brushes.White);
    private readonly RowDefinition artRow = new();
    private string? coverKey;

    /// <summary>The cover's height for a tile this wide, at this shape (width ÷ height).</summary>
    public static double ArtHeight(double width, double ratio) => Math.Round(width / Math.Max(0.3, ratio));

    public TitleTile()
    {
        Background = Brushes.Transparent;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.LowQuality);
        Grid grid = new();
        grid.RowDefinitions.Add(artRow);
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Extra) });
        art.Background = CellHelper.Brush(Color.FromArgb(0x26, 255, 255, 255));
        fitBox.Children.Add(cover);
        fitBox.Children.Add(fitFrame);
        fitBox.SizeChanged += (_, _) => { if (fitting) CellHelper.RoundClip(fitBox, fitFrame.CornerRadius.TopLeft); };
        art.Child = fitBox;
        Grid artGrid = new();
        artGrid.Children.Add(art);
        badgeHost.Background = CellHelper.Brush(Color.FromArgb(0xCC, 0x0F, 0x11, 0x15));
        badgeHost.Child = badge;
        artGrid.Children.Add(badgeHost);
        artGrid.Children.Add(frame);
        grid.Children.Add(artGrid);
        StackPanel texts = new() { Margin = new Thickness(2, 7, 2, 0) };
        texts.Children.Add(title);
        texts.Children.Add(meta);
        meta.Margin = new Thickness(0, 2, 0, 0);
        Grid.SetRow(texts, 1);
        grid.Children.Add(texts);
        Child = grid;
    }

    /// <param name="ratio">The pictures' shape (width ÷ height).</param>
    /// <param name="fit">The picture keeps its own shape inside (not cut to fill).</param>
    public void Bind(Shelf shelf, bool cursor, IScreenHost host, double width, bool pictures, double ratio = 0.75, bool fit = false)
    {
        ScreenTheme style = host.Style;
        double radius = style.Look.CoverRadius;
        artRow.Height = new GridLength(pictures ? ArtHeight(width, ratio) : 0);
        cover.Stretch = fit ? Stretch.Uniform : Stretch.UniformToFill;
        art.Background = fit ? Brushes.Transparent : CellHelper.Brush(Color.FromArgb(0x26, 255, 255, 255));
        art.CornerRadius = new CornerRadius(radius);
        frame.CornerRadius = new CornerRadius(radius);
        fitFrame.CornerRadius = new CornerRadius(radius);
        art.SizeChanged -= OnArtSize;
        art.SizeChanged += OnArtSize;
        CellHelper.RoundClip(art, radius);
        fitting = fit;
        fitBox.HorizontalAlignment = fit ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        fitBox.VerticalAlignment = fit ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        if (fit) CellHelper.RoundClip(fitBox, radius); else fitBox.Clip = null;
        frame.BorderBrush = cursor && !fit ? style.FrameBrush : Brushes.Transparent;
        fitFrame.BorderBrush = cursor && fit ? style.FrameBrush : Brushes.Transparent;
        badge.Text = host.Loc.Format(shelf.Albums.Count == 1 ? "library.count_album" : "library.count_albums", shelf.Albums.Count);
        NameText.Set(title, shelf.Title, RomanPlace.Albums, host, 0.76);
        title.Foreground = style.TextBrush;
        meta.Text = shelf.Meta;
        meta.Foreground = style.SecondaryBrush;
        if (!pictures) { coverKey = null; cover.Source = null; return; }

        // the game's (movie's, show's) own cover when one was downloaded, else its first album's
        if (shelf.Cover.Length > 0 && CellHelper.FileImage(shelf.Cover) is BitmapSource own)
        {
            coverKey = shelf.Cover;
            cover.Source = own;
            return;
        }
        string key = shelf.Albums.Count > 0 ? shelf.Albums[0].CoverUrl : "";
        if (coverKey == key && cover.Source != null) return;
        coverKey = key;
        cover.Source = null;
        host.Covers.Request(key, bitmap =>
        {
            if (coverKey != key || bitmap == null) return;
            cover.Source = bitmap;
        });
    }

    private void OnArtSize(object sender, SizeChangedEventArgs e) =>
        CellHelper.RoundClip(art, art.CornerRadius.TopLeft);
}

/// <summary>
/// A card in a one-column list ("Cards in a list"): the picture on the left, and beside it the name, a line about it, a line in
/// the category's color (counts, year) and a few lines of description (a game's, a franchise's, an artist's biography).
/// Used by every kind of list (artists, composers, franchises, albums, works, titles).
/// </summary>
public sealed class DetailCard : Border
{
    private readonly Grid grid = new();
    private readonly Border art = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock title = CellHelper.Text(19, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock line = CellHelper.Text(14, Brushes.White);
    private readonly TextBlock accentLine = CellHelper.Text(14, Brushes.White);
    private readonly TextBlock about = new() { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center };
    private ShapedImage? photo;
    private double photoSize;
    private string boundKey = "";
    private int version;

    public DetailCard()
    {
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(2);
        Padding = new Thickness(14);
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.LowQuality);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        art.Child = cover;
        art.Background = CellHelper.Brush(Color.FromArgb(0x26, 255, 255, 255));
        grid.Children.Add(art);
        texts.Children.Add(title);
        texts.Children.Add(line);
        texts.Children.Add(accentLine);
        texts.Children.Add(about);
        line.Margin = accentLine.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        Child = grid;
    }

    /// <param name="coverKey">A song whose cover is shown (Covers.Request).</param>
    /// <param name="file">A picture on disk (a game's cover), shown first.</param>
    /// <param name="person">The picture is a person's (artist shape; their photo is looked up, and their biography when there is no description).</param>
    public void Bind(string name, string lineText, string accentText, string aboutText, bool cursor, IScreenHost host, double height, Color accent,
        bool pictures, bool person, string coverKey, string? file = null, double ratio = 1, bool fit = false)
    {
        ScreenTheme style = host.Style;
        Background = CellHelper.Brush(Color.FromArgb(cursor ? (byte)0x24 : (byte)0x12, 255, 255, 255));
        BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;
        double size = Math.Max(48, height - 32);
        double fs = Math.Clamp(height * 0.14, 15, 26);
        title.FontSize = fs;
        title.FontFamily = style.TitleFont;
        line.FontSize = accentLine.FontSize = fs * 0.74;
        about.FontSize = fs * 0.7;
        about.MaxHeight = Math.Max(0, height - 32 - fs * 3.2);
        NameText.Set(title, name, person ? RomanPlace.Artists : RomanPlace.Albums, host, 0.76);
        title.Foreground = style.TextBrush;
        line.Text = lineText;
        line.Foreground = style.SecondaryBrush;
        line.Visibility = lineText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        accentLine.Text = accentText;
        accentLine.Foreground = CellHelper.Brush(accent);
        accentLine.Visibility = accentText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        about.Text = aboutText;
        about.Foreground = style.SecondaryBrush;
        about.Visibility = aboutText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        texts.Margin = new Thickness(pictures ? 18 : 4, 0, 8, 0);

        int now = ++version;
        string bindKey = name + "|" + coverKey + "|" + file + "|" + size + "|" + pictures + "|" + ratio + "|" + fit;
        bool same = bindKey == boundKey;
        boundKey = bindKey;

        if (person && pictures && aboutText.Length == 0) _ = BioAsync(host, name, now);
        if (!pictures)
        {
            art.Visibility = Visibility.Collapsed;
            if (photo != null) photo.Visibility = Visibility.Collapsed;
            return;
        }
        if (same && (person ? photo?.Source != null : cover.Source != null)) return;

        if (person)
        {
            art.Visibility = Visibility.Collapsed;
            if (photo == null || Math.Abs(photoSize - size) > 0.5)
            {
                if (photo != null) grid.Children.Remove(photo);
                photoSize = size;
                photo = new ShapedImage(size, CellHelper.ArtistShape(host)) { VerticalAlignment = VerticalAlignment.Center };
                grid.Children.Insert(0, photo);
            }
            photo.Visibility = Visibility.Visible;
            photo.SetShape(CellHelper.ArtistShape(host));
            photo.Source = null;
            ShapedImage target = photo;
            host.Covers.Request(coverKey, bitmap => { if (now == version && bitmap != null && target.Source == null) target.Source = bitmap; });
            _ = PhotoAsync(host, name, target, now);
            return;
        }
        if (photo != null) photo.Visibility = Visibility.Collapsed;
        art.Visibility = Visibility.Visible;
        art.Height = size;
        art.Width = Math.Round(size * Math.Max(0.3, ratio));   // the pictures' shape chosen (a poster, a box, wide...)
        cover.Stretch = fit ? Stretch.Uniform : Stretch.UniformToFill;
        art.CornerRadius = new CornerRadius(style.Look.CoverRadius);
        art.SizeChanged -= OnArt;
        art.SizeChanged += OnArt;
        CellHelper.RoundClip(art, style.Look.CoverRadius);
        cover.Source = null;
        if (!string.IsNullOrEmpty(file) && CellHelper.FileImage(file) is BitmapSource own) { cover.Source = own; return; }
        host.Covers.Request(coverKey, bitmap => { if (now == version && bitmap != null) cover.Source = bitmap; });
    }

    private void OnArt(object sender, SizeChangedEventArgs e) => CellHelper.RoundClip(art, art.CornerRadius.TopLeft);

    private async Task PhotoAsync(IScreenHost host, string name, ShapedImage target, int now)
    {
        string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
        BitmapSource? thumb = await host.Artists.GetThumbAsync(name, language, host.Config.AudioDbKey);
        if (thumb != null && now == version) target.Source = thumb;
    }

    /// <summary>A person's biography, when there is no other description (only the first lines show).</summary>
    private async Task BioAsync(IScreenHost host, string name, int now)
    {
        try
        {
            string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
            ArtistData? data = await host.Artists.GetAsync(name, language, host.Config.AudioDbKey);
            if (now != version || string.IsNullOrWhiteSpace(data?.Bio)) return;
            about.Text = data!.Bio!.Length > 400 ? data.Bio[..400] : data.Bio;
            about.Visibility = Visibility.Visible;
        }
        catch { /* no biography */ }
    }
}
