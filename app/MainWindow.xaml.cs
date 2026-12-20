using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Lyrics;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

public partial class MainWindow : Window
{
    private readonly AppConfig config = AppConfig.Load();
    private readonly Localizer loc = new();
    private readonly ThemeService themes = new();
    private ThemeInfo theme = null!;
    private readonly InputMap input;
    private readonly BridgeClient client;
    private readonly PlayerState state = new();
    private readonly GamepadInput gamepad = new();
    private readonly DispatcherTimer tick = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private ScreenId page = ScreenId.NowPlaying;
    private bool connected;
    private bool lastInputIsPad;
    private ThemeDefinition T => theme.Definition;

    // Elementos criados em código (dependem do pacote de ícones ativo)
    private readonly List<Border> buttonHosts = new();
    private readonly List<Border> starHosts = new();
    private readonly List<HalfStar> starIcons = new();
    private readonly List<Border> rateHosts = new();
    private readonly List<HalfStar> rateIcons = new();
    private UiIcon lyricsIcon = null!, shuffleIcon = null!, playIcon = null!;
    private readonly List<Border> rateAlbumHosts = new();
    private readonly List<HalfStar> rateAlbumIcons = new();
    private UiIcon rateHeartIcon = null!;
    private Border rateHeartHost = null!;
    private Border rateBanHost = null!;
    private UiIcon rateBanIcon = null!;
    private UiIcon repeatIcon = null!, favoriteIcon = null!, volumeIcon = null!, loveIcon = null!;

    private readonly SolidColorBrush accentBrush = new(Colors.White);   // cor de destaque (anima ao trocar de capa)
    private Color accent = Colors.White;
    private ImageStats? stats;
    private int artVersion;
    private bool lyricsOn;
    private LyricsDoc? lyrics;
    private bool? shownFavorite;
    private int shownRating = -1;

    private bool isFullscreen;
    private bool restoreMaximized;
    private Rect restoreBounds = new(100, 100, 1280, 720);
    private int loveVersion;

    /// <summary>Aparece em Configurações e no diagnóstico (F9): serve para conferir qual versão está rodando.</summary>
    public const string BuildId = "2.70.0";

    private bool? titleCompact;
    private int titleVersion;

    // Cores do tema já convertidas (evita reler o texto da cor a cada atualização da tela)
    private Color cText = Colors.White, cDim = Colors.Gray, cSecondary = Colors.White, cFavorite = Colors.HotPink;

    // Fundo desfocado: o desfoque é feito UMA vez numa imagem pequena (CPU, em segundo plano), em vez de um
    // BlurEffect de tela cheia que a placa de vídeo recalcula toda vez que algo atrás dele muda.
    private BlurSource? blurSource;
    private int blurBuiltRadius = -1;
    private int blurVersion;

    private double lastProgressWidth = -1;
    private double lastVolumeWidth = -1;

    public MainWindow()
    {
        InitializeComponent();
        if (AppMode.Movies)
        {
            Title = AppMode.Name;
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/movies.ico")); } catch { /* sem ícone */ }
        }

        config.TryApplyBridgeFile();
        Localizer.Capitalize = config.UiCapitalize;
        loc.Load(config.Language);
        theme = themes.Get(config.Theme);
        input = new InputMap(config);
        ApplySavedWindowState();
        PrepareHiddenStart();

        client = new BridgeClient(config);
        client.MessageReceived += m => Dispatcher.InvokeAsync(() => OnMessage(m));
        StartStreaming();
        client.ConnectionChanged += c => Dispatcher.InvokeAsync(() => OnConnection(c));

        gamepad.ButtonPressed += OnPadButton;
        // No teclado na tela, segurar LB/RB (cursor) ou X (apagar) repete
        gamepad.ExtraRepeat = name => name is "LB" or "RB" or "X"
            && (textEntry.IsOpen || (miniWindow is { IsVisible: true } mw && mw.Panel.Entry.IsOpen));
        gamepad.ButtonReleased += OnPadReleased;
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;
        PreviewMouseWheel += OnMouseWheel;
        Activated += (_, _) =>
        {
            UpdatePadActive();
            client.Send(new { cmd = "get_state" }); // ao voltar para a janela, sincroniza
        };
        Deactivated += (_, _) =>
        {
            UpdatePadActive();
            CancelHold();
        };
        ProgressHost.MouseLeftButtonDown += OnProgressClick;
        VolumeTrackHost.MouseLeftButtonDown += OnVolumeClick;

        Loaded += OnLoaded;
        HangWatch.Start(Dispatcher);   // a frozen screen leaves a note in crash.log (and resources every 30 min in trace.log)
        Closing += (_, _) =>
        {
            appClosing = true;
            miniHotkey.Dispose();
            tray?.Dispose();
            miniWindow?.Close();
            floatingLyrics?.Close();   // (the floating lyrics go with the app)
            SaveDesktopOnExit();   // (before the window state: it is saved with it)
            SaveWindowState();
            config.Save();
            QuitMusicBeeIfWanted();
        };
        Closed += (_, _) =>
        {
            spectrum?.Dispose();
            romanizer.Flush();
            translator.Flush();
            sound.Dispose();
            focusGuard.Stop();
            CompositionTarget.Rendering -= OnRendering;
            tick.Stop();
            gamepad.Stop();
            input.SaveTo(config);
            StopMediaSession();
            StopRemoteApi();
            StopPhoneRemote();
            StopSources();   // (the plugins' programs: Soulseek...)
            StopServers();
            client.Dispose();
            config.Save();
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AddTaskbarButtons(this);
        CrashLog.Mark("janela carregada");
        InitScreens();
        AttachEdgeFades();
        InitRomanization();
        InitMemoryTrim();
        Controls.MiniLyricsView.Scale = config.MiniLyricsScale;
        library.SetEditionOnly(config.VersionButtonsEditionOnly);
        LibraryService.AutoEditions = config.AutoEditions;
        library.SetBundles(config.BundleByVersion, config.BundleByMedia, config.BundleByFormat);
        library.SetAlbumSplit(config.AlbumSplit);   // (what tells same-named albums apart)
        library.SetCategory(config.LibraryCategory);
        HtpcPlayer.Screens.SelectionMark.Motion = config.SelectionMotion;   // the selections' motion, for the whole app   // the library opens on the category shown last
        InitMouse();
        InitAddons();
        InitSources();   // (music source plugins: Soulseek...)
        InitServers();   // (server plugins: the media server)
        _ = Task.Run(FileAssociations.EnsureAddonPackages);   // (.lyraplugin opens with this Lyra)
        InitVideo();
        InitMovies();

        // Com o mouse: clicar no nome do artista abre/fecha a biografia; clicar na tela "Tocando agora" com ela aberta fecha.
        ArtistText.Cursor = Cursors.Hand;
        ArtistText.MouseLeftButtonUp += (_, _) =>
        {
            if (bioOpen) CloseBio();
            else OpenBio();
        };
        NowPlayingPage.MouseLeftButtonUp += (_, e) =>
        {
            if (bioOpen && !ReferenceEquals(e.OriginalSource, ArtistText)) CloseBio();
        };
        ApplyTheme();
        BuildSettings();
        BuildControlsPage();
        lyricsOn = config.LyricsDefaultOn;   // opção: o Tocando agora abre com a letra ligada
        RefreshAll();
        ApplyStartScreen();
        ApplySpectrum();
        if (startHidden) SplashLayer.Visibility = Visibility.Collapsed;   // hidden in the tray: no splash screen
        else StartSplash();
        // ao abrir, a janela vem para a frente (sem precisar de alt+tab); de novo logo depois, caso algo roube o foco
        Dispatcher.BeginInvoke(new Action(() => { if (!startHidden && !MiniVisible && WindowState != WindowState.Minimized) ForceForeground(); }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Task.Delay(700).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { if (!startHidden && !IsActive && WindowState != WindowState.Minimized && !MiniVisible) ForceForeground(); })));
        if (config.SoundStartup && !startHidden) sound.Play(UiSound.Startup);

        if (!AppMode.Movies) client.Start();   // o Media Center não usa o MusicBee
        InitMediaSession();                      // what is playing, shared with Windows and other apps
        InitRemoteApi();                         // the control API for other apps (Game Bar widgets, scripts...)
        InitPhoneRemote();                       // the phone remote on the home network (off until turned on)
        gamepad.Mode = config.ControllerMode;
        gamepad.WindowActive = IsActive;
        gamepad.Start();
        tick.Tick += (_, _) => OnTick();
        tick.Start();
        // (the progress bar's smooth frame only while the window is seen: a hidden window keeps nothing ticking)
        IsVisibleChanged += (_, _) =>
        {
            CompositionTarget.Rendering -= OnRendering;
            if (IsVisible) CompositionTarget.Rendering += OnRendering;
        };
        if (IsVisible) CompositionTarget.Rendering += OnRendering;

        if (config.Fullscreen)
        {
            if (startHidden) pendingFullscreen = true;   // when the window is first shown
            else { config.Fullscreen = false; SetFullscreen(true); }
        }
        if (startHidden) Dispatcher.BeginInvoke(new Action(FinishHiddenStart), System.Windows.Threading.DispatcherPriority.Loaded);
        Focus();
        InitMini();
        if (!AppMode.Movies) _ = StartupAsync();
        ScheduleStandaloneSetup();
        ScheduleAutoBackups();
    }

