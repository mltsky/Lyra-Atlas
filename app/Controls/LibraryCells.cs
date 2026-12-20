using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

// Células das telas de biblioteca. São reaproveitadas ao rolar, então cada uma guarda a "chave" do que mostra
// agora, para ignorar uma capa que chega atrasada depois de a célula já mostrar outro item.
// Cuidados de desempenho: pincéis congelados e reaproveitados, animações só quando o estado muda, nada de recalcular
// o que não mudou.

internal static class CellHelper
{
    /// <summary>The artists' picture shape in the library: Classical can have its own (its tabs' view options), else the general one.</summary>
    public static ShapeKind ArtistShape(IScreenHost host) =>
        host.Library.Category == "classical" && !string.IsNullOrEmpty(host.Config.ClassicalArtistShape) ? ShapeFactory.Parse(host.Config.ClassicalArtistShape) : host.Style.ArtistShape;

    public static readonly DropShadowEffect TextShadow = CreateShadow();
    private static readonly Dictionary<Color, SolidColorBrush> Brushes_ = new();

    private static DropShadowEffect CreateShadow()
    {
        DropShadowEffect shadow = new() { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 };
        shadow.Freeze();
        return shadow;
    }

    /// <summary>Pincel congelado para uma cor (compartilhado: criar um pincel novo a cada linha era caro).</summary>
    public static SolidColorBrush Brush(Color color)
    {
        if (Brushes_.TryGetValue(color, out SolidColorBrush? hit)) return hit;
        SolidColorBrush brush = new(color);
        brush.Freeze();
        if (Brushes_.Count > 512) Brushes_.Clear();
        Brushes_[color] = brush;
        return brush;
    }

    public static TextBlock Text(double size, Brush brush, FontWeight? weight = null) => new()
    {
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
    };

    public static void FadeIn(UIElement element, int milliseconds = 220)
    {
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)));
    }

    public static void Pulse(FrameworkElement element, double scale)
    {
        if (element.RenderTransform is not ScaleTransform st || st.IsFrozen)
        {
            st = new ScaleTransform(1, 1);
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = st;
        }

        DoubleAnimation animation = new(scale, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    /// <summary>Recorta o elemento com cantos arredondados (0 = sem recorte).</summary>
    public static void RoundClip(FrameworkElement element, double radius)
    {
        if (radius <= 0 || element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            element.Clip = null;
            return;
        }
        RectangleGeometry clip = new(new Rect(0, 0, element.ActualWidth, element.ActualHeight), radius, radius);
        clip.Freeze();
        element.Clip = clip;
    }

    private static readonly Dictionary<string, (BitmapSource? Image, DateTime Written)> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A picture saved on disk (a game's cover, a franchise's picture), kept in memory at that width; read again when the file
    /// changes (a picture downloaded again keeps its name). Null when it can't be read.
    /// </summary>
    /// <summary>
    /// A franchise's own picture (franchise-*, soundtrack-* beside its songs) over the album cover shown first, when it has
    /// one. Read off the screen's thread; still: says whether the cell still shows that franchise.
    /// </summary>
    public static async Task ApplyFranchisePictureAsync(string trackUrl, int width, ShapedImage target, Func<bool> still)
    {
        if (string.IsNullOrEmpty(trackUrl)) return;
        BitmapSource? picture = await Task.Run(() =>
        {
            string? file = SoundtrackArt.IconFor(trackUrl);
            return file == null ? null : FileImage(file, Math.Clamp(width, 64, 600));
        });
        if (picture != null && still()) target.Source = picture;
    }

    public static BitmapSource? FileImage(string path, int width = 360)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string key = path + "|" + width;
        DateTime written = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        lock (Files)
        {
            if (Files.TryGetValue(key, out var hit) && hit.Written == written) return hit.Image;
        }
        BitmapSource? image = null;
        try
        {
            if (written != DateTime.MinValue)
            {
                BitmapImage b = new();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                b.DecodePixelWidth = width;
                b.UriSource = new Uri(path);
                b.EndInit();
                b.Freeze();
                image = b;
            }
        }
        catch
        {
            // a picture Windows can't read (WebP, AVIF: kept before they were turned into JPEG): read it the safe way
            try { image = ImageTools.DecodeUntrusted(System.IO.File.ReadAllBytes(path), width); }
            catch { image = null; }
        }
        lock (Files)   // (also read from worker threads: the franchises' pictures)
        {
            if (Files.Count > 200) Files.Clear();
            Files[key] = (image, written);
        }
        return image;
    }

    public static string AlbumName(AlbumInfo album, Localizer loc) =>
        string.IsNullOrWhiteSpace(album.Title) ? loc["library.unknown_album"] : album.Title;

    /// <summary>A composer's years and period before the counts ("1770–1827 · Classical · ").</summary>
    public static string InfoPrefix(ArtistEntry artist, Localizer loc)
    {
        List<string> parts = new();
        if (artist.Info.Length > 0) parts.Add(artist.Info);
        if (artist.Period.Length > 0) parts.Add(loc["period." + artist.Period]);
        return parts.Count == 0 ? "" : string.Join(" · ", parts) + " · ";
    }

    /// <summary>"2019 · LP · 2 discos": ano (4 dígitos), tipo (MediaType/Release Type) e, se houver mais de um disco, quantos.</summary>
    public static string AlbumMeta(AlbumInfo album, Localizer loc)
    {
        List<string> parts = new();
        if (album.Year.Length > 0) parts.Add(album.Year);
        if (album.Group.Length > 0) parts.Add(loc[(album.IsWork ? "form." : "medium.") + album.Group]);
        else if (album.ReleaseType.Length > 0) parts.Add(album.ReleaseType);
        if (album.IsWork) parts.Add(loc.Format(album.DiscCount == 1 ? "library.recording" : "library.recordings", album.DiscCount));
        else if (album.DiscCount > 1) parts.Add(loc.Format("library.discs", album.DiscCount));
        int rating = AlbumMarks.Current.HalvesOf(album);
        if (rating > 0) parts.Add(AlbumMarks.StarsShort(rating));
        if (AlbumMarks.Current.IsFavorite(album)) parts.Add("♥");
        return string.Join(" · ", parts);
    }

    /// <summary>"3:45" já formatado, ou vazio.</summary>
    public static string LengthText(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        if (raw.Contains(':')) return raw.Trim();
        return double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ms)
            ? $"{(int)(ms / 60000)}:{(int)(ms / 1000) % 60:00}"
            : "";
    }
}

