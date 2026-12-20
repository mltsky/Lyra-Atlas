using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Lyrics;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// "Tocando agora" do mini player, com os MESMOS atalhos do player principal: ← fila · → biografia · ↑↓ volume · A tocar/pausar ·
/// B menu · Y letra · X embaralhar · Selecionar repetir · R3 nota · LT/RT ±5 s · LB/RB faixa anterior/próxima.
/// </summary>
public sealed class MiniNowPlayingPage : MiniPage
{
    private const int ButtonCount = 6;

    // capa e letra (a letra toma o lugar da capa)
    private readonly Border coverBox = new() { Width = 210, Height = 210, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
    private readonly CrossfadeImage cover = new() { Stretch = Stretch.UniformToFill };

    // a video playing in the background takes the place of the cover (the picture is the player's own, lent here)
    private readonly Border videoBox = new() { Background = Brushes.Black, Visibility = Visibility.Collapsed };

    /// <summary>The background video's picture in place of the cover (null: the cover again).</summary>
    public void SetVideo(FrameworkElement? picture)
    {
        videoBox.Child = picture;
        videoBox.Visibility = picture == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private readonly TextBlock titleText = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock artistText = new() { FontSize = 15, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), Cursor = Cursors.Hand };
    private readonly TranslateTransform titleShift = new();

    private readonly Border progressHit = new() { Height = 22, Background = Brushes.Transparent, Cursor = Cursors.Hand };
    private readonly Border progressTrack = new() { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border progressFill = new() { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
    private readonly TranslateTransform dotShift = new();
    private readonly System.Windows.Shapes.Ellipse progressDot = new() { Width = 13, Height = 13, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-6.5, 0, 0, 0), IsHitTestVisible = false };
    private readonly TextBlock timeText = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 6, 0) };

    private readonly List<(Border Box, UiIcon Icon, InputAction Action)> buttons = new();