    // ================================================================ MusicBee

    private async Task StartupAsync()
    {
        await Task.Delay(500); // deixa a janela terminar de aparecer
        if (client.WantsLocal) return;   // standalone: the app plays by itself (MusicBee is only opened to import its library)
        if (!config.LaunchMusicBee || MusicBeeLauncher.IsRunning()) return;

        string? exe = MusicBeeLauncher.FindExecutable(config.MusicBeePath);
        if (exe == null)
        {
            exe = BrowseForMusicBee(explain: true);
            if (exe == null) return;
        }

        config.MusicBeePath = exe;
        ShowToast(loc["status.launching"]);
        await MusicBeeLauncher.LaunchAsync(exe, config.LaunchMode);
        BeginFocusGuard();
    }

    /// <summary>Pede para o usuário apontar o MusicBee.exe (a configuração inicial quando não está no lugar padrão).</summary>
    private string? BrowseForMusicBee(bool explain)
    {
        if (explain)
        {
            MessageBoxResult answer = MessageBox.Show(this, loc["setup.message"], loc["setup.title"],
                MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK)
            {
                config.LaunchMusicBee = false; // não pergunta de novo; dá para reativar nas configurações
                return null;
            }
        }

        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = loc["setup.title"],
            Filter = "MusicBee.exe|MusicBee.exe|*.exe|*.exe",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            config.MusicBeePath = dialog.FileName;
            config.LaunchMusicBee = true;
            return dialog.FileName;
        }

