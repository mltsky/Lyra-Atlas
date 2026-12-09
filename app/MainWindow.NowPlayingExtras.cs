using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// Extras do "Tocando agora": favoritar o artista no painel do artista (R3), galeria de imagens do artista (→ de novo)
// e informações técnicas do arquivo (← de novo no painel da fila). Cada um pode ser desligado nas configurações.
public partial class MainWindow
{
    private string? techUrl;   // arquivo cujas informações técnicas foram pedidas ao plugin

    // ================================================================ artista favorito (painel do artista)

    private string BioNameText(string name)
    {
        string artist = state.Track == null ? name : TrackArtistName(state.Track);
        return ArtistMarks.Current.IsFavorite(artist) ? name + "  ♥" : name;
    }

    private void FavoriteBioArtist()
    {
        if (state.Track is not TrackInfo t) return;
        string artist = TrackArtistName(t);
        if (string.IsNullOrWhiteSpace(artist)) return;

        ArtistMarks.Current.Toggle(artist);
        bool value = ArtistMarks.Current.IsFavorite(artist);
        BioName.Text = BioNameText(string.IsNullOrWhiteSpace(t.Artist) ? loc["np.unknown_artist"] : t.Artist);
        ShowToast(loc[value ? "toast.artist_favorited" : "toast.artist_unfavorited"]);
    }

    // ================================================================ painel de informações / galeria (desliza da direita)

    private enum InfoMode { None, Tech, Gallery }
    private InfoMode infoMode;
    private bool InfoOpen => infoMode != InfoMode.None;

    private readonly List<Border> galleryFrames = new();
    private List<ArtistService.PictureCandidate> galleryItems = new();
    private string galleryArtist = "";
    private int galleryCursor;

    private Panel? hintBarParent;
    private int hintBarIndex;
    private bool galleryHooked;