/// <summary>Cabeçalho de disco dentro da lista de faixas de um álbum com vários discos.</summary>
public sealed record DiscHeader(int Disc, string? Name);

/// <summary>
/// Capa quadrada com a legenda (título, artista, ano · tipo). Pelo tema/configurações a legenda fica abaixo da capa ou sobre ela,
/// com fundo da cor da capa, preto transparente ou sem fundo, e com o texto à esquerda ou centralizado.
/// </summary>
public sealed class AlbumCell : Border
{
    private readonly Grid grid = new();
    private readonly RowDefinition captionRow = new();
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Border caption = new() { Padding = new Thickness(10, 7, 10, 6) };
    private readonly TextBlock title = CellHelper.Text(15, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock artistText = CellHelper.Text(12.5, Brushes.White);
    private readonly TextBlock meta = CellHelper.Text(12, Brushes.White);
    private readonly Border frame = new() { BorderThickness = new Thickness(3), IsHitTestVisible = false };
    private string? coverKey;
    private AlbumInfo? boundAlbum;
    private ScreenTheme? boundStyle;
    private int boundRoman;   // versão da romanização com que o cartão foi desenhado
    private string boundMarks = "";   // favorito/nota do álbum com que o cartão foi desenhado (muda em tempo real)

    private static string MarksOf(AlbumInfo album) => AlbumMarks.Current.IsFavorite(album) + "|" + AlbumMarks.Current.HalvesOf(album);
    private double radius;

    /// <summary>Altura da faixa de legenda (abaixo da capa) conforme as linhas mostradas.</summary>
    public static double CaptionHeight(LibraryLook look)
    {
        int lines = (look.AlbumShowArtist ? 1 : 0) + (look.AlbumShowMeta ? 1 : 0);
        return 19 + 21 + lines * 17;
    }

    public AlbumCell()
    {
        Background = Brushes.Transparent;
        SnapsToDevicePixels = true;
        // A célula inteira vira uma textura: ao rolar, o WPF só move a textura em vez de redesenhar textos e imagens a cada quadro.
        // (Sem a animação de "crescer" ao selecionar: ela forçava redesenhar o texto em outra escala, e cortava a moldura nas bordas.)
        CacheMode = new BitmapCache();
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.LowQuality);   // as capas já são miniaturas

        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(captionRow);

        Border coverHost = new() { Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255)), Child = cover };
        grid.Children.Add(coverHost);

        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(title);
        texts.Children.Add(artistText);
        texts.Children.Add(meta);
        caption.Child = texts;
        grid.Children.Add(caption);

        Grid.SetRowSpan(frame, 2);
        grid.Children.Add(frame);
        grid.SizeChanged += (_, _) => CellHelper.RoundClip(grid, radius);
        Child = grid;
    }

    public void Bind(AlbumInfo album, bool cursor, IScreenHost host)
    {
        ScreenTheme style = host.Style;

        // Caminho rápido: mesmo álbum e mesma aparência → só a moldura de seleção muda (mover o cursor não refaz textos nem pincéis)
        if (ReferenceEquals(boundAlbum, album) && ReferenceEquals(boundStyle, style) && boundRoman == host.Romanizer.Version && boundMarks == MarksOf(album))
        {
            frame.BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;
            return;
        }
        boundAlbum = album;
        boundStyle = style;
        boundRoman = host.Romanizer.Version;
        boundMarks = MarksOf(album);

        LibraryLook look = style.Look;
        bool overlay = look.CaptionOverlay;

        // Cantos arredondados do cartão inteiro
        if (Math.Abs(radius - look.CoverRadius) > 0.01)
        {
            radius = look.CoverRadius;
            frame.CornerRadius = new CornerRadius(radius);
            CellHelper.RoundClip(grid, radius);
        }

        // Posição da legenda
        captionRow.Height = overlay ? new GridLength(0) : new GridLength(CaptionHeight(look));
        Grid.SetRow(caption, overlay ? 0 : 1);
        caption.VerticalAlignment = overlay ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;

        // Texto
        TextAlignment align = look.CaptionCentered ? TextAlignment.Center : TextAlignment.Left;
        title.TextAlignment = align;
        artistText.TextAlignment = align;
        meta.TextAlignment = align;

        NameText.Set(title, CellHelper.AlbumName(album, host.Loc), RomanPlace.Albums, host, 0.78);
        NameText.Set(artistText, album.Artist, RomanPlace.Artists, host, 0.8);
        artistText.Visibility = look.AlbumShowArtist && album.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        string metaText = CellHelper.AlbumMeta(album, host.Loc);
        meta.Text = metaText;
        meta.Visibility = look.AlbumShowMeta && metaText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        artistText.Foreground = style.SecondaryBrush;
        meta.Foreground = style.DimBrush;

        ApplyCaptionBackground(album, look, overlay);

        frame.BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;

        string key = album.CoverUrl;
        if (coverKey == key && cover.Source != null && ReferenceEquals(cover.Source, host.Covers.TryGet(key))) return; // a mesma capa, só mudou o cursor

        coverKey = key;
        cover.Source = null;
        host.Covers.Request(key, bitmap =>
        {
            if (coverKey != key || bitmap == null) return;
            cover.Source = bitmap;
            if (album.Accent == null && host.Covers.TryGetAccent(key) is Color dominant)
                album.Accent = ImageTools.Darken(dominant, 0.55);
            ApplyCaptionBackground(album, host.Style.Look, host.Style.Look.CaptionOverlay);
        });
    }

    private void ApplyCaptionBackground(AlbumInfo album, LibraryLook look, bool overlay)
    {
        bool noBackground = look.AlbumCaptionBackground == "none";
        switch (look.AlbumCaptionBackground)
        {
            case "dark":
                caption.Background = CellHelper.Brush(Color.FromArgb(overlay ? (byte)0xB4 : (byte)0xA0, 0, 0, 0));
                break;
            case "none":
                caption.Background = Brushes.Transparent;
                break;
            default:
                Color baseColor = album.Accent ?? Color.FromRgb(38, 38, 46);
                caption.Background = CellHelper.Brush(Color.FromArgb(overlay ? (byte)0xE6 : (byte)0xFF, baseColor.R, baseColor.G, baseColor.B));
                break;
        }

        Effect? shadow = noBackground ? CellHelper.TextShadow : null;
        title.Effect = shadow;
        artistText.Effect = shadow;
        meta.Effect = shadow;
    }
}