    private readonly Border volumeBox = new() { Height = 18, Margin = new Thickness(34, 6, 34, 0), Opacity = 0, IsHitTestVisible = false };
    private readonly UiIcon volumeIcon = new("volume", 16);
    private readonly TextBlock volumeText = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 34, TextAlignment = TextAlignment.Right };
    private readonly Border volumeTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border volumeFill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

    private TrackInfo? trackShown;
    private int romanShown = -1;
    private bool? favoriteShown;
    private double volumeShown = -1;
    private long volumeVisibleUntil;

    // "A seguir": a próxima faixa, no espaço livre embaixo
    private readonly Border nextBox = new() { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 14, 9), Margin = new Thickness(0, 6, 0, 2), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
    private readonly TextBlock nextLabel = new() { FontSize = 11, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock nextTitle = new() { FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock nextArtist = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
    private LibTrack? nextShown;
    private readonly Border nextCoverBox = new() { Width = 46, Height = 46, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image nextCover = new() { Stretch = Stretch.UniformToFill };
    private string nextCoverKey = "";

    // letra em lista abaixo da barra de volume (opção)
    private readonly Grid lyricsHost = new() { Height = 210, Visibility = Visibility.Collapsed, Opacity = 0 };
    private readonly Border lyricsScrim = new() { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(16), Visibility = Visibility.Collapsed };
    private readonly MiniLyricsView lyricsView = new();
    private readonly StackPanel snippet = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock lyricNow = new() { FontSize = 17, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock lyricNext = new() { FontSize = 13, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private string lyricSignature = "";
    private bool lyricsInitialized;
    private bool? overlayShown;
    private string layoutSignature = "";

    public override string TitleKey => "mini.title";

    public MiniNowPlayingPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        for (int i = 0; i < 8; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ApplyRowLayout();

        // ---- capa / letra
        Grid coverLayers = new();
        coverLayers.Children.Add(cover);
        coverLayers.Children.Add(videoBox);
        coverBox.Child = coverLayers;
        coverBox.SizeChanged += (_, _) => CellHelper.RoundClip(coverBox, 16);
        coverBox.MouseLeftButtonUp += (_, _) => ToggleLyrics();
        coverBox.MouseRightButtonUp += (_, e) => { OpenOptions(); e.Handled = true; };
        lyricsHost.Children.Add(lyricsScrim);
        lyricsHost.Children.Add(lyricsView);
        // a click on the lyrics: the other kind (over the cover ⇄ in its place); a right click: no lyrics (the cover)
        lyricsHost.Background = Brushes.Transparent;
        lyricsHost.Cursor = System.Windows.Input.Cursors.Hand;
        lyricsHost.MouseLeftButtonUp += (_, e) =>
        {
            // (the next of the lyrics' places, as a click on the cover: the lyrics cover it, so the click lands here)
            ToggleLyrics();
            e.Handled = true;
        };
        lyricsHost.MouseRightButtonUp += (_, e) =>
        {
            ToggleLyrics();
            e.Handled = true;
        };
        lyricsHost.SizeChanged += (_, _) => CellHelper.RoundClip(lyricsHost, Host.Config.MiniLyricsOverlay ? 16 : 0);
        Grid area = new() { Height = 214, Margin = new Thickness(0, 2, 0, 12) };
        area.Children.Add(coverBox);
        area.Children.Add(lyricsHost);
        SetRow(area, 0);
        Children.Add(area);

        // ---- título e artista
        StackPanel titles = new() { RenderTransform = titleShift };
        titles.Children.Add(titleText);
        artistText.MouseLeftButtonUp += (_, _) => Shell.Navigate(MiniPageId.Bio);
        titles.Children.Add(artistText);
        SetRow(titles, 1);
        Children.Add(titles);

        // ---- progresso
        Grid trackHost = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        trackHost.Children.Add(progressTrack);
        trackHost.Children.Add(progressFill);
        progressDot.RenderTransform = dotShift;
        trackHost.Children.Add(progressDot);
        progressHit.Child = trackHost;
        progressHit.MouseLeftButtonUp += (_, e) =>
        {
            double width = progressTrack.ActualWidth;
            if (width <= 0 || Host.DurationMs <= 0) return;
            double ratio = Math.Clamp(e.GetPosition(progressTrack).X / width, 0, 1);
            Host.SeekTo(ratio * Host.DurationMs);
        };
        StackPanel progress = new() { Margin = new Thickness(0, 16, 0, 2) };
        progress.Children.Add(progressHit);
        progress.Children.Add(timeText);
        SetRow(progress, 2);
        Children.Add(progress);

        // ---- botões
        StackPanel row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        (string kind, InputAction action, double size, double box)[] defs =
        {
            ("prev", InputAction.PrevTrack, 26, 54),
            ("play", InputAction.PlayPause, 36, 68),
            ("next", InputAction.NextTrack, 26, 54),
            ("shuffle", InputAction.ToggleShuffle, 21, 46),
            ("repeat", InputAction.CycleRepeat, 21, 46),
            ("favorite_off", InputAction.ToggleFavorite, 21, 46),
        };
        for (int i = 0; i < ButtonCount; i++)
        {
            (string kind, InputAction action, double size, double box) = defs[i];
            UiIcon icon = new(kind, size);
            Border button = new()
            {
                Child = icon,
                Width = box,
                Height = box,
                CornerRadius = new CornerRadius(box / 2),
                Margin = new Thickness(2),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1),
            };
            InputAction captured = action;
            Border captureBox = button;
            button.MouseLeftButtonUp += (_, _) =>
            {
                MiniMotion.Pop(captureBox, Shell.Ms(200));
                Host.PlayerAction(captured);
                Refresh();
            };
            button.MouseEnter += (_, _) => MiniMotion.ScaleTo(captureBox, 1.1, Shell.Ms(120));
            button.MouseLeave += (_, _) => MiniMotion.ScaleTo(captureBox, 1.0, Shell.Ms(160));
            buttons.Add((button, icon, action));
            row.Children.Add(button);
        }
        SetRow(row, 3);
        Children.Add(row);

        // ---- trecho da letra (linha atual e a seguinte)
        snippet.Children.Add(lyricNow);
        snippet.Children.Add(lyricNext);
        SetRow(snippet, 6);   // logo ABAIXO da barra de volume
        Children.Add(snippet);

        // ---- volume (aparece um instante quando muda)
        Grid volumeBar = new() { VerticalAlignment = VerticalAlignment.Center };
        volumeBar.Children.Add(volumeTrack);
        volumeBar.Children.Add(volumeFill);
        Grid volumeHost = new() { VerticalAlignment = VerticalAlignment.Center };
        volumeHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volumeHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        volumeHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(volumeText, 2);
        volumeHost.Children.Add(volumeText);
        volumeIcon.Margin = new Thickness(0, 0, 10, 0);
        volumeIcon.VerticalAlignment = VerticalAlignment.Center;
        volumeHost.Children.Add(volumeIcon);
        SetColumn(volumeBar, 1);
        volumeHost.Children.Add(volumeBar);
        volumeBox.Child = volumeHost;
        SetRow(volumeBox, 5);
        Children.Add(volumeBox);

        // ---- a seguir
        StackPanel nextStack = new() { VerticalAlignment = VerticalAlignment.Center };
        nextStack.Children.Add(nextLabel);
        nextStack.Children.Add(nextTitle);
        nextStack.Children.Add(nextArtist);
        nextCoverBox.Child = nextCover;
        Grid nextGrid = new();
        nextGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nextGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nextGrid.Children.Add(nextCoverBox);
        SetColumn(nextStack, 1);
        nextGrid.Children.Add(nextStack);
        nextBox.Child = nextGrid;
        nextBox.MouseLeftButtonUp += (_, _) => Host.PlayerAction(InputAction.NextTrack);
        SetRow(nextBox, 7);
        Children.Add(nextBox);

    }

    /// <summary>A próxima faixa da fila chegou (null = não há).</summary>
    public void SetNext(LibTrack? next)
    {
        bool changed = nextShown?.Url != next?.Url;
        nextShown = next;
        if (next == null)
        {
            nextBox.Visibility = Visibility.Collapsed;
            return;
        }

        ApplyNextCover(next);
        nextTitle.Text = next.DisplayTitle;
        nextArtist.Text = string.IsNullOrWhiteSpace(next.Album) ? next.Artist : next.Artist + "  ·  " + next.Album;
        if (nextBox.Visibility != Visibility.Visible || changed)
        {
            nextBox.Visibility = Visibility.Visible;
            MiniMotion.Fade(nextBox, 1, Shell.Ms(300), from: 0);
        }
    }

    private void ApplyNextCover(LibTrack next)
    {
        bool show = Host.Config.MiniNextCover;
        nextCoverBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        string key = string.IsNullOrEmpty(next.CoverUrl) ? next.Url : next.CoverUrl;
        if (key == nextCoverKey && nextCover.Source != null) return;
        nextCoverKey = key;
        nextCover.Source = Host.Covers.TryGet(key);
        if (nextCover.Source != null) return;
        Host.Covers.Request(key, bitmap =>
        {
            if (nextCoverKey != key || bitmap == null) return;   // a próxima faixa mudou enquanto a capa carregava
            nextCover.Source = bitmap;
        });
    }

    /// <summary>Organiza as linhas de baixo: com a letra em lista, ela ocupa o espaço livre e o "a seguir" fica embaixo; sem ela, o "a seguir" fica logo abaixo do volume.</summary>
    private void ApplyRowLayout()
    {
        // "A seguir" fica SEMPRE embaixo, no espaço livre
        RowDefinitions[6].Height = GridLength.Auto;
        RowDefinitions[7].Height = new GridLength(1, GridUnitType.Star);
        nextBox.VerticalAlignment = VerticalAlignment.Bottom;
    }

    /// <summary>A fila mudou: confere de novo qual é a próxima faixa.</summary>
    public void OnQueueChanged()
    {
        if (IsVisible && Host.CurrentTrack != null) Host.RequestMiniNext();
    }

    // ================================================================ entrada

    public override void OnEnter(object? argument)
    {
        trackShown = null;
        romanShown = -1;
        favoriteShown = null;
        lyricSignature = "";
        ApplyLyricsMode(animate: lyricsInitialized);
        lyricsInitialized = true;
        layoutSignature = "";
        Refresh();
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            // ← abre a fila e → a biografia (como no player principal)
            case InputAction.Left: Shell.Navigate(MiniPageId.Queue); return true;
            case InputAction.Right: Shell.Navigate(MiniPageId.Bio); return true;
            case InputAction.Up: Host.PlayerAction(InputAction.VolumeUp); return true;
            case InputAction.Down: Host.PlayerAction(InputAction.VolumeDown); return true;
            case InputAction.Accept:
            case InputAction.PlayPause:
                MiniMotion.Pop(buttons[1].Box, Shell.Ms(200));
                Host.PlayerAction(InputAction.PlayPause);
                Refresh();
                return true;
            case InputAction.Back: Shell.Navigate(MiniPageId.Menu); return true;   // B abre o menu

            case InputAction.PrevTrack: Host.PlayerAction(InputAction.PrevTrack); return true;
            case InputAction.NextTrack: Host.PlayerAction(InputAction.NextTrack); return true;
            case InputAction.SeekBack: Host.SeekTo(Math.Max(0, Host.PositionMs - 5000)); return true;
            case InputAction.SeekForward: Host.SeekTo(Math.Min(Math.Max(0, Host.DurationMs), Host.PositionMs + 5000)); return true;

            case InputAction.ToggleLyrics: ToggleLyrics(); return true;
            case InputAction.ToggleShuffle:
            case InputAction.CycleRepeat:
            case InputAction.ToggleFavorite:
            case InputAction.ToggleBan:
            case InputAction.VolumeUp:
            case InputAction.VolumeDown:
            case InputAction.ToggleMute:
                Host.PlayerAction(action);
                Refresh();
                return true;
            case InputAction.RateTrack: OpenRating(); return true;
            case InputAction.Options: OpenOptions(); return true;

            case InputAction.LyricsScrollUp:
            case InputAction.LyricsScrollDown:
                return true;

            // Busca: Ctrl+F / F7 no teclado; no controle, Start (o clique do analógico esquerdo continua sendo a nota)
            case InputAction.Search:
                if (!Host.PadActive) Shell.OpenSearch();
                return true;
            case InputAction.Menu:
                if (Host.PadActive)
                {
                    Shell.OpenSearch();
                    return true;
                }
                break;
        }
        return false;
    }

    /// <summary>
    /// The song playing's options (Select / O, or a right click on the cover): the equalizer, its music video, rate it.
    /// </summary>
    private void OpenOptions()
    {
        if (Host.CurrentTrack is not TrackInfo t) return;
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = Host.Loc["eq.title"], IsGroup = true,
                Value = () => Host.Loc[Host.Config.EqEnabled ? "value.on" : "value.off"] + "  ›",
                Activate = () => Dispatcher.BeginInvoke(new Action(() => Shell.ShowPopup(Host.Loc["eq.title"], Host.EqualizerItems()))),
            },
        };
        PluginContext song = new()
        {
            Place = "nowplaying", Title = t.Title, Artist = t.Artist, AlbumArtist = t.AlbumArtist, Album = t.Album,
            Year = t.Year, Genre = t.Genre, Path = t.Url, Seconds = Host.DurationMs / 1000,
        };
        if (Host.MusicVideoItem(song) is PopupItem watch) items.Add(watch);
        items.AddRange(Host.PluginItems(song));   // (a plugin's "watch the music video" plays in the mini player too)
        items.Add(new PopupItem { Label = Host.Loc["rate.title"], IsGroup = true, Value = () => "›", Activate = () => Dispatcher.BeginInvoke(new Action(OpenRating)) });
        Shell.ShowPopup(t.Title, items);
    }

    private void OpenRating()
    {
        if (Host.CurrentTrack == null) return;
        string mode = Host.Config.RatePopupMode;
        AlbumInfo? album = mode != "track" || Host.Config.RatePopupFavorite ? Host.Library.AlbumOf(Host.CurrentTrack.Url) : null;
        bool showTrack = mode != "album" || album == null;
        List<PopupItem> items = new();
        if (showTrack)
        {
            items.Add(new PopupItem { Label = Host.Loc["rate.none"], Activate = () => Host.SetRating(0) });
            for (int halves = 1; halves <= 10; halves++)
            {
                int value = halves;
                items.Add(new PopupItem { LabelStars = halves, Activate = () => Host.SetRating(value) });
            }
            bool banned = Host.CurrentTrack.Banned;
            items.Add(new PopupItem { Label = Host.Loc[banned ? "rate.unban" : "rate.ban"], Activate = () => Host.PlayerAction(InputAction.ToggleBan) });
        }
        if (album != null)
        {
            AlbumMarks marks = AlbumMarks.Current;
            if (mode != "track")
                items.Add(new PopupItem
                {
                    Label = Host.Loc["rate.album"],
                    ValueStars = () => marks.HalvesOf(album),
                    KeepOpen = true,
                    Change = d => marks.SetHalves(album, Math.Clamp(marks.HalvesOf(album) + d, 0, 10)),
                    Activate = () => marks.SetHalves(album, (marks.HalvesOf(album) + 1) % 11),
                });
            if (Host.Config.RatePopupFavorite)
                items.Add(new PopupItem
                {
                    Label = Host.Loc["rate.favorite_album"],
                    Value = () => HeartStyle.Glyph(marks.IsFavorite(album)),
                    KeepOpen = true,
                    Change = _ => marks.SetFavorite(album, !marks.IsFavorite(album)),
                    Activate = () => marks.SetFavorite(album, !marks.IsFavorite(album)),
                });
        }
        Shell.ShowPopup(Host.Loc[showTrack ? "rate.title" : "rate.album"], items);
    }

    // ================================================================ letra no lugar da capa

    /// <summary>
    /// A click on the cover (or on the lyrics) cycles the lyrics' three places: the lines under the volume (the cover
    /// shown) → the lyrics in the cover's place → the lyrics over the cover → under the volume again.
    /// </summary>
    private void ToggleLyrics()
    {
        AppConfig c = Host.Config;
        int now = c.MiniLyrics ? (c.MiniLyricsOverlay ? 2 : 1) : 0;
        int next = (now + 1) % 3;
        c.MiniLyricsSnippet = true;   // (the lines under the volume: their place when the lyrics aren't open)
        c.MiniLyrics = next >= 1;
        c.MiniLyricsOverlay = next == 2;
        c.Save();
        ApplyLyricsMode(animate: true);
        Refresh();
    }

    private void ApplyLyricsMode(bool animate)
    {
        bool on = Host.Config.MiniLyrics;
        bool overlay = Host.Config.MiniLyricsOverlay;
        overlayShown = overlay;
        int ms = animate ? Shell.Ms(260) : 0;

        // Sobre a capa: a letra tem o tamanho da capa e um escurecimento transparente por trás. No lugar da capa: ocupa a largura toda.
        lyricsScrim.Visibility = overlay ? Visibility.Visible : Visibility.Collapsed;
        lyricsHost.Width = overlay ? 210 : double.NaN;
        lyricsHost.HorizontalAlignment = overlay ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        CellHelper.RoundClip(lyricsHost, overlay ? 16 : 0);

        lyricsView.Reset();   // refaz a posição e as cores com o novo tamanho
        if (on)
        {
            lyricsHost.Visibility = Visibility.Visible;
            Panel.SetZIndex(lyricsHost, 5);
            lyricsHost.UpdateLayout();
            MiniMotion.Fade(lyricsHost, 1, ms, from: 0);
            if (overlay)
            {
                coverBox.Visibility = Visibility.Visible;
                MiniMotion.Fade(coverBox, 1, ms);
            }
            else
            {
                MiniMotion.Fade(coverBox, 0, ms, done: () => { if (Host.Config.MiniLyrics && !Host.Config.MiniLyricsOverlay) coverBox.Visibility = Visibility.Collapsed; });
            }
        }
        else
        {
            coverBox.Visibility = Visibility.Visible;
            MiniMotion.Fade(coverBox, 1, ms, from: 0);
            MiniMotion.Fade(lyricsHost, 0, ms, done: () => { if (!Host.Config.MiniLyrics) lyricsHost.Visibility = Visibility.Collapsed; });
        }
    }

    // ================================================================ aparência

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        titleText.FontFamily = style.TitleFont;
        titleText.Foreground = style.TextBrush;
        artistText.FontFamily = style.Font;
        artistText.Foreground = style.SecondaryBrush;
        timeText.FontFamily = style.Font;
        timeText.Foreground = style.DimBrush;

        progressTrack.Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        progressFill.Background = style.AccentBrush;
        progressDot.Fill = style.TextBrush;
        volumeTrack.Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        volumeFill.Background = style.AccentBrush;

        lyricsView.Restyle(style);
        lyricNow.FontFamily = style.Font;
        lyricNow.Foreground = style.TextBrush;
        lyricNext.FontFamily = style.Font;
        lyricNext.Foreground = style.DimBrush;
        ApplyNextStyle(style);
        nextLabel.FontFamily = style.Font;
        nextLabel.Text = Host.MenuText(Host.Loc["mini.up_next"]);
        nextTitle.FontFamily = style.TitleFont;
        nextArtist.FontFamily = style.Font;
        Refresh();
    }

    private void ApplyNextStyle(ScreenTheme style)
    {
        switch (Host.Config.MiniNextBackground)
        {
            case "match":
            case "white":   // (valor antigo) agora é "combinar com o tema/capa"
                nextBox.Background = new SolidColorBrush(Color.FromArgb(0x5A, style.Accent.R, style.Accent.G, style.Accent.B));
                nextLabel.Foreground = style.SecondaryBrush;
                nextTitle.Foreground = style.TextBrush;
                nextArtist.Foreground = style.SecondaryBrush;
                break;
            case "black":
                nextBox.Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0));
                nextLabel.Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA));
                nextTitle.Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));
                nextArtist.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));
                break;
            default:
                nextBox.Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
                nextLabel.Foreground = style.AccentBrush;
                nextTitle.Foreground = style.TextBrush;
                nextArtist.Foreground = style.DimBrush;
                break;
        }
    }

    public override void Tick() => Refresh();

    public override string DebugInfo() =>
        $"[agora tocando] {ActualWidth:0}x{ActualHeight:0}\n" +
        $"cover   {Box(coverBox, this)}\n" +
        $"host    {Box(lyricsHost, this)}\n" +
        $"scrim   {Box(lyricsScrim, this)} r16\n" +
        $"{lyricsView.DebugInfo(this)}\n" +
        $"snippet {Box(snippet, this)}\n" +
        $"volume  {Box(volumeBox, this)}\n" +
        $"next    {Box(nextBox, this)}\n" +
        $"cfg lyrics={Host.Config.MiniLyrics} overlay={Host.Config.MiniLyricsOverlay} single={Host.Config.MiniLyricsSingleLine} italic={Host.Config.MiniLyricsItalic}";

    private void Refresh()
    {
        if (!IsVisible) return;
        ScreenTheme style = Host.Style;
        TrackInfo? track = Host.CurrentTrack;

        // ---- faixa nova (ou a romanização chegou): título e artista entram com um leve deslize
        bool newTrack = !ReferenceEquals(track, trackShown);
        if (newTrack || romanShown != Host.Romanizer.Version)
        {
            bool changedSong = trackShown?.Url != track?.Url;
            trackShown = track;
            romanShown = Host.Romanizer.Version;

            string title = track == null ? Host.Loc["np.nothing"]
                : string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.Url) : track.Title;
            NameText.Set(titleText, track?.Banned == true ? "⊘ " + title : title, RomanPlace.NowPlaying, Host, 0.6);
            NameText.Set(artistText, track == null ? "" : string.IsNullOrWhiteSpace(track.Artist) ? Host.Loc["np.unknown_artist"] : track.Artist, RomanPlace.NowPlaying, Host, 0.8);
            // classical: the work and its part after who plays it, smaller ("St Matthew Passion  ·  Part One")
            if (track != null && Host.Library.WorkLineOf(track.Url) is { Length: > 0 } workLine)
            {
                artistText.Inlines.Add(new System.Windows.Documents.LineBreak());
                artistText.Inlines.Add(new System.Windows.Documents.Run(workLine) { FontSize = artistText.FontSize * 0.8, Foreground = Host.Style.DimBrush });
            }

            if (changedSong)
            {
                MiniMotion.Fade(titleText, 1, Shell.Ms(320), from: 0);
                MiniMotion.Fade(artistText, 1, Shell.Ms(320), from: 0, delay: Shell.Ms(70));
                MiniMotion.Slide(titleShift, false, 18, 0, Shell.Ms(320));
            }
            if (changedSong && track != null) Host.RequestMiniNext();
        }
        if (!ReferenceEquals(cover.Source, Host.CurrentCover)) cover.Source = Host.CurrentCover;   // o CrossfadeImage faz a transição

        // ---- progresso (anima até o ponto onde estará no próximo ciclo, então corre sem solavancos)
        double duration = Host.DurationMs, position = Host.PositionMs;
        double width = progressTrack.ActualWidth;
        if (width > 0)
        {
            double now = duration > 0 ? width * Math.Clamp(position / duration, 0, 1) : 0;
            progressFill.BeginAnimation(FrameworkElement.WidthProperty, null);
            progressFill.Width = now;
            dotShift.BeginAnimation(TranslateTransform.XProperty, null);
            dotShift.X = now;
            progressDot.Visibility = Host.Config.MiniProgressDot ? Visibility.Visible : Visibility.Collapsed;
            if (Host.IsPlaying && duration > 0 && Shell.Ms(1) > 0)
            {
                double ahead = width * Math.Clamp((position + 250) / duration, 0, 1);
                progressFill.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(now, ahead, Motion.MiniMs(250)));
                dotShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(now, ahead, Motion.MiniMs(250)));
            }
        }
        timeText.Text = Format(position) + " / " + Format(duration);

        // ---- botões
        PlayerState player = Host.Player;
        Color on = style.Accent, off = style.Dim, normal = style.Text;
        buttons[1].Icon.SetKind(Host.IsPlaying ? "pause" : "play");
        foreach (int i in new[] { 0, 1, 2 }) buttons[i].Icon.Foreground = new SolidColorBrush(normal);
        buttons[3].Icon.Foreground = new SolidColorBrush(player.Shuffle ? on : off);
        buttons[4].Icon.SetKind(player.Repeat == "one" ? "repeat_one" : "repeat");
        buttons[4].Icon.Foreground = new SolidColorBrush(player.Repeat == "none" ? off : on);
        bool favorite = track?.Favorite == true;
        buttons[5].Icon.SetKind(favorite ? "favorite" : "favorite_off");
        buttons[5].Icon.Foreground = new SolidColorBrush(favorite ? HeartStyle.Resolve(Host.Config, HeartStyle.Pink, style.Accent) : normal);
        if (favoriteShown is bool before && before != favorite) buttons[5].Icon.Pulse();
        favoriteShown = favorite;

        // ---- cartão "a seguir": fundo e capa
        string signature2 = Host.Config.MiniNextBackground + "|" + Host.Config.MiniNextCover;
        if (signature2 != layoutSignature)
        {
            layoutSignature = signature2;
            ApplyNextStyle(style);
            if (nextShown != null) ApplyNextCover(nextShown);
        }

        // ---- letra
        FontStyle lyricStyle = Host.Config.MiniLyricsItalic ? FontStyles.Italic : FontStyles.Normal;
        lyricNow.FontStyle = lyricStyle;
        lyricNext.FontStyle = lyricStyle;
        lyricsView.Italic = Host.Config.MiniLyricsItalic;
        lyricsView.EnsureTheme(style);
        lyricsView.OnScrim = Host.Config.MiniLyricsOverlay;
        if (overlayShown != Host.Config.MiniLyricsOverlay) ApplyLyricsMode(animate: true);   // a opção "sobre a capa" mudou
        LyricsDoc? doc = Host.CurrentLyrics;
        lyricsView.Update(doc, position, duration, Host.Loc, Shell.Ms(1) > 0);

        string now1 = "", next1 = "";
        if (doc is { IsSynced: true } && doc.Lines.Count > 0)
        {
            int index = doc.IndexAt(position);
            if (index >= 0)
            {
                now1 = doc.Lines[index].Text;
                if (index + 1 < doc.Lines.Count) next1 = doc.Lines[index + 1].Text;
            }
        }
        // (romanized lyrics: the line's romanization under it, or only the romanization)
        string? nowRoman = LyricsRoman.Under(now1);
        now1 = LyricsRoman.Shown(now1);
        next1 = LyricsRoman.Shown(next1);
        if (nowRoman != null) now1 += "\n" + nowRoman;
        string signature = now1 + "\n" + next1 + "|" + LyricsRoman.Version;
        if (signature != lyricSignature)
        {
            lyricSignature = signature;
            lyricNow.Text = now1;
            lyricNext.Text = next1;
            MiniMotion.Fade(lyricNow, 1, Shell.Ms(240), from: 0.1);
        }
        snippet.Visibility = !Host.Config.MiniLyricsSnippet || Host.Config.MiniLyrics || signature.Trim().Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        // ---- volume: aparece um instante quando muda
        double volume = Host.Player.Mute ? 0 : Host.Player.Volume;
        if (volumeShown >= 0 && Math.Abs(volume - volumeShown) > 0.004) volumeVisibleUntil = Environment.TickCount64 + 1800;
        volumeShown = volume;
        volumeIcon.SetKind(volume <= 0.001 ? "volume_off" : "volume");
        volumeIcon.Foreground = style.SecondaryBrush;
        volumeText.Foreground = style.SecondaryBrush;
        volumeText.FontFamily = style.Font;
        volumeText.Visibility = Host.Config.MiniVolumePercent ? Visibility.Visible : Visibility.Collapsed;
        volumeText.Text = $"{(int)Math.Round(volume * 100)}%";
        double trackWidth = volumeTrack.ActualWidth;
        if (trackWidth > 0)
        {
            volumeFill.BeginAnimation(FrameworkElement.WidthProperty, null);
            volumeFill.Width = trackWidth * Math.Clamp(volume, 0, 1);
        }
        bool showVolume = Host.Config.MiniVolumeAlways || Environment.TickCount64 < volumeVisibleUntil;
        if (showVolume && volumeBox.Opacity < 0.99 && volumeBox.Tag == null) { volumeBox.Tag = "on"; MiniMotion.Fade(volumeBox, 1, Shell.Ms(160)); }
        else if (!showVolume && volumeBox.Tag != null) { volumeBox.Tag = null; MiniMotion.Fade(volumeBox, 0, Shell.Ms(300)); }
    }

    private static string Format(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}

