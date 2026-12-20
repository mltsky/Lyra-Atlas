using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// O "casco" do mini player: cabeçalho (voltar, nome, alfinete, fechar), as páginas (Tocando agora, menu, biblioteca, fila, biografia,
/// configurações) com transições suaves, o fundo (capa desfocada, cores do álbum ou foto do artista), o menu de opções, o teclado
/// da busca e os avisos. Funciona com mouse, teclado e controle.
/// </summary>
public sealed class MiniPanel : Grid
{
    private readonly IScreenHost host;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<MiniPageId, MiniPage> pages = new();
    private readonly Stack<MiniPageId> history = new();
    private readonly Grid pageHost = new();
    private MiniPage? current;
    private MiniPageId currentId = MiniPageId.NowPlaying;

    // cabeçalho
    private readonly Border backButton = new();
    private readonly TextBlock backGlyph = new() { Text = "‹", FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -4, 0, 0) };
    private readonly TextBlock headerTitle = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border pinButton = new();
    // (an outlined pin; on top of the other windows: the same pin filled)
    private readonly TextBlock pinGlyph = new() { Text = "\uE718", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border closeButton = new();
    private readonly TextBlock closeGlyph = new() { Text = "✕", FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    // avisos e "segure para abrir o player"
    private readonly Border toastBox = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 14, 8), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed, IsHitTestVisible = false, Opacity = 0 };
    private readonly TextBlock toastText = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap };
    private readonly TranslateTransform toastShift = new();
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };
    private readonly Border holdBar = new() { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch, IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Point(0, 0.5), CornerRadius = new CornerRadius(2) };
    private readonly ScaleTransform holdScale = new(0, 1);

    // fundo
    private int backdropVersion;
    private ImageSource? backdropCover;
    private string backdropArtist = "";
    private string backdropMode = "";
    private ScreenTheme? styleShown;

    /// <summary>Fundo (capa desfocada, cores ou foto do artista). A janela o põe atrás do painel.</summary>
    public PageBackdrop Backdrop { get; } = new();

    /// <summary>Teclado/caixa de texto (versão pequena).</summary>
    public TextEntryPopup Entry { get; }

    /// <summary>How far the overlays (menu, keyboard) reach past the panel: out to the card's edge (the panel's own margin).</summary>
    public void SetOverlayBleed(double margin)
    {
        Popup.Margin = new Thickness(-margin);
        Entry.Margin = new Thickness(-margin);
        Entry.Bleed = margin;
    }

    /// <summary>Menu de opções (versão pequena).</summary>
    public PopupMenu Popup { get; }

    /// <summary>O visual do tema mudou: a janela pinta o cartão com ele.</summary>
    public event Action<ScreenTheme>? StyleChanged;

    /// <summary>The Video page came up (true) or went away (false): the window takes the video's shape, or the card's.</summary>
    public event Action<bool>? VideoModeChanged;

    public MiniPageId CurrentId => currentId;

    private Grid? headerRow;
    private bool videoLayout;

    /// <summary>Video only: no header (the page has its own buttons over the picture).</summary>
    public void SetVideoLayout(bool on)
    {
        videoLayout = on;
        if (headerRow != null) headerRow.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The theme again (after the video's black window).</summary>
    public void ReapplyStyle()
    {
        styleShown = null;
        Restyle();
    }

    private bool popupBlurOn;

    /// <summary>O que se fotografa para o desfoque só do cartão: a área da janela (com o fundo), não só o painel.</summary>
    private FrameworkElement? BlurRoot() => System.Windows.Media.VisualTreeHelper.GetParent(this) as FrameworkElement ?? this;

    private void UpdatePopupBlur()
    {
        bool want = (host.Config.MenuBlur == "screen" && Popup.IsOpen) || (host.Config.KeyboardBlur == "screen" && Entry.IsOpen);
        if (want == popupBlurOn) return;
        popupBlurOn = want;

        System.Windows.Media.Effects.BlurEffect blur = new() { Radius = want ? 0 : 10, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        pageHost.Effect = blur;
        System.Windows.Media.Animation.DoubleAnimation animation = new(want ? 10 : 0, TimeSpan.FromMilliseconds(180));
        if (!want)
        {
            animation.Completed += (_, _) =>
            {
                if (!popupBlurOn) pageHost.Effect = null;
            };
        }
        blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, animation);
    }

    public bool IsMenuPage => current is MiniMenuPage;

    public MiniPanel(IScreenHost host)
    {
        this.host = host;
        SnapsToDevicePixels = true;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        BuildHeader();

        SetRow(pageHost, 1);
        Children.Add(pageHost);
        pages[MiniPageId.NowPlaying] = new MiniNowPlayingPage(host, this);
        pages[MiniPageId.Menu] = new MiniMenuPage(host, this);
        pages[MiniPageId.Library] = new MiniLibraryPage(host, this);
        pages[MiniPageId.Queue] = new MiniQueuePage(host, this);
        pages[MiniPageId.Bio] = new MiniBioPage(host, this);
        pages[MiniPageId.Lyrics] = new MiniLyricsPage(host, this);   // Menu › Lyrics (as on the phone)
        pages[MiniPageId.Settings] = new MiniSettingsPage(host, this);
        pages[MiniPageId.Video] = new MiniVideoPage(host, this);
        pages[MiniPageId.Movies] = new MiniMoviesPage(host, this);
        pages[MiniPageId.VideoLibrary] = new MiniVideoLibraryPage(host, this);   // Media Center: the library in the mini mode   // Media Center: "Now watching" when no video plays
        foreach (MiniPage page in pages.Values) pageHost.Children.Add(page);

        // Camadas por cima: menu de opções, teclado, aviso e a barra de "segurar"
        Popup = new PopupMenu(host, compact: true) { BlurRoot = BlurRoot };
        SetRowSpan(Popup, 2);
        Panel.SetZIndex(Popup, 40);
        Children.Add(Popup);

        Entry = new TextEntryPopup(host, compact: true) { BlurRoot = BlurRoot };
        SetRowSpan(Entry, 2);
        Panel.SetZIndex(Entry, 50);
        Children.Add(Entry);
        // their darkening covers the whole card (out to its rounded edge), not only the panel inside its margin
        foreach (FrameworkElement layer in new FrameworkElement[] { Popup, Entry })
        {
            FrameworkElement l = layer;
            l.SizeChanged += (_, _) => l.Clip = new RectangleGeometry(new Rect(0, 0, l.ActualWidth, l.ActualHeight), 22, 22);
        }
        SetOverlayBleed(18);

        toastBox.Child = toastText;
        toastBox.RenderTransform = toastShift;
        SetRow(toastBox, 1);
        Panel.SetZIndex(toastBox, 60);
        Children.Add(toastBox);
        toastTimer.Tick += (_, _) =>
        {
            toastTimer.Stop();
            MiniMotion.Fade(toastBox, 0, Ms(180), done: () => { if (toastBox.Opacity <= 0.01) toastBox.Visibility = Visibility.Collapsed; });
        };

        holdBar.RenderTransform = holdScale;
        SetRow(holdBar, 1);
        Panel.SetZIndex(holdBar, 70);
        Children.Add(holdBar);

        timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) timer.Start();
            else timer.Stop();
        };
    }

    /// <summary>Duração de uma animação, já considerando a opção "animações" e a velocidade (0 = sem animação).</summary>
    public int Ms(int baseMs) => host.Config.MiniAnimations ? Math.Max(1, (int)(baseMs / Math.Clamp(host.Config.MiniAnimSpeed, 0.4, 3.0))) : 0;

    // ================================================================ cabeçalho

    private void BuildHeader()
    {
        Grid header = new() { Height = 40, Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        headerRow = header;
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Arrastar a janela pelo cabeçalho
        header.MouseLeftButtonDown += (_, e) =>
        {
            // not on the buttons: dragging the window there swallowed their click (pin and close did nothing)
            if (e.OriginalSource is DependencyObject d && (MouseNav.IsWithin(d, backButton) || MouseNav.IsWithin(d, pinButton) || MouseNav.IsWithin(d, closeButton))) return;
            if (e.ButtonState == MouseButtonState.Pressed) host.DragMiniWindow();
        };

        backButton.Child = backGlyph;
        backButton.Width = backButton.Height = 34;
        backButton.CornerRadius = new CornerRadius(17);
        backButton.Cursor = Cursors.Hand;
        backButton.Background = Brushes.Transparent;
        backButton.Visibility = Visibility.Collapsed;
        backButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            GoBackOrHome();
        };
        header.Children.Add(backButton);

        SetColumn(headerTitle, 1);
        header.Children.Add(headerTitle);

        pinButton.Child = pinGlyph;
        pinButton.Width = pinButton.Height = 34;
        pinButton.CornerRadius = new CornerRadius(17);
        pinButton.Cursor = Cursors.Hand;
        pinButton.Background = Brushes.Transparent;
        pinButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            host.ToggleMiniTopmost();
            Tick();
        };
        SetColumn(pinButton, 2);
        header.Children.Add(pinButton);

        closeButton.Child = closeGlyph;
        closeButton.Width = closeButton.Height = 34;
        closeButton.CornerRadius = new CornerRadius(17);
        closeButton.Cursor = Cursors.Hand;
        closeButton.Background = Brushes.Transparent;
        closeButton.Margin = new Thickness(4, 0, 0, 0);
        closeButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            host.ExitMiniMode();
        };
        SetColumn(closeButton, 3);
        header.Children.Add(closeButton);

        SetRow(header, 0);
        Children.Add(header);
    }

    /// <summary>Mostra/esconde o alfinete e o nome conforme as opções; atualiza o texto e o botão de voltar.</summary>
    public void ApplyHeaderOptions()
    {
        AppConfig c = host.Config;
        pinButton.Visibility = c.MiniShowPin ? Visibility.Visible : Visibility.Collapsed;
        headerTitle.Visibility = c.MiniShowName ? Visibility.Visible : Visibility.Collapsed;
        if (current != null) headerTitle.Text = host.MenuText(host.Loc[current.TitleKey]);

        pinGlyph.Text = host.MiniTopmost ? "\uE841" : "\uE718";
        pinGlyph.Foreground = host.MiniTopmost ? new SolidColorBrush(host.Style.Accent) : host.Style.TextBrush;
        pinGlyph.Opacity = host.MiniTopmost ? 1.0 : 0.55;
        Color accent = host.Style.Accent;
        pinButton.Background = host.MiniTopmost ? new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)) : Brushes.Transparent;

        bool canBack = history.Count > 0 || currentId != HomeId;
        if (canBack && backButton.Visibility != Visibility.Visible)
        {
            backButton.Visibility = Visibility.Visible;
            MiniMotion.Fade(backButton, 1, Ms(180), from: 0);
        }
        else if (!canBack && backButton.Visibility == Visibility.Visible)
        {
            MiniMotion.Fade(backButton, 0, Ms(140), done: () => { if (history.Count == 0 && currentId == HomeId) backButton.Visibility = Visibility.Collapsed; });
        }
    }

    // ================================================================ páginas

    public MiniPage? Page(MiniPageId id) => pages.TryGetValue(id, out MiniPage? page) ? page : null;

    /// <summary>Vai para uma página (a atual entra no histórico, para o "voltar").</summary>
    /// <summary>
    /// The page "now playing" means: the video while one plays in the background; otherwise the song (Music Player) or the
    /// "Now watching" card (Media Center, which has no songs).
    /// </summary>
    private MiniPageId HomeId => AppMode.Movies ? MiniPageId.Movies : host.VideoInBackground ? MiniPageId.Video : MiniPageId.NowPlaying;

    // Media Center: its "Now watching" card is the main page; the floating video is opened from it
    private MiniPageId Resolve(MiniPageId id) =>
        id is MiniPageId.NowPlaying or MiniPageId.Movies ? HomeId
        : AppMode.Movies && id == MiniPageId.Library ? MiniPageId.VideoLibrary   // Media Center' library is its videos
        : id;

    /// <summary>The main page of the mini mode (Media Center' "Now watching" card): holding Back there opens the main window.</summary>
    public bool IsMainPage => AppMode.Movies && current is MiniMoviesPage;

    /// <summary>Media Center: the film shown by the "Now watching" card, behind the whole card (null: none).</summary>
    public void SetMovieBackdrop(ImageSource? image)
    {
        if (image == null)
        {
            Backdrop.Clear();
            return;
        }
        Backdrop.ShowImage(image);
        Backdrop.Dim = Math.Clamp(host.Config.MiniDim, 0, 0.9) * 0.6;
    }

    public void Navigate(MiniPageId id, object? argument = null)
    {
        id = Resolve(id);
        MiniPage target = pages[id];
        if (ReferenceEquals(target, current))
        {
            target.OnEnter(argument);
            return;
        }

        if (current != null) history.Push(currentId);
        ShowPage(id, argument, forward: true, instant: false);
    }

    /// <summary>Volta à página anterior. false se não há nenhuma.</summary>
    public bool GoBack()
    {
        if (history.Count == 0) return false;
        ShowPage(history.Pop(), null, forward: false, instant: false);
        return true;
    }

    /// <summary>Volta; se não há para onde, vai para "Tocando agora".</summary>
    public void GoBackOrHome()
    {
        if (!GoBack()) GoHome();
    }

    public void GoHome()
    {
        history.Clear();
        if (currentId == HomeId && current != null) return;
        ShowPage(MiniPageId.NowPlaying, null, forward: false, instant: false);
    }

    /// <summary>
    /// "Now playing" is the video while one plays (like the main player, where Now Playing opens the video), and the song
    /// again when it ends. Called when a video starts, goes to the background or closes.
    /// </summary>
    public void SyncNowPlaying()
    {
        if (current == null) return;
        if (AppMode.Movies)
        {
            if (currentId == MiniPageId.Video && !host.VideoInBackground) ShowPage(MiniPageId.Movies, null, forward: false, instant: false);
            return;
        }
        if ((currentId is MiniPageId.NowPlaying or MiniPageId.Movies) && host.VideoInBackground) ShowPage(MiniPageId.NowPlaying, null, forward: true, instant: false);
        else if (currentId == MiniPageId.Video && !host.VideoInBackground) ShowPage(MiniPageId.NowPlaying, null, forward: false, instant: false);
    }

    private void ShowPage(MiniPageId id, object? argument, bool forward, bool instant)
    {
        // the mini player's "now playing" is the video while one plays
        id = Resolve(id);
        MiniPage next = pages[id];
        MiniPage? old = ReferenceEquals(current, next) ? null : current;
        bool wasVideo = current != null && currentId == MiniPageId.Video;
        current = next;
        currentId = id;
        // the window's shape follows the page: also when it was left in the video's shape (the mini player hidden on the
        // Video page and shown again), or the card's text would be laid out in the video's small window
        bool isVideo = id == MiniPageId.Video;
        if (wasVideo != isVideo || videoLayout != isVideo) VideoModeChanged?.Invoke(isVideo);

        double dx = forward ? 30 : -30;
        int ms = instant ? 0 : Ms(260);

        next.Visibility = Visibility.Visible;
        Panel.SetZIndex(next, 2);
        next.Restyle();
        next.OnEnter(argument);
        MiniMotion.Fade(next, 1, ms, from: 0, delay: instant ? 0 : Ms(40));
        MiniMotion.Slide(next.Shift, false, dx, 0, ms, delay: instant ? 0 : Ms(40));

        if (old != null)
        {
            old.OnLeave();
            Panel.SetZIndex(old, 1);
            MiniMotion.Fade(old, 0, Ms(170), done: () =>
            {
                if (!ReferenceEquals(old, current)) old.Visibility = Visibility.Collapsed;
            });
            MiniMotion.Slide(old.Shift, false, 0, -dx * 0.6, Ms(200));
        }

        ApplyHeaderOptions();
    }

    // ================================================================ ciclo de vida

    /// <summary>O painel acabou de aparecer: recomeça em "Tocando agora".</summary>
    public void OnShown()
    {
        host.EnsureLibrary();
        history.Clear();
        foreach (MiniPage page in pages.Values)
        {
            page.Visibility = Visibility.Collapsed;
            page.BeginAnimation(OpacityProperty, null);
            page.Opacity = 0;
        }

        current = null;
        currentId = MiniPageId.NowPlaying;   // first: the window's shape is asked for with no page on (not the Video page it was left on)
        if (videoLayout) VideoModeChanged?.Invoke(false);   // starts as the normal card
        styleShown = null;
        backdropCover = null;
        Restyle();
        ShowPage(MiniPageId.NowPlaying, null, forward: true, instant: true);
        RefreshBackdrop();
    }

    /// <summary>A busca (linha de comando <c>--search</c> ou atalho): abre a biblioteca já na aba de faixas com o texto.</summary>
    public void SearchFor(string query)
    {
        Navigate(MiniPageId.Library, new MiniLibraryRequest(2, query, OpenSearch: query.Length == 0));
    }

    public void OpenSearch()
    {
        if (AppMode.Movies) return;   // no song library in Media Center
        Navigate(MiniPageId.Library, new MiniLibraryRequest(null, null, OpenSearch: true));
    }

    /// <summary>A fila chegou do MusicBee (para a página de fila).</summary>
    public void OnQueue(List<LibTrack> list, int offset, int currentIndex) => ((MiniQueuePage)pages[MiniPageId.Queue]).OnQueue(list, offset, currentIndex);

    public void OnQueueChanged()
    {
        ((MiniQueuePage)pages[MiniPageId.Queue]).OnQueueChanged();
        ((MiniNowPlayingPage)pages[MiniPageId.NowPlaying]).OnQueueChanged();   // a próxima faixa pode ter mudado
    }

    /// <summary>A próxima faixa da fila chegou (cartão "A seguir" do Tocando agora).</summary>
    public void OnNextTrack(LibTrack? next) => ((MiniNowPlayingPage)pages[MiniPageId.NowPlaying]).SetNext(next);

    private void Tick()
    {
        if (!IsVisible) return;
        if (!ReferenceEquals(styleShown, host.Style)) Restyle();
        ApplyHeaderOptions();
        UpdateBackdropIfNeeded();
        UpdatePopupBlur();
        current?.Tick();
        UpdateDebug();
    }

    // ================================================================ diagnóstico (F9)

    private readonly Border debugBox = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xEE, 0, 0, 0)),
        Padding = new Thickness(6, 4, 6, 4),
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock debugText = new()
    {
        FontFamily = new FontFamily("Consolas"),
        FontSize = 9.5,
        Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xFF, 0x9A)),
        TextWrapping = TextWrapping.NoWrap,
    };

    private void UpdateDebug()
    {
        if (!host.Config.MiniDebug)
        {
            if (debugBox.Visibility != Visibility.Collapsed) debugBox.Visibility = Visibility.Collapsed;
            return;
        }

        if (debugBox.Child == null)
        {
            debugBox.Child = debugText;
            SetRowSpan(debugBox, 2);
            Panel.SetZIndex(debugBox, 90);
            Children.Add(debugBox);
        }

        debugBox.Visibility = Visibility.Visible;
        Window? window = Window.GetWindow(this);
        string win = window == null ? "?" : $"{window.ActualWidth:0}x{window.ActualHeight:0} @{window.Left:0},{window.Top:0}";
        debugText.Text =
            $"{MainWindow.BuildId}  mini={ActualWidth:0}x{ActualHeight:0}  window={win}  dpi={VisualTreeHelper.GetDpi(this).DpiScaleX:0.00}\n" +
            $"scale={host.Config.MiniScale}  page={current?.GetType().Name}  theme={host.Config.Theme}\n" +
            (current?.DebugInfo() ?? "") + "\n" +
            Popup.DebugInfo() + "\n" + Entry.DebugInfo() + "\n" +
            "(F9 fecha)";
    }

    // ================================================================ aparência

    private void Restyle()
    {
        ScreenTheme style = host.Style;
        styleShown = style;

        headerTitle.Foreground = style.DimBrush;
        headerTitle.FontFamily = style.TitleFont;
        backGlyph.Foreground = style.SecondaryBrush;
        closeGlyph.Foreground = style.SecondaryBrush;

        toastBox.Background = new SolidColorBrush(Color.FromArgb(0xEE, 18, 18, 22));
        toastText.Foreground = style.TextBrush;
        toastText.FontFamily = style.Font;
        holdBar.Background = style.AccentBrush;

        foreach (MiniPage page in pages.Values) page.Restyle();
        StyleChanged?.Invoke(style);
    }

    // ================================================================ avisos

    public void ShowMessage(string text)
    {
        toastText.Text = text;
        toastTimer.Stop();
        toastBox.Visibility = Visibility.Visible;
        MiniMotion.Fade(toastBox, 1, Ms(180), from: 0);
        MiniMotion.Slide(toastShift, true, 10, 0, Ms(220));
        toastTimer.Start();
    }

    public void ShowPopup(string title, IReadOnlyList<PopupItem> items) => Popup.Show(title, items);

    /// <summary>Segurar "voltar" no menu: uma barra enche até abrir o player principal.</summary>
    public void BeginHoldVisual(int ms)
    {
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        holdScale.ScaleX = 0;
        holdBar.BeginAnimation(OpacityProperty, null);
        holdBar.Opacity = 1;
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.MiniMs(ms)));
    }

    public void EndHoldVisual()
    {
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        holdScale.ScaleX = 0;
        MiniMotion.Fade(holdBar, 0, Ms(160));
    }

    // ================================================================ fundo

    /// <summary>Refaz o fundo agora (a opção mudou).</summary>
    public void RefreshBackdrop()
    {
        backdropCover = null;
        backdropMode = "";
        UpdateBackdropIfNeeded();
    }

    // a page's own backdrop while it is open (an album's artwork, an artist's or a game's picture); cleared on the way out
    private ImageSource? pageCover;
    private string pageArtist = "";

    /// <summary>
    /// The page asks for its own background: an album's artwork, or an artist's, composer's, franchise's or title's
    /// picture. Both empty puts the playing song's back.
    /// </summary>
    public void SetPageBackdrop(ImageSource? cover, string? artist)
    {
        string who = artist ?? "";
        if (ReferenceEquals(cover, pageCover) && who == pageArtist) return;
        pageCover = cover;
        pageArtist = who;
        UpdateBackdropIfNeeded();
    }

    private void UpdateBackdropIfNeeded()
    {
        if (AppMode.Movies) return;   // Media Center: the "Now watching" card sets the film's backdrop itself
        string mode = host.Config.MiniBackground;
        // the page's own picture first (an opened album, an artist's page), then the playing song's
        string artist = pageArtist.Length > 0 ? pageArtist : host.ThemeArtist ?? "";
        ImageSource? cover = pageCover ?? host.ThemeCover;
        // a page asking for a picture decides how it is shown: the artist's photo on their page, the artwork on an album's
        // (the plain colours stay as they are, and "none" stays off)
        if (mode is not ("none" or "colors"))
        {
            if (pageArtist.Length > 0) mode = "artist";
            else if (pageCover != null) mode = "cover";
        }

        bool changed = mode != backdropMode || !ReferenceEquals(cover, backdropCover) || (mode == "artist" && artist != backdropArtist)
                       || Math.Abs(host.Config.MiniBlur - backdropBlur) > 0.001;
        backdropBlur = host.Config.MiniBlur;
        if (!changed)
        {
            // só o escurecimento pode ter mudado
            Backdrop.Dim = BackdropDim(mode);
            return;
        }

        backdropMode = mode;
        backdropCover = cover;
        backdropArtist = artist;
        _ = BuildBackdropAsync(mode, cover as BitmapSource, artist);
    }

    private double backdropBlur = -1;

    private double BackdropDim(string mode)
    {
        double dim = Math.Clamp(host.Config.MiniDim, 0, 0.92);
        return mode == "colors" ? dim * 0.65 : dim;   // o degradê de cores já é escuro
    }

    private async Task BuildBackdropAsync(string mode, BitmapSource? cover, string artist)
    {
        int version = ++backdropVersion;
        try
        {
            if (mode == "none")
            {
                Backdrop.Clear();
                return;
            }

            if (mode == "artist" && artist.Length > 0)
            {
                string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
                BitmapSource? photo = ArtistService.Saved(artist, wide: true);   // what the other modes already downloaded
                if (photo == null)
                {
                    ArtistData? data = await host.Artists.GetAsync(artist, language, host.Config.AudioDbKey);
                    if (version != backdropVersion) return;
                    photo = data?.Background ?? data?.Fanart.FirstOrDefault() ?? data?.Thumb;
                }
                if (photo != null)
                {
                    (BitmapSource blurred, _) = await PageBackdrop.BlurAsync(photo, Math.Max(1, (int)Math.Round(14 * host.Config.MiniBlur)));
                    if (version != backdropVersion) return;
                    Backdrop.Dim = BackdropDim(mode);
                    Backdrop.ShowImage(blurred);
                    return;
                }
                // sem foto desse artista: cai na capa desfocada
            }

            if (cover == null)
            {
                Backdrop.Clear();
                return;
            }

            if (mode == "colors")
            {
                ImageStats stats = await Task.Run(() => ImageTools.Analyze(cover));
                if (version != backdropVersion) return;
                Backdrop.Dim = BackdropDim(mode);
                Backdrop.ShowBrush(PageBackdrop.GradientFrom(stats.Palette));
                return;
            }

            // (Settings › Mini player › Blur: 0,25× to 2× the usual strength)
            (BitmapSource image, _) = await PageBackdrop.BlurAsync(cover, Math.Max(1, (int)Math.Round(30 * host.Config.MiniBlur)));
            if (version != backdropVersion) return;
            Backdrop.Dim = BackdropDim(mode);
            Backdrop.ShowImage(image);
        }
        catch (Exception ex)
        {
            CrashLog.Write("mini player: fundo", ex);
        }
    }

    // ================================================================ entrada (teclado e controle)

    public bool HandleAction(InputAction action)
    {
        // Teclado ou menu aberto: recebem tudo
        if (Entry.IsOpen)
        {
            Entry.HandleAction(action);
            return true;
        }
        if (Popup.IsOpen)
        {
            Popup.HandleAction(action);
            return true;
        }

        if (current != null && current.HandleAction(action)) return true;

        switch (action)
        {
            // Comandos que valem em qualquer página
            case InputAction.PlayPause:
            case InputAction.PrevTrack:
            case InputAction.NextTrack:
            case InputAction.ToggleFavorite:
            case InputAction.VolumeUp:
            case InputAction.VolumeDown:
            case InputAction.ToggleMute:
                host.PlayerAction(action);
                return true;
            case InputAction.Menu:
            case InputAction.OpenMainMenu:
                if (AppMode.Movies) Navigate(MiniPageId.Settings);   // Media Center' mini mode has no separate menu
                else if (currentId != MiniPageId.Menu) Navigate(MiniPageId.Menu);
                return true;
            case InputAction.GoSettings: Navigate(MiniPageId.Settings); return true;
            case InputAction.GoLibrary: Navigate(MiniPageId.Library); return true;
            case InputAction.GoQueue: Navigate(MiniPageId.Queue); return true;
            case InputAction.Back:
                if (history.Count > 0) return GoBack();
                if (currentId != MiniPageId.NowPlaying)
                {
                    GoHome();
                    return true;
                }
                return false;   // em "Tocando agora" sem nada aberto, quem chama decide (fecha o mini player)
        }
        return false;
    }
}