/// <summary>Álbum em modo lista: capa pequena, título, "artista · ano · tipo" e o número de faixas.</summary>
public sealed class AlbumRow : Border
{
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Border coverHost = new();
    private readonly TextBlock title = CellHelper.Text(17, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock subtitle = CellHelper.Text(13, Brushes.White, FontWeights.Light);
    private readonly TextBlock right = CellHelper.Text(14, Brushes.White);
    private readonly Border bar = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };
    private string? coverKey;
    private double radius = -1;

    public AlbumRow()
    {
        Background = Brushes.Transparent;
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.LowQuality);

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        coverHost.Margin = new Thickness(14, 0, 14, 0);
        coverHost.Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255));
        coverHost.Child = cover;
        coverHost.SizeChanged += (_, _) => CellHelper.RoundClip(coverHost, radius);
        grid.Children.Add(coverHost);

        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(title);
        texts.Children.Add(subtitle);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        right.Margin = new Thickness(10, 0, 18, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        grid.Children.Add(bar);
        Child = grid;
    }

    /// <param name="pictures">false: names only (no cover).</param>
    /// <param name="artistOnly">Under the name, the artist alone (no year, type or track count: the mini player).</param>
    /// <summary>An album's kind in a word: modern's genre, a soundtrack's medium (Game, Movie, TV show…), a classical work's form.</summary>
    public static string KindOf(AlbumInfo album, IScreenHost host)
    {
        LibTrack? first = album.Tracks.FirstOrDefault();
        if (first == null) return "";
        if (first.Category == "soundtracks")
            return album.Tracks.Select(t => t.SoundtrackType).FirstOrDefault(x => x.Length > 0) ?? "";
        if (first.Category == "classical" && album.IsWork && album.Group is { Length: > 0 } form && form != "other")
            return host.Loc["form." + form];
        return album.Tracks.Select(t => GenreTree.Primary(t.Genre)).Where(g => g.Length > 0)
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
    }

    public void Bind(AlbumInfo album, bool cursor, IScreenHost host, double rowHeight, bool pictures = true, bool artistOnly = false, bool kind = false)
    {
        ScreenTheme style = host.Style;
        CornerRadius = new CornerRadius(style.Def.RowRadius);
        // names only: no cover, the text a little in from the edge
        coverHost.Margin = pictures ? new Thickness(14, 0, 14, 0) : new Thickness(18, 0, 0, 0);
        double side = pictures ? Math.Max(24, rowHeight - 12) : 0;
        coverHost.Width = side;
        coverHost.Height = side;
        if (Math.Abs(radius - style.Look.CoverRadius) > 0.01)
        {
            radius = style.Look.CoverRadius;
            CellHelper.RoundClip(coverHost, radius);
        }

        double fs = Math.Clamp(rowHeight * 0.28, 13, 22);
        title.FontSize = fs;
        subtitle.FontSize = fs * 0.76;
        right.FontSize = fs * 0.8;

        NameText.Set(title, CellHelper.AlbumName(album, host.Loc), RomanPlace.Albums, host, 0.76);
        title.Foreground = style.TextBrush;

        List<string> parts = new();
        if ((artistOnly || style.Look.AlbumShowArtist) && album.Artist.Length > 0) parts.Add(album.Artist);
        // (asked: the genre — a soundtrack's kind, game, film, show…; a work's form — after the artist, no counts)
        if (kind && KindOf(album, host) is { Length: > 0 } k) parts.Add(k);
        string meta = CellHelper.AlbumMeta(album, host.Loc);
        if (!artistOnly && style.Look.AlbumShowMeta && meta.Length > 0) parts.Add(meta);
        NameText.SetParts(subtitle, parts, " · ", RomanPlace.Artists, host, 0.8);
        subtitle.Foreground = style.SecondaryBrush;
        subtitle.Visibility = parts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        right.Text = artistOnly || kind ? "" : host.Loc.Format("library.count_tracks", album.Tracks.Count);
        right.Foreground = style.DimBrush;

        style.Mark.Apply(this, null, cursor, radius: style.Def.RowRadius);   // the row draws the bar itself: rounded corners, like the menus

        if (!pictures) { coverKey = null; cover.Source = null; return; }
        string key = album.CoverUrl;
        if (coverKey == key && cover.Source != null && ReferenceEquals(cover.Source, host.Covers.TryGet(key))) return;
        coverKey = key;
        cover.Source = null;
        host.Covers.Request(key, bitmap =>
        {
            if (coverKey != key || bitmap == null) return;
            cover.Source = bitmap;
        });
    }
}