        if (explain) config.LaunchMusicBee = false;
        return null;
    }

    // ================================================================ estado da janela

    // ---- opening hidden in the tray (--tray, or Settings › General › Start hidden in the tray): the window is made off screen
    //      (it has to load: everything starts with it), then hidden, with the tray icon to bring it back. No splash screen.
    private bool startHidden;
    private bool pendingFullscreen;
    private Rect hiddenRestore;
    private WindowState hiddenRestoreState;

    private static readonly string[] HiddenArgs = { "--tray", "--hidden", "--minimized", "--start-hidden", "--hide", "--hide-main" };

    private void PrepareHiddenStart()
    {
        string[] args = Environment.GetCommandLineArgs().Skip(1).Select(a => a.Trim().ToLowerInvariant()).ToArray();
        bool asked = args.Any(a => HiddenArgs.Contains(a));
        bool shown = args.Any(a => a is "--show" or "--show-main" or "--main" or "--main-here" or "--bring-main" or "--mini" or "--show-mini" or "--mini-here" or "--bring-mini" or "--mini-only" or "--toggle-mini" || a.StartsWith("--search"));
        startHidden = (asked || config.StartInTray) && !args.Any(a => a is "--show" or "--show-main" or "--main" or "--main-here" or "--bring-main");
        // opening in the desktop mode (asked, or the setting): the TV window stays hidden, no splash screen
        bool desktopAsked = args.Any(a => (a.StartsWith("--desktop") && !a.StartsWith("--desktop-look")) || a == "--show-desktop");
        bool desktopSetting = args.Length == 0 && (config.DesktopStart switch { "always" => true, "never" => false, _ => config.DesktopOnStart });
        if ((desktopAsked || desktopSetting) && config.DesktopSkipSplash && !args.Any(a => a is "--show" or "--show-main" or "--main" or "--main-here" or "--bring-main"))
        {
            startHidden = true;
            shown = false;
            asked = true;
            if (config.DesktopSmallSplash) ShowDesktopSplash();
        }
        if (!startHidden) return;
        if (shown && !asked) { startHidden = false; return; }   // the setting, but a mini player asked for: as before
        Rect work = SystemParameters.WorkArea;
        double left = double.IsNaN(Left) ? work.Left + (work.Width - Width) / 2 : Left;
        double top = double.IsNaN(Top) ? work.Top + (work.Height - Height) / 2 : Top;
        hiddenRestore = new Rect(left, top, Width, Height);
        hiddenRestoreState = WindowState;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowState = WindowState.Normal;
        Left = -32000;
        Top = -32000;
        ShowInTaskbar = false;
        ShowActivated = false;
        CrashLog.Mark("abrindo escondido na bandeja");
    }

    private void FinishHiddenStart()
    {
        Hide();
        Left = hiddenRestore.Left;
        Top = hiddenRestore.Top;
        WindowState = hiddenRestoreState;
        ShowInTaskbar = true;
        ShowActivated = true;
        EnsureTray();
        startHidden = false;
    }

    /// <summary>The window comes out of the tray for the first time: what waited for it (full screen).</summary>
    private void AfterShownFromTray()
    {
        if (!pendingFullscreen) return;
        pendingFullscreen = false;
        config.Fullscreen = false;
        SetFullscreen(true);
    }

    private void ApplySavedWindowState()
    {
        if (!config.RememberWindow || config.WindowWidth < 400 || config.WindowHeight < 250) return;

        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        bool visible = config.WindowLeft + config.WindowWidth > vl + 80 && config.WindowLeft < vl + vw - 80
                       && config.WindowTop + 60 > vt && config.WindowTop < vt + vh - 80;
        if (!visible) return; // monitor que não existe mais: usa a posição padrão

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = config.WindowLeft;
        Top = config.WindowTop;
        Width = config.WindowWidth;
        Height = config.WindowHeight;
        restoreBounds = new Rect(Left, Top, Width, Height);
        if (config.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SaveWindowState()
    {
        if (!config.RememberWindow)
        {
            config.Fullscreen = false;
            return;
        }

        Rect bounds;
        bool maximized;
        if (isFullscreen)
        {
            bounds = restoreBounds;
            maximized = restoreMaximized;
        }
        else
        {
            maximized = WindowState == WindowState.Maximized;
            bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        }

        config.WindowLeft = bounds.Left;
        config.WindowTop = bounds.Top;
        config.WindowWidth = bounds.Width;
        config.WindowHeight = bounds.Height;
        config.WindowMaximized = maximized;
    }

    // ================================================================ aparência

    private static SolidColorBrush Solid(string? hex) => new(ThemeService.ParseColor(hex, Colors.White));
    private static Color Col(string? hex) => ThemeService.ParseColor(hex, Colors.White);

    private static SolidColorBrush GlassBrush(double opacity) =>
        new(Color.FromArgb((byte)Math.Clamp(opacity * 255, 0, 255), 255, 255, 255));

    private static void AnimateColor(Brush? brush, Color to, int ms = 180)
    {
        if (brush is SolidColorBrush b && !b.IsFrozen)
            b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, Motion.TvMs(ms)));
    }

    private static void AnimateScale(FrameworkElement element, double to, int ms = 160)
    {
        if (element.RenderTransform is ScaleTransform scale && !scale.IsFrozen)
        {
            DoubleAnimation animation = new(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
    }

    /// <summary>Anima a cor do ícone. Só mexe no pincel LOCAL do ícone, nunca no herdado da janela.</summary>
    private static void SetIconColor(UiIcon icon, Color color)
    {
        if (icon.TargetColor == color) return;   // já está (ou indo para) esta cor: não reinicia a animação
        icon.TargetColor = color;

        if (icon.ReadLocalValue(Control.ForegroundProperty) is SolidColorBrush brush && !brush.IsFrozen)
            AnimateColor(brush, color, 160);
        else
            icon.Foreground = new SolidColorBrush(color);
    }

    private static void FadeVisibility(FrameworkElement element, bool visible)
    {
        // Sem este "já está assim", cada chamada reiniciava o fade (a letra piscava e sumia por um instante).
        if (element.Tag is bool current && current == visible) return;
        element.Tag = visible;

        if (visible)
        {
            element.Visibility = Visibility.Visible;
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(260)));
        }
        else
        {
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(180));
            fade.Completed += (_, _) => { if (element.Tag is bool b && !b) element.Visibility = Visibility.Collapsed; };
            element.BeginAnimation(OpacityProperty, fade);
        }
    }

    /// <summary>Mostra/esconde um bloco "deslizando": a altura encolhe e o resto do painel acompanha suavemente.</summary>
    private static void CollapseAnimated(FrameworkElement element, bool show)
    {
        if (element.Tag is bool current && current == show) return;
        element.Tag = show;

        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        if (show)
        {
            element.BeginAnimation(FrameworkElement.MaxHeightProperty, null);
            element.MaxHeight = double.PositiveInfinity;
            element.Visibility = Visibility.Visible;

            // Altura natural do bloco, para animar de 0 até ela.
            element.Measure(new Size(element.ActualWidth > 0 ? element.ActualWidth : 600, double.PositiveInfinity));
            double target = element.DesiredSize.Height;
            if (target <= 0.5)
            {
                element.BeginAnimation(OpacityProperty, null);
                element.Opacity = 1;
                return;
            }

            DoubleAnimation grow = new(0, target, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease };
            grow.Completed += (_, _) =>
            {
                if (element.Tag is bool b && b)
                {
                    element.BeginAnimation(FrameworkElement.MaxHeightProperty, null); // volta ao tamanho natural
                    element.MaxHeight = double.PositiveInfinity;
                }
            };
            element.BeginAnimation(FrameworkElement.MaxHeightProperty, grow);
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(260)));
        }
        else
        {
            double from = element.ActualHeight;
            if (element.Visibility != Visibility.Visible || from <= 0.5)
            {
                element.Visibility = Visibility.Collapsed;
                return;
            }

            DoubleAnimation shrink = new(from, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
            shrink.Completed += (_, _) => { if (element.Tag is bool b && !b) element.Visibility = Visibility.Collapsed; };
            element.BeginAnimation(FrameworkElement.MaxHeightProperty, shrink);
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, Motion.TvMs(180)));
        }
    }

    private void ApplyTheme()
    {
        ColorsDef c = T.Colors;
        FontsDef f = T.Fonts;
        GlassDef g = T.Glass;
        LayoutDef lay = T.Layout;

        UiIcon.Resolver = themes.BuildIcons(theme, config.IconPack);
        ButtonGlyph.Monochrome = config.ButtonColors == "mono";

        cText = Col(c.Text);
        cDim = Col(c.TextDim);
        cSecondary = Col(c.TextSecondary);
        cFavorite = Col(c.Favorite);

        FontFamily = ThemeService.MakeFont(f.Family, theme.Folder);
        Foreground = Solid(c.Text);

        ArtistText.FontSize = f.ArtistSize;
        ArtistText.Foreground = Solid(c.TextSecondary);
        TitleText.BeginAnimation(TextBlock.FontSizeProperty, null);
        TitleText.FontSize = f.TitleSize;
        titleCompact = null;   // recalcula o tamanho compacto com o novo tema
        TitleText.FontFamily = ThemeService.MakeFont(string.IsNullOrWhiteSpace(f.TitleFamily) ? f.Family : f.TitleFamily, theme.Folder);
        AlbumText.Foreground = Solid(c.TextSecondary);
        AlbumText.FontSize = f.AlbumSize;
        ElapsedText.Foreground = Solid(c.TextDim);
        RemainingText.Foreground = Solid(c.TextDim);
        VolumeText.Foreground = Solid(c.TextDim);
        StatusText.Foreground = Solid(c.TextDim);
        SettingsTitle.Foreground = Solid(c.Text);
        ControlsTitle.Foreground = Solid(c.Text);
        RateTitle.Foreground = Solid(c.Text);
        RateTrackText.Foreground = Solid(c.TextSecondary);
        RateValue.Foreground = Solid(c.TextSecondary);
        LoveText.Foreground = Solid(c.Text);

        Brush trackBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        ProgressTrack.Background = trackBrush;
        VolumeTrack.Background = trackBrush;
        ProgressFill.Background = accentBrush;
        ProgressThumb.Background = accentBrush;
        VolumeFill.Background = accentBrush;

        // Vidro (estilo Metro: cantos retos por padrão)
        Brush border = GlassBrush(g.BorderOpacity);
        CornerRadius radius = new(g.CornerRadius);
        Brush popupFill = new SolidColorBrush(Color.FromArgb(0xE8, 0x14, 0x14, 0x18));

        InfoPanel.Background = GlassBrush(g.Opacity);
        InfoPanel.BorderBrush = border;
        InfoPanel.CornerRadius = radius;
        foreach (Border popup in new[] { RatePopup, LovePopup, BioPanel })
        {
            popup.Background = popupFill;
            popup.BorderBrush = border;
            popup.CornerRadius = radius;
        }
        CoverFrame.BorderBrush = g.CoverBorder ? border : Brushes.Transparent;

        // Disposição: capa à esquerda ou à direita
        int size = Math.Clamp(lay.CoverSize, 240, 600);
        CoverFrame.Width = size;
        CoverFrame.Height = size;
        bool coverRight = lay.CoverSide.Equals("right", StringComparison.OrdinalIgnoreCase);
        Col0.Width = coverRight ? new GridLength(1, GridUnitType.Star) : new GridLength(size);
        Col2.Width = coverRight ? new GridLength(size) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(CoverFrame, coverRight ? 2 : 0);
        Grid.SetColumn(InfoPanel, coverRight ? 0 : 2);

        ApplyCover();
        ApplyBars();
        BuildControls();
        UpdateAccent();
        ApplyBackground();
        ConfigureLyrics();
    
        ApplyFonts();
        ApplyEffects();
        ApplyHintBar();
        ApplySoundConfig();
        ApplyEdgeFade();
    }

    // ================================================================ efeitos do tema (brilhos e reflexo)

    private SparkleView? sparkleShown;

    /// <summary>Liga ou desliga os brilhos e o reflexo do título conforme o tema e a opção do usuário.</summary>
    private void ApplyEffects()
    {
        EffectsDef fx = T.Effects;
        SparkleView.Amount = config.SparkleAmount;   // how many of them (Settings › Look)
        // the animations, each mode's own (Settings › Look › Animations; the mini player's own switch)
        Motion.Tv = config.TvAnimations;
        Motion.Desktop = config.DesktopAnimations;
        Motion.Mini = config.MiniAnimations;

        SparkleBack.Stop();
        SparkleFront.Stop();
        SparkleBack.Visibility = Visibility.Collapsed;
        SparkleFront.Visibility = Visibility.Collapsed;
        sparkleShown = null;

        if (config.Sparkles ?? fx.Sparkles)
        {
            SparkleView view = fx.SparkleLayer.Equals("back", StringComparison.OrdinalIgnoreCase) ? SparkleBack : SparkleFront;
            view.Configure(fx.SparkleCount, SparkleColor(fx), fx.SparkleSize, fx.SparkleSpeed, fx.SparkleOpacity, config.SparkleStyle ?? fx.SparkleStyle);
            view.Visibility = Visibility.Visible;
            view.Start();
            sparkleShown = view;
        }
        ApplyMiniSparkles();
        desktopWindow?.ApplyEffects();

        if (fx.ShimmerTitle)
        {
            // O reflexo é um tom mais claro da própria cor do título
            Color light = Color.FromRgb((byte)Math.Min(255, cText.R + 70), (byte)Math.Min(255, cText.G + 70), (byte)Math.Min(255, cText.B + 70));
            Shimmer.Apply(TitleText, cText, Colors.White.Equals(cText) ? Color.FromRgb(255, 236, 190) : light);
        }
        else
        {
            Shimmer.Remove(TitleText);
        }
    }

    /// <summary>The mini player's particles: the same as the main window's, when Mini player › Particles is on.</summary>
    private void ApplyMiniSparkles()
    {
        if (miniWindow == null) return;
        EffectsDef fx = T.Effects;
        bool on = config.MiniParticles && (config.Sparkles ?? fx.Sparkles);
        // the mini player can have its own kind of particle (Settings › Mini player › Particles), else the main window's
        string style = config.MiniSparkleStyle is { Length: > 0 } own ? own : config.SparkleStyle ?? fx.SparkleStyle;
        miniWindow.SetSparkles(on, fx.SparkleCount, SparkleColor(fx), fx.SparkleSize, fx.SparkleSpeed, fx.SparkleOpacity,
            style, fx.SparkleLayer.Equals("back", StringComparison.OrdinalIgnoreCase));
    }

    private Color SparkleColor(EffectsDef fx) => fx.SparkleColor.ToLowerInvariant() switch
    {
        "accent" => accent,
        "white" => Colors.White,
        _ => Col(fx.SparkleColor),
    };

    /// <summary>Cantos arredondados da capa (opção nas configurações; se não definida, vale o tema).</summary>
    private void ApplyCover()
    {
        double radius = config.CoverRadius ?? T.Glass.CornerRadius;
        CoverFrame.CornerRadius = new CornerRadius(radius);

        double side = CoverFrame.Width - 2;
        if (CoverFrame.Child is FrameworkElement inner)
        {
            double inside = Math.Max(0, radius - 1);
            inner.Clip = new RectangleGeometry(new Rect(0, 0, side, side), inside, inside);
        }
    }

    /// <summary>Barras de progresso e volume com pontas arredondadas ou retas.</summary>
    private void ApplyBars()
    {
        bool round = config.RoundBars ?? T.Layout.RoundBars;
        const double height = 6;
        double r = round ? height / 2 : 0;

        foreach (Border bar in new[] { ProgressTrack, ProgressFill, VolumeTrack, VolumeFill })
        {
            bar.Height = height;
            bar.CornerRadius = new CornerRadius(r);
        }

        // Redondo: bolinha. Reto: uma barrinha vertical em pé, como um "I".
        if (round)
        {
            ProgressThumb.Width = 16;
            ProgressThumb.Height = 16;
            ProgressThumb.CornerRadius = new CornerRadius(8);
        }
        else
        {
            ProgressThumb.Width = 6;
            ProgressThumb.Height = 22;
            ProgressThumb.CornerRadius = new CornerRadius(0);
        }

        lastProgressWidth = -1; // força reposicionar a alça com o novo tamanho
    }

    private Border MakeHost(FrameworkElement child, double width, double height, double radius, Thickness margin) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = new CornerRadius(radius),
        BorderThickness = new Thickness(2),
        BorderBrush = new SolidColorBrush(Colors.Transparent),
        Background = new SolidColorBrush(Colors.Transparent),
        Margin = margin,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Cursor = Cursors.Hand,
        RenderTransformOrigin = new Point(0.5, 0.5),
        RenderTransform = new ScaleTransform(1, 1),
        Child = child,
    };

    private void BuildControls()
    {
        double cs = T.Layout.ControlSize;

        // Botões: letra · shuffle · anterior · play · próxima · repetir · favorito
        ControlsGrid.Children.Clear();
        buttonHosts.Clear();

        List<string> kinds = new() { "lyrics", "shuffle", "prev", "play", "next", "repeat", "favorite_off" };
        if (VideoInBackground || (config.NowPlayingVideoButton && AnyVideoAction())) kinds.Add("video");   // the background video: full screen
        for (int i = 0; i < kinds.Count; i++)
        {
            int index = i;
            bool main = i == 3;

            UiIcon icon = new(kinds[i], main ? cs * 1.3 : cs);
            double side = main ? T.Layout.PlayButtonSize : T.Layout.ControlButtonSize;
            double gap = Math.Max(0, T.Layout.ControlSpacing) / 2.0;
            Border host = MakeHost(icon, side, side, main ? side / 2 : 8, new Thickness(gap, 6, gap, 6));
            host.MouseLeftButtonUp += (_, _) => ActivateButton(index);
            host.MouseEnter += (_, _) =>
            {
                AnimateColor(host.Background, Color.FromArgb(0x22, 255, 255, 255));
                AnimateScale(host, 1.08);
            };
            host.MouseLeave += (_, _) =>
            {
                AnimateColor(host.Background, Colors.Transparent);
                AnimateScale(host, 1.0);
            };

            ControlsGrid.Children.Add(host);
            buttonHosts.Add(host);

            switch (i)
            {
                case 0: lyricsIcon = icon; break;
                case 1: shuffleIcon = icon; break;
                case 3: playIcon = icon; break;
                case 5: repeatIcon = icon; break;
                case 6: favoriteIcon = icon; break;
            }
        }

        // Estrelas inline
        StarsPanel.Children.Clear();
        starHosts.Clear();
        starIcons.Clear();
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            HalfStar star = new(26);
            Border host = MakeHost(star, 44, 40, 6, new Thickness(2, 0, 2, 0));
            host.MouseLeftButtonUp += (_, e) => SetRating(HalvesAt(host, e, index));
            StarsPanel.Children.Add(host);
            starHosts.Add(host);
            starIcons.Add(star);
        }

        // Estrelas do pop-up de nota (maiores)
        RateStars.Children.Clear();
        rateHosts.Clear();
        rateIcons.Clear();

        // Opção extra "banir": fica à esquerda das estrelas e se alcança apertando ← depois de "sem nota"
        rateBanIcon = new UiIcon("ban", 40);
        rateBanHost = MakeHost(rateBanIcon, 70, 66, 8, new Thickness(4, 0, 26, 0));
        rateBanHost.MouseLeftButtonUp += (_, _) =>
        {
            ratePreview = -1;
            RefreshRatePopup();
            CloseRatePopup(apply: true);
        };
        RateStars.Children.Add(rateBanHost);
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            HalfStar star = new(46);
            Border host = MakeHost(star, 70, 66, 8, new Thickness(4, 0, 4, 0));
            host.MouseLeftButtonUp += (_, e) =>
            {
                ratePreview = HalvesAt(host, e, index);
                RefreshRatePopup();
                CloseRatePopup(apply: true);
            };
            RateStars.Children.Add(host);
            rateHosts.Add(host);
            rateIcons.Add(star);
        }

        volumeIcon = new UiIcon("volume", 24);
        VolumeIconHost.Content = volumeIcon;
        VolumeTrackHost.Background = new SolidColorBrush(Colors.Transparent);

        loveIcon = new UiIcon("favorite", 64);
        LoveIconHost.Content = loveIcon;

        // Pop-up de nota: estrelas do álbum e o coração de "favoritar o álbum"
        RateAlbumStars.Children.Clear();
        rateAlbumHosts.Clear();
        rateAlbumIcons.Clear();
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            HalfStar star = new(40);
            Border host = MakeHost(star, 60, 56, 8, new Thickness(3, 0, 3, 0));
            host.MouseLeftButtonUp += (_, e) =>
            {
                rateRow = rateRows.IndexOf("album");
                albumPreview = HalvesAt(host, e, index);
                RefreshRatePopup();
                CloseRatePopup(apply: true);
            };
            RateAlbumStars.Children.Add(host);
            rateAlbumHosts.Add(host);
            rateAlbumIcons.Add(star);
        }
        rateHeartIcon = new UiIcon("favorite_off", 40);
        rateHeartHost = MakeHost(rateHeartIcon, 70, 66, 8, new Thickness(26, 0, 4, 0));
        rateHeartHost.MouseLeftButtonUp += (_, _) =>
        {
            heartPreview = !heartPreview;
            RefreshRatePopup();
        };
    }

    private void UpdateAccent()
    {
        ImageStats? shownStats = videoStats ?? stats;   // a video open: its poster's colors
        Color fallback = Col(T.Colors.FallbackAccent);
        if (shownStats == null)
            accent = fallback;
        else if (config.AccentFromAlbum)
            accent = ColorTools.Pastel(shownStats.Accent);   // a cor da capa, só que mais suave e clara (pastel), em qualquer tema
        else
            accent = T.Colors.Accent.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? shownStats.Accent
                : ThemeService.ParseColor(T.Colors.Accent, fallback);

        // the opposite color of the wheel, for the whole interface (Settings › Theme)
        if (config.DesktopHighlightComplement && shownStats != null)
        {
            var (h, s, l) = ColorTools.ToHsl(accent);
            if (s > 0.08) accent = ColorTools.FromHsl((h + 0.5) % 1.0, s, l);
        }
        AnimateColor(accentBrush, accent, 400);

        screenTheme = MakeScreenTheme();
        if (spectrumView != null) spectrumView.Accent = accent;
        if (sparkleShown != null && T.Effects.SparkleColor.Equals("accent", StringComparison.OrdinalIgnoreCase)) sparkleShown.SetColor(accent);   // os brilhos acompanham a cor da capa
        if (page != ScreenId.NowPlaying) CurrentPage()?.Restyle();
    }

    private void ApplyBackground()
    {
        BackgroundDef b = T.Background;
        string mode = BackgroundMode();
        bool artistMode = mode == "artist";
        bool imageMode = mode == "blur" || artistMode;
        double luminance = ThemeStats?.Luminance ?? 0.5;
        double dim;

        BgImage.Visibility = imageMode ? Visibility.Visible : Visibility.Collapsed;
        BgColors.Visibility = imageMode ? Visibility.Collapsed : Visibility.Visible;

        // Saiu do modo "artista": larga as fotos e volta à capa desfocada
        if (!artistMode && artistFrames.Count > 0)
        {
            artistTimer.Stop();
            artistFrames.Clear();
            artistBackgroundName = null; artistWithoutPhotos = null;
            blurBuiltRadius = -1;
        }

        if (imageMode)
        {
            BgImage.Effect = null; // a imagem já chega desfocada (RebuildBlur)
            BgImage.RenderTransformOrigin = new Point(0.5, 0.5);
            BgImage.RenderTransform = new ScaleTransform(b.Scale, b.Scale);

            if (artistMode)
            {
                RefreshArtistBackground();            // busca as fotos do artista (assíncrono)
                if (ArtistFramesActive) luminance = artistFrames[artistFrameIndex % artistFrames.Count].Luminance;
                else RebuildBlur();                   // até as fotos chegarem (ou se não houver), a capa desfocada
            }
            else
            {
                RebuildBlur();
            }

            // Escurecimento adaptativo: imagem clara escurece mais, escura menos.
            dim = b.DimMin + (b.DimMax - b.DimMin) * luminance;
        }
        else if (mode == "colors")
        {
            if (ThemeStats is ImageStats shown) BgColors.SetBrush(ColorsBrush(shown.Palette, b.ColorsDarken));
            else BgColors.SetBrush(Solid(b.SolidColor));
            dim = b.ColorsDim;
        }
        else
        {
            BgColors.SetBrush(Solid(b.SolidColor));
            dim = 0;
        }

        dim = Math.Clamp(dim + config.DimBoost, 0, 0.95);
        DimLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(dim, Motion.TvMs(500)));
    }

    /// <summary>Refaz o desfoque (em segundo plano) quando a intensidade muda; a imagem pronta só é trocada no fim.</summary>
    private async void RebuildBlur()
    {
        if (ThemeBlur == null) return;

        int radius = config.BlurRadius ?? T.Background.BlurRadius;
        if (radius == blurBuiltRadius) return;
        blurBuiltRadius = radius;

        int version = ++blurVersion;
        BlurSource source = ThemeBlur;
        try
        {
            ImageSource blurred = await Task.Run(() => ImageTools.Blur(source, radius));
            if (version == blurVersion && !ArtistFramesActive) BgImage.Source = blurred;
        }
        catch
        {
            // mantém a imagem anterior
        }
    }

    // (the "Album colors" background: soft glows of the cover's colors, or the straight gradient — Settings › Appearance)
    private static Brush ColorsBrush(Color[] palette, double darken) => ColorScape.Make(palette, darken);

    private void ConfigureLyrics()
    {
        FontsDef f = T.Fonts;
        double size = f.LyricsSize * config.LyricsScale;

        // Linhas fora de foco: o texto do tema com a opacidade escolhida
        Color textColor = ThemeService.ParseColor(T.Colors.Text, Colors.White);
        byte unfocused = (byte)Math.Round(Math.Clamp(config.LyricsUnfocusedOpacity, 0.1, 1.0) * 255);
        Brush dim = new SolidColorBrush(Color.FromArgb(unfocused, textColor.R, textColor.G, textColor.B));

        // Linha atual: cor do texto, cor da interface (a da capa, que muda a cada música) ou uma cor escolhida
        Brush accentFill = new SolidColorBrush(accent);
        Brush text = config.LyricsHighlight switch
        {
            "text" => Solid(T.Colors.Text),
            "accent" => accentBrush,
            string hex => new SolidColorBrush(ThemeService.ParseColor(hex, textColor)),
        };

        // "theme" segue o tema; "left", "center" e "right" forçam o alinhamento
        string alignName = config.LyricsAlign == "theme" ? f.LyricsAlign.ToLowerInvariant() : config.LyricsAlign;
        TextAlignment align = alignName switch
        {
            "center" => TextAlignment.Center,
            "right" => TextAlignment.Right,
            _ => TextAlignment.Left,
        };
        LyricsStyle style = config.LyricsStyle.Equals("focus", StringComparison.OrdinalIgnoreCase)
            ? LyricsStyle.Focus
            : LyricsStyle.Scroll;

        FontFamily font = string.IsNullOrWhiteSpace(config.LyricsFont) ? FontFamily : FontCatalog.Resolve(config.LyricsFont);
        LyricsPanel.NoAutoScroll = config.LyricsNoAutoScroll;
        LyricsPanel.Configure(style, size, font, text, dim, accentFill, align, config.LyricsItalic, config.LyricsBoldCurrent);
        LyricsPanel.SetDocument(lyrics, loc["np.no_lyrics"]);
        UpdateLyricsVisibility();
    }

    /// <summary>Letra e blocos extras (estrelas, volume) entram e saem deslizando.</summary>
    private void UpdateLyricsVisibility()
    {
        bool hideExtras = lyricsOn && config.LyricsHidesExtras;

        // O que existe é decidido nas configurações; se a letra pede espaço, o bloco todo recolhe.
        StarsPanel.Visibility = config.RatingMode == "inline" ? Visibility.Visible : Visibility.Collapsed;
        VolumeRow.Visibility = config.ShowVolume ? Visibility.Visible : Visibility.Collapsed;
        bool anyExtras = config.RatingMode == "inline" || config.ShowVolume;

        FadeVisibility(LyricsPanel, lyricsOn);
        CollapseAnimated(ExtrasPanel, anyExtras && !hideExtras);
        UpdateTitleCompact();

    }

    /// <summary>Com a letra aberta, o título encolhe e fica numa linha só (mais espaço para a letra).</summary>
    private void UpdateTitleCompact()
    {
        bool compact = lyricsOn && config.LyricsHidesExtras;
        if (titleCompact == compact) return;
        titleCompact = compact;

        double full = T.Fonts.TitleSize;
        double target = compact ? Math.Max(22, full * 0.58) : full;
        int version = ++titleVersion;

        TitleText.TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap;

        DoubleAnimation animation = new(target, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        animation.Completed += (_, _) =>
        {
            if (version != titleVersion) return;
            TitleText.BeginAnimation(TextBlock.FontSizeProperty, null); // solta a animação (senão ela "prende" o valor)
            TitleText.FontSize = target;
        };
        TitleText.BeginAnimation(TextBlock.FontSizeProperty, animation);
    }

    // ================================================================ mensagens do plugin

    private void OnConnection(bool isConnected)
    {
        CrashLog.Mark(isConnected ? "conectado ao MusicBee" : "desconectado do MusicBee");
        connected = isConnected;
        WatchPluginHello(isConnected);
        if (isConnected) library.ConnectionEstablished();
        // the library starts loading as soon as there's something to load it from (not when a screen first wants it)
        if (isConnected && !AppMode.Movies) library.EnsureLoaded(client);
        if (isConnected && client.IsLocal && config.EqEnabled) SendEq();   // (the app's own player starts without it)
        else library.ConnectionLost();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (connected || AppMode.Movies) { StatusText.Text = ""; return; }   // Media Center has no MusicBee to wait for

        if (config.Invalid) StatusText.Text = loc.Format("status.config_error", AppConfig.ConfigPath);
        else if (string.IsNullOrEmpty(config.Token)) StatusText.Text = loc["status.waiting"];
        else StatusText.Text = loc["status.connecting"];
    }

    private void OnMessage(JsonElement m)
    {
        if (StreamHoldsMessage(m)) return;   // (a streaming service's tab is the one playing: MainWindow.Streaming.cs)
        PhoneReplyArrived(m);   // an answer a phone remote waits for (MainWindow.PhoneRemote.cs)
        switch (m.Str("type"))
        {
            case "state":
                {
                    System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
                    string? previousUrl = state.Track?.Url;
                    TrackInfo? previousTrack = state.Track;
                    bool wasPlaying = state.IsPlaying;
                    double keepVolume = state.Volume;
                    state.ApplyState(m);
                    if (!wasPlaying && state.IsPlaying) OnMusicStarted();   // music and a video never play together
                    UpdateMediaSession();
                    RefreshTaskbarButtons();
                    PushRemoteState(force: false);
                    if (volumeTimer.IsEnabled) state.Volume = keepVolume;   // não deixa o estado do servidor brigar com a rampa
                    bool trackChanged = state.Track?.Url != previousUrl;
                    if (trackChanged) OnTrackChanged();
                    ListeningState(previousTrack, wasPlaying);
                    // (the song's texts only when the song or its details changed: every state message — a pause, the
                    // volume, the position — redid them, several times a second while songs were being picked)
                    if (trackChanged || !Equals(previousTrack, state.Track)) RefreshTrackText();
                    RefreshControls();
                    RefreshProgress();
                    RefreshVolume();
                    RefreshStars();
                    if (ratePopupOpen) RefreshRatePopup();
                    AfterState(trackChanged);
                    if (took.ElapsedMilliseconds > 120) CrashLog.Mark($"slow: state message took {took.ElapsedMilliseconds} ms (song changed: {trackChanged})");
                    break;
                }
            case "position":
                state.ApplyPosition(m);
                RefreshProgress();
                break;
            case "artwork":
                _ = SetArtworkAsync(m.Str("data"));
                OnArtworkForSession(m.Str("data"));
                OnArtworkForRemote(m.Str("data"));
                break;
            case "lyrics":
                OnLyrics(m);
                break;
            case "tracks":
                library.OnTracks(m);
                break;
            case "cover":
                covers.OnCoverMessage(m);
                break;
            case "playlists":
                OnPlaylistsMessage(m);
                break;
            case "playlist_tracks":
                OnPlaylistTracksMessage(m);
                break;
            case "playlist_changed":
                libraryScreen.OnPlaylistChanged(m.Str("url"));
                desktopWindow?.OnPlaylistChanged(m.Str("url"));
                break;
            case "queue":
                OnQueueMessage(m);
                break;
            case "queue_move_result":
                OnQueueMoveResult(m);
                break;
            case "artist_picture":
                OnArtistPictureMessage(m);
                break;
            case "track_lengths":
                if (m.Obj("lengths") is JsonElement lengths && library.ApplyLengths(lengths) > 0) libraryScreen.PlayingChanged();
                break;
            case "hello":
                OnPluginHello(m);
                break;
            default:
                if (!OnLocalMessage(m.Str("type"), m))   // only the app's own engine sends these
                    OnTagMessage(m.Str("type"), m);   // edição de tags, capas e desfazer
                break;
            case "event":
                OnEventMessage(m.Str("name"));
                break;
            case "ack":
                // O plugin recusou o comando (ex.: MusicBee não aceitou o repeat ou o favorito):
                // avisa na tela e pede o estado real, desfazendo qualquer mudança otimista.
                if (!m.Bool("ok") && ToolsAckFailed(m.Str("cmd") ?? "", m.Str("error") ?? "")) break;   // the tag tools say it their way
                if (!m.Bool("ok") && m.Str("cmd") != "get_lyrics" && m.Str("cmd") != "get_cover")
                {
                    ShowToast(loc.Format("toast.command_failed", m.Str("cmd") ?? "?", m.Str("error") ?? "?"));
                    client.Send(new { cmd = "get_state" });
                }
                break;
            case "quick_edit_done":
                if (m.Arr("failed").Any()) client.Send(new { cmd = "get_state" });
                break;
        }
    }

    private void OnTrackChanged()
    {
        lyrics = null;
        shownFavorite = null;   // não "pula" o coração só porque a faixa mudou
        shownRating = -1;
        LyricsPanel.SetDocument(null, loc["np.no_lyrics"]);
        RequestLyrics();
        EqForTrack();
    }

    private void RequestLyrics()
    {
        if (state.Track != null) client.Send(new { cmd = "get_lyrics", url = state.Track.Url });
    }

    private void OnLyrics(JsonElement m)
    {
        if (m.Str("url") != state.Track?.Url) return;
        CrashLog.Mark("letra: recebida");

        List<(string Source, string Text)> candidates = new();
        foreach (JsonElement c in m.Arr("candidates"))
            candidates.Add((c.Str("source") ?? "", c.Str("text") ?? ""));

        lyrics = LyricsParser.ParseBest(candidates);
        LyricsRoman.UseSong(state.Track?.Url, lyrics);   // (its saved romanization, song.romanized.lrc)
        LyricsPanel.SetDocument(lyrics, loc["np.no_lyrics"]);
        LyricsPanel.RefreshRoman();
        RefreshControls();
        // the phone remote shows them too (lyrics downloaded for a song that had none come this way)
        phoneServer?.Broadcast("lyrics", JsonSerializer.Serialize(new { url = state.Track?.Url ?? "" }));
    }

    private async Task SetArtworkAsync(string? base64)
    {
        int version = ++artVersion;
        lastArtworkBase64 = base64;

        if (string.IsNullOrEmpty(base64))
        {
            ShowArtwork(null, null, null, null, 0);
            return;
        }

        int radius = config.BlurRadius ?? T.Background.BlurRadius;
        try
        {
            // Decodificar, analisar e desfocar a capa tudo fora da thread da interface.
            var result = await Task.Run(() =>
            {
                byte[] bytes = Convert.FromBase64String(base64);
                System.Windows.Media.Imaging.BitmapImage fullImage = ImageTools.Decode(bytes, 1000);
                System.Windows.Media.Imaging.BitmapImage small = ImageTools.Decode(bytes, 256);
                BlurSource source = ImageTools.ToBlurSource(small);
                System.Windows.Media.Imaging.BitmapSource blurred = ImageTools.Blur(source, radius);
                ImageStats imageStats = ImageTools.Analyze(small);
                return (fullImage, source, blurred, imageStats);
            });

            if (version != artVersion) return; // chegou uma capa mais nova
            ShowArtwork(result.fullImage, result.source, result.blurred, result.imageStats, radius);
        }
        catch
        {
            ShowArtwork(null, null, null, null, 0);
        }
    }

    private void ShowArtwork(ImageSource? full, BlurSource? source, ImageSource? blurred, ImageStats? newStats, int radius)
    {
        stats = newStats;
        blurSource = source;
        blurBuiltRadius = source == null ? -1 : radius;

        Cover.Source = full;
        SaveSplashCover(full);
        if (config.SplashBackground == "artist") _ = SaveSplashArtistAsync(state.Track?.Artist);
        menuScreen?.PlayingChanged();   // o cartão do menu mostra a capa nova
        if (!ArtistFramesActive && !videoTheme) BgImage.Source = blurred;   // (a video open: its cover stays the background)
        if (videoTheme) blurBuiltRadius = config.BlurRadius ?? T.Background.BlurRadius;   // ApplyBackground must not blur the song's over it
        UpdateAccent();
        ApplyBackground();

        // Só a cor de destaque muda: NÃO reconstrói a letra (reconstruir zerava a rolagem e reiniciava o fade).
        LyricsPanel.SetAccent(new SolidColorBrush(accent));

        RefreshControls();
        RefreshStars();
        UpdateFocus();
    }

    // ================================================================ atualização da tela

    private void RefreshAll()
    {
        RefreshTrackText();
        RefreshControls();
        RefreshProgress();
        RefreshVolume();
        RefreshStars();
        UpdateLyricsVisibility();
        UpdateFocus();
        UpdateStatus();
        RefreshSettings();
        RefreshControlsPage();
        RefreshHints();
    }

    private void RefreshTrackText()
    {
        TrackInfo? t = NpTrack;
        CrashLog.Mark("faixa: " + (t?.Artist ?? "-") + " - " + (t?.Title ?? "-"));
        if (t == null)
        {
            ArtistText.Text = "";
            TitleText.Text = loc["np.nothing"];
            AlbumText.Text = "";
            return;
        }

        string artist = string.IsNullOrWhiteSpace(t.Artist) ? loc["np.unknown_artist"] : t.Artist;
        string title = string.IsNullOrWhiteSpace(t.Title) ? Path.GetFileNameWithoutExtension(t.Url) : t.Title;

        // Nome + romanização (menor e mais apagada) ao lado, se ligada para o Tocando agora
        bool upper = T.Fonts.ArtistUppercase;
        NameText.Set(ArtistText, upper ? artist.ToUpperInvariant() : artist, RomanPlace.NowPlaying, this, 0.8, upper, source: artist);
        NameText.Set(TitleText, t.Banned ? "⊘ " + title : title, RomanPlace.NowPlaying, this, 0.5);
        // classical: the work and its part ("St Matthew Passion  ·  Part One") in the album's place
        string workLine = library.WorkLineOf(t.Url);
        NameText.Set(AlbumText, workLine.Length > 0 ? workLine : t.Album, RomanPlace.NowPlaying, this, 0.8);
    }

    private void RefreshControls()
    {
        if (playIcon == null) return;

        Color on = accent;
        Color off = cDim;
        Color normal = cText;

        playIcon.SetKind(NpPlaying ? "pause" : "play");
        foreach (int i in new[] { 2, 3, 4 }) SetIconColor((UiIcon)buttonHosts[i].Child, normal);

        SetIconColor(shuffleIcon, state.Shuffle ? on : off);
        repeatIcon.SetKind(state.Repeat == "one" ? "repeat_one" : "repeat");
        SetIconColor(repeatIcon, state.Repeat == "none" ? off : on);
        SetIconColor(lyricsIcon, lyricsOn ? on : (lyrics != null ? normal : off));

        // Favorito em tempo real: o coração muda de cor e "pula" quando o valor muda (aqui ou no MusicBee)
        bool favorite = state.Track?.Favorite == true;
        favoriteIcon.SetKind(favorite ? "favorite" : "favorite_off");
        SetIconColor(favoriteIcon, favorite ? HeartColor() : normal);
        if (shownFavorite is bool previous && previous != favorite) favoriteIcon.Pulse();
        shownFavorite = favorite;
    }

    /// <summary>A nota da faixa em meios pontos (0 a 10): o MusicBee aceita 0,5 a 5 de meio em meio.</summary>
    private int CurrentRating()
    {
        double.TryParse(state.Track?.Rating, NumberStyles.Float, CultureInfo.InvariantCulture, out double rating);
        return Math.Clamp((int)Math.Round(rating * 2), 0, 10);
    }

    /// <summary>Clique numa estrela: a metade esquerda é meio ponto, a direita é o ponto inteiro.</summary>
    private static int HalvesAt(FrameworkElement host, System.Windows.Input.MouseButtonEventArgs e, int index)
    {
        bool left = host.ActualWidth > 0 && e.GetPosition(host).X < host.ActualWidth / 2;
        return index * 2 + (left ? 1 : 2);
    }

    private static string RatingText(int halves) => (halves / 2.0).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>Cor dos corações pela opção: do tema, do álbum (destaque) ou branco.</summary>
    private Color HeartColor() => HeartStyle.Resolve(config, cFavorite, accent);

    private void RefreshStars()
    {
        int full = CurrentRating();
        Color on = accent;
        Color off = cDim;

        for (int i = 0; i < starIcons.Count; i++) starIcons[i].Set(Math.Clamp(full - i * 2, 0, 2), on, off);

        // Nota em tempo real: a estrela que acabou de acender "pula"
        if (shownRating >= 0 && shownRating != full && full > 0) starIcons[(full - 1) / 2].Pulse();
        shownRating = full;
    }

    /// <summary>Textos de tempo (10x por segundo).</summary>
    private void RefreshProgress()
    {
        double duration = NpDuration;
        double position = NpPosition;
        if (duration > 0) position = Math.Min(position, duration);

        ElapsedText.Text = FormatTime(position);
        RemainingText.Text = duration > 0 ? "-" + FormatTime(duration - position) : "";
    }

    /// <summary>Barra e bolinha do progresso, a cada quadro (60 fps), para o movimento ser contínuo.</summary>
    private void UpdateProgressVisual()
    {
        double duration = NpDuration;
        double ratio = duration > 0 ? Math.Clamp(NpPosition / duration, 0, 1) : 0;

        // Passos de meio pixel: evita pedir um novo layout a cada quadro sem mudança visível.
        double width = Math.Round(ProgressHost.ActualWidth * ratio * 2) / 2;
        if (Math.Abs(width - lastProgressWidth) < 0.01) return;
        lastProgressWidth = width;

        ProgressFill.Width = width;
        ProgressThumb.Margin = new Thickness(Math.Max(0, width - ProgressThumb.Width / 2), 0, 0, 0);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (page == ScreenId.NowPlaying) UpdateProgressVisual();
    }

    private void RefreshVolume()
    {
        if (volumeIcon == null) return;

        double level = state.Mute ? 0 : state.Volume;
        double width = Math.Round(VolumeTrackHost.ActualWidth * Math.Clamp(level, 0, 1), 1);
        if (Math.Abs(width - lastVolumeWidth) > 0.05)
        {
            lastVolumeWidth = width;
            VolumeFill.Width = width;
        }

        VolumeText.Text = $"{(int)Math.Round(state.Volume * 100)}%";
        volumeIcon.SetKind(level <= 0 ? "volume_off" : "volume");
        SetIconColor(volumeIcon, cSecondary);
    }

    private void UpdateFocus()
    {
        // Não há mais "foco" nos botões: cada função tem o seu atalho. Aqui só fica o aro do botão de play.
        Color outline = Color.FromArgb(0x59, 255, 255, 255);
        for (int i = 0; i < buttonHosts.Count; i++)
            AnimateColor(buttonHosts[i].BorderBrush, i == 3 ? outline : Colors.Transparent);
    }

    private bool popupBlurOn;

    /// <summary>Camada extra de desfoque atrás dos menus e do teclado (opção): borra as telas por baixo enquanto algum está aberto.</summary>
    private void UpdatePopupBlur()
    {
        bool want = (config.MenuBlur == "screen" && (menuPopup.IsOpen || imagePicker.IsOpen)) || (config.KeyboardBlur == "screen" && textEntry.IsOpen);
        if (want == popupBlurOn) return;
        popupBlurOn = want;

        System.Windows.Media.Effects.BlurEffect blur = new() { Radius = want ? 0 : 16, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        NowPlayingPage.Effect = blur;
        ScreenLayer.Effect = blur;
        DoubleAnimation animation = new(want ? 16 : 0, TimeSpan.FromMilliseconds(180));
        if (!want)
        {
            animation.Completed += (_, _) =>
            {
                if (popupBlurOn) return;
                NowPlayingPage.Effect = null;
                ScreenLayer.Effect = null;
            };
        }
        blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, animation);
    }

    private void OnTick()
    {
        // the sparkles rest while nobody can see them: minimized, or a video in front of everything
        if (sparkleShown != null)
            sparkleShown.Paused = WindowState == WindowState.Minimized || (moviePlayer.IsOpen && !moviePlayer.InBackground) || VideoInFront;
        if (miniWindow != null) miniWindow.SparklesPaused = !miniWindow.IsVisible || miniWindow.VideoMode;
        UpdatePopupBlur();
        UpdateSplash();
        TickDesktopSplash();
        CheckWhatsNew();
        // (hidden — the desktop mode or the tray —: nothing on it to draw)
        if (!IsVisible) return;
        RefreshProgress();
        RefreshVolume();

        if (capture != null && DateTime.UtcNow > captureUntil) EndCapture();
        if (DebugText.Visibility == Visibility.Visible) DebugText.Text = BuildDebugText();

        if (lyricsOn && lyrics != null)
        {
            double duration = state.DurationMs;
            double position = state.PositionMs + config.LyricsOffsetMs;
            LyricsPanel.UpdatePosition(position, duration > 0 ? position / duration : 0);
        }
    }

    private string BuildDebugText()
    {
        return string.Join("\n", new[]
        {
            $"build {BuildId}   (F9 fecha)",
            $"lyricsOn={lyricsOn}  config.hideExtras={config.LyricsHidesExtras}  style={config.LyricsStyle}  scale={config.LyricsScale:0.00}",
            $"doc: lines={(lyrics?.Lines.Count.ToString() ?? "-")} synced={(lyrics?.IsSynced.ToString() ?? "-")} source={lyrics?.Source ?? "-"}",
            $"pos={state.PositionMs / 1000:0.0}s dur={state.DurationMs / 1000:0.0}s playing={state.IsPlaying}",
            $"panel {LyricsPanel.ActualWidth:0}x{LyricsPanel.ActualHeight:0} vis={LyricsPanel.Visibility} opacity={LyricsPanel.Opacity:0.00}",
            $"extras vis={ExtrasPanel.Visibility} h={ExtrasPanel.ActualHeight:0} tag={ExtrasPanel.Tag} | stars={StarsPanel.Visibility} volume={VolumeRow.Visibility}",
            $"title size={TitleText.FontSize:0.0} compact={titleCompact}",
            LyricsPanel.DebugInfo(),
        });
    }

    private static string FormatTime(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // ================================================================ comandos

    private void ToggleLyrics()
    {
        lyricsOn = !lyricsOn;
        UpdateLyricsVisibility();
        RefreshControls();
        if (lyricsOn && lyrics == null) RequestLyrics();
    }

    private void ToggleFavorite()
    {
        if (state.Track is not TrackInfo t) return;

        bool value = !t.Favorite;
        state.Track = t with { Favorite = value };
        client.Send(new { cmd = "set_favorite", urls = new[] { t.Url }, value });
        RefreshControls();
        if (config.RatingMode == "popup") ShowLoveToast(value);
    }

    /// <summary>Clique numa estrela: tocar na nota atual remove a nota.</summary>
    private void SetRating(int halves)
    {
        SetRatingValue(halves == CurrentRating() ? 0 : halves);
    }

    private void SetRatingValue(int value)
    {
        if (state.Track is not TrackInfo t) return;

        string text = RatingText(value);
        state.Track = t with { Rating = value == 0 ? "" : text };
        client.Send(new { cmd = "set_rating", urls = new[] { t.Url }, value = text });
        RefreshStars();
        ShowToast(value == 0 ? loc["toast.rating_cleared"] : loc.Format("toast.rated", text));
    }

    private void TogglePlayPause()
    {
        // Atualiza o ícone na hora; o servidor confirma em seguida (e corrige, se o MusicBee recusar).
        state.SetPlayState(state.IsPlaying ? "paused" : "playing");
        RefreshControls();
        client.Send(new { cmd = "play_pause" });
    }

    private void CycleRepeat()
    {
        state.Repeat = state.Repeat switch { "none" => "all", "all" => "one", _ => "none" };
        client.Send(new { cmd = "set_repeat", value = state.Repeat });
        RefreshControls();
    }

    private void Seek(double deltaMs)
    {
        SeekTo(state.PositionMs + deltaMs);
    }

    private void SeekTo(double ms)
    {
        if (state.DurationMs <= 0) return;
        ms = Math.Clamp(ms, 0, state.DurationMs);
        state.SetPosition(ms);
        client.Send(new { cmd = "seek", position = (int)ms });
        RefreshProgress();
    }

    // Volume suave: cada toque move um ALVO (sempre 5% de passo, sem aceleração) e um temporizador leva o volume até ele em
    // poucos quadros. O alvo nunca fica mais de 10% à frente do valor mostrado, então o volume PARA logo depois que você solta a tecla
    // (antes ele continuava deslizando). O MusicBee só é avisado de ~60 em ~60 ms, para não pesar.
    private readonly DispatcherTimer volumeTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(30) };
    private double volumeTarget;
    private long lastVolumeSend;

    private void AdjustVolume(double delta)
    {
        if (state.Mute && delta > 0)
        {
            state.Mute = false;
            client.Send(new { cmd = "set_mute", value = false });
        }

        if (!config.VolumeSmooth)
        {
            state.Volume = Math.Round(Math.Clamp(state.Volume + delta, 0, 1), 2);
            client.Send(new { cmd = "set_volume", value = state.Volume });
            RefreshVolume();
            return;
        }

        double basis = volumeTimer.IsEnabled ? volumeTarget : state.Volume;
        double wanted = basis + Math.Sign(delta) * 0.05;
        volumeTarget = Math.Clamp(wanted, Math.Max(0, state.Volume - 0.10), Math.Min(1, state.Volume + 0.10));
        if (!volumeTimer.IsEnabled) volumeTimer.Start();
    }

    private void OnVolumeTick(object? sender, EventArgs e)
    {
        double diff = volumeTarget - state.Volume;
        if (Math.Abs(diff) < 0.004)
        {
            state.Volume = volumeTarget;
            volumeTimer.Stop();
            SendVolume(force: true);
            RefreshVolume();
            return;
        }

        double move = diff * 0.5;
        if (Math.Abs(move) < 0.01) move = Math.Sign(diff) * Math.Min(0.01, Math.Abs(diff));
        state.Volume = Math.Clamp(state.Volume + move, 0, 1);
        SendVolume(force: false);
        RefreshVolume();
    }

    private void SendVolume(bool force)
    {
        long now = Environment.TickCount64;
        if (!force && now - lastVolumeSend < 60) return;
        lastVolumeSend = now;
        client.Send(new { cmd = "set_volume", value = Math.Round(state.Volume, 3) });
    }

    private void OnProgressClick(object sender, MouseEventArgs e)
    {
        double width = ProgressHost.ActualWidth;
        if (width <= 0) return;
        SeekTo(Math.Clamp(e.GetPosition(ProgressHost).X / width, 0, 1) * state.DurationMs);
    }

    private void OnVolumeClick(object sender, MouseEventArgs e)
    {
        double width = VolumeTrackHost.ActualWidth;
        if (width <= 0) return;
        state.Volume = Math.Round(Math.Clamp(e.GetPosition(VolumeTrackHost).X / width, 0, 1), 2);
        client.Send(new { cmd = "set_volume", value = state.Volume });
        RefreshVolume();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (page != ScreenId.NowPlaying || ratePopupOpen || menuPopup.IsOpen || textEntry.IsOpen || imagePicker.IsOpen || VideoInFront) return;

        if (InfoOpen)
        {
            SmoothScroll.By(infoMode == InfoMode.Gallery ? GalleryScroll : InfoScroll, -e.Delta);
            e.Handled = true;
            return;
        }

        // Com a biografia aberta, a roda rola o texto dela
        if (bioOpen)
        {
            ScrollBio(-e.Delta);
            e.Handled = true;
            return;
        }

        // Sobre uma letra sem tempo, a roda rola a letra; no resto da tela, ajusta o volume.
        if (lyricsOn && LyricsPanel.IsUnsynced && LyricsPanel.IsMouseOver)
        {
            LyricsPanel.ScrollBy(-e.Delta);
            e.Handled = true;
            return;
        }
        AdjustVolume(e.Delta > 0 ? 0.05 : -0.05);
    }

    // ================================================================ modo de janela

    // Dois modos: com borda (janela normal) e tela cheia SEM borda. Alt+Enter ou F11 alternam.

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    /// <summary>Área inteira do monitor onde a janela está (inclui a barra de tarefas), em unidades do WPF.</summary>
    private Rect GetMonitorBounds()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            IntPtr monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };

            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                Matrix toDips = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                Point topLeft = toDips.Transform(new Point(info.Monitor.Left, info.Monitor.Top));
                Point bottomRight = toDips.Transform(new Point(info.Monitor.Right, info.Monitor.Bottom));
                return new Rect(topLeft, bottomRight);
            }
        }
        catch
        {
            // cai para o monitor principal
        }
        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    private void SetFullscreen(bool on)
    {
        if (on == isFullscreen) return;
        isFullscreen = on;
        config.Fullscreen = on;

        if (on)
        {
            restoreMaximized = WindowState == WindowState.Maximized;
            restoreBounds = restoreMaximized ? RestoreBounds : new Rect(Left, Top, Width, Height);

            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;

            Rect screen = GetMonitorBounds();
            Left = screen.Left;
            Top = screen.Top;
            Width = screen.Width;
            Height = screen.Height;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;

            Left = restoreBounds.Left;
            Top = restoreBounds.Top;
            Width = restoreBounds.Width;
            Height = restoreBounds.Height;
            if (restoreMaximized) WindowState = WindowState.Maximized;
        }

        RefreshSettings();
    }

    // ================================================================ avisos

    private void ShowToast(string text)
    {
        if (!config.ShowToasts) return;
        if (MiniVisible) miniWindow!.Panel.ShowMessage(text);   // o mini player tem o próprio aviso
        if (DesktopVisible && config.DesktopToasts) desktopWindow!.ShowMessage(text);   // the desktop window too (unless turned off)
        StatusText.Text = text;
        toastTimer.Stop();
        toastTimer.Tick -= OnToastTick;
        toastTimer.Tick += OnToastTick;
        toastTimer.Start();
    }

    private void OnToastTick(object? sender, EventArgs e)
    {
        toastTimer.Stop();
        UpdateStatus();
    }

    /// <summary>Pop-up do coração: aparece com um "pulo", segura um instante e some.</summary>
    private void ShowLoveToast(bool loved)
    {
        int version = ++loveVersion;

        loveIcon.SetKind(loved ? "favorite" : "favorite_off");
        SetIconColor(loveIcon, loved ? HeartColor() : cSecondary);
        LoveText.Text = loc[loved ? "toast.loved" : "toast.unloved"];

        LovePopup.Visibility = Visibility.Visible;

        DoubleAnimationUsingKeyFrames fade = new();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1350))));
        fade.Completed += (_, _) => { if (version == loveVersion) LovePopup.Visibility = Visibility.Collapsed; };
        LovePopup.BeginAnimation(OpacityProperty, fade);

        DoubleAnimationUsingKeyFrames pop = new();
        pop.KeyFrames.Add(new LinearDoubleKeyFrame(0.6, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        LoveScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        LoveScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}