/// <summary>
/// A letra como uma LISTA que rola: todas as linhas, com a atual no centro (mais forte) e as vizinhas esmaecendo; quando a linha muda,
/// a lista desliza suavemente até a nova. Serve tanto no lugar da capa quanto sobre ela (com um escurecimento transparente).
/// Sem letra sincronizada, a posição segue o andamento da música.
/// </summary>
internal sealed class MiniLyricsView : Grid
{
    private double lineSize = 15;

    /// <summary>Every mini lyrics view's size, as a share of its usual one (Settings › Mini player › Lyrics size).</summary>
    public static double Scale { get; set; } = 1.0;
    private double builtScale = 1.0;

    /// <summary>The lines' size (15 on Now Playing; larger on the Lyrics page).</summary>
    public double LineSize
    {
        get => lineSize;
        set
        {
            if (Math.Abs(lineSize - value) < 0.1) return;
            lineSize = value;
            foreach (TextBlock line in lines) line.FontSize = value * Scale;
            measuredWidth = -1;
            shownIndex = int.MinValue;
        }
    }

    /// <summary>The line sung in this color (the Lyrics page: the accent); null: the theme's text color.</summary>
    public Brush? Highlight { get; set; }

    /// <summary>How strong the other lines are (1: as drawn; less: fainter, the line sung stands out more).</summary>
    public double DimScale { get; set; } = 1;