/// <summary>Foto (ou capa) do artista no formato escolhido, com o nome e a contagem de álbuns embaixo.</summary>
public sealed class ArtistCell : Border
{
    public const double Extra = 74;

    private readonly Grid host = new();
    private readonly TextBlock name = CellHelper.Text(16, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock sub = CellHelper.Text(12.5, Brushes.White, FontWeights.Light);
    private readonly Border frame = new() { BorderThickness = new Thickness(0, 0, 0, 3), IsHitTestVisible = false };
    private ShapedImage? photo;
    private double photoSize;
    private string? key;
    private string? boundName;
    private ScreenTheme? boundStyle;
    private int boundRoman;
    private bool boundFavorite;

    public ArtistCell()
    {
        Background = Brushes.Transparent;
        SnapsToDevicePixels = true;
        CacheMode = new BitmapCache();

        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Extra) });

        name.TextAlignment = TextAlignment.Center;
        sub.TextAlignment = TextAlignment.Center;
        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 6, 4, 0) };
        texts.Children.Add(name);
        texts.Children.Add(sub);
        Grid.SetRow(texts, 1);
        host.Children.Add(texts);

        Grid.SetRowSpan(frame, 2);
        host.Children.Add(frame);
        Child = host;
    }

    public static double PhotoSizeFor(double cellWidth) => Math.Max(60, Math.Min(cellWidth - 24, 300));

    public void Bind(ArtistEntry artist, bool cursor, IScreenHost hostApp, double cellWidth)
    {
        ScreenTheme style = hostApp.Style;
        double size = PhotoSizeFor(cellWidth);

        // Caminho rápido: mesmo artista, mesma aparência e mesmo tamanho → só a moldura de seleção muda
        if (photo != null && boundName == artist.Name && ReferenceEquals(boundStyle, style) && Math.Abs(photoSize - size) <= 0.5
            && boundRoman == hostApp.Romanizer.Version && boundFavorite == ArtistMarks.Current.IsFavorite(artist))
        {
            frame.BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;
            return;
        }
        boundStyle = style;
        boundRoman = hostApp.Romanizer.Version;
        boundFavorite = ArtistMarks.Current.IsFavorite(artist);

        if (photo == null || Math.Abs(photoSize - size) > 0.5)
        {
            if (photo != null) host.Children.Remove(photo);
            photoSize = size;
            photo = new ShapedImage(size, CellHelper.ArtistShape(hostApp))
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            host.Children.Insert(0, photo);
            key = null;   // a foto nova está vazia: precisa receber a imagem de novo
            boundName = null;
        }
        else
        {
            photo.SetShape(CellHelper.ArtistShape(hostApp));
        }

        NameText.Set(name, string.IsNullOrWhiteSpace(artist.Name) ? hostApp.Loc["library.unknown_" + (artist.Kind is "composer" or "franchise" ? artist.Kind : "artist")] : artist.Name, RomanPlace.Artists, hostApp, 0.76);
        sub.Text = CellHelper.InfoPrefix(artist, hostApp.Loc) + CategoryText.CountsLine(artist, hostApp.Loc) + (boundFavorite ? "  ♥" : "");
        sub.Foreground = style.SecondaryBrush;
        frame.BorderBrush = cursor ? style.FrameBrush : Brushes.Transparent;

        string coverKey = artist.CoverUrl;
        if (boundName == artist.Name && key == coverKey && photo.Source != null) return;
        boundName = artist.Name;

        key = coverKey;
        photo.Source = null;
        ShapedImage target = photo;
        string artistName = artist.Name;

        // Primeiro a capa do 1º álbum (já está em cache e aparece na hora); depois a foto do artista, quando chegar
        hostApp.Covers.Request(coverKey, bitmap =>
        {
            if (key != coverKey || boundName != artistName || bitmap == null || target.Source != null) return;
            target.Source = bitmap;
        });
        if (artist.Kind == "franchise") _ = CellHelper.ApplyFranchisePictureAsync(coverKey, (int)(size * 2), target, () => boundName == artistName);
        else if (artist.Kind is not ("title" or "genre" or "genre_all")) _ = ApplyArtistPhotoAsync(hostApp, artistName, target);
    }

    private async Task ApplyArtistPhotoAsync(IScreenHost host, string name, ShapedImage target)
    {
        string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
        BitmapSource? thumb = await host.Artists.GetThumbAsync(name, language, host.Config.AudioDbKey);
        if (thumb != null && boundName == name) target.Source = thumb;   // a foto do artista tem prioridade sobre a capa
    }
}

