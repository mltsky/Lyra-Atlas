using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// An album opened in the wall, on a card in its cover's colors: the cover (left or right), the title, artist and year,
/// a play button, the album's rating (shown under the mouse), how many songs and how long at the right edge, and the
/// songs ("1 ⋅ Title … 3:45", their romanized or translated names below or after them), in two columns when there are
/// many. Under the mouse a song shows its heart and stars to love and rate it. A double click plays from a song; a right
/// click gives its menu. The song playing is in the accent.
/// </summary>
public sealed class AlbumDetail : Border, IPlayingAware
{
    private readonly IDesktopHost host;
    private readonly DesktopLook look;
    private readonly AlbumInfo album;
    private readonly List<(LibTrack Track, TextBlock Number, TextBlock Title)> rows = new();
    private readonly StackPanel albumStars = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(-StarGap, 6, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Opacity = 0, Height = 16 };
    private int albumHalves;

    private AppConfig C => host.Config;

    public AlbumDetail(IDesktopHost host, DesktopLook look, AlbumInfo album, string? playingUrl,
        Action<AlbumInfo, UIElement> albumMenu, Action<LibTrack, int, UIElement> trackMenu, Action<AlbumInfo>? openBooklet = null)
    {
        this.host = host;
        this.albumMenuAction = albumMenu;
        // the card's text suits its color (known when the cover was seen before): dark on a light card, light on a dark one
        Color[]? known = album.CoverUrl.Length > 0 && Palettes.TryGetValue(album.CoverUrl, out Color[]? p) ? p : null;
        lightCard = known != null ? IsLight(CardColors(known).Item1) : lastCard is { } lc ? IsLight(lc.A) : look.Light;
        this.look = look = lightCard == look.Light ? look : lightCard ? DesktopLook.LightOf(host) : DesktopLook.Dark(host);
        this.album = album;
        // the card (opaque, edge to edge): the cover's colors in a pattern, a sweep across with two soft pools of light in
        // it; it starts in the last opened album's colors and blends into this one's
        Color solid = Color.FromRgb(look.Background.R, look.Background.G, look.Background.B);
        (Color A, Color B, Color C) start = known != null ? CardColors(known) : lastCard ?? (solid, solid, solid);
        cardFrom = new GradientStop(start.A, 0);
        cardTo = new GradientStop(start.B, 1);
        LinearGradientBrush card = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        card.GradientStops.Add(cardFrom);
        card.GradientStops.Add(cardTo);
        Background = card;
        poolLow = new GradientStop(start.C, 0);
        poolHigh = new GradientStop(Lighter(start.A, 0.1), 0);
        RadialGradientBrush low = new() { Center = new Point(0.12, 1), GradientOrigin = new Point(0.12, 1), RadiusX = 0.55, RadiusY = 1.1 };
        low.GradientStops.Add(poolLow);
        low.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        RadialGradientBrush high = new() { Center = new Point(0.78, 0), GradientOrigin = new Point(0.78, 0), RadiusX = 0.4, RadiusY = 0.9 };
        high.GradientStops.Add(poolHigh);
        high.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        notchBrush = new SolidColorBrush(Mix(start.A, start.B, notchAt / 2));
        metaBrush = new SolidColorBrush(lastMeta ?? look.Secondary);
        CornerRadius = new CornerRadius(0);
        Padding = new Thickness(0);
        // a very thin outline (light on the dark colors, dark on the light ones)
        BorderThickness = new Thickness(0, 1, 0, 1);
        BorderBrush = OutlineBrush = DesktopLook.Frozen(look.Light ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        Grid pattern = new() { ClipToBounds = true };   // (nothing past the panel's edges: the blurred cover is cut off there)
        // (simple, as Eole's: one color, no pattern)
        // the cover, blurred, filling the panel behind everything (how blurred and how dark: the settings)
        Border behind = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        Border behindDim = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        if (C.DesktopAlbumCoverBehind)
        {
            behind.Effect = new System.Windows.Media.Effects.BlurEffect
            {
                Radius = Math.Clamp(C.DesktopAlbumBehindBlur, 6, 90), KernelType = System.Windows.Media.Effects.KernelType.Gaussian,
                RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance,
            };
            behindDim.Background = DesktopLook.Frozen(Color.FromArgb((byte)(Math.Clamp(C.DesktopAlbumBehindDim, 0, 0.9) * 255), 0, 0, 0));
            pattern.Children.Add(behind);
            pattern.Children.Add(behindDim);
        }
        MouseRightButtonUp += (_, e) =>
        {
            albumMenu(album, this);
            e.Handled = true;
        };

        bool coverRight = C.DesktopDetailCover == "right";
        Grid layout = new();
        ColumnDefinition coverColumn = new() { Width = new GridLength(210) };
        ColumnDefinition songsColumn = new() { Width = new GridLength(1, GridUnitType.Star) };
        if (coverRight)
        {
            layout.ColumnDefinitions.Add(songsColumn);
            layout.ColumnDefinitions.Add(coverColumn);
        }
        else
        {
            layout.ColumnDefinitions.Add(coverColumn);
            layout.ColumnDefinitions.Add(songsColumn);
        }

        // ---- the cover (its colors become the card's)
        // "to the edges": square corners, bigger, and no room left around it — it touches the panel's top and side
        bool coverEdge = C.DesktopAlbumCoverEdge;
        // (the same size either way: at the edges it only loses the room around it, so a short release's panel is exactly
        // as tall as the art and the art meets its top and bottom edges)
        double coverSize = 210;
        Border cover = new() { Width = coverSize, Height = coverSize, CornerRadius = new CornerRadius(coverEdge ? 0 : DesktopLook.R(6)), Background = look.HoverBrush, VerticalAlignment = VerticalAlignment.Top };
        coverBox = cover;
        shownCoverKey = album.CoverUrl;
        // under the cover: its reflection, fading out (only as far as the songs leave room: it adds no height)
        Border reflection = new() { Width = coverSize, Height = coverSize, CornerRadius = cover.CornerRadius, IsHitTestVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        // the fade is over the room there is (it ends before the room does: never a hard edge), at most 95 pixels long
        // (in the room's own pixels: a mask relative to a canvas would follow its content, the whole cover, not the room)
        LinearGradientBrush fadeOut = new() { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, 95) };
        fadeOut.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0, 0, 0), 0));
        fadeOut.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        Canvas reflectionRoom = new() { ClipToBounds = true, IsHitTestVisible = false, OpacityMask = fadeOut };
        reflectionRoom.SizeChanged += (_, e) => fadeOut.EndPoint = new Point(0, Math.Clamp(e.NewSize.Height - 2, 1, 95));
        reflectionRoom.Children.Add(reflection);
        // a double click on the cover: the picture at full size (the file's own, else the folder's)
        cover.Cursor = Cursors.Hand;
        cover.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            string? url = album.Tracks.FirstOrDefault()?.Url;
            string caption = album.Title;
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    byte[]? bytes = url != null && System.IO.File.Exists(url) ? HtpcPlayer.Core.Local.TagIO.ReadPicture(url) : null;
                    if (bytes == null && url != null && HtpcPlayer.Core.Local.CoverFinder.FolderCover(url) is string f && System.IO.File.Exists(f)) bytes = System.IO.File.ReadAllBytes(f);
                    if (bytes == null) return;
                    System.Windows.Media.Imaging.BitmapSource full = ImageTools.DecodeAny(bytes, Math.Min(2400, Math.Max(1, ImageTools.SizeOf(bytes).Width)));
                    Dispatcher.BeginInvoke(new Action(() => DeskPictureView.Show(this, full, caption)));
                }
                catch
                {
                    // (no picture to show)
                }
            });
        };
        Grid coverStack = new();
        coverStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        coverStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        coverStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        coverStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        coverStack.Children.Add(cover);
        // the files' format, under the cover (when asked there)
        if (C.DesktopFormatBadge == "cover")
        {
            badgeUnderHolder.HorizontalAlignment = HorizontalAlignment.Center;
            badgeUnderHolder.Margin = new Thickness(0, 10, 0, 0);
            badgeUnderHolder.Content = FormatBadge();
            Grid.SetRow(badgeUnderHolder, 1);
            coverStack.Children.Add(badgeUnderHolder);
        }
        // the other pictures in the album's folder (not a booklet's): small, under the cover; a click shows one large
        StackPanel under = new();
        if (C.DesktopAlbumLanguage && AlbumLanguage.Of(album) is { Length: > 0 } language)
            under.Children.Add(new TextBlock
            {
                Text = language, FontSize = 12, FontFamily = look.Font, Foreground = CardDim, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0), Width = 210, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
        if (C.DesktopDiscChips && !album.IsWork && album.Tracks.Select(t => album.SectionOf(t)).Distinct().Count() > 1) under.Children.Add(DiscChips(cover, reflection));
        if (C.DesktopAltCovers) under.Children.Add(OtherCovers(cover));
        if (under.Children.Count > 0)
        {
            Grid.SetRow(under, 2);
            coverStack.Children.Add(under);
        }
        Grid.SetRow(reflectionRoom, 3);
        if (C.DesktopReflection) coverStack.Children.Add(reflectionRoom);
        if (album.CoverUrl.Length > 0)
        {
            host.Covers.Request(album.CoverUrl, small =>
            {
                if (small != null) BlendCard(small);
            });
            host.Covers.RequestLarge(album.CoverUrl, bmp =>
            {
                if (bmp == null) return;
                // (a cover that isn't square shows whole, the rest see-through)
                cover.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
                if (C.DesktopAlbumCoverBehind)
                {
                    // (filling it: cut off, never squashed — and a little past the edges, so the blur has no pale rim)
                    behind.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                    behind.Margin = new Thickness(-60);
                    behind.Visibility = behindDim.Visibility = Visibility.Visible;
                    behind.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.DeskMs(380)));
                }
                reflection.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform, AlignmentY = AlignmentY.Top, RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5) };
                cover.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.3, 1, Motion.DeskMs(320)));
            });
        }
        else BlendTo(solid, solid, solid);
        Grid.SetColumn(coverStack, coverRight ? 1 : 0);
        layout.Children.Add(coverStack);
        // (no cover, by choice: the songs take the whole width)
        bool showCover = C.DesktopAlbumCover;
        if (!showCover)
        {
            coverColumn.Width = new GridLength(0);
            coverStack.Visibility = Visibility.Collapsed;
        }

        // ---- the album: title, artist · year, rating (under the mouse) | songs · time (type) at the right edge
        StackPanel side = new() { Margin = !showCover ? new Thickness(0) : coverRight ? new Thickness(0, 0, 24, 0) : new Thickness(24, 0, 0, 0) };
        Grid.SetColumn(side, coverRight ? 0 : 1);
        layout.Children.Add(side);

        Grid head = new() { Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel names = new();
        TextBlock title = new()
        {
            FontSize = 18, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        NameText.Set(title, album.Title.Length > 0 ? album.Title : "—", RomanPlace.Albums, host, 0.42);
        // (the romanization takes the card's own faint color: the TV theme's was white on a light card)
        foreach (Run extra in title.Inlines.Skip(1).OfType<Run>()) extra.Foreground = CardSecondary;
        if (album.EditionNote.Length > 0)   // (the edition, smaller, in parentheses; none for the standard one)
            title.Inlines.Add(new Run("\u00A0\u00A0(" + album.EditionNote + ")") { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = CardSecondary });
        // the genre where the rating was (a setting): the rating then sits after the title (and its romanization)
        bool genreHere = C.DesktopAlbumGenre;
        // (the title goes in one parent only: the row beside the stars, or the names straight away)
        StackPanel titleRow = new() { Orientation = Orientation.Horizontal };
        if (genreHere)
        {
            titleRow.Children.Add(title);
            names.Children.Add(titleRow);
        }
        else names.Children.Add(title);
        // artist · year (· its type: Game, Movie, EP..., when asked)
        bool classical = album.Tracks.FirstOrDefault()?.Category == "classical";
        string kind = album.Tracks.FirstOrDefault()?.SoundtrackType is { Length: > 0 } st ? st
            : album.ReleaseType.Length > 0 ? album.ReleaseType : classical ? "" : album.Group;
        List<string> meta = new();
        if (album.Artist.Length > 0) meta.Add(album.Artist);
        if (YearOf(album.Year) is { Length: > 0 } year) meta.Add(year);
        // classical: the composer's period, and the genre (the kind of work: Opera, Symphony, Passion…)
        string periodText = classical && WorkStructure.PeriodOf(album, host.Library) is { Length: > 0 } period ? host.Loc["period." + period] : "";
        bool composerRight = classical && C.DesktopClassicalComposer;
        string composerName = classical ? (album.IsWork ? album.Artist : album.Tracks.Select(t => t.Composer).FirstOrDefault(c => c.Length > 0) ?? "") : "";
        // (the composer at the right: not in the artist line too)
        if (composerRight && composerName.Length > 0 && meta.Count > 0 && string.Equals(meta[0], composerName, StringComparison.OrdinalIgnoreCase)) meta.RemoveAt(0);
        if (classical)
        {
            if (!genreHere)
            {
                string genre = album.Tracks.Select(t => GenreTree.Primary(t.Genre)).FirstOrDefault(g => g.Length > 0) ?? "";
                if (genre.Length > 0) meta.Add(genre);
                else if (FormOfAlbum is var f && f != "other") meta.Add(host.Loc["form." + f]);
            }
        }
        kind = EditionTags.Title(kind);
        if (C.DesktopShowMediaType && kind.Length > 0) meta.Add(kind);
        // its media (CD, Vinyl, Digital, SACD…: the MEDIATYPE tag), after the type
        string mediaText = C.DesktopShowMedia && album.Tracks.Select(t => t.MediaType).FirstOrDefault(m => m.Length > 0) is { } media
            && !string.Equals(media, kind, StringComparison.OrdinalIgnoreCase) ? EditionTags.Title(media) : "";
        if (mediaText.Length > 0 && !C.DesktopMediaRight) meta.Add(mediaText);
        // (in one of the cover's vivid colors, made light, as MusicBee's)
        // the booklet (a booklet folder's pictures, or PDFs): a small link under the title
        if (openBooklet != null && Booklets.Has(album))
        {
            StackPanel link = new() { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0) };
            link.Children.Add(DesktopIcons.Make("book", 13, CardSecondary));
            link.Children.Add(new TextBlock { Text = host.Loc["booklet.open"], FontSize = 12.5, FontFamily = look.Font, Foreground = CardSecondary, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            link.MouseEnter += (_, _) => link.Opacity = 0.75;
            link.MouseLeave += (_, _) => link.Opacity = 1;
            link.MouseLeftButtonUp += (_, e) => { e.Handled = true; openBooklet(album); };
            // right click: delete it (to the Recycle Bin)
            link.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                DeskMenu.Show(link, look, new List<DeskMenu.Item>
                {
                    new(host.Loc["booklet.open"], () => openBooklet(album), "book"),
                    new(host.Loc["booklet.delete"], () =>
                    {
                        string? failed = Booklets.Delete(album);
                        host.ShowToast(failed == null ? host.Loc["booklet.deleted"] : host.Loc.Format("booklet.delete_failed", failed));
                        if (failed == null) link.Visibility = Visibility.Collapsed;
                    }, "clear"),
                });
            };
            bookletLink = link;
        }
        metaLine = new TextBlock
        {
            Text = string.Join("  ·  ", meta), FontSize = 13, FontFamily = look.Font, Foreground = metaBrush,
            Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        names.Children.Add(metaLine);
        // (the pieces of the line that a chosen recording changes, to be made again then)
        metaBase = (meta.ToList(), kind, mediaText);
        if (bookletLink != null) names.Children.Add(bookletLink);
        // the album's other versions (a Japanese release, a deluxe one, a vinyl rip, a FLAC copy): a button each
        if (album.Versions is { Count: > 1 } versions) names.Children.Add(VersionRow(versions));
        // the album's own rating: shown under the mouse; a click on a star rates it (its left half: half a star)
        albumHalves = AlbumMarks.Current.HalvesOf(album);
        PaintAlbumStars();
        albumStars.MouseLeftButtonUp += (_, e) =>
        {
            int halves = HalvesAt(e.GetPosition(albumStars).X - StarGap, 16);
            if (halves == AlbumMarks.Current.OwnHalves(album)) halves = 0;
            AlbumMarks.Current.SetHalves(album, halves);
            albumHalves = AlbumMarks.Current.HalvesOf(album);
            PaintAlbumStars();
            e.Handled = true;
        };
        head.Children.Add(names);
        // after the stars, the album's heart: a click loves or unloves it; like the stars, it fades in under the mouse
        // and stays once loved
        Border albumHeart = new() { Padding = new Thickness(7, 0, 4, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        bool loved = AlbumMarks.Current.IsFavorite(album);
        void PaintHeart() => albumHeart.Child = DesktopIcons.Make(loved ? "heart" : "heart_off", 14, loved ? Hi : CardSecondary);
        PaintHeart();
        albumHeart.MouseLeftButtonDown += (_, e) => e.Handled = true;
        albumHeart.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            loved = !loved;
            AlbumMarks.Current.SetFavorite(album, loved);
            PaintHeart();
            host.ShowToast(host.Loc[loved ? "desktop.album_loved" : "desktop.album_unloved"]);
        };
        albumHeart.Opacity = loved ? 1 : 0;
        // (always shown once rated; else only under the mouse)
        albumStars.Opacity = albumHalves > 0 ? 1 : 0;
        // not rated: the stars take no room, so a loved album's heart sits where they'd be; under the mouse they open
        // (the heart slides aside to make room) and close again after
        albumStars.ClipToBounds = true;
        albumStars.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // (a little room past the last star: it was cut off at the edge)
        double starsWidth = Math.Max(albumStars.DesiredSize.Width, 5 * 16) + 4;
        void Room(bool open)
        {
            if (albumHalves > 0)
            {
                albumStars.BeginAnimation(WidthProperty, null);
                albumStars.Width = double.NaN;
                return;
            }
            // (from where it is now, never from "Auto": an animation can't start from NaN — it broke the window's drawing)
            double from = double.IsNaN(albumStars.Width) ? albumStars.ActualWidth : albumStars.Width;
            if (double.IsNaN(from)) from = open ? 0 : starsWidth;
            albumStars.BeginAnimation(WidthProperty, null);
            albumStars.Width = from;
            albumStars.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(from, open ? starsWidth : 0, Motion.DeskMs(open ? 180 : 240))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
        }
        if (albumHalves == 0) albumStars.Width = 0;
        // the heart too takes no room while hidden (not a favorite, not under the mouse): what follows it (a classical
        // album's work) sits in its place, and slides aside when it shows
        albumHeart.ClipToBounds = true;
        albumHeart.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double heartWidth = Math.Max(albumHeart.DesiredSize.Width, 21);
        void HeartRoom(bool open)
        {
            double from = double.IsNaN(albumHeart.Width) ? albumHeart.ActualWidth : albumHeart.Width;
            if (double.IsNaN(from)) from = open ? 0 : heartWidth;
            albumHeart.BeginAnimation(WidthProperty, null);
            albumHeart.Width = from;
            albumHeart.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(from, open ? heartWidth : 0, Motion.DeskMs(open ? 180 : 240))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
        }
        albumHeart.Width = loved ? heartWidth : 0;
        head.MouseEnter += (_, _) =>
        {
            Room(true);
            HeartRoom(true);
            Fade(albumStars, 1);
            Fade(albumHeart, loved ? 1 : 0.7);
        };
        head.MouseLeave += (_, _) =>
        {
            if (albumHalves == 0)
            {
                Fade(albumStars, 0);
                Room(false);
            }
            if (!loved)
            {
                Fade(albumHeart, 0);
                HeartRoom(false);
            }
        };
        // the stars and the heart together, wherever the stars go
        StackPanel rating = new() { Orientation = Orientation.Horizontal };

        // at the right edge, fainter: how many songs and how long (and the type, when asked)
        List<string> right = new() { host.Loc.Format("desktop.songs", album.Tracks.Count) };
        double totalMs = album.Tracks.Sum(t => LengthMs(t.Length));
        if (totalMs > 0) right.Add(LongTime(totalMs));
        StackPanel rightText = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 4, 0, 0) };
        // the line: [the composer, bigger] [the media, a chip] [the format badge] songs · time
        StackPanel rightLine = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (composerRight && composerName.Length > 0)
        {
            StackPanel who = new() { Margin = new Thickness(0, -3, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            who.Children.Add(new TextBlock { Text = composerName, FontSize = 15.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = CardSecondary, TextAlignment = TextAlignment.Right, HorizontalAlignment = HorizontalAlignment.Right });
            // its period under it
            if (periodText.Length > 0)
                who.Children.Add(new TextBlock { Text = periodText, FontSize = 11.5, FontFamily = look.Font, Foreground = CardSecondary, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Right });
            rightLine.Children.Add(who);
        }
        // a soundtrack: written for it (score) or gathered from songs (licensed), in big letters as the composer is
        if (C.DesktopScoreKind && ScoreKindText() is { Length: > 0 } scoreKind)
            rightLine.Children.Add(new TextBlock
            {
                Text = scoreKind, FontSize = 15.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font,
                Foreground = CardSecondary, Margin = new Thickness(0, -3, 12, 0), VerticalAlignment = VerticalAlignment.Top,
            });
        if (C.DesktopMediaRight)
        {
            mediaHolder.Content = mediaText.Length > 0 ? Chip(mediaText, C.DesktopMediaChip) : null;
            rightLine.Children.Add(mediaHolder);
        }
        if (C.DesktopFormatBadge == "right")
        {
            badgeRightHolder.Margin = new Thickness(0, -2, 10, 0);
            badgeRightHolder.Content = FormatBadge();
            rightLine.Children.Add(badgeRightHolder);
        }
        rightInfo = new TextBlock { Text = string.Join("  ·  ", right), FontSize = 12.5, FontFamily = look.Font, Foreground = CardSecondary, TextAlignment = TextAlignment.Right, Opacity = 0.62 };
        rightLine.Children.Add(rightInfo);
        rightText.Children.Add(rightLine);
        // under it, the album's own rating (shown under the mouse; at full strength, though the text beside it is fainter)
        albumStars.HorizontalAlignment = HorizontalAlignment.Left;
        albumStars.Margin = new Thickness(0);
        rating.Children.Add(albumStars);
        rating.Children.Add(albumHeart);
        // classical: after the heart, the work (all the songs are one) and the composer's period, smaller
        if (classical)
        {
            List<string> works = album.Tracks.Where(InWork).Select(t => t.Work).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!album.IsWork && works.Count == 1 && album.Tracks.All(InWork))
                rating.Children.Add(new TextBlock { Text = works[0], FontSize = 12.5, FontFamily = look.Font, Foreground = CardSecondary, Opacity = 0.85, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 });
            if (!composerRight && periodText.Length > 0)
                rating.Children.Add(new TextBlock { Text = periodText, FontSize = 11, FontFamily = look.Font, Foreground = CardSecondary, Opacity = 0.65, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        rating.HorizontalAlignment = HorizontalAlignment.Right;
        Grid rightSide = new() { Margin = new Thickness(16, 0, 0, 0) };
        rightText.Margin = new Thickness(0, 4, 0, 0);
        rightSide.Children.Add(rightText);
        rating.VerticalAlignment = VerticalAlignment.Top;
        rating.Margin = new Thickness(0, 26, 0, 0);
        if (genreHere)
        {
            string genre = album.Tracks.Select(t => GenreTree.Primary(t.Genre)).Where(g => g.Length > 0)
                .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
            StackPanel genres = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 0, 0) };
            genres.Children.Add(new TextBlock
            {
                Text = genre, FontSize = 12.5, FontFamily = look.Font, Foreground = CardSecondary, Opacity = 0.8,
                HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220,
            });
            // under it, smaller: the secondary genres (after the first comma of the genre tag; Settings › Album)
            if (C.DesktopSecondaryGenres)
            {
                List<string> more = album.Tracks.SelectMany(t => GenreTree.Secondary(t.Genre))
                    .Where(g => !string.Equals(g, genre, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(6).ToList();
                if (more.Count > 0)
                    genres.Children.Add(new TextBlock
                    {
                        Text = string.Join(" · ", more), FontSize = 11, FontFamily = look.Font, Foreground = CardSecondary, Opacity = 0.6,
                        HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 240, Margin = new Thickness(0, 2, 0, 0),
                    });
            }
            rightSide.Children.Add(genres);
            rating.HorizontalAlignment = HorizontalAlignment.Left;
            rating.VerticalAlignment = VerticalAlignment.Center;
            rating.Margin = new Thickness(12, 3, 0, 0);
            titleRow.Children.Add(rating);
        }
        else rightSide.Children.Add(rating);
        Grid.SetColumn(rightSide, 1);
        head.Children.Add(rightSide);
        side.Children.Add(head);

        // ---- a work on more than one release: a small card for each, the chosen one's tracks below (as in the TV mode)
        if (ReleaseCards(trackMenu) is FrameworkElement releases) side.Children.Add(releases);

        // ---- the songs (a double click plays from one): two columns when there are more than a few
        List<string> urls = album.Tracks.Select(t => t.Url).ToList();
        songUrls = urls;
        songMenu = trackMenu;
        songsHost.Content = MakeSongs(urls, trackMenu);
        songsHost.Margin = new Thickness(0, bookletLink != null ? 3 : 8, 0, 0);   // (a little closer under the booklet's link)
        side.Children.Add(songsHost);

        // to the edges: nothing between the cover and the panel's top and side (the songs keep their room)
        layout.Margin = coverEdge
            ? coverRight ? new Thickness(26, 0, 0, 0) : new Thickness(0, 0, 26, 0)
            : new Thickness(26, 16, 26, 26);
        if (coverEdge)
        {
            cover.Margin = new Thickness(0);
            side.Margin = coverRight ? new Thickness(0, 16, 24, 26) : new Thickness(24, 16, 0, 26);
        }
        pattern.Children.Add(layout);
        Child = pattern;
        SetPlaying(playingUrl);

        // a romanization or translation that arrives while the album is open: drawn in
        Loaded += (_, _) => host.Romanizer.Updated += OnRomanized;
        Unloaded += (_, _) => host.Romanizer.Updated -= OnRomanized;
    }

    private void OnRomanized()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (var (track, _, title) in rows) SetSongTitle(title, track);
        }));
    }

    // the card's two colors, blended from the last album opened into this one's
    private readonly GradientStop cardFrom, cardTo, poolLow, poolHigh;
    private readonly SolidColorBrush notchBrush;
    private readonly SolidColorBrush metaBrush;

    /// <summary>What marks the song playing, the loved heart and the stars: the cover's own vivid color (the one the artist line
    /// has), not the look's default accent.</summary>
    private Brush Hi => metaBrush;
    private static Color? lastMeta;
    private static (Color A, Color B, Color C)? lastCard;
    private double notchAt = 0.1;

    /// <summary>The color of the arrow pointing at the album's cover above (the card's color where it points).</summary>
    public Brush NotchBrush => notchBrush;

    /// <summary>Where the arrow is across the card (0 to 1): its color follows the card's there.</summary>
    public void SetNotchPlace(double fraction)
    {
        notchAt = Math.Clamp(fraction, 0, 1);
        if (lastCard is { } c) notchBrush.Color = Mix(c.A, c.B, notchAt / 2);
    }

    private readonly bool lightCard;
    private StackPanel? bookletLink;

    // the card's own text colors: see-through black on a light card, see-through white on a dark one, so they stay
    // readable on any color (a bright yellow, a pink...)
    private Brush? cardSecondary, cardDim, cardFaint;
    private Brush CardSecondary => cardSecondary ??= DesktopLook.Frozen(lightCard ? Color.FromArgb(0xDC, 0, 0, 0) : Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
    private Brush CardDim => cardDim ??= DesktopLook.Frozen(lightCard ? Color.FromArgb(0xBC, 0, 0, 0) : Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
    private Brush CardFaint => cardFaint ??= DesktopLook.Frozen(lightCard ? Color.FromArgb(0x80, 0, 0, 0) : Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF));

    /// <summary>The card's thin outline (the arrow above has it too).</summary>
    public Brush OutlineBrush { get; } = Brushes.Transparent;

    /// <param name="staying">Another recording's (or disc's) cover while the panel stays open: its colors, but kept on this
    /// card's side of light and dark (the panel isn't made again, which lost the recording chosen), and not remembered as
    /// the album's own.</param>
    private void BlendCard(BitmapSource bitmap, bool staying = false)
    {
        Color[] picked = AlbumPalette.ExtractMany(bitmap);
        if (album.CoverUrl.Length > 0 && !staying)
        {
            if (Palettes.Count > 600) Palettes.Clear();
            Palettes[album.CoverUrl] = picked;
        }
        (Color a, Color b, Color c) = CardColors(picked);
        if (staying && IsLight(a) != lightCard)
        {
            // (pushed to this card's side: lighter or darker until the text on it is still readable)
            var (h, s, l) = ColorTools.ToHsl(picked[0]);
            s = Math.Min(s, 0.85);
            for (int i = 0; i < 40 && IsLight(ColorTools.FromHsl(h, s, l)) != lightCard; i++) l = Math.Clamp(l + (lightCard ? 0.03 : -0.03), 0.05, 0.93);
            a = ColorTools.FromHsl(h, s, l);
            b = ColorTools.FromHsl(h, s, Math.Max(0.06, l - 0.06));
            c = a;
        }
        if (IsLight(a) != lightCard)
        {
            // (drawn for the other kind of card: made again, now knowing its colors)
            lastCard = (a, b, c);
            Dispatcher.BeginInvoke(new Action(() => NeedsRebuild?.Invoke()));
            return;
        }
        BlendTo(a, b, c);
        // the artist · year line: the cover's most vivid color, light
        // (the cover's real accent, however small it is on the cover; a cover with none has a plain, neutral highlight)
        Color vivid = picked.Length > 3 && picked[3].A > 0 ? picked[3] : Colors.Transparent;
        var (vh, vs, _) = ColorTools.ToHsl(vivid);
        if (C.DesktopHighlightComplement) vh = (vh + 0.5) % 1.0;   // the opposite color of the wheel (Settings › Desktop)
        Color meta = vivid.A == 0 || vs < 0.15 ? look.Secondary : lightCard
            ? ColorTools.FromHsl(vh, Math.Max(vs, 0.6), 0.22) : ColorTools.FromHsl(vh, Math.Max(vs, 0.6), vh is < 0.03 or > 0.97 ? 0.64 : 0.76);   // (clearly darker or lighter than the card; a red stays red, not salmon)
        lastMeta = meta;
        metaBrush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(meta, Motion.DeskMs(650)));
    }

    private void BlendTo(Color a, Color b, Color c)
    {
        lastCard = (a, b, c);
        TimeSpan time = TimeSpan.FromMilliseconds(650);
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        void To(System.Windows.Media.Animation.Animatable target, DependencyProperty property, Color color) =>
            target.BeginAnimation(property, new System.Windows.Media.Animation.ColorAnimation(color, time) { EasingFunction = ease });
        To(cardFrom, GradientStop.ColorProperty, a);
        To(cardTo, GradientStop.ColorProperty, b);
        To(poolLow, GradientStop.ColorProperty, c);
        To(poolHigh, GradientStop.ColorProperty, Lighter(a, look.Light ? 0.04 : 0.07));
        To(notchBrush, SolidColorBrush.ColorProperty, Mix(a, b, notchAt / 2));   // (the card's color along its top edge there)
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color Lighter(Color c, double by)
    {
        var (h, s, l) = ColorTools.ToHsl(c);
        return ColorTools.FromHsl(h, s, Math.Min(1, l + by));
    }

    private static string YearOf(string year) => year.Length >= 4 && year[..4].All(char.IsDigit) ? year[..4] : year;

    /// <summary>
    /// The card's colors, as MusicBee's: the cover's main color as it is (a yellow cover gives a yellow card, a dark one a
    /// dark card), only kept from the extremes, a little darker toward the bottom right.
    /// </summary>
    private static (Color, Color, Color) CardColors(Color[] picked)
    {
        var (h, s, l) = ColorTools.ToHsl(picked[0]);
        s = Math.Min(s, 0.85);
        l = Math.Clamp(l, 0.10, 0.80);
        // (a card in the middle — neither light nor dark — made the text hard to read either way: it's pushed to one
        // side until its brightness is clearly light or clearly dark)
        static double Lum(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        double lum = Lum(ColorTools.FromHsl(h, s, l));
        if (lum is > 0.36 and < 0.66)
        {
            bool up = lum >= 0.5;
            for (int i = 0; i < 40 && Lum(ColorTools.FromHsl(h, s, l)) is > 0.36 and < 0.66; i++) l = Math.Clamp(l + (up ? 0.02 : -0.02), 0.06, 0.92);
        }
        return (ColorTools.FromHsl(h, s, l), ColorTools.FromHsl(h, s, Math.Max(0.06, l - 0.06)), ColorTools.FromHsl(h, s, l));
    }

    /// <summary>A light card (its text dark).</summary>
    private static bool IsLight(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255 > 0.55;

    // each cover's picked colors (so an album opened again is drawn in them at once, its text dark or light to suit)
    private static readonly Dictionary<string, Color[]> Palettes = new();

    /// <summary>The cover's colors turned out light where the text was drawn light (or the other way): the card is made again.</summary>
    public event Action? NeedsRebuild;


    private void PaintAlbumStars()
    {
        albumStars.Children.Clear();
        albumStars.Children.Add(new Border { Width = StarGap, Background = Brushes.Transparent });   // (a click here: no rating)
        for (int i = 0; i < 5; i++) albumStars.Children.Add(Star(Math.Clamp(albumHalves - i * 2, 0, 2), 16));
    }

    private FrameworkElement Star(int halves, double size)
    {
        Grid cell = new() { Width = size, Height = size, Margin = new Thickness(0, 0, size * 0.18, 0) };
        cell.Children.Add(DesktopIcons.Make("star_off", size, CardDim, 1.3));
        if (halves > 0)
        {
            FrameworkElement on = DesktopIcons.Make("star", size, Hi);
            if (halves == 1) on.Clip = new RectangleGeometry(new Rect(0, 0, size / 2, size));
            cell.Children.Add(on);
        }
        return cell;
    }

    /// <summary>The rating a click at x gives (stars of that size): the left half of a star, half of it.</summary>
    /// <summary>The empty space before the first star: a click there takes the rating away.</summary>
    private const double StarGap = 7;

    private static int HalvesAt(double x, double size)
    {
        if (x < 0) return 0;
        double pitch = size * 1.18;
        int star = Math.Clamp((int)(x / pitch), 0, 4);
        return star * 2 + (x - star * pitch < size / 2 ? 1 : 2);
    }

    private static void Fade(UIElement e, double to) =>
        e.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(to, Motion.DeskMs(to > 0 ? 140 : 260)));

    /// <summary>The kind of work (its genre first, else its title): symphony, opera, passion… (Core/WorkStructure).</summary>
    private string FormOfAlbum => WorkStructure.FormOf(album);

    /// <summary>A classical song that belongs to a work (not a title that only became its own "work").</summary>
    private static bool InWork(LibTrack t) => t.Work.Length > 0 && !(t.WorkLoose && string.Equals(t.Work, t.DisplayTitle.Trim(), StringComparison.OrdinalIgnoreCase));

    // a work's releases: the sections (its recordings), one card each, and which one is being shown (null: all of them)
    private readonly ContentControl songsHost = new();
    private List<string> songUrls = new();
    private Action<LibTrack, int, UIElement>? songMenu;
    /// <summary>Another version of the album chosen (its button).</summary>
    private readonly Action<AlbumInfo, UIElement> albumMenuAction;

    public event Action<AlbumInfo>? VersionChosen;

    /// <summary>
    /// The version buttons, in levels: the editions; under them the media of the chosen edition; under those the file
    /// formats of the chosen medium. A level with only one choice is not shown (an album with one edition on CD and
    /// vinyl shows just CD and vinyl; with one edition and medium it shows just the formats).
    /// </summary>
    private FrameworkElement VersionRow(List<AlbumInfo> versions)
    {
        StackPanel levels = new();
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        List<string> editions = versions.Select(v => v.VersionEdition).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<AlbumInfo> ofEdition = versions.Where(v => Same(v.VersionEdition, album.VersionEdition)).ToList();
        List<string> medias = ofEdition.Select(v => v.VersionMedia).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<AlbumInfo> ofMedia = ofEdition.Where(v => Same(v.VersionMedia, album.VersionMedia)).ToList();
        List<string> formats = ofMedia.Select(v => v.VersionFormat).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // the closest version to what is shown now among those that have the wanted value (same medium, then same format)
        AlbumInfo Closest(IEnumerable<AlbumInfo> among) =>
            among.OrderByDescending(v => Same(v.VersionMedia, album.VersionMedia) ? 2 : 0)
                 .ThenByDescending(v => Same(v.VersionFormat, album.VersionFormat) ? 1 : 0).First();

        if (editions.Count > 1)
            levels.Children.Add(VersionLevel(editions, e => e.Length > 0 ? e : host.Loc["version.standard"], album.VersionEdition,
                e => Closest(versions.Where(v => Same(v.VersionEdition, e)))));
        if (medias.Count > 1)
            levels.Children.Add(VersionLevel(medias, m => m.Length > 0 ? m : "—", album.VersionMedia,
                m => Closest(ofEdition.Where(v => Same(v.VersionMedia, m)))));
        if (formats.Count > 1)
            levels.Children.Add(VersionLevel(formats, f => f.Length > 0 ? f : "—", album.VersionFormat,
                f => ofMedia.First(v => Same(v.VersionFormat, f))));
        return levels;
    }

    private FrameworkElement VersionLevel(List<string> values, Func<string, string> label, string current, Func<string, AlbumInfo> pick)
    {
        WrapPanel row = new() { Margin = new Thickness(0, 6, 0, 0) };
        foreach (string value in values)
        {
            bool on = string.Equals(value, current, StringComparison.OrdinalIgnoreCase);
            AlbumInfo target = pick(value);
            TextBlock text = new()
            {
                Text = EditionTags.Title(label(value)), FontSize = 12, FontFamily = look.Font,
                Foreground = on ? CardSecondary : CardDim, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            };
            Border chip = new()
            {
                Child = text, Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 6, 4), Cursor = Cursors.Hand,
                CornerRadius = new CornerRadius(DesktopLook.R(9)), BorderThickness = new Thickness(2),
                Background = on ? DesktopLook.Frozen(Color.FromArgb(0x30, metaBrush.Color.R, metaBrush.Color.G, metaBrush.Color.B)) : Brushes.Transparent,
                BorderBrush = on ? Hi : CardFaint,
            };
            // the chosen one has the highlight color outline
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!on) VersionChosen?.Invoke(target);
            };
            // right click: this version's own menu (edit its tags alone, play it, remove it...)
            chip.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                albumMenuAction(target, chip);
            };
            row.Children.Add(chip);
        }
        return row;
    }

    private int? shownSection;

    // the details that follow the recording chosen in a work (its year, kind, media, songs, time, format)
    private TextBlock? metaLine, rightInfo;
    private (List<string> Parts, string Kind, string Media) metaBase = (new List<string>(), "", "");
    private readonly ContentControl badgeUnderHolder = new(), badgeRightHolder = new(), mediaHolder = new() { VerticalAlignment = VerticalAlignment.Top };

    /// <summary>The info about the album (year, media type, songs, time, format and rate) again, for the recording chosen.</summary>
    private void RefreshScope()
    {
        List<LibTrack> scope = Scope;
        if (scope.Count == 0) scope = album.Tracks.ToList();
        if (rightInfo != null)
        {
            List<string> right = new() { host.Loc.Format("desktop.songs", scope.Count) };
            double ms = scope.Sum(t => LengthMs(t.Length));
            if (ms > 0) right.Add(LongTime(ms));
            rightInfo.Text = string.Join("  ·  ", right);
        }
        if (badgeUnderHolder.Content != null || C.DesktopFormatBadge == "cover") badgeUnderHolder.Content = FormatBadge();
        if (badgeRightHolder.Content != null || C.DesktopFormatBadge == "right") badgeRightHolder.Content = FormatBadge();
        if (metaLine != null)
        {
            // the year of that recording, its media and its kind
            List<string> parts = metaBase.Parts.ToList();
            string yearNow = scope.Select(t => t.Year).FirstOrDefault(y => y.Length >= 4) is { } y2 ? YearOf(y2) : YearOf(album.Year);
            string yearThen = YearOf(album.Year);
            int at = yearThen.Length > 0 ? parts.FindIndex(x => x == yearThen) : -1;
            if (at >= 0 && yearNow.Length > 0) parts[at] = yearNow;
            string mediaNow = scope.Select(t => t.MediaType).FirstOrDefault(m => m.Length > 0) ?? "";
            if (C.DesktopShowMedia && !C.DesktopMediaRight)
            {
                int m = metaBase.Media.Length > 0 ? parts.FindIndex(x => x == metaBase.Media) : -1;
                if (m >= 0) { if (mediaNow.Length > 0) parts[m] = mediaNow; else parts.RemoveAt(m); }
                else if (mediaNow.Length > 0 && !string.Equals(mediaNow, metaBase.Kind, StringComparison.OrdinalIgnoreCase)) parts.Add(mediaNow);
            }
            metaLine.Text = string.Join("  ·  ", parts);
        }
        if (C.DesktopMediaRight)
        {
            string mediaNow = scope.Select(t => t.MediaType).FirstOrDefault(m => m.Length > 0) ?? "";
            mediaHolder.Content = C.DesktopShowMedia && mediaNow.Length > 0 && !string.Equals(mediaNow, metaBase.Kind, StringComparison.OrdinalIgnoreCase) ? Chip(mediaNow, C.DesktopMediaChip) : null;
        }
    }
    private readonly List<(int Section, Border Card)> releaseCards = new();

    /// <summary>
    /// A work played on more than one release: a small square for each (its cover, its year and who plays it), like the
    /// TV mode's. Clicking one shows only that recording's tracks; clicking it again shows them all. Null: only one.
    /// </summary>
    private FrameworkElement? ReleaseCards(Action<LibTrack, int, UIElement> trackMenu)
    {
        if (!album.IsWork) return null;
        List<int> sections = album.Tracks.Select(album.SectionOf).Distinct().OrderBy(s => s).ToList();
        if (sections.Count < 2) return null;
        releaseCards.Clear();
        WrapPanel row = new() { Margin = new Thickness(0, 10, 0, 2) };
        foreach (int section in sections)
        {
            LibTrack? first = album.Tracks.FirstOrDefault(t => album.SectionOf(t) == section);
            if (first == null) continue;
            int which = section;
            StackPanel inside = new();
            Border art = new()
            {
                Width = 54, Height = 54, CornerRadius = new CornerRadius(DesktopLook.R(8)), Background = CardFaint,
                BorderBrush = CardSecondary, BorderThickness = new Thickness(1),
            };
            host.Covers.Request(first.Url, image =>
            {
                if (image != null) art.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            });
            inside.Children.Add(art);
            string who = first.Orchestra.Length > 0 ? first.Orchestra : first.Conductor.Length > 0 ? first.Conductor : first.Artist;
            inside.Children.Add(new TextBlock
            {
                Text = first.Year.Length >= 4 ? first.Year[..4] : who, FontSize = 10.5, FontFamily = look.Font, Foreground = CardDim,
                MaxWidth = 54, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
            });
            Border card = new()
            {
                Child = inside, Padding = new Thickness(5), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
                CornerRadius = new CornerRadius(DesktopLook.R(10)), Background = Brushes.Transparent,
                ToolTip = (first.Album.Length > 0 ? first.Album : who) + (who.Length > 0 && first.Album.Length > 0 ? "  ·  " + who : ""),
            };
            card.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                shownSection = shownSection == which ? null : which;
                PaintReleaseCards();
                RefreshScope();
                if (songMenu != null) songsHost.Content = MakeSongs(songUrls, songMenu);
                // the panel takes that recording's own colours (its cover), as opening another album does
                string coverOf = shownSection is int only
                    ? album.Tracks.FirstOrDefault(t => album.SectionOf(t) == only)?.Url ?? album.CoverUrl
                    : album.CoverUrl;
                host.Covers.Request(coverOf, image =>
                {
                    if (image != null) BlendCard(image);
                });
            };
            releaseCards.Add((which, card));
            row.Children.Add(card);
        }
        PaintReleaseCards();
        return row;
    }

    private void PaintReleaseCards()
    {
        foreach ((int section, Border card) in releaseCards)
            card.Background = shownSection == section ? CardFaint : Brushes.Transparent;
    }

    /// <summary>A classical album (not a work's page) with two works or more: the works as headers, their movements under them.</summary>
    private bool WorkHeads => !album.IsWork && album.Tracks.FirstOrDefault()?.Category == "classical"
        && album.Tracks.Where(InWork).Select(t => t.Work).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2;

    private FrameworkElement MakeSongs(List<string> urls, Action<LibTrack, int, UIElement> trackMenu)
    {
        List<FrameworkElement> items = new();
        bool discs = album.DiscCount > 1 || album.Sections != null;
        bool workHeads = WorkHeads;
        int lastSection = int.MinValue;
        string lastPart = "", lastWork = "";
        for (int i = 0; i < album.Tracks.Count; i++)
        {
            LibTrack t = album.Tracks[i];
            int section = album.SectionOf(t);
            if (shownSection is int only && section != only) continue;   // one release chosen: only its tracks
            // a big work's parts (Part One, Act II…): a smaller header inside the disc or recording
            void PartHeader()
            {
                if (t.Section.Length == 0 || string.Equals(t.Section, lastPart, StringComparison.OrdinalIgnoreCase)) return;
                lastPart = t.Section;
                items.Add(new TextBlock
                {
                    Text = t.Section, FontSize = 12, FontStyle = FontStyles.Italic, FontFamily = look.Font, Foreground = CardSecondary,
                    Margin = new Thickness(6, items.Count == 0 ? 0 : 8, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            if (discs && section != lastSection)
            {
                lastPart = "";
                lastSection = section;
                string name = album.DiscNames.TryGetValue(section, out string? n) && n.Length > 0
                    ? host.Loc.Format("desktop.disc_named", section, n)
                    : host.Loc.Format("desktop.disc", section);
                TextBlock discHead = new()
                {
                    FontSize = 12, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = CardDim,
                    Margin = new Thickness(6, items.Count == 0 ? 0 : 10, 0, 4),
                };
                // (the disc's title in another script has its romanization after it, as an album's does)
                NameText.Set(discHead, name, RomanPlace.Albums, host, 0.85, source: album.DiscNames.TryGetValue(section, out string? titleOnly) && titleOnly.Length > 0 ? titleOnly : null);
                foreach (Run extra in discHead.Inlines.Skip(1).OfType<Run>()) extra.Foreground = CardSecondary;
                items.Add(discHead);
            }
            // a classical album's works (Sonata No. 1…, Partita No. 2…): a header each, its movements under it
            if (workHeads)
            {
                string work = InWork(t) ? t.Work : "";
                if (!string.Equals(work, lastWork, StringComparison.OrdinalIgnoreCase))
                {
                    lastWork = work;
                    lastPart = "";
                    if (work.Length > 0)
                        items.Add(new TextBlock
                        {
                            Text = work, FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = CardSecondary,
                            Margin = new Thickness(6, items.Count == 0 ? 0 : 12, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis,
                        });
                }
            }
            PartHeader();
            items.Add(SongRow(t, i, urls, trackMenu));
        }

        // the album's videos (in its folder, or the video library's for it): after the songs, played with a double click
        IReadOnlyList<AlbumVideo> videos = host.AlbumVideos(album);
        if (videos.Count > 0)
        {
            items.Add(new TextBlock
            {
                Text = host.Loc["desktop.album_videos"], FontSize = 12, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = CardDim,
                Margin = new Thickness(6, items.Count == 0 ? 0 : 10, 0, 4),
            });
            foreach (AlbumVideo v in videos) items.Add(VideoRow(v));
        }

        if (items.Count <= 6) return Column(items);
        int half = (items.Count + 1) / 2;
        Grid two = new();
        two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        FrameworkElement left = Column(items.Take(half).ToList());
        FrameworkElement right = Column(items.Skip(half).ToList());
        Grid.SetColumn(right, 2);
        two.Children.Add(left);
        two.Children.Add(right);
        return two;
    }

    private static StackPanel Column(List<FrameworkElement> items)
    {
        StackPanel col = new();
        foreach (FrameworkElement e in items) col.Children.Add(e);
        return col;
    }

    /// <summary>A song's title, with its romanized or translated name below it or after it (smaller, fainter).</summary>
    private void SetSongTitle(TextBlock block, LibTrack t)
    {
        // (a work's page, or a classical album under its works' headers: the movement's own name)
        bool movement = album.IsWork || (InWork(t) && (WorkHeads || album.Tracks.FirstOrDefault()?.Category == "classical" && WorkStructure.AlbumIsOneWork(album.Title)));
        string shown = movement && t.MovementName.Length > 0 ? t.MovementName : t.DisplayTitle;
        // (what the title says after the name — (Remix), (A Cappella), - Live Session — small and faint, also when "Detect editions" is off)
        string note = t.TitleNote.Length > 0 && LibraryService.AutoEditions ? t.TitleNote : "";
        if (note.Length == 0)
        {
            string plain = EditionTags.SplitSong(shown, out string found, out _);
            if (found.Length > 0) { shown = plain; note = found; }
        }
        string? extra = C.DesktopRoman == "off" ? null : host.Romanizer.TryGet(shown);
        block.Inlines.Clear();
        block.Inlines.Add(new Run(shown));
        if (note.Length > 0)
            block.Inlines.Add(new Run("  (" + note + ")") { FontSize = block.FontSize * 0.82, FontWeight = FontWeights.Normal, Foreground = CardFaint });
        if (!string.IsNullOrWhiteSpace(extra) && extra != shown)
        {
            if (C.DesktopRoman == "below") block.Inlines.Add(new LineBreak());
            block.Inlines.Add(new Run((C.DesktopRoman == "below" ? "" : "  ") + extra)
            {
                FontSize = block.FontSize * 0.82,
                FontWeight = FontWeights.Normal,
                Foreground = CardFaint,
            });
        }
        // another artist than the album's: on a line of its own under the title
        if (OtherArtist(t) is { } other)
        {
            block.Inlines.Add(new LineBreak());
            block.Inlines.Add(new Run(other) { Foreground = CardDim, FontSize = 12, FontWeight = FontWeights.Normal });
        }
    }

    // ---- the album's other pictures (alternative covers, back covers...): Core/Booklets.OtherPictures (not the booklet's,
    // no thumbnails or players' cache files, each picture once), found off the screen's thread

    /// <summary>A small outlined picture for each DIFFERENT cover among a multi-disc album's discs (the pictures are compared by a
    /// hash of their pixels: discs sharing one picture add nothing). Hidden until they are read; none when all are the same.
    /// A click shows that cover and the card takes its colors; the same again goes back to the album's.</summary>
    private FrameworkElement DiscChips(Border cover, Border reflection)
    {
        WrapPanel strip = new() { Width = 210, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        string? shown = null;
        List<(string Key, Border Chip)> chips = new();
        void Paint()
        {
            foreach ((string key, Border chip) in chips)
            {
                bool on = shown == key;
                chip.BorderBrush = on ? Hi : CardFaint;
                chip.Opacity = shown == null || on ? 1 : 0.6;
            }
        }
        void Show(string url)
        {
            if (url.Length == 0) return;
            host.Covers.RequestLarge(url, bmp =>
            {
                if (bmp == null) return;
                cover.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
                reflection.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform, AlignmentY = AlignmentY.Top, RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5) };
                cover.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.4, 1, Motion.DeskMs(220)));
            });
            host.Covers.Request(url, small => { if (small != null) BlendCard(small); });
        }
        // a picture's look in 16 x 16 gray levels: the same picture saved twice (another size, another compression) is the same
        static byte[] HashOf(BitmapSource bitmap)
        {
            FormatConvertedBitmap flat = new(new TransformedBitmap(bitmap, new ScaleTransform(16.0 / bitmap.PixelWidth, 16.0 / bitmap.PixelHeight)), PixelFormats.Gray8, null, 0);
            byte[] pixels = new byte[flat.PixelWidth * flat.PixelHeight];
            flat.CopyPixels(pixels, flat.PixelWidth, 0);
            return pixels;
        }
        static bool Alike(byte[] a, byte[] b)
        {
            if (a.Length != b.Length || a.Length == 0) return a.Length == b.Length;
            double sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
            return sum / a.Length < 9;
        }
        List<(int Number, string First)> discs = album.Tracks.GroupBy(t => album.SectionOf(t)).OrderBy(g => g.Key)
            .Select(g => (g.Key, g.OrderBy(t => t.TrackNo).First().Url)).ToList();
                int missingDiscs = 0;
        Dictionary<int, (byte[] Hash, BitmapSource Picture)> read = new();
        bool built = false;
        void Done()
        {
            if (built || read.Count + missingDiscs < discs.Count) return;
            built = true;
            // all the discs' pictures when any one differs from the others; none when they are all the same
            List<byte[]> kinds = new();
            foreach (byte[] h in read.Values.Select(v => v.Hash))
                if (!kinds.Any(k => Alike(k, h))) kinds.Add(h);
            if (kinds.Count < 2) return;
            foreach ((int number, string first) in discs)
            {
                if (!read.TryGetValue(number, out (byte[] Hash, BitmapSource Picture) got)) continue;
                Border chip = new()
                {
                    Width = 38, Height = 38, Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand, CornerRadius = new CornerRadius(DesktopLook.R(5)),
                    BorderThickness = new Thickness(1.5), BorderBrush = CardFaint, ClipToBounds = true,
                    Background = new ImageBrush(got.Picture) { Stretch = Stretch.UniformToFill },
                    ToolTip = host.Loc.Format("library.disc_header", number),
                };
                string key = "disc" + number, url = first;
                BitmapSource small = got.Picture;
                chip.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    CrashLog.Mark("album: disc picture " + key + " chosen");
                    shown = shown == key ? null : key;
                    Paint();
                    if (shown == null) { Show(album.CoverUrl); return; }
                    // (the disc's own small picture at once, the sharp one when it arrives)
                    cover.Background = new ImageBrush(small) { Stretch = Stretch.Uniform };
                    reflection.Background = new ImageBrush(small) { Stretch = Stretch.Uniform, AlignmentY = AlignmentY.Top, RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5) };
                    cover.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.4, 1, Motion.DeskMs(220)));
                    BlendCard(small, true);   // (staying: a card of the other lightness is pushed to this side, not rebuilt, which would forget the choice)
                    host.Covers.RequestLarge(url, bmp =>
                    {
                        if (bmp == null || shown != key) return;
                        cover.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
                        reflection.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform, AlignmentY = AlignmentY.Top, RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5) };
                    });
                };
                chips.Add((key, chip));
                strip.Children.Add(chip);
            }
            CrashLog.Mark("album: " + chips.Count + " disc chips for " + album.Title);
            if (chips.Count > 0) { Paint(); strip.Visibility = Visibility.Visible; }
        }
        // the album's own picture first (a disc with the same picture adds nothing), then each disc's
        host.Covers.Request(album.CoverUrl, own =>
        {
            foreach ((int number, string first) in discs)
            {
                int n = number;
                host.Covers.Request(first, small =>
                {
                    if (small != null) read[n] = (HashOf(small), small);
                    else missingDiscs++;
                    if (small == null) { if (read.Count + missingDiscs >= discs.Count) Done(); } else Done();
                });
            }
        });
        return strip;
    }

    private FrameworkElement OtherCovers(Border cover)
    {
        WrapPanel strip = new() { Width = 210, Margin = new Thickness(0, 6, 0, 0) };
        System.Threading.Tasks.Task.Run(() => Booklets.OtherPictures(album)).ContinueWith(t =>
        {
            if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Count >= 2) FillCovers(strip, cover, t.Result);   // (only the cover itself: nothing)
        }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        return strip;
    }

    private static BitmapSource Picture(byte[] bytes, int width)
    {
        try { return ImageTools.Decode(bytes, width); }
        catch { return ImageTools.DecodeUntrusted(bytes, width); }
    }

    private void FillCovers(WrapPanel strip, Border cover, List<string> pictures)
    {
        Brush? original = null;
        Border? shown = null;
        foreach (string path in pictures)
        {
            Border thumb = new()
            {
                Width = 38, Height = 38, Margin = new Thickness(0, 0, 5, 5), CornerRadius = new CornerRadius(DesktopLook.R(3)),
                Background = HoverOnCard, Cursor = Cursors.Hand, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent,
                ToolTip = System.IO.Path.GetFileName(path),
            };
            string file = path;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    byte[] bytes = System.IO.File.ReadAllBytes(file);
                    BitmapSource small = Picture(bytes, 96);
                    small.Freeze();
                    Dispatcher.BeginInvoke(new Action(() => thumb.Background = new ImageBrush(small) { Stretch = Stretch.UniformToFill }));
                }
                catch
                {
                    // unreadable
                }
            });
            thumb.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                original ??= cover.Background;
                if (ReferenceEquals(shown, thumb))
                {
                    // the same again: back to the album's cover
                    cover.Background = original;
                    thumb.BorderBrush = Brushes.Transparent;
                    shown = null;
                    return;
                }
                if (shown != null) shown.BorderBrush = Brushes.Transparent;
                shown = thumb;
                thumb.BorderBrush = Hi;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        BitmapSource big = Picture(System.IO.File.ReadAllBytes(file), 700);
                        big.Freeze();
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!ReferenceEquals(shown, thumb)) return;
                            cover.Background = new ImageBrush(big) { Stretch = Stretch.Uniform };
                            cover.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.4, 1, Motion.DeskMs(220)));
                        }));
                    }
                    catch
                    {
                        // unreadable
                    }
                });
            };
            strip.Children.Add(thumb);
        }
    }

    /// <summary>A video of the album: its number, a film mark, its title; a double click plays it (full screen).</summary>
    private Border VideoRow(AlbumVideo v)
    {
        Grid line = new() { MinHeight = 27 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(C.DesktopTrackDot ? 16 : 14) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock number = new()
        {
            Text = v.Number?.ToString() ?? "", TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            FontSize = C.DesktopStrongNumbers ? 13 : 12.5, FontFamily = look.Font, Foreground = NumberBrush,
            FontWeight = C.DesktopStrongNumbers ? FontWeights.SemiBold : FontWeights.Normal,
        };
        FrameworkElement film = DesktopIcons.Make("film", 12, CardDim);
        film.HorizontalAlignment = HorizontalAlignment.Center;
        film.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(film, 1);
        TextBlock title = new()
        {
            Text = v.Title, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 0, 0),
        };
        Grid.SetColumn(title, 2);
        line.Children.Add(number);
        line.Children.Add(film);
        line.Children.Add(title);
        Border row = new()
        {
            Child = line, CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Padding = new Thickness(0, 0, 8, 0), ToolTip = host.Loc["desktop.video_play_hint"],
        };
        row.MouseEnter += (_, _) => row.Background = HoverOnCard;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) host.PlayAlbumVideo(v.Item);
            e.Handled = true;
        };
        // its menu: play it, or "not part of this album" (it no longer shows here)
        row.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            DeskMenu.Show(row, look, new List<DeskMenu.Item>
            {
                new(host.Loc["desktop.play"], () => host.PlayAlbumVideo(v.Item), "play"),
                DeskMenu.Item.Line,
                new(host.Loc["video.not_this_album"], () =>
                {
                    host.ExcludeAlbumVideo(album, v.Item);
                    row.Visibility = Visibility.Collapsed;
                }, "clear"),
            });
        };
        return row;
    }

    // ---- choosing songs: a click chooses one, Ctrl+click adds or takes one away, Shift+click a run of them; a right click
    // on a chosen one acts on all of them (edit their tags together, play them, queue them)
    private readonly HashSet<int> selected = new();
    private readonly Dictionary<int, Border> songRows = new();
    private int anchor = -1;

    /// <summary>The songs chosen (in the album's order).</summary>
    public IReadOnlyList<LibTrack> SelectedTracks => selected.OrderBy(i => i).Where(i => i < album.Tracks.Count).Select(i => album.Tracks[i]).ToList();

    private void Select(int index, ModifierKeys mods)
    {
        if ((mods & ModifierKeys.Shift) != 0 && anchor >= 0)
        {
            if ((mods & ModifierKeys.Control) == 0) selected.Clear();
            for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++) selected.Add(i);
        }
        else if ((mods & ModifierKeys.Control) != 0)
        {
            if (!selected.Remove(index)) selected.Add(index);
            anchor = index;
        }
        else
        {
            selected.Clear();
            selected.Add(index);
            anchor = index;
        }
        if (index >= 0 && index < album.Tracks.Count) ShowDiscCover(album.Tracks[index]);
        foreach ((int i, Border row) in songRows)
            row.Background = selected.Contains(i) ? SelectedOnCard : row.IsMouseOver ? HoverOnCard : Brushes.Transparent;
    }

    // ---- the keyboard in the songs (the album opened with Enter: Down goes into its songs)
    private int keyIndex = -1;

    /// <summary>The keyboard is in the songs (Up/Down move, Enter plays, Esc or Up at the top go back to the albums).</summary>
    public bool KeysInSongs => keyIndex >= 0 || keysArmed;
    private bool keysArmed;

    /// <summary>A song has the cursor (not just armed).</summary>
    public bool KeysChosen => keyIndex >= 0;

    /// <summary>Opened (a click or Enter): the keyboard is in its songs, the first Down choosing the first.</summary>
    public void ArmKeys() => keysArmed = true;

    /// <summary>The keyboard cursor moved among the songs (it enters them at the first); false: it left them (above the first).</summary>
    public bool MoveKey(int step)
    {
        int count = album.Tracks.Count;
        if (count == 0) return false;
        keysArmed = false;
        int next = keyIndex < 0 ? (step < 0 ? -1 : 0) : keyIndex + step;
        if (next < 0)
        {
            LeaveKeys();
            return false;
        }
        keyIndex = Math.Clamp(next, 0, count - 1);
        Select(keyIndex, ModifierKeys.None);
        if (songRows.TryGetValue(keyIndex, out Border? row)) row.BringIntoView();
        return true;
    }

    /// <summary>Enter: plays the album from the song with the cursor (Shift+Enter: adds it to the queue).</summary>
    public void PlayKey(bool queue)
    {
        if (keyIndex < 0 || keyIndex >= album.Tracks.Count) return;
        if (queue) host.AddToQueue(new[] { album.Tracks[keyIndex].Url });
        else host.PlayTracks(album.Tracks.Select(t => t.Url).ToList(), keyIndex);
    }

    public void LeaveKeys()
    {
        keyIndex = -1;
        keysArmed = false;
        selected.Clear();
        foreach ((int _, Border row) in songRows) row.Background = row.IsMouseOver ? HoverOnCard : Brushes.Transparent;
    }

    private Brush SelectedOnCard => DesktopLook.Frozen(lightCard ? Color.FromArgb(0x26, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

    private Brush HoverOnCard => DesktopLook.Frozen(lightCard ? Color.FromArgb(0x16, 0, 0, 0) : Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));

    /// <summary>The songs' numbers: faint, or clearer (Settings › An opened album).</summary>
    private Brush NumberBrush => C.DesktopStrongNumbers ? CardSecondary : CardDim;

    private string? OtherArtist(LibTrack t) =>
        t.Artist.Length > 0 && !string.Equals(t.Artist, album.Artist, StringComparison.OrdinalIgnoreCase) && !album.IsWork
        && !(C.DesktopClassicalHideArtist && t.Category == "classical") ? t.Artist : null;

    /// <summary>A small label; as a chip: a rounded card around it.</summary>
    private FrameworkElement Chip(string text, bool card)
    {
        TextBlock label = new() { Text = text, FontSize = 12, FontFamily = look.Font, Foreground = CardSecondary, VerticalAlignment = VerticalAlignment.Center };
        if (!card) { label.Margin = new Thickness(0, 0, 10, 0); label.Opacity = 0.8; return label; }
        return new Border
        {
            Child = label, CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, -2, 10, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
        };
    }

    /// <summary>
    /// The files' format (FLAC · 24/96, MP3 · 320 kbps): lossless or hi-res in gold, its outline shimmering slowly;
    /// lossy in the cover's colors. Null when nothing's known.
    /// </summary>
    /// <summary>"Original score" or "Licensed soundtrack", when the album's songs say which it is.</summary>
    private string ScoreKindText()
    {
        string kind = album.Tracks.Select(t => t.ScoreKind.Trim()).FirstOrDefault(k => k.Length > 0) ?? "";
        if (kind.Length == 0) return "";
        return kind.StartsWith("lic", StringComparison.OrdinalIgnoreCase) ? host.Loc["album.licensed"]
            : kind.StartsWith("sco", StringComparison.OrdinalIgnoreCase) ? host.Loc["album.score"]
            : kind;
    }

    /// <summary>The songs the panel's details are about: a work's chosen recording, else the whole album.</summary>
    private List<LibTrack> Scope => shownSection is int only ? album.Tracks.Where(t => album.SectionOf(t) == only).ToList() : album.Tracks.ToList();

    private FrameworkElement? FormatBadge()
    {
        List<LibTrack> scope = Scope;
        if (scope.Count == 0) scope = album.Tracks.ToList();
        LibTrack? first = scope.FirstOrDefault();
        if (first == null) return null;
        string ext = System.IO.Path.GetExtension(first.Url).TrimStart('.').ToUpperInvariant();
        if (ext.Length == 0) return null;
        bool lossless = ext is "FLAC" or "ALAC" or "WAV" or "AIFF" or "AIF" or "APE" or "WV" or "DSF" or "DFF" or "TTA";
        if (ext == "M4A" && first.Bitrate > 600) { ext = "ALAC"; lossless = true; }
        int rate = scope.Select(t => t.SampleRate).DefaultIfEmpty(0).Max();
        int kbps = (int)scope.Where(t => t.Bitrate > 0).Select(t => t.Bitrate).DefaultIfEmpty(0).Average();
        bool hiRes = rate > 48000;
        string detail = lossless ? (rate > 0 ? (rate % 1000 == 0 ? (rate / 1000) + " kHz" : (rate / 1000.0).ToString("0.#") + " kHz") : "")
                                 : kbps > 0 ? kbps + " kbps" : "";
        // a lossless file says its sample rate and nothing else (its bitrate only when the rate is unknown)
        if (lossless && C.DesktopFormatBitrate && kbps > 0 && detail.Length == 0) detail = kbps + " kbps";
        string text = detail.Length > 0 ? ext + " · " + detail : ext;
        bool gold = lossless || hiRes;
        TextBlock label = new() { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, VerticalAlignment = VerticalAlignment.Center };
        Border badge = new() { Child = label, CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(8, 2, 8, 3), BorderThickness = new Thickness(1.4), VerticalAlignment = VerticalAlignment.Top };
        if (gold)
        {
            // on a pale or yellow cover a light gold disappears: the badge goes dark gold on a cream wash instead
            bool darkGold = lightCard;
            label.Foreground = DesktopLook.Frozen(darkGold ? Color.FromRgb(0x6B, 0x4C, 0x08) : Color.FromRgb(0xF3, 0xD3, 0x7A));
            badge.Background = new SolidColorBrush(darkGold
                ? Color.FromArgb(0x3C, 0xFF, 0xF2, 0xC8)
                : Color.FromArgb(0x26, 0xD4, 0xA2, 0x3A));
            Color shineLow = darkGold ? Color.FromRgb(0x6B, 0x4C, 0x08) : Color.FromRgb(0xB8, 0x86, 0x2B);
            // (a light that travels along the gold outline)
            LinearGradientBrush shine = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1), MappingMode = BrushMappingMode.RelativeToBoundingBox };
            GradientStop glow = new(darkGold ? Color.FromRgb(0xC6, 0x93, 0x16) : Color.FromRgb(0xFF, 0xF1, 0xC2), 0);
            shine.GradientStops.Add(new GradientStop(shineLow, -0.4));
            shine.GradientStops.Add(glow);
            shine.GradientStops.Add(new GradientStop(shineLow, 0.4));
            badge.BorderBrush = shine;
            System.Windows.Media.Animation.DoubleAnimation along = new(-0.4, 1.4, TimeSpan.FromSeconds(2.6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(along, 24);
            glow.BeginAnimation(GradientStop.OffsetProperty, along);
            shine.GradientStops[0].BeginAnimation(GradientStop.OffsetProperty, new System.Windows.Media.Animation.DoubleAnimation(-0.8, 1.0, Motion.DeskSec(2.6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            shine.GradientStops[2].BeginAnimation(GradientStop.OffsetProperty, new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.8, Motion.DeskSec(2.6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        }
        else
        {
            // the cover's color (the panel's accent)
            label.Foreground = CardSecondary;
            Color c = look.AccentBrush is SolidColorBrush accent ? accent.Color : Colors.White;
            badge.Background = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B));
            badge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, c.R, c.G, c.B));
        }
        return badge;
    }

    // ---- the song playing: the line being sung under its title (synced lyrics; Settings › An opened album)
    private TextBlock? lyricLine;
    private int lyricIndex = -2;

    /// <summary>The line sung now, under the song playing (10 times a second while the album is open).</summary>
    public void ShowLyric(HtpcPlayer.Lyrics.LyricsDoc? doc, double positionMs)
    {
        if (lyricLine == null) return;
        int index = C.DesktopAlbumLyrics && doc is { IsSynced: true, Lines.Count: > 0 } ? doc.IndexAt(positionMs) : -1;
        if (index == lyricIndex) return;
        lyricIndex = index;
        string text = index >= 0 && index < doc!.Lines.Count ? doc.Lines[index].Text.Trim() : "";
        if (text.Length == 0)
        {
            // (between lines: the room kept, so the rows don't jump; no lyrics: no room)
            lyricLine.Visibility = index >= 0 ? Visibility.Hidden : Visibility.Collapsed;
            return;
        }
        lyricLine.Text = text;
        lyricLine.Visibility = Visibility.Visible;
        lyricLine.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 0.85, Motion.DeskMs(260)));
    }

    /// <summary>A song with other versions (remix, live...): a small chip with its kind, beside the title's cell (not inside the title, where a long
    /// title would trim it away).</summary>
    private FrameworkElement? VersionChip(LibTrack t)
    {
        if (!(C.SongVersionBadge && host.Library.Tracks is IReadOnlyList<LibTrack> everything && (t.VersionKind.Length > 0 || SongVersions.HasOthers(t, everything)) && !SongVersions.IsOriginal(t))) return null;
        return new Border
        {
            BorderBrush = Hi, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(DesktopLook.R(8)),
            Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            Child = new TextBlock { Text = SongVersions.KindLabel(t, k => host.Loc[k]), FontSize = 10.5, FontWeight = FontWeights.Normal, Foreground = Hi },
        };
    }

    private Border SongRow(LibTrack t, int index, List<string> urls, Action<LibTrack, int, UIElement> trackMenu)
    {
        bool below = C.DesktopRoman == "below" || OtherArtist(t) != null;
        Grid line = new() { MinHeight = 27 };   // (rows as tight as the cover is tall: 6 rows of 30 beside a 210 cover)
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        bool showDot = C.DesktopTrackDot;
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(showDot ? 16 : 14) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

        TextBlock number = new()
        {
            // (a work's movements and numbers by their own number: I, II… or 1, 2…, as its kind counts them)
            Text = album.IsWork && t.Movement > 0 ? WorkStructure.NumberText(t.Movement, FormOfAlbum)
                 : t.TrackNo > 0 ? t.TrackNo.ToString() : (index + 1).ToString(),
            FontSize = C.DesktopStrongNumbers ? 13 : 12.5, FontFamily = look.Font, Foreground = NumberBrush,
            FontWeight = C.DesktopStrongNumbers ? FontWeights.SemiBold : FontWeights.Normal,
            TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        TextBlock dot = new() { Text = showDot ? "⋅" : "", FontSize = 14, Foreground = CardDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextBlock title = new()
        {
            FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = below ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxHeight = below ? 58 : double.PositiveInfinity,
            Margin = new Thickness(0, 4, 0, 4),
        };
        SetSongTitle(title, t);

        // love and rate: shown under the mouse only
        // (a loved song's heart stays shown, when asked: Settings › An opened album)
        StackPanel marks = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0), Background = Brushes.Transparent };
        Border heart = new() { Child = DesktopIcons.Make(t.Favorite ? "heart" : "heart_off", 13, t.Favorite ? Hi : CardSecondary), Padding = new Thickness(3), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        heart.MouseLeftButtonUp += (_, e) =>
        {
            t.Favorite = !t.Favorite;
            host.SetFavorite(t.Url, t.Favorite);
            heart.Child = DesktopIcons.Make(t.Favorite ? "heart" : "heart_off", 13, t.Favorite ? Hi : CardSecondary);
            e.Handled = true;
        };
        bool LovedShown() => t.Favorite && C.DesktopShowLoved;
        heart.Opacity = LovedShown() ? 1 : 0;
        StackPanel stars = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6 - StarGap, 0, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        void PaintStars()
        {
            stars.Children.Clear();
            stars.Children.Add(new Border { Width = StarGap, Background = Brushes.Transparent });   // (a click here: no rating)
            int halves = (int)Math.Round(t.Rating * 2);
            for (int i = 0; i < 5; i++) stars.Children.Add(Star(Math.Clamp(halves - i * 2, 0, 2), 12));
        }
        PaintStars();
        stars.MouseLeftButtonUp += (_, e) =>
        {
            int halves = HalvesAt(e.GetPosition(stars).X - StarGap, 12);
            if (halves == (int)Math.Round(t.Rating * 2)) halves = 0;
            t.Rating = halves / 2.0;
            host.SetTrackRating(t.Url, halves);
            PaintStars();
            e.Handled = true;
        };
        // banned: a stop sign in the heart's place (the song is skipped when it comes), the title dimmer; a click lifts it
        // and gives the heart back
        Border ban = new() { Child = DesktopIcons.Make("ban", 13, CardSecondary), Padding = new Thickness(3), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = null };
        ban.Visibility = t.Banned ? Visibility.Visible : Visibility.Collapsed;
        ban.MouseLeftButtonUp += (_, e) =>
        {
            t.Banned = false;
            host.SetBan(t.Url, false);
            ban.Visibility = Visibility.Collapsed;
            heart.Visibility = Visibility.Visible;
            title.Opacity = 1;
            e.Handled = true;
        };
        if (t.Banned) { title.Opacity = 0.45; heart.Visibility = Visibility.Collapsed; }
        marks.Children.Add(ban);
        marks.Children.Add(heart);
        marks.Children.Add(stars);

        TextBlock length = new()
        {
            Text = t.Length, FontSize = 12, FontFamily = look.Font, Foreground = CardDim,
            TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
        };
        Grid.SetColumn(dot, 1);
        TextBlock sung = new()
        {
            FontSize = 12, FontStyle = FontStyles.Italic, FontFamily = look.Font, Foreground = Hi,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, -2, 0, 5), Visibility = Visibility.Collapsed,
        };
        // the lyrics search: the line found in this song's lyrics (also under the song playing, beside the line sung)
        TextBlock found = new()
        {
            FontSize = 12, FontStyle = FontStyles.Italic, FontFamily = look.Font, Foreground = CardSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, -2, 0, 5), Visibility = Visibility.Collapsed,
        };
        StackPanel titleCell = new() { VerticalAlignment = VerticalAlignment.Center };
        titleCell.Children.Add(title);
        titleCell.Children.Add(found);
        titleCell.Children.Add(sung);
        // (the title's cell takes what is left; the version chip keeps its own place at its right edge)
        Grid titleRow = new();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(titleCell);
        if (VersionChip(t) is { } versionChip)
        {
            Grid.SetColumn(versionChip, 1);
            titleRow.Children.Add(versionChip);
        }
        Grid.SetColumn(titleRow, 2);
        Grid.SetColumn(marks, 3);
        Grid.SetColumn(length, 4);
        line.Children.Add(number);
        line.Children.Add(dot);
        line.Children.Add(titleRow);
        line.Children.Add(marks);
        line.Children.Add(length);

        Border row = new() { Child = line, CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        stars.Opacity = 0;
        songRows[index] = row;
        row.MouseEnter += (_, _) =>
        {
            if (!selected.Contains(index)) row.Background = HoverOnCard;
            Fade(stars, 1);
            Fade(heart, 1);
        };
        row.MouseLeave += (_, _) =>
        {
            if (!selected.Contains(index)) row.Background = Brushes.Transparent;
            Fade(stars, 0);
            if (!LovedShown()) Fade(heart, 0);
        };
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) host.PlayTracks(urls, index);
            else Select(index, Keyboard.Modifiers);
            e.Handled = true;
        };
        row.MouseRightButtonUp += (_, e) =>
        {
            if (!selected.Contains(index)) Select(index, ModifierKeys.None);
            trackMenu(t, index, row);
            e.Handled = true;
        };
        rows.Add((t, number, title));
        lyricLines[t] = sung;
        foundLines[t] = found;
        PaintFound(t, found);
        return row;
    }

    private readonly Dictionary<LibTrack, TextBlock> lyricLines = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LibTrack, TextBlock> foundLines = new(ReferenceEqualityComparer.Instance);
    private Func<string, string>? foundLineOf;   // the lyrics search's line for a song ("" = none); null: not searching lyrics

    /// <summary>The lyrics search's found lines under the songs (null: no lyrics search: none shown).</summary>
    public void ShowFound(Func<string, string>? lineOf)
    {
        foundLineOf = lineOf;
        foreach ((LibTrack t, TextBlock line) in foundLines) PaintFound(t, line);
    }

    private void PaintFound(LibTrack t, TextBlock line)
    {
        string text = foundLineOf?.Invoke(t.Url).Trim() ?? "";
        line.Text = text.Length > 0 ? "“" + text + "”" : "";
        line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- a disc's own cover (its own files' artwork): the panel's picture changes to it when its songs are chosen or played
    private Border? coverBox;
    private string shownCoverKey = "";

    /// <summary>The cover of a song's disc, when it differs from the one shown: the picture changes with a fade, the
    /// card's colors follow it.</summary>
    private void ShowDiscCover(LibTrack t)
    {
        if (coverBox == null || !C.DesktopDiscCovers || album.DiscCount <= 1 && album.Sections == null) return;
        string key = t.CoverUrl.Length > 0 ? t.CoverUrl : t.Url;
        if (key.Length == 0 || string.Equals(key, shownCoverKey, StringComparison.OrdinalIgnoreCase)) return;
        shownCoverKey = key;
        Border box = coverBox;
        host.Covers.RequestLarge(key, bmp =>
        {
            if (bmp == null || !string.Equals(shownCoverKey, key, StringComparison.OrdinalIgnoreCase)) return;
            box.Background = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
            box.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.25, 1, Motion.DeskMs(360)));
        });
        host.Covers.Request(key, small =>
        {
            if (small != null && string.Equals(shownCoverKey, key, StringComparison.OrdinalIgnoreCase)) BlendCard(small, staying: true);
        });
    }

    public void SetPlaying(string? url)
    {
        if (lyricLine != null) lyricLine.Visibility = Visibility.Collapsed;
        lyricLine = null;
        lyricIndex = -2;
        foreach (var (track, number, title) in rows)
        {
            bool on = url != null && string.Equals(track.Url, url, StringComparison.OrdinalIgnoreCase);
            title.Foreground = on ? Hi : look.TextBrush;
            title.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            title.Effect = on && !lightCard ? look.Glow : null;   // (a glow on a light card looks like a dark smudge)
            number.Foreground = on ? Hi : NumberBrush;
            if (on)
            {
                lyricLine = lyricLines[track];
                ShowDiscCover(track);
            }
        }
    }

    /// <summary>"3:45" or "1:02:03" in milliseconds (0 when there is none).</summary>
    public static double LengthMs(string length)
    {
        if (string.IsNullOrWhiteSpace(length)) return 0;
        string[] parts = length.Trim().Split(':');
        double total = 0;
        foreach (string p in parts)
        {
            if (!double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return 0;
            total = total * 60 + v;
        }
        return total * 1000;
    }

    private string LongTime(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1 ? host.Loc.Format("desktop.hours_minutes", (int)t.TotalHours, t.Minutes) : host.Loc.Format("desktop.minutes", Math.Max(1, (int)Math.Round(t.TotalMinutes)));
    }
}