    /// <summary>Lyrics with no times of their own stay where they're scrolled to (Settings › Lyrics).</summary>
    public bool NoAutoScroll
    {
        get => noAutoScroll;
        set
        {
            noAutoScroll = value;
            IsHitTestVisible = value;   // (so the wheel reaches them; otherwise clicks go through, as before)
        }
    }

    private bool noAutoScroll;
    private readonly Border bar = new();

    /// <summary>…and which line that is (the wheel moves it).</summary>
    private int scrolledTo;

    /// <summary>An effect on the line sung (a glow); null: none.</summary>
    public System.Windows.Media.Effects.Effect? HighlightEffect { get; set; }
    private static readonly Brush LightDim = MakeLightDim();

    private static Brush MakeLightDim()
    {
        SolidColorBrush brush = new(Color.FromArgb(0xD0, 255, 255, 255));
        brush.Freeze();
        return brush;
    }

    private readonly StackPanel list = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly TranslateTransform shift = new();
    private readonly List<TextBlock> lines = new();
    private double[] tops = Array.Empty<double>();
    private double[] heights = Array.Empty<double>();
    private double measuredWidth = -1;
    private LyricsDoc? shownDoc;
    private int shownIndex = int.MinValue;
    private bool noLyrics;
    private ScreenTheme? style;
    private bool singleLine;
    private bool italic;