/// <summary>Artista em modo lista: foto pequena no formato escolhido, nome e contagens.</summary>
public sealed class ArtistRow : Border
{
    private readonly Grid grid = new();
    private readonly TextBlock name = CellHelper.Text(18, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock sub = CellHelper.Text(13, Brushes.White, FontWeights.Light);
    private readonly Border bar = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };
    private ShapedImage? photo;
    private double photoSize;
    private string? key;
    private string? boundName;

    public ArtistRow()
    {
        Background = Brushes.Transparent;

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 16, 0) };
        texts.Children.Add(name);
        texts.Children.Add(sub);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        grid.Children.Add(bar);
        Child = grid;
    }

    /// <param name="pictures">false: names only (no picture).</param>
    public void Bind(ArtistEntry artist, bool cursor, IScreenHost host, double rowHeight, bool pictures = true)
    {
        ScreenTheme style = host.Style;
        CornerRadius = new CornerRadius(style.Def.RowRadius);
        double size = Math.Max(24, rowHeight - 12);
        if (!pictures)
        {
            if (photo != null) grid.Children.Remove(photo);
            photo = null;
            key = boundName = null;
        }

        else if (photo == null || Math.Abs(photoSize - size) > 0.5)
        {
            if (photo != null) grid.Children.Remove(photo);
            photoSize = size;
            photo = new ShapedImage(size, CellHelper.ArtistShape(host)) { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Insert(0, photo);
            key = null;
        }
        else
        {
            photo.SetShape(CellHelper.ArtistShape(host));
        }

        double fs = Math.Clamp(rowHeight * 0.30, 13, 24);
        name.FontSize = fs;
        sub.FontSize = fs * 0.72;
        NameText.Set(name, string.IsNullOrWhiteSpace(artist.Name) ? host.Loc["library.unknown_" + (artist.Kind is "composer" or "franchise" ? artist.Kind : "artist")] : artist.Name, RomanPlace.Artists, host, 0.76);
        name.Foreground = style.TextBrush;
        sub.Text = CellHelper.InfoPrefix(artist, host.Loc) + CategoryText.CountsLine(artist, host.Loc) + (ArtistMarks.Current.IsFavorite(artist) ? "  ♥" : "");
        sub.Foreground = style.SecondaryBrush;

        style.Mark.Apply(this, null, cursor, radius: style.Def.RowRadius);   // the row draws the bar itself: rounded corners, like the menus
        if (photo == null) return;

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
        if (artist.Kind == "franchise") _ = CellHelper.ApplyFranchisePictureAsync(coverKey, (int)(size * 2), target, () => boundName == artistName);
        else if (artist.Kind is not ("title" or "genre" or "genre_all")) _ = ApplyArtistPhotoAsync(host, artistName, target);
    }

    private async Task ApplyArtistPhotoAsync(IScreenHost host, string name, ShapedImage target)
    {
        string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
        BitmapSource? thumb = await host.Artists.GetThumbAsync(name, language, host.Config.AudioDbKey);
        if (thumb != null && boundName == name) target.Source = thumb;
    }
}