/// <summary>
/// A cover's main colors, bold: the pixels counted in fine color bins, the bins grouped into a few clear colors (each kept
/// as its strongest bin, not an average of everything near it, so the colors stay vivid), the most present first, with
/// vivid colors counting more than greys. Then a clearly different second and third color.
/// </summary>
public static class AlbumPalette
{
    private static readonly Dictionary<BitmapSource, Color[]> Cache = new();

    public static (Color A, Color B) Extract(BitmapSource bitmap)
    {
        Color[] c = ExtractMany(bitmap);
        return (c[0], c[1]);
    }

    /// <summary>Three colors: the main one, a different second, a different third (darker versions when the cover has fewer).</summary>
    public static Color[] ExtractMany(BitmapSource bitmap)
    {
        if (Cache.TryGetValue(bitmap, out Color[]? hit)) return hit;
        Color[] result = { Color.FromRgb(0x30, 0x30, 0x38), Color.FromRgb(0x20, 0x20, 0x26), Color.FromRgb(0x28, 0x28, 0x30), Color.FromArgb(0, 0, 0, 0) };
        try
        {
            FormatConvertedBitmap bgra = new(bitmap, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            int stride = w * 4;
            byte[] px = new byte[stride * h];
            bgra.CopyPixels(px, stride, 0);
            // fine bins (16 levels a channel): how much of each, and its own average
            Dictionary<int, (double Weight, double R, double G, double B, int N)> bins = new();
            int step = Math.Max(1, Math.Min(w, h) / 96);
            for (int y = 0; y < h; y += step)
                for (int x = 0; x < w; x += step)
                {
                    int i = y * stride + x * 4;
                    if (px[i + 3] < 128) continue;   // (see-through parts don't count)
                    byte r = px[i + 2], g = px[i + 1], b = px[i];
                    var (_, s, l) = ColorTools.ToHsl(Color.FromRgb(r, g, b));
                    bool grey = s < 0.18 || l < 0.07 || l > 0.95;
                    double wgt = grey ? 0.7 : 1 + 0.4 * s * (1 - Math.Abs(l - 0.5));   // (mostly how much of the cover it covers)
                    int key = (r >> 4) << 8 | (g >> 4) << 4 | (b >> 4);
                    bins.TryGetValue(key, out var bin);
                    bins[key] = (bin.Weight + wgt, bin.R + r, bin.G + g, bin.B + b, bin.N + 1);
                }
            if (bins.Count == 0) return Remember(bitmap, result);

            // the cover's real accent: the most vivid hue it has, even when it covers only a small part (a red detail on a
            // black cover); transparent when the cover has no real color (black and white, even a slightly tinted one)
            Color accentPick = Color.FromArgb(0, 0, 0, 0);
            {
                double total = bins.Values.Sum(v => v.Weight);
                double[] hueW = new double[24];
                (double Score, Color Color)[] strongest = new (double, Color)[24];
                foreach (var bin in bins.Values)
                {
                    Color c = Color.FromRgb((byte)(bin.R / bin.N), (byte)(bin.G / bin.N), (byte)(bin.B / bin.N));
                    var (hh, ss, ll) = ColorTools.ToHsl(c);
                    double chroma = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
                    if (ss < 0.35 || chroma < 45 || ll < 0.14 || ll > 0.88) continue;
                    int bucket = Math.Clamp((int)(hh * 24), 0, 23);
                    hueW[bucket] += bin.Weight;
                    double score = bin.Weight * (0.5 + ss);
                    if (score > strongest[bucket].Score) strongest[bucket] = (score, c);
                }
                double best = 0;
                for (int i = 0; i < 24; i++)
                {
                    double near = hueW[i] + hueW[(i + 1) % 24] + hueW[(i + 23) % 24];
                    if (near < total * 0.002) continue;   // (under a fifth of a percent of the cover: a speck, not a color)
                    if (near > best && strongest[i].Score > 0) { best = near; accentPick = strongest[i].Color; }
                }
            }

            // grouped: each bin joins the first group close enough to it (the group keeps its strongest bin's color)
            List<(Color Color, double Weight)> groups = new();
            foreach (var bin in bins.Values.OrderByDescending(b => b.Weight))
            {
                Color c = Color.FromRgb((byte)(bin.R / bin.N), (byte)(bin.G / bin.N), (byte)(bin.B / bin.N));
                int near = groups.FindIndex(gr => Distance(gr.Color, c) < 60);
                if (near >= 0) groups[near] = (groups[near].Color, groups[near].Weight + bin.Weight);
                else groups.Add((c, bin.Weight));
            }
            groups = groups.OrderByDescending(gr => gr.Weight).ToList();
            List<Color> picked = new() { groups[0].Color };
            foreach (var gr in groups.Skip(1))
            {
                if (picked.Count == 3) break;
                if (gr.Weight < groups[0].Weight * 0.04) break;   // (a speck isn't one of the cover's colors)
                if (picked.All(p => Different(p, gr.Color))) picked.Add(gr.Color);
            }
            while (picked.Count < 3)
            {
                Color last = picked[^1];
                var (hh, ss, ll) = ColorTools.ToHsl(last);
                picked.Add(ColorTools.FromHsl(hh, ss, ll > 0.5 ? ll - 0.25 : ll + 0.18));
            }
            // a little bolder (a grey stays grey: the faint tint of a black and white picture isn't a color)
            result = picked.Select(c =>
            {
                var (hh, ss, ll) = ColorTools.ToHsl(c);
                return ss < 0.14 ? ColorTools.FromHsl(hh, 0, ll) : ss < 0.2 ? c : ColorTools.FromHsl(hh, Math.Min(1, ss * 1.2 + 0.05), ll);
            }).Append(accentPick).ToArray();
        }
        catch
        {
            // a picture that can't be read: the plain colors
        }
        return Remember(bitmap, result);
    }

    private static Color[] Remember(BitmapSource bitmap, Color[] colors)
    {
        if (Cache.Count > 300) Cache.Clear();
        Cache[bitmap] = colors;
        return colors;
    }

    private static double Distance(Color a, Color b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr * 0.3 + dg * dg * 0.59 + db * db * 0.11) * 1.7;
    }

    /// <summary>Clearly another color: another hue, or much lighter or darker.</summary>
    private static bool Different(Color a, Color b)
    {
        var (h1, s1, l1) = ColorTools.ToHsl(a);
        var (h2, s2, l2) = ColorTools.ToHsl(b);
        double hue = Math.Abs(h1 - h2);
        hue = Math.Min(hue, 1 - hue);
        bool bothColorful = s1 > 0.18 && s2 > 0.18;
        return (bothColorful && hue > 0.07) || Math.Abs(l1 - l2) > 0.22 || Math.Abs(s1 - s2) > 0.4;
    }
}