    /// <summary>
    /// Abre o painel. Informações técnicas: entram pela esquerda e a fila e a capa deslizam para a direita.
    /// Galeria: cobre a janela toda (segue a proporção real da tela) e entra pela direita.
    /// </summary>
    private void OpenInfoPanel(InfoMode mode, string title)
    {
        if (InfoOpen) return;
        infoMode = mode;
        GalleryPreview.Visibility = Visibility.Collapsed;
        galleryPreview = false;

        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        TimeSpan time = TimeSpan.FromMilliseconds(420);

        if (mode == InfoMode.Gallery)
        {
            if (!galleryHooked)
            {
                galleryHooked = true;
                GalleryLayer.SizeChanged += (_, _) =>
                {
                    if (infoMode != InfoMode.Gallery) return;
                    UpdateGalleryScale();
                    BuildGallery();
                };
            }

            GalleryTitle.Text = MenuCase(title);
            GalleryTitle.Foreground = Solid(T.Colors.Text);
            GalleryBody.Children.Clear();
            GalleryLayer.Visibility = Visibility.Visible;
            GalleryLayer.UpdateLayout();
            UpdateGalleryScale();

            // o guia de botões vai para dentro da galeria (ela cobre o palco)
            if (HintBar.Parent is Panel parent)
            {
                hintBarParent = parent;
                hintBarIndex = parent.Children.IndexOf(HintBar);
                parent.Children.Remove(HintBar);
                GalleryHintHost.Children.Add(HintBar);
            }

            double width = Math.Max(GalleryLayer.ActualWidth, 800);
            GalleryShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(width, 0, time) { EasingFunction = ease });
            BioShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-Math.Max(Stage.ActualWidth, 1200), time) { EasingFunction = ease });
        }
        else
        {
            ApplyBioPanel();
            InfoTitle.Text = MenuCase(title);
            InfoTitle.Foreground = Solid(T.Colors.Text);
            InfoFooter.Text = "";
            InfoBody.Children.Clear();
            SidePanel.HorizontalAlignment = HorizontalAlignment.Left;
            SidePanel.Width = 520;
            SidePanel.Margin = new Thickness(56, 40, 0, 72);
            SidePanel.Padding = new Thickness(22);
            SidePanel.Visibility = Visibility.Visible;

            InfoShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-900, 0, time) { EasingFunction = ease });
            QueueShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(560, time) { EasingFunction = ease });   // a fila vai para a direita do painel
            NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(1080, time) { EasingFunction = ease });
        }
        RefreshHints();
    }

    /// <summary>A galeria escala o texto pela proporção da janela, mas o espaço da grade acompanha a forma real da tela.</summary>
    private void UpdateGalleryScale()
    {
        double w = GalleryLayer.ActualWidth, h = GalleryLayer.ActualHeight;
        if (w <= 0 || h <= 0) return;
        double s = Math.Max(0.5, Math.Min(w / 1280.0, h / 720.0));
        GalleryScale.ScaleX = GalleryScale.ScaleY = s;
    }

    private void CloseInfoPanel(bool immediate = false)
    {
        if (!InfoOpen) return;
        InfoMode was = infoMode;
        infoMode = InfoMode.None;
        techUrl = null;
        galleryPreview = false;
        GalleryPreview.Visibility = Visibility.Collapsed;

        CubicEase ease = new() { EasingMode = EasingMode.EaseInOut };
        TimeSpan time = TimeSpan.FromMilliseconds(immediate ? 1 : 380);

        if (was == InfoMode.Gallery)
        {
            // devolve o guia de botões ao palco
            if (hintBarParent != null && HintBar.Parent == GalleryHintHost)
            {
                GalleryHintHost.Children.Remove(HintBar);
                hintBarParent.Children.Insert(Math.Clamp(hintBarIndex, 0, hintBarParent.Children.Count), HintBar);
            }

            DoubleAnimation slideOut = new(Math.Max(GalleryLayer.ActualWidth, 800), time) { EasingFunction = ease };
            slideOut.Completed += (_, _) => { if (!InfoOpen) GalleryLayer.Visibility = Visibility.Collapsed; };
            GalleryShift.BeginAnimation(TranslateTransform.XProperty, slideOut);
            BioShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, time) { EasingFunction = ease });
            NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-500, time) { EasingFunction = ease });
        }
        else
        {
            DoubleAnimation slideOut = new(-900, time) { EasingFunction = ease };
            slideOut.Completed += (_, _) => { if (!InfoOpen) SidePanel.Visibility = Visibility.Collapsed; };
            InfoShift.BeginAnimation(TranslateTransform.XProperty, slideOut);
            QueueShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, time) { EasingFunction = ease });
            NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(520, time) { EasingFunction = ease });
        }
        RefreshHints();
    }

    private void HandleInfoAction(InputAction action)
    {
        if (infoMode == InfoMode.Tech)
        {
            switch (action)
            {
                case InputAction.Up: SmoothScroll.By(InfoScroll, -90); break;
                case InputAction.Down: SmoothScroll.By(InfoScroll, 90); break;
                case InputAction.Back:
                case InputAction.Right:
                case InputAction.Left:
                    CloseInfoPanel();
                    break;
            }
            return;
        }

        // imagem aberta (quase tela cheia)
        if (galleryPreview)
        {
            switch (action)
            {
                case InputAction.Left:
                case InputAction.Up:
                case InputAction.PrevTrack:   // L1
                    StepPreview(-1);
                    break;
                case InputAction.Right:
                case InputAction.Down:
                case InputAction.NextTrack:   // R1
                    StepPreview(1);
                    break;
                case InputAction.TrackOptions:
                case InputAction.ToggleBan:
                    ToggleGalleryBan();
                    break;
                case InputAction.Accept:
                case InputAction.Back:
                    CloseGalleryPreview();
                    break;
            }
            return;
        }

        switch (action)
        {
            case InputAction.Left:
                if (galleryCursor % galleryCols == 0) CloseInfoPanel();
                else MoveGallery(-1);
                break;
            case InputAction.Right: MoveGallery(1); break;
            case InputAction.PrevTrack: MoveGallery(-1); break;
            case InputAction.NextTrack: MoveGallery(1); break;
            case InputAction.ToggleLyrics:   // triângulo / Y: alterna entre as imagens liberadas e as banidas
                galleryBannedView = !galleryBannedView;
                galleryCursor = 0;
                BuildGallery();
                break;
            case InputAction.Up: MoveGallery(-galleryCols); break;
            case InputAction.Down: MoveGallery(galleryCols); break;
            case InputAction.Accept:
                ShowGalleryPreview();
                break;
            case InputAction.TrackOptions:   // quadrado / X: bane ou libera a imagem
            case InputAction.ToggleBan:
                ToggleGalleryBan();
                break;
            case InputAction.Back:
                CloseInfoPanel();
                break;
        }
    }

    // ================================================================ galeria de imagens do artista

    private bool galleryPreview;
    private bool galleryBannedView;
    private int galleryCols = 5;
    private List<ArtistService.PictureCandidate> galleryAll = new();
    private List<System.Windows.Media.Imaging.BitmapSource?> galleryThumbs = new();

    private async void OpenArtistGallery()
    {
        if (state.Track is not TrackInfo t || InfoOpen) return;
        string artist = TrackArtistName(t);
        if (string.IsNullOrWhiteSpace(artist)) return;

        ShowToast(loc["picture.searching"]);
        List<ArtistService.PictureCandidate> found;
        try
        {
            // its other form too (romanized or translated: "宇多田ヒカル" and "Hikaru Utada"), and the pictures kept for the background
            string? other = romanizer.Current(artist) ?? romanizer.TryGet(artist);
            found = await artists.GetGalleryAsync(artist, BioLanguage(), config.AudioDbKey, other != null ? new[] { other } : null);
        }
        catch (Exception ex)
        {
            CrashLog.Write("galeria do artista", ex);
            found = new List<ArtistService.PictureCandidate>();
        }

        if (!bioOpen || InfoOpen || state.Track == null) return;   // o painel foi fechado enquanto as imagens chegavam

        galleryAll = found;
        galleryThumbs = new List<System.Windows.Media.Imaging.BitmapSource?>();
        foreach (ArtistService.PictureCandidate candidate in found)
        {
            try { galleryThumbs.Add(ImageTools.DecodeUntrusted(candidate.Bytes, 480)); }
            catch (Exception ex)
            {
                CrashLog.Write("galeria: imagem inválida", ex);
                galleryThumbs.Add(null);
            }
        }

        galleryArtist = artist;
        galleryCursor = 0;
        galleryBannedView = false;
        OpenInfoPanel(InfoMode.Gallery, loc["gallery.title"]);
        BuildGallery();
    }

    /// <summary>Monta a grade: só as imagens liberadas (ou só as banidas, com o triângulo).</summary>
    private void BuildGallery()
    {
        GalleryTitle.Text = MenuCase(loc[galleryBannedView ? "gallery.title_banned" : "gallery.title"]);
        GalleryTitle.Foreground = Solid(T.Colors.Text);
        GalleryBody.Children.Clear();
        galleryFrames.Clear();
        galleryItems = new List<ArtistService.PictureCandidate>();
        galleryIndexes.Clear();

        double scale = Math.Max(0.1, GalleryScale.ScaleX);
        double avail = Math.Max(600, GalleryLayer.ActualWidth / scale - 104);   // largura real da tela, em unidades da galeria
        galleryCols = Math.Clamp((int)Math.Round(avail / 200), 3, 10);
        double cell = Math.Floor(avail / galleryCols) - 8;

        WrapPanel wrap = new();
        for (int i = 0; i < galleryAll.Count; i++)
        {
            ArtistService.PictureCandidate candidate = galleryAll[i];
            if (galleryThumbs[i] == null) continue;
            bool banned = ArtistService.IsBanned(galleryArtist, candidate.Label, candidate.Bytes);
            if (banned != galleryBannedView) continue;

            Border frame = new()
            {
                Width = cell, Height = cell, Margin = new Thickness(4),
                BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(14),
                Child = new Border { CornerRadius = new CornerRadius(11), Background = new ImageBrush(galleryThumbs[i]) { Stretch = Stretch.UniformToFill } },
            };
            int tile = galleryItems.Count;
            frame.Cursor = Cursors.Hand;
            frame.MouseMove += (_, e) =>
            {
                if (galleryPreview || galleryCursor == tile || !MouseNav.Hover(e)) return;
                galleryCursor = tile;
                StyleGallery();
            };
            frame.MouseLeftButtonUp += (_, _) =>
            {
                if (galleryPreview) return;
                galleryCursor = tile;
                StyleGallery();
                ShowGalleryPreview();
            };
            galleryItems.Add(candidate);
            galleryIndexes.Add(i);
            galleryFrames.Add(frame);
            wrap.Children.Add(frame);
        }

        galleryCursor = Math.Clamp(galleryCursor, 0, Math.Max(0, galleryItems.Count - 1));
        if (galleryItems.Count == 0)
        {
            GalleryBody.Children.Add(new TextBlock
            {
                Text = loc[galleryBannedView ? "gallery.no_banned" : "picture.none"],
                FontSize = 18, Foreground = Solid(T.Colors.Text), Margin = new Thickness(6),
            });
        }
        else
        {
            GalleryBody.Children.Add(wrap);
            StyleGallery();
        }
        RefreshHints();
    }

    private readonly List<int> galleryIndexes = new();

    /// <summary>A imagem selecionada quase em tela cheia, com cantos arredondados. Aparece com fade; ao trocar, desliza.</summary>
    private void ShowGalleryPreview(int slide = 0)
    {
        if (galleryCursor >= galleryItems.Count) return;
        ArtistService.PictureCandidate c = galleryItems[galleryCursor];
        System.Windows.Media.Imaging.BitmapSource bmp;
        try
        {
            bmp = ImageTools.DecodeUntrusted(c.Bytes, 1800);
        }
        catch (Exception ex)
        {
            CrashLog.Write("galeria: imagem grande", ex);
            return;
        }

        double maxW = Math.Max(300, GalleryLayer.ActualWidth * 0.94), maxH = Math.Max(300, GalleryLayer.ActualHeight * 0.92);
        double scale = Math.Min(maxW / Math.Max(1, bmp.PixelWidth), maxH / Math.Max(1, bmp.PixelHeight));
        PreviewImage.Width = Math.Max(50, bmp.PixelWidth * scale);
        PreviewImage.Height = Math.Max(50, bmp.PixelHeight * scale);
        PreviewImage.Background = new ImageBrush(bmp) { Stretch = Stretch.Fill };
        PreviewImage.Opacity = 1;

        bool opening = !galleryPreview;
        galleryPreview = true;
        GalleryPreview.Visibility = Visibility.Visible;
        if (opening)
        {
            PreviewShift.BeginAnimation(TranslateTransform.XProperty, null);
            GalleryPreview.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }
        else if (slide != 0)
        {
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            PreviewShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slide * 360, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
            PreviewImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)));
        }
        RefreshHints();
    }

    private void StepPreview(int delta)
    {
        if (galleryItems.Count == 0) return;
        int next = Math.Clamp(galleryCursor + delta, 0, galleryItems.Count - 1);
        if (next == galleryCursor) return;
        galleryCursor = next;
        StyleGallery();
        ShowGalleryPreview(delta);
    }

    private void CloseGalleryPreview()
    {
        if (!galleryPreview) return;
        galleryPreview = false;
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { if (!galleryPreview) GalleryPreview.Visibility = Visibility.Collapsed; };
        GalleryPreview.BeginAnimation(OpacityProperty, fade);
        RefreshHints();
    }

    private void MoveGallery(int delta)
    {
        if (galleryItems.Count == 0) return;
        galleryCursor = Math.Clamp(galleryCursor + delta, 0, galleryItems.Count - 1);
        StyleGallery();
    }

    private void StyleGallery()
    {
        for (int i = 0; i < galleryFrames.Count; i++)
            galleryFrames[i].BorderBrush = i == galleryCursor ? new SolidColorBrush(accent) : Brushes.Transparent;
        if (galleryCursor < galleryFrames.Count)
        {
            Border frame = galleryFrames[galleryCursor];
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => SmoothScroll.Reveal(GalleryScroll, frame, GalleryBody)));
        }
    }

    /// <summary>Bane a imagem (ela some da grade) ou, na lista de banidas, libera de novo.</summary>
    private void ToggleGalleryBan()
    {
        if (galleryCursor >= galleryItems.Count) return;
        ArtistService.PictureCandidate c = galleryItems[galleryCursor];
        bool now = !galleryBannedView;
        artists.SetBanned(galleryArtist, c.Label, c.Bytes, now);
        ShowToast(loc[now ? "gallery.banned" : "gallery.unbanned"]);

        BuildGallery();
        if (galleryPreview)
        {
            if (galleryItems.Count == 0) CloseGalleryPreview();
            else ShowGalleryPreview(1);
        }
    }

    // ================================================================ informações técnicas do arquivo

    private void ShowTechInfo()
    {
        if (state.Track is not TrackInfo t || InfoOpen) return;
        techUrl = t.Url;
        OpenInfoPanel(InfoMode.Tech, t.Title);
        InfoBody.Children.Add(new TextBlock { Text = loc["tech.loading"], FontSize = 18, Foreground = Solid(T.Colors.Text), Margin = new Thickness(6) });
        client.Send(new { cmd = "get_tags", url = t.Url });
    }

    private void OnTechInfo(JsonElement message)
    {
        if (state.Track is not TrackInfo t || infoMode != InfoMode.Tech) return;
        JsonElement props = message.Obj("properties") ?? default;

        InfoBody.Children.Clear();
        int shown = 0;
        void Add(string labelKey, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            Grid row = new() { Margin = new Thickness(6, 7, 6, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            TextBlock label = new() { Text = loc[labelKey], FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255)), TextWrapping = TextWrapping.Wrap };
            TextBlock val = new() { Text = value, FontSize = 17, Foreground = Solid(T.Colors.Text), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right };
            Grid.SetColumn(val, 1);
            row.Children.Add(label);
            row.Children.Add(val);
            InfoBody.Children.Add(row);
            shown++;
        }

        Add("tech.format", props.Str("format"));
        Add("tech.kind", props.Str("kind"));
        Add("tech.bitrate", props.Str("bitrate"));
        Add("tech.sample_rate", props.Str("sample_rate"));
        Add("tech.channels", props.Str("channels"));
        Add("tech.duration", props.Str("duration"));
        if (long.TryParse(props.Str("size"), out long bytes) && bytes > 0) Add("tech.size", $"{bytes / 1048576.0:0.0} MB");
        else Add("tech.size", props.Str("size"));
        Add("tech.play_count", props.Str("play_count"));
        Add("tech.skip_count", props.Str("skip_count"));
        Add("tech.last_played", props.Str("last_played"));
        Add("tech.date_added", props.Str("date_added"));
        Add("tech.path", System.IO.Path.GetFileName(t.Url));

        if (shown == 0)
            InfoBody.Children.Add(new TextBlock { Text = loc["tech.none"], FontSize = 18, Foreground = Solid(T.Colors.Text), Margin = new Thickness(6) });
    }
}