/// <summary>
/// Linha de faixa: [número] [·] [capa] título, artista · álbum, e à direita ♪ ♥/⊘ e a duração. A altura vem do tamanho
/// escolhido; muito baixa vira o modo compacto (uma linha só, sem capa). O título é mais forte e o artista/álbum mais fino.
/// </summary>
public sealed class TrackRow : Border
{
    public const double Height_ = 58;

    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock number = CellHelper.Text(15, Brushes.White);
    private readonly TextBlock dot = CellHelper.Text(15, Brushes.White);
    private readonly TextBlock title = CellHelper.Text(17, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock subtitle = CellHelper.Text(13, Brushes.White, FontWeights.Light);
    private readonly TextBlock playing = CellHelper.Text(15, Brushes.White);
    private readonly TextBlock mark = CellHelper.Text(16, Brushes.White);
    private readonly TextBlock length = CellHelper.Text(14, Brushes.White);
    private readonly Border bar = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock versionText = CellHelper.Text(11, Brushes.White);
    private readonly Border versionPill = new() { BorderThickness = new Thickness(1.5), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Border coverHost = new() { Margin = new Thickness(6, 0, 14, 0) };
    private readonly Border numberHost = new() { MinWidth = 46, Padding = new Thickness(14, 0, 4, 8) };   // o número sobe um pouco
    private readonly StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center };
    private string? coverKey;
    private double radius = -1;

    public TrackRow()
    {
        Background = Brushes.Transparent;
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.LowQuality);

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // número
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // ponto ou capa
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        number.HorizontalAlignment = HorizontalAlignment.Right;
        number.VerticalAlignment = VerticalAlignment.Center;
        numberHost.Child = number;
        grid.Children.Add(numberHost);

        // O ponto separa o número do título quando a capa está escondida
        dot.Text = "•";
        dot.FontWeight = FontWeights.Black;
        dot.VerticalAlignment = VerticalAlignment.Center;
        dot.Margin = new Thickness(8, 0, 18, 6);   // sobe junto com o número
        dot.Visibility = Visibility.Collapsed;
        Grid.SetColumn(dot, 1);
        grid.Children.Add(dot);

        coverHost.Background = CellHelper.Brush(Color.FromArgb(0x30, 255, 255, 255));
        coverHost.Child = cover;
        coverHost.SizeChanged += (_, _) => CellHelper.RoundClip(coverHost, radius);
        Grid.SetColumn(coverHost, 1);
        grid.Children.Add(coverHost);

        texts.Children.Add(title);
        texts.Children.Add(subtitle);
        Grid.SetColumn(texts, 2);
        grid.Children.Add(texts);

        StackPanel right = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        playing.Margin = new Thickness(0, 0, 10, 0);
        mark.Margin = new Thickness(0, 0, 14, 0);
        length.MinWidth = 44;
        length.TextAlignment = TextAlignment.Right;
        versionPill.Child = versionText;
        right.Children.Add(versionPill);   // (the song's version, a pill at the far right: remix, live...)
        right.Children.Add(playing);
        right.Children.Add(mark);
        right.Children.Add(length);
        Grid.SetColumn(right, 3);
        grid.Children.Add(right);

        grid.Children.Add(bar);
        Child = grid;
    }