    private bool onScrim;
    private ScreenTheme? appliedTheme;

    /// <summary>Sobre o escurecimento da capa: o texto fica sempre claro (não depende da cor do tema, que pode ser escura).</summary>
    public bool OnScrim
    {
        get => onScrim;
        set
        {
            if (onScrim == value) return;
            onScrim = value;
            shownIndex = int.MinValue;
        }
    }

    /// <summary>Garante que o tema chegou (sem ele o texto ficava com a cor padrão, preta, e sumia sobre o escurecimento).</summary>
    public void EnsureTheme(ScreenTheme theme)
    {
        if (ReferenceEquals(appliedTheme, theme)) return;
        appliedTheme = theme;
        Restyle(theme);
    }

    public bool Italic
    {
        get => italic;
        set
        {
            if (italic == value) return;
            italic = value;
            shownIndex = int.MinValue;
        }
    }

    public string DebugInfo(FrameworkElement relativeTo)
    {
        string box;
        try
        {
            Rect r = TransformToAncestor(relativeTo).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight));
            box = $"x{r.X:0} y{r.Y:0} {r.Width:0}x{r.Height:0}";
        }
        catch { box = $"{ActualWidth:0}x{ActualHeight:0}"; }

        string line = "-";
        if (shownIndex >= 0 && shownIndex < lines.Count)
        {
            TextBlock t = lines[shownIndex];
            string color = (t.Foreground as SolidColorBrush)?.Color.ToString() ?? "?";
            line = $"#{shownIndex} fg={color} op={t.Opacity:0.00} top={(shownIndex < tops.Length ? tops[shownIndex] : -1):0} h={(shownIndex < heights.Length ? heights[shownIndex] : -1):0}";
        }
        return $"lyrics  {box} vis={Visibility.ToString()[0]} op={Opacity:0.00}\n" +
               $"  lines={lines.Count} none={noLyrics} scrim={onScrim} single={singleLine} theme={(appliedTheme != null)}\n" +
               $"  shiftY={shift.Y:0.0} listH={list.ActualHeight:0} measuredW={measuredWidth:0}\n" +
               $"  now {line}";
    }

    /// <summary>Força o recálculo da posição e das cores na próxima atualização.</summary>
    public void Reset()
    {
        measuredWidth = -1;
        shownIndex = int.MinValue;
        lyricsOpacityFix();
    }

    private void lyricsOpacityFix()
    {
        Opacity = 1;
        foreach (TextBlock line in lines) line.BeginAnimation(UIElement.OpacityProperty, null);
    }

    private bool threeLines;

    /// <summary>Only the line before, the one sung and the next (the others hidden; the list still slides to each line).</summary>
    public bool ThreeLines
    {
        get => threeLines;
        set
        {
            if (threeLines == value) return;
            threeLines = value;
            shownIndex = int.MinValue;
        }
    }

    /// <summary>Mostra só a linha atual (as outras ficam escondidas).</summary>
    public bool SingleLine
    {
        get => singleLine;
        set
        {
            if (singleLine == value) return;
            singleLine = value;
            shownIndex = int.MinValue;   // repinta
        }
    }

    public MiniLyricsView()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        // lyrics that stay put: the wheel moves them, a line at a time
        PreviewMouseWheel += (_, e) =>
        {
            if (!noAutoScroll || lines.Count == 0) return;
            scrolledTo = Math.Clamp(scrolledTo + (e.Delta > 0 ? -1 : 1), 0, lines.Count - 1);
            e.Handled = true;
        };
        list.RenderTransform = shift;
        // the list on a Canvas, as wide as the view and as tall as its lines: laid out straight in the view, a list taller
        // than the view was cut at the view's height before it moved, so the lines further down came up blank
        Canvas board = new();
        board.Children.Add(list);
        Children.Add(board);
        // a thin rounded bar at the right, while they're scrolled by hand: how far down they are, and draggable
        bar.HorizontalAlignment = HorizontalAlignment.Right;
        bar.VerticalAlignment = VerticalAlignment.Top;
        bar.Width = 4;
        bar.CornerRadius = new CornerRadius(2);
        bar.Margin = new Thickness(0, 0, 2, 0);
        bar.Visibility = Visibility.Collapsed;
        bar.Cursor = System.Windows.Input.Cursors.Hand;
        Children.Add(bar);
        bar.MouseLeftButtonDown += (_, e) => { bar.CaptureMouse(); e.Handled = true; };
        bar.MouseLeftButtonUp += (_, _) => bar.ReleaseMouseCapture();
        bar.MouseMove += (_, e) =>
        {
            if (!bar.IsMouseCaptured || lines.Count == 0 || ActualHeight < 20) return;
            double at = e.GetPosition(this).Y / ActualHeight;
            scrolledTo = Math.Clamp((int)Math.Round(at * (lines.Count - 1)), 0, lines.Count - 1);
        };
        SizeChanged += (_, _) =>
        {
            list.Width = Math.Max(0, ActualWidth);
            measuredWidth = -1;
            shownIndex = int.MinValue;   // refaz a posição com o novo tamanho
        };
    }

    public void Restyle(ScreenTheme theme)
    {
        style = theme;
        foreach (TextBlock line in lines) line.FontFamily = theme.Font;
        shownIndex = int.MinValue;   // refaz as cores
    }

    /// <summary>Romanizes a lyrics line (null: off, or not known yet); set by the app from its setting.</summary>
    public static Func<string, string?>? Romanize { get; set; }
    /// <summary>Goes up when romanizations arrive (or the setting changes): the lines are made again.</summary>
    public static int RomanVersion { get => LyricsRoman.Version; set => LyricsRoman.Version = value; }
    private bool instantPaint;
    private int jumpTo = int.MinValue;
    private DateTime jumpSeen;
    private int shownRomanVersion;

    private void Rebuild(LyricsDoc? doc, Localizer loc)
    {
        lines.Clear();
        list.Children.Clear();
        noLyrics = doc == null || doc.Lines.Count == 0;

        IEnumerable<string> texts = noLyrics ? new[] { loc["mini.no_lyrics"] } : doc!.Lines.Select(l => l.Text);
        foreach (string text in texts)
        {
            TextBlock line = new()
            {
                Text = text.Trim().Length == 0 ? "♪" : text,
                FontSize = lineSize * Scale,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 5, 12, 5),
            };
            // lyrics in another script: their romanization, small, under each line — or only the romanization (Settings ›
            // Lyrics › Romanized lyrics)
            if (!noLyrics && text.Trim().Length > 0)
            {
                string main = LyricsRoman.Shown(text);
                if (LyricsRoman.Under(text) is { Length: > 0 } roman)
                {
                    line.Inlines.Clear();
                    line.Inlines.Add(new System.Windows.Documents.Run(main));
                    line.Inlines.Add(new System.Windows.Documents.LineBreak());
                    line.Inlines.Add(new System.Windows.Documents.Run(roman) { FontSize = Math.Max(9, lineSize * Scale * LyricsRoman.Scale), FontStyle = FontStyles.Italic });
                }
                else line.Text = main;
            }
            if (style != null) line.FontFamily = style.Font;
            lines.Add(line);
            list.Children.Add(line);
        }
        measuredWidth = -1;
    }

    /// <summary>Mede as linhas na largura atual para saber onde cada uma começa (a lista é centrada pela linha atual).</summary>
    private void Measure()
    {
        if (Math.Abs(measuredWidth - ActualWidth) < 0.5 && tops.Length == lines.Count) return;

        list.Measure(new Size(ActualWidth, double.PositiveInfinity));
        tops = new double[lines.Count];
        heights = new double[lines.Count];
        double y = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            tops[i] = y;
            heights[i] = lines[i].DesiredSize.Height;
            y += heights[i];
        }
        measuredWidth = ActualWidth;
    }

    public void Update(LyricsDoc? doc, double positionMs, double durationMs, Localizer loc, bool animate)
    {
        if (ActualWidth < 40 || ActualHeight < 40) return;   // escondida ou ainda sem tamanho
        if (Math.Abs(builtScale - Scale) > 0.001)
        {
            // the size changed: the lines made again at the new size
            builtScale = Scale;
            shownDoc = null;
        }

        int center;
        if (doc == null || doc.Lines.Count == 0) center = 0;
        else if (doc.IsSynced) center = doc.IndexAt(positionMs);
        // lyrics with no times: guessed from how far the song is — unless they're to stay put (Settings › Lyrics), where
        // they're scrolled by hand
        else if (noAutoScroll) center = Math.Clamp(scrolledTo, 0, doc.Lines.Count - 1);
        else center = durationMs > 0 ? Math.Clamp((int)(positionMs / durationMs * doc.Lines.Count), 0, doc.Lines.Count - 1) : 0;

        // (only new romanizations for the same lyrics: redrawn in place, without fading the lines in again; it flashed)
        bool romanOnly = ReferenceEquals(doc, shownDoc) && lines.Count > 0 && shownRomanVersion != RomanVersion;
        bool docChanged = !ReferenceEquals(doc, shownDoc) || lines.Count == 0 || shownRomanVersion != RomanVersion;
        shownRomanVersion = RomanVersion;
        if (docChanged)
        {
            shownDoc = doc;
            Rebuild(doc, loc);
            shownIndex = int.MinValue;
        }
        instantPaint = romanOnly;
        if (center == shownIndex)
        {
            jumpTo = int.MinValue;
            return;
        }
        // a big jump (a click on the seek bar) waits until the new place holds for a moment: right after a seek the
        // player still reports the old time once or twice, and the lyrics went there, back, and there again
        if (shownIndex != int.MinValue && !docChanged && Math.Abs(center - shownIndex) > 2)
        {
            if (jumpTo != center)
            {
                jumpTo = center;
                jumpSeen = DateTime.UtcNow;
                return;
            }
            if (DateTime.UtcNow - jumpSeen < TimeSpan.FromMilliseconds(220)) return;
        }
        jumpTo = int.MinValue;

        bool first = shownIndex == int.MinValue;
        shownIndex = center;
        ShowBar(center);
        // first the new look (the line sung in semibold can wrap onto another line), then where the lines really are:
        // measuring before painting left the positions of the old look, and the list jumped or stopped off-center
        Paint(center);
        int focus = Math.Clamp(center, 0, lines.Count - 1);
        double focusMiddle;
        try
        {
            list.UpdateLayout();
            TextBlock line = lines[focus];
            focusMiddle = line.TranslatePoint(new Point(0, 0), list).Y + line.ActualHeight / 2;
        }
        catch
        {
            measuredWidth = -1;
            Measure();
            focusMiddle = tops[focus] + heights[focus] / 2;
        }

        // centraliza a linha atual (antes da primeira linha, a primeira fica no centro)
        double target = ActualHeight / 2 - focusMiddle;
        double from = shift.Y;
        shift.BeginAnimation(TranslateTransform.YProperty, null);
        shift.Y = from;
        if (first || !animate)
        {
            shift.Y = target;
        }
        else
        {
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, target, Motion.MiniMs(420))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
    }

    /// <summary>A linha atual forte e destacada; as vizinhas vão esmaecendo com a distância.</summary>
    /// <summary>The thin bar at the right: where in the lyrics we are (only while they're scrolled by hand).</summary>
    private void ShowBar(int center)
    {
        if (!noAutoScroll || lines.Count < 2 || ActualHeight < 40)
        {
            bar.Visibility = Visibility.Collapsed;
            return;
        }
        double height = Math.Max(26, ActualHeight * 0.18);
        bar.Height = height;
        bar.Margin = new Thickness(0, (ActualHeight - height) * Math.Clamp(center / (double)(lines.Count - 1), 0, 1), 2, 0);
        bar.Background = style?.DimBrush ?? Brushes.Gray;
        bar.Opacity = 0.5;
        bar.Visibility = Visibility.Visible;
    }

    private void Paint(int center)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            int distance = Math.Abs(i - center);
            double opacity = noLyrics ? 0.8 : distance == 0 ? 1.0 : singleLine ? 0.0 : distance == 1 ? 0.62 : threeLines ? 0.0 : distance == 2 ? 0.42 : 0.24;
            if (distance > 0 && !noLyrics) opacity *= DimScale;
            TextBlock line = lines[i];
            line.Effect = distance == 0 && !noLyrics ? HighlightEffect : null;
            line.FontWeight = distance == 0 && !noLyrics ? FontWeights.SemiBold : FontWeights.Normal;
            line.FontStyle = italic ? FontStyles.Italic : FontStyles.Normal;
            if (onScrim) line.Foreground = distance == 0 ? Brushes.White : LightDim;
            else if (style != null) line.Foreground = distance == 0 ? (noLyrics ? style.SecondaryBrush : Highlight ?? style.TextBrush) : style.SecondaryBrush;

            if (distance <= 3 && !instantPaint) MiniMotion.Fade(line, opacity, 240, from: line.Opacity);
            else
            {
                line.BeginAnimation(UIElement.OpacityProperty, null);
                line.Opacity = opacity;
            }
        }
    }
}