    /// <param name="numberText">Se não for nulo, mostra o número da faixa antes da capa (lista de um álbum).</param>
    /// <param name="showCover">Mostra a capa pequena na linha (ignorada no modo compacto).</param>
    public void Bind(LibTrack track, bool cursor, bool isPlaying, string? numberText, IScreenHost host,
        bool grabbed = false, double rowHeight = Height_, bool showCover = true, bool showAlbum = true, RomanPlace place = RomanPlace.Tracks, string? titleText = null,
        string? sideText = null)
    {
        string shownTitle = titleText ?? track.DisplayTitle;
        ScreenTheme style = host.Style;
        CornerRadius = new CornerRadius(style.Def.RowRadius);
        bool compact = rowHeight < 48;
        // (what the title says after the name — (Remix), (A Cappella), - Live Session — small and faint after it, as in the desktop mode)
        string note = titleText == null && track.TitleNote.Length > 0 && LibraryService.AutoEditions ? track.TitleNote : "";
        if (note.Length == 0)
        {
            string plain = EditionTags.SplitSong(shownTitle, out string found, out _);
            if (found.Length > 0) { shownTitle = plain; note = found; }
        }

        double fs = Math.Clamp(rowHeight * 0.30, 13, 24);
        title.FontSize = fs;
        subtitle.FontSize = fs * 0.78;
        number.FontSize = fs * 0.9;
        dot.FontSize = fs * 0.75;   // metade do tamanho anterior
        playing.FontSize = fs * 0.9;
        mark.FontSize = fs * 0.95;
        length.FontSize = fs * 0.85;

        // Texto
        // (sideText: shown in the artist's place — a work's part, "Part One", on a work's page)
        string artist = sideText ?? (string.IsNullOrWhiteSpace(track.Artist) ? "" : track.Artist);
        string album = !showAlbum || string.IsNullOrWhiteSpace(track.Album) ? "" : " · " + track.Album;
        title.Foreground = isPlaying ? style.AccentBrush : style.TextBrush;
        texts.Opacity = track.Banned ? 0.45 : 1;
        if (compact)
        {
            title.Inlines.Clear();
            title.Inlines.Add(new System.Windows.Documents.Run(shownTitle));
            if (note.Length > 0)   // (the note sits right after the name, before the artist)
                title.Inlines.Add(new System.Windows.Documents.Run("  (" + note + ")") { FontSize = fs * 0.82, FontWeight = FontWeights.Normal, Foreground = style.DimBrush });
            if (artist.Length > 0)
                title.Inlines.Add(new System.Windows.Documents.Run("   " + artist) { Foreground = style.DimBrush, FontSize = fs * 0.85, FontWeight = FontWeights.Light });
            subtitle.Visibility = Visibility.Collapsed;
        }
        else
        {
            // Título e "artista · álbum", cada um com a sua romanização (menor e mais apagada) ao lado, se ligada
            NameText.Set(title, shownTitle, place, host, 0.74);
            List<string> subtitleParts = new();
            if (artist.Length > 0) subtitleParts.Add(artist);
            if (album.Length > 0) subtitleParts.Add(track.Album);
            NameText.SetParts(subtitle, subtitleParts, " · ", place, host, 0.8);
            subtitle.Foreground = style.SecondaryBrush;
            subtitle.Visibility = Visibility.Visible;
        }
        if (note.Length > 0 && !compact)
            title.Inlines.Add(new System.Windows.Documents.Run("  (" + note + ")") { FontSize = fs * 0.82, FontWeight = FontWeights.Normal, Foreground = style.DimBrush });
        // a song with other versions (remix, live...): its kind in a pill at the far right (the desktop mode's chip)
        bool version = host.Config.SongVersionBadge && host.Library.Tracks is IReadOnlyList<LibTrack> everything
            && (track.VersionKind.Length > 0 || SongVersions.HasOthers(track, everything)) && !SongVersions.IsOriginal(track);
        versionPill.Visibility = version ? Visibility.Visible : Visibility.Collapsed;   // (compact rows too, a little smaller)
        if (version)
        {
            versionText.Text = SongVersions.KindLabel(track, k => host.Loc[k]);
            versionText.FontSize = Math.Max(10, fs * (compact ? 0.7 : 0.62));
            versionPill.Padding = compact ? new Thickness(7, 0, 7, 1) : new Thickness(8, 1, 8, 2);
            versionText.Foreground = style.AccentBrush;
            versionPill.BorderBrush = style.AccentBrush;
            versionPill.CornerRadius = new CornerRadius(Math.Max(8, fs * 0.55));
        }

        playing.Text = grabbed ? "⇅" : isPlaying ? "♪" : "";
        playing.Foreground = style.AccentBrush;
        mark.Text = track.Banned ? "⊘" : track.Favorite ? "♥" : "";
        mark.Foreground = track.Banned ? CellHelper.Brush(Color.FromRgb(230, 90, 90)) : CellHelper.Brush(HeartStyle.Resolve(host.Config, HeartStyle.Pink, style.Accent));
        length.Text = CellHelper.LengthText(track.Length);
        length.Foreground = style.DimBrush;

        style.Mark.Apply(this, null, cursor, radius: style.Def.RowRadius);   // the row draws the bar itself: rounded corners, like the menus
        if (grabbed) Background = CellHelper.Brush(Color.FromArgb(0x80, style.Accent.R, style.Accent.G, style.Accent.B));   // faixa agarrada (reordenando)

        // Número, ponto e capa
        bool wantCover = showCover && !compact;
        bool hasNumber = numberText != null;
        numberHost.Visibility = hasNumber ? Visibility.Visible : Visibility.Collapsed;
        number.Text = numberText ?? "";
        number.Foreground = style.SecondaryBrush;
        dot.Foreground = style.SecondaryBrush;
        dot.Visibility = hasNumber && !wantCover ? Visibility.Visible : Visibility.Collapsed;
        // the number and the dot on the title's line (the title is the upper of the two lines, so they go up by half
        // the second line's height; with one line, in the middle)
        double lift = subtitle.Visibility == Visibility.Visible ? Math.Round(subtitle.FontSize * 1.33) : 0;
        numberHost.Padding = new Thickness(14, 0, 4, lift);
        dot.Margin = new Thickness(8, 0, 18, lift);

        coverHost.Visibility = wantCover ? Visibility.Visible : Visibility.Collapsed;
        double side = Math.Max(20, rowHeight - 14);
        coverHost.Width = side;
        coverHost.Height = side;
        coverHost.Margin = new Thickness(hasNumber ? 6 : 14, 0, 14, 0);
        if (Math.Abs(radius - style.Look.CoverRadius) > 0.01)
        {
            radius = style.Look.CoverRadius;
            CellHelper.RoundClip(coverHost, radius);
        }

        // Sem número nem capa o texto precisa de um respiro à esquerda
        texts.Margin = new Thickness(!hasNumber && !wantCover ? 18 : 0, 0, 0, 0);

        if (!wantCover)
        {
            coverKey = null;
            cover.Source = null;
            return;
        }

        string key = track.CoverUrl.Length > 0 ? track.CoverUrl : track.Url;
        if (coverKey == key && cover.Source != null && ReferenceEquals(cover.Source, host.Covers.TryGet(key))) return;

        coverKey = key;
        cover.Source = null;
        host.Covers.Request(key, bitmap =>
        {
            if (coverKey != key || bitmap == null) return;
            cover.Source = bitmap;
        });
    }
}

/// <summary>Linha da lista de faixas de um álbum: ou uma faixa, ou o cabeçalho de um disco ("Disco 2 — nome").</summary>
public sealed class AlbumListRow : Border
{
    private readonly TrackRow track = new();
    private readonly TextBlock header = CellHelper.Text(15, Brushes.White, FontWeights.SemiBold);

    public AlbumListRow()
    {
        Background = Brushes.Transparent;
        header.VerticalAlignment = VerticalAlignment.Bottom;
        header.Margin = new Thickness(18, 0, 0, 8);
        header.Visibility = Visibility.Collapsed;

        Grid grid = new();
        grid.Children.Add(track);
        grid.Children.Add(header);
        Child = grid;
    }

    public void Bind(object item, bool cursor, bool isPlaying, string? numberText, IScreenHost host, double rowHeight, bool showCover, string? titleText = null)
    {
        if (item is DiscHeader disc)
        {
            ScreenTheme style = host.Style;
            track.Visibility = Visibility.Collapsed;
            header.Visibility = Visibility.Visible;

            // (-1: a header of its own, its name only: the album's videos)
            string text = disc.Disc < 0 ? disc.Name ?? "" : host.Loc.Format("library.disc_header", disc.Disc == 0 ? 1 : disc.Disc);
            if (disc.Disc >= 0 && !string.IsNullOrWhiteSpace(disc.Name)) text += " — " + disc.Name;
            header.Text = host.Config.UppercaseTabs ? text.ToUpperInvariant() : text;
            header.Foreground = style.AccentBrush;
            return;
        }

        header.Visibility = Visibility.Collapsed;
        track.Visibility = Visibility.Visible;
        if (item is Controls.Desktop.AlbumVideo video)
        {
            // an album's video: a row like a song's ("▶ Video" under its title)
            LibTrack shown = new() { Url = "video:" + video.Item.Id, Title = video.Title, Artist = "▶ " + host.Loc["desktop.video_playing"] };
            track.Bind(shown, cursor, false, video.Number?.ToString() ?? "▶", host, rowHeight: rowHeight, showCover: false, showAlbum: false);
            return;
        }
        // Na página do álbum o álbum já está no painel ao lado: a segunda linha mostra só o artista
        track.Bind((LibTrack)item, cursor, isPlaying, numberText, host, rowHeight: rowHeight, showCover: showCover, showAlbum: false, titleText: titleText);
    }
}

/// <summary>Linha simples de texto (playlists).</summary>
public sealed class ListRow : Border
{
    public const double Height_ = 58;

    private readonly TextBlock title = CellHelper.Text(20, Brushes.White);
    private readonly TextBlock subtitle = CellHelper.Text(13, Brushes.White, FontWeights.Light);
    private readonly Border bar = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };

    public ListRow()
    {
        Background = Brushes.Transparent;

        Grid grid = new();
        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 16, 0) };
        texts.Children.Add(title);
        texts.Children.Add(subtitle);
        grid.Children.Add(texts);
        grid.Children.Add(bar);
        Child = grid;
    }

    public void Bind(string name, string? detail, bool cursor, IScreenHost host)
    {
        ScreenTheme style = host.Style;
        CornerRadius = new CornerRadius(style.Def.RowRadius);
        title.Text = name;
        title.Foreground = style.TextBrush;
        subtitle.Text = detail ?? "";
        subtitle.Foreground = style.SecondaryBrush;
        subtitle.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;

        style.Mark.Apply(this, null, cursor, radius: style.Def.RowRadius);   // the row draws the bar itself: rounded corners, like the menus
    }
}
