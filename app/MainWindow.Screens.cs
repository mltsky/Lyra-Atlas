using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

// Gerenciador de telas: navegação e transições, serviços (biblioteca, capas, artistas), biografia,
// fundo com fotos do artista e tela de abertura.
public partial class MainWindow : IScreenHost
{
    // ================================================================ serviços e telas

    private readonly LibraryService library = new();
    private LyricSearch? lyricSearch;
    LyricSearch IScreenHost.Lyrics => lyricSearch ??= new LyricSearch(config, o => client.Send(o), () => client.IsLocal);

    void IScreenHost.SetEntryToggle(Func<string> label, Action toggle, Func<string>? title) => ActiveEntry.SetToggle(label, toggle, title);
    void IScreenHost.SetEntrySuggestions(Action<string, Action<IReadOnlyList<string>>> provider, Func<string, string, string> apply) => ActiveEntry.SetSuggestions(provider, apply);
    private readonly CoverCache covers = new();
    private readonly ArtistService artists = new();

    private ScreenTheme screenTheme = new(Colors.White, Colors.LightGray, Colors.Gray, Colors.DodgerBlue,
        new FontFamily("Segoe UI"), ShapeKind.Circle, new ScreensDef(),
        LibraryLook.From(new LibraryDef(), new AppConfig()));
    private FontFamily menuFont = new("Segoe UI");

    private PopupMenu menuPopup = null!;
    private MainMenuScreen menuScreen = null!;
    private MoviesHomeScreen? moviesHome;   // Media Center: its own home screen in place of the music player's menu

    /// <summary>The page behind ScreenId.Menu: the music menu, or Media Center' home screen.</summary>
    private ScreenPage HomeMenuPage => (ScreenPage?)moviesHome ?? menuScreen;
    private LibraryScreen libraryScreen = null!;
    private QueueScreen queueScreen = null!;

    private readonly Dictionary<ScreenId, FrameworkElement> screenRoots = new();
    private readonly Dictionary<ScreenId, TranslateTransform> screenShifts = new();
    private readonly Stack<ScreenId> history = new();

    // IScreenHost (implementação explícita: as telas só enxergam o que está na interface)
    AppConfig IScreenHost.Config => config;
    Localizer IScreenHost.Loc => loc;
    InputMap IScreenHost.Input => input;
    ScreenTheme IScreenHost.Style => screenTheme;
    LibraryService IScreenHost.Library => library;
    CoverCache IScreenHost.Covers => covers;
    ArtistService IScreenHost.Artists => artists;
    TrackInfo? IScreenHost.CurrentTrack => NpTrack;
    bool IScreenHost.PadActive => lastInputIsPad;
    string IScreenHost.ButtonStyle => config.ButtonStyle;
    void IScreenHost.Send(object payload) => client.Send(payload);
    void IScreenHost.EnsureLibrary() => library.EnsureLoaded(client);
    void IScreenHost.Navigate(ScreenId id) => Navigate(id);
    void IScreenHost.GoBack() => GoBack();
    void IScreenHost.PlayTracks(IReadOnlyList<string> urls, int startIndex) => PlayTracksCore(urls, startIndex);
    void IScreenHost.AddToQueue(IReadOnlyList<string> urls) => AddToQueueCore(urls);
    void IScreenHost.QueueWith(QueueMode mode, IReadOnlyList<string> urls) => QueueWithCore(mode, urls);
    void IScreenHost.SetFavorite(string url, bool value) => SetFavoriteCore(url, value);
    void IScreenHost.SetBan(string url, bool value) => SetBanCore(url, value);
    void IScreenHost.SaveAlbumArt(string url, string suggestedName)
    {
        string name = suggestedName;
        foreach (char bad in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(bad, ' ');
        if (name.Trim().Length == 0) name = "cover";
        PickFolder(loc["tags.cover_save"].TrimEnd('\u2026', '.'),
            folder => client.Send(new { cmd = "save_cover", url, to = System.IO.Path.Combine(folder, name.Trim() + ".jpg") }));
    }

    void IScreenHost.ChooseArtistPicture(string artist) => _ = ChooseArtistPictureAsync(artist, background: false);

    IReadOnlyList<string> Controls.Desktop.IDesktopHost.TagNames => TagNames;

    void Controls.Desktop.IDesktopHost.AskTagNames() => AskTagNames();

    string Controls.Desktop.IDesktopHost.UseCustomTag(string name) => UseCustomTag(name);

    void IScreenHost.ChooseArtistBackground(string artist) => _ = ChooseArtistPictureAsync(artist, background: true);
    void IScreenHost.RequestTrackLengths(IReadOnlyList<string> urls) => client.Send(new { cmd = "get_track_lengths", urls = urls.Take(400).ToList() });

    double IScreenHost.BackdropDim(double luminance)
    {
        // EXATAMENTE o escurecimento do "Tocando agora": adaptativo (imagem clara escurece mais) mais o ajuste do usuário.
        // Sem o escurecimento extra das telas cheias: ele só vale para o fundo do player, não para estas imagens.
        BackgroundDef b = T.Background;
        return Math.Clamp(b.DimMin + (b.DimMax - b.DimMin) * luminance + config.DimBoost, 0, 0.95);
    }
    void IScreenHost.ShowPopup(string title, IReadOnlyList<PopupItem> items, int selected) => menuPopup.Show(title, items, selected);
    string IScreenHost.MenuText(string text) => MenuCase(text);
    string IScreenHost.TabText(string text) => config.UppercaseTabs ? text.ToUpperInvariant() : text;
    ImageSource? IScreenHost.CurrentCover => Cover.Source;
    void IScreenHost.ShowToast(string text) => ShowToast(text);
    void IScreenHost.RefreshHints() => RefreshHints();
    void IScreenHost.RequestQueue() => RequestQueue("screen", 0, 1000);
    void IScreenHost.ExitApp() => BeginExit();

    private void InitScreens()
    {
        covers.Attach(client);

        menuScreen = new MainMenuScreen(this);
        libraryScreen = new LibraryScreen(this);
        queueScreen = new QueueScreen(this);
        tagEditor = new TagEditorScreen(this);
        lyricsSync = new LyricsSyncScreen(this);
        reviewScreen = new ReviewScreen(this);

        foreach ((ScreenId id, ScreenPage control) in new (ScreenId, ScreenPage)[]
                 {
                     (ScreenId.Menu, menuScreen), (ScreenId.Library, libraryScreen),
                     (ScreenId.Queue, queueScreen), (ScreenId.TagEditor, tagEditor), (ScreenId.LyricsSync, lyricsSync), (ScreenId.Review, reviewScreen),
                 })
        {
            TranslateTransform shift = new();
            control.Visibility = Visibility.Collapsed;
            control.Opacity = 0;
            control.RenderTransform = shift;
            ScreenLayer.Children.Add(control);
            screenRoots[id] = control;
            screenShifts[id] = shift;
        }

        screenRoots[ScreenId.NowPlaying] = NowPlayingPage;
        screenShifts[ScreenId.NowPlaying] = NpShift;
        screenRoots[ScreenId.Settings] = SettingsPage;
        screenShifts[ScreenId.Settings] = SettingsShift;
        screenRoots[ScreenId.Controls] = ControlsPage;
        screenShifts[ScreenId.Controls] = ControlsShift;

        library.Changed += OnLibraryChanged;
        artistTimer.Tick += (_, _) => AdvanceArtistFrame();

        // Menu de contexto modal (por cima de tudo, menos as dicas de botões)
        menuPopup = new PopupMenu(this) { BlurRoot = () => WindowRoot };
        PopupHost.Children.Add(menuPopup);
        menuPopup.Closed += RefreshHints;

        imagePicker = new ImagePicker(this);
        PopupHost.Children.Add(imagePicker);
        imagePicker.Closed += RefreshHints;

        // Caixa de texto com teclado na tela (busca e edição de tags)
        textEntry = new TextEntryPopup(this) { BlurRoot = () => WindowRoot };
        // (while the desktop window is the one in use, the TV mode's menus and text boxes show in it)
        menuPopup.Redirect = (title, items, selected) =>
        {
            if (!DesktopVisible || desktopWindow == null) return false;
            desktopWindow.ShowMenu(title, items, selected);
            return true;
        };
        textEntry.Redirect = (title, initial, accept, changed, cancel) =>
        {
            if (!DesktopVisible || desktopWindow == null) return false;
            desktopWindow.AskTextInCard(title, initial, accept, changed, cancel);
            return true;
        };
        PopupHost.Children.Add(textEntry);
        textEntry.Closed += RefreshHints;
        focusGuard.Tick += OnFocusGuardTick;
        artists.MusicBeeFallback = MusicBeePictureAsync;   // sem foto escolhida nem baixada, usa a que o MusicBee já tem

        holdTimer.Tick += OnHoldTimer;
        favHoldTimer.Tick += OnFavHoldTimer;
        volumeTimer.Tick += OnVolumeTick;

        // Biblioteca: pular para o artista/álbum a partir da biografia (também com o mouse)
        BioArtistButton.MouseLeftButtonUp += (_, _) => JumpToArtist();
        BioAlbumButton.MouseLeftButtonUp += (_, _) => JumpToAlbum();
        BioQueueButton.MouseLeftButtonUp += (_, _) => Navigate(ScreenId.Queue);
    }

    private ScreenPage? PageOf(ScreenId id) => id switch
    {
        ScreenId.Menu => HomeMenuPage,
        ScreenId.Library => libraryScreen,
        ScreenId.Queue => queueScreen,
        ScreenId.TagEditor => tagEditor,
        ScreenId.LyricsSync => lyricsSync,
        ScreenId.Videos => videosScreen,
        ScreenId.Review => reviewScreen,
        _ => null,
    };

    private ScreenPage? CurrentPage() => page switch
    {
        ScreenId.Menu => HomeMenuPage,
        ScreenId.Library => libraryScreen,
        ScreenId.Queue => queueScreen,
        ScreenId.TagEditor => tagEditor,
        ScreenId.LyricsSync => lyricsSync,
        ScreenId.Videos => videosScreen,
        ScreenId.Review => reviewScreen,
        _ => null,
    };

    private string MenuCase(string text) => config.UppercaseMenus ? text.ToUpperInvariant() : text;

    private ScreenTheme MakeScreenTheme() =>
        new(cText, cSecondary, cDim, accent, menuFont, ShapeFactory.Parse(config.ArtistShape), T.Screens, LibraryLook.From(T.Screens.Library, config), config.HighlightStyle, ScreensTitleFont(), T.Ui);

    /// <summary>Se o tema pede, os títulos, abas e itens de menu de todas as telas usam a fonte de título do tema (ex.: um tema elegante com serifa).</summary>
    private FontFamily? ScreensTitleFont() =>
        T.Ui.TitleFontOnScreens && !string.IsNullOrWhiteSpace(T.Fonts.TitleFamily) ? ThemeService.MakeFont(T.Fonts.TitleFamily, theme.Folder) : null;

    /// <summary>Intensidade do escurecimento das telas: a do usuário, ou a do tema.</summary>
    private double EffectiveScreenDim => Math.Clamp(config.ScreenDim ?? T.Screens.Dim, 0, 0.95);

    void IScreenHost.RefreshStyle()
    {
        screenTheme = MakeScreenTheme();
        ApplyScreensLook();
    }

    /// <summary>Fonte dos menus (configurável) e novo tema de cores/fonte para as telas cheias.</summary>
    private void ApplyFonts()
    {
        menuFont = string.IsNullOrWhiteSpace(config.MenuFont) ? FontFamily : FontCatalog.Resolve(config.MenuFont);
        foreach (DependencyObject target in new DependencyObject[] { ScreenLayer, BioPanel, HintBar, StatusText, RatePopup, LovePopup, SplashLayer })
            TextElement.SetFontFamily(target, menuFont);

        screenTheme = MakeScreenTheme();
        ApplyBioPanel();
        ApplyScreensLook();
    }

    private void OnLibraryChanged()
    {
        lyricSearch?.Forget();   // songs or lyrics may have changed: the next lyrics search reads again
        OnLibraryChangedForPhone();
        AskSoundtrackDetailsOnce();
        // once: the soundtracks' covers kept from before 2.0.24 (the game's art taken from the folder as the album's) go
        if (library.Loaded && client.IsLocal && !config.SoundtrackCoversRechecked)
        {
            config.SoundtrackCoversRechecked = true;
            covers.Forget(library.AllTracks.Where(t => t.Category == "soundtracks").SelectMany(t => new[] { t.Url, t.CoverUrl }).Where(u => u.Length > 0).Distinct().ToList());
            config.Save();
        }
        // once: the covers of songs on discs with artwork in only some songs (they showed the folder's picture before)
        if (library.Loaded && client.IsLocal && !config.DiscCoversRechecked)
        {
            config.DiscCoversRechecked = true;
            covers.Forget(library.AllTracks.Where(t => t.DiscNo > 1 || t.DiscTotal > 1).Select(t => t.Url).Distinct().ToList());
            config.Save();
        }
        if (page == ScreenId.Library) libraryScreen.DataChanged();
        else if (page == ScreenId.Menu) HomeMenuPage.DataChanged();
    }

    // ================================================================ ações de reprodução vindas das telas

    private void PlayTracksCore(IReadOnlyList<string> urls, int startIndex)
    {
        if (urls.Count == 0) return;
        client.Send(new { cmd = "play_tracks", urls, start_index = startIndex });
        if (!DesktopVisible) ShowToast(loc["toast.playing"]);   // (the desktop mode shows the song in its bar: no "Playing…")
        if (config.OpenNowPlayingOnPlay && !MiniFocused) Navigate(ScreenId.NowPlaying);   // tocando pelo mini player a tela principal não muda
    }

    private void AddToQueueCore(IReadOnlyList<string> urls)
    {
        if (urls.Count == 0) return;
        switch (config.QueueAddMode)
        {
            case "next": QueueWithCore(QueueMode.Next, urls); break;
            case "last": QueueWithCore(QueueMode.Last, urls); break;
            default: ShowQueueChoice(urls); break;
        }
    }

    private void ShowQueueChoice(IReadOnlyList<string> urls)
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["queue.add_next"], Activate = () => QueueWithCore(QueueMode.Next, urls) },
            new PopupItem { Label = loc["queue.add_last"], Activate = () => QueueWithCore(QueueMode.Last, urls) },
            new PopupItem { Label = loc["queue.add_now"], Activate = () => QueueWithCore(QueueMode.Now, urls) },
            new PopupItem { Label = loc["queue.add_shuffle"], Activate = () => QueueWithCore(QueueMode.Shuffle, urls) },
        };
        menuPopup.Show(loc.Format("queue.add_title", urls.Count), items);
    }

    private void QueueWithCore(QueueMode mode, IReadOnlyList<string> urls)
    {
        if (urls.Count == 0) return;

        switch (mode)
        {
            case QueueMode.Now:
                PlayTracksCore(urls, 0);
                break;
            case QueueMode.Shuffle:
                PlayTracksCore(urls.OrderBy(_ => Random.Shared.Next()).ToList(), 0);
                break;
            case QueueMode.Next:
                client.Send(new { cmd = "queue_next", urls });
                ShowToast(loc.Format("toast.queued_next", urls.Count));
                break;
            default:
                client.Send(new { cmd = "queue_last", urls });
                ShowToast(loc.Format("toast.queued", urls.Count));
                break;
        }
    }

    private void SetFavoriteCore(string url, bool value)
    {
        client.Send(new { cmd = "set_favorite", urls = new[] { url }, value });
        if (state.Track is TrackInfo current && current.Url == url)
        {
            state.Track = current with { Favorite = value };
            RefreshControls();
        }
        ShowToast(loc[value ? "toast.favorited" : "toast.unfavorited"]);
    }

    // ================================================================ navegação entre telas

    /// <summary>Abre uma tela; Voltar retorna à anterior.</summary>
    private void Navigate(ScreenId target)
    {
        // a setting run from the desktop window that needs a TV screen (a remapping, a sync...): to TV mode for it
        if ((desktopRowRun || desktopWindow?.Menu.Running == true) && DesktopVisible)
        {
            desktopRowRun = false;
            ((Controls.Desktop.IDesktopHost)this).SwitchToTv();
        }
        // a video playing in the background: Now Playing opens the video player again
        if (target == ScreenId.NowPlaying && VideoInBackground)
        {
            ShowVideoFull();
            return;
        }
        if (target == page) return;

        // Do "Tocando agora" aberto pela biblioteca, Voltar (círculo) retorna à biblioteca (opção)
        returnToLibrary = target == ScreenId.NowPlaying && page == ScreenId.Library && config.BackToLibrary;

        if (target == HomeScreen)
        {
            history.Clear();
            SwitchScreen(target, back: true);
            return;
        }

        history.Push(page);
        SwitchScreen(target, back: false);
    }

    private bool returnToLibrary;

    /// <summary>A tela "de casa": o Tocando agora (Music Player) ou a biblioteca de vídeos (Media Center).</summary>
    private static ScreenId HomeScreen => AppMode.Movies ? ScreenId.Videos : ScreenId.NowPlaying;

    private void GoBack()
    {
        ScreenId target = history.Count > 0 ? history.Pop() : HomeScreen;
        if (target == page) target = page == HomeScreen ? ScreenId.Menu : HomeScreen;   // no Media Center, voltar da biblioteca abre o menu
        SwitchScreen(target, back: true);
    }

    /// <summary>Start / F2: abre as configurações; com elas abertas, volta.</summary>
    private void ToggleSettings()
    {
        if (page == ScreenId.Settings) GoBack();
        else Navigate(ScreenId.Settings);
    }

    /// <summary>O aplicativo abre direto no menu principal (configurável em Janela → Tela inicial).</summary>
    private void ApplyStartScreen()
    {
        if (AppMode.Movies && moviesHome != null && config.MoviesStartScreen != "library")
        {
            // Media Center opens on its home screen
            page = ScreenId.Menu;
            history.Clear();
            NowPlayingPage.Visibility = Visibility.Collapsed;
            NowPlayingPage.Opacity = 0;
            moviesHome.Visibility = Visibility.Visible;
            moviesHome.Opacity = 1;
            ScreenDim.Opacity = EffectiveScreenDim;
            moviesHome.OnShow();
            RefreshHints();
            return;
        }
        if (AppMode.Movies)
        {
            // Media Center abre na biblioteca de vídeos
            page = ScreenId.Videos;
            history.Clear();
            NowPlayingPage.Visibility = Visibility.Collapsed;
            NowPlayingPage.Opacity = 0;
            videosScreen.Visibility = Visibility.Visible;
            videosScreen.Opacity = 1;
            ScreenDim.Opacity = EffectiveScreenDim;
            videosScreen.OnShow();
            RefreshHints();
            return;
        }
        if (config.StartScreen != "menu") return;

        page = ScreenId.Menu;
        history.Clear();
        history.Push(ScreenId.NowPlaying);

        NowPlayingPage.Visibility = Visibility.Collapsed;
        NowPlayingPage.Opacity = 0;
        menuScreen.Visibility = Visibility.Visible;
        menuScreen.Opacity = 1;
        ScreenDim.Opacity = EffectiveScreenDim;

        menuScreen.OnShow();
        RefreshHints();
    }

    /// <summary>Menu principal: abre; dentro dele, volta.</summary>
    private void ToggleMenu()
    {
        if (page == ScreenId.Menu)
        {
            Navigate(HomeScreen);
            return;
        }

        history.Clear();
        history.Push(HomeScreen);
        SwitchScreen(ScreenId.Menu, back: false);
    }

    /// <summary>A tela antiga desliza e some; a nova desliza para dentro (da direita ao avançar, da esquerda ao voltar).</summary>
    private void SwitchScreen(ScreenId target, bool back)
    {
        if (target == page) return;
        if (InfoOpen) CloseInfoPanel(immediate: true);
        if (bioOpen) CloseBio(immediate: true);
        if (queuePanelOpen) CloseQueuePanel(immediate: true);

        ScreenId from = page;
        page = target;
        int direction = back ? -1 : 1;

        FrameworkElement outgoing = screenRoots[from];
        FrameworkElement incoming = screenRoots[target];
        TranslateTransform outShift = screenShifts[from];
        TranslateTransform inShift = screenShifts[target];

        string mode = (config.Transition ?? T.Ui.Transition).ToLowerInvariant();
        int ms = Math.Clamp(config.TransitionMs ?? T.Ui.TransitionMs, 0, 1000);

        // Zera os deslocamentos de transições anteriores (podem ter ficado "presos" no fim da animação)
        foreach (TranslateTransform shift in new[] { outShift, inShift })
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            shift.X = 0;
            shift.Y = 0;
        }

        if (mode == "none" || ms == 0)
        {
            outgoing.BeginAnimation(OpacityProperty, null);
            outgoing.Opacity = 0;
            outgoing.Visibility = Visibility.Collapsed;
            incoming.BeginAnimation(OpacityProperty, null);
            incoming.Opacity = 1;
            incoming.Visibility = Visibility.Visible;
        }
        else
        {
            bool vertical = mode == "rise";
            bool slides = mode is "slide" or "rise";
            DependencyProperty axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
            double distance = !slides ? 0 : vertical ? 40 : 70;

            DoubleAnimation fadeOut = new(0, TimeSpan.FromMilliseconds(ms * 0.65));
            fadeOut.Completed += (_, _) => { if (page != from) outgoing.Visibility = Visibility.Collapsed; };
            outgoing.BeginAnimation(OpacityProperty, fadeOut);
            if (slides)
                outShift.BeginAnimation(axis, new DoubleAnimation(-direction * distance, Motion.TvMs(ms * 0.73))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
                });

            incoming.Visibility = Visibility.Visible;
            incoming.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, Motion.TvMs(ms)) { BeginTime = TimeSpan.FromMilliseconds(ms * 0.35) });
            if (slides)
                inShift.BeginAnimation(axis, new DoubleAnimation(direction * distance, 0, Motion.TvMs(ms * 1.15))
                {
                    BeginTime = TimeSpan.FromMilliseconds(ms * 0.35),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
        }

        // Escurecimento atrás das telas cheias (configurável)
        double dim = target == ScreenId.NowPlaying ? 0 : EffectiveScreenDim;
        ScreenDim.BeginAnimation(OpacityProperty, new DoubleAnimation(dim, Motion.TvMs(320)));

        (from == ScreenId.NowPlaying ? null : PageOf(from))?.OnHide();
        CurrentPage()?.OnShow();
        ApplySpectrum();
        if (target == ScreenId.Settings) { inOptions = false; subCategory = null; RenderCategory(); }
        if (target == ScreenId.Controls) RefreshControlsPage();
        RefreshSettings();
        RefreshHints();
    }

    // ================================================================ mensagens (biblioteca, capas, playlists, fila)

    private void OnPlaylistsMessage(JsonElement message)
    {
        List<PlaylistInfo> list = message.Arr("playlists")
            .Select(p => new PlaylistInfo(p.Str("url") ?? "", p.Str("name") ?? ""))
            .Where(p => p.Url.Length > 0)
            .ToList();
        libraryScreen.SetPlaylists(list);
        desktopWindow?.OnPlaylists(list);
        knownPlaylists = list;
    }

    private List<PlaylistInfo> knownPlaylists = new();
    IReadOnlyList<PlaylistInfo> HtpcPlayer.Controls.Desktop.IDesktopHost.Playlists => knownPlaylists;

    private void OnPlaylistTracksMessage(JsonElement message)
    {
        string url = message.Str("url") ?? "";
        List<LibTrack> tracks = message.Arr("tracks").Select(LibraryService.ParseTrack).ToList();
        libraryScreen.SetPlaylistTracks(url, tracks);
        desktopWindow?.OnPlaylistTracks(url, tracks);
    }

    private readonly Queue<string> queueRequests = new();
    private List<LibTrack> neighborTracks = new();
    private int neighborOffset;
    private int neighborCurrent = -1;

    private void RequestQueue(string kind, int offset, int limit)
    {
        queueRequests.Enqueue(kind);
        client.Send(new { cmd = "get_queue", offset, limit });
    }

    private void OnQueueMessage(JsonElement message)
    {
        string kind = queueRequests.Count > 0 ? queueRequests.Dequeue() : "screen";
        int offset = (int)message.Num("offset");
        int current = (int)message.Num("current_index");
        List<LibTrack> list = message.Arr("tracks").Select(LibraryService.ParseTrack).ToList();
        if (kind == "phone")
        {
            PhoneQueueArrived(message);   // the phone remote asked (MainWindow.PhoneRemote.cs)
            return;
        }

        if (kind == "bio")
        {
            // A faixa tocando está além desta janela: pede uma janela em volta dela.
            if (current >= offset + list.Count && message.Bool("has_more"))
            {
                RequestQueue("bio", Math.Max(0, current - 4), 12);
                return;
            }
            neighborTracks = list;
            neighborOffset = offset;
            neighborCurrent = current;
            UpdateBioNeighbors();
        }
        else if (kind == "side")
        {
            if (current >= offset + list.Count && message.Bool("has_more"))
            {
                RequestQueue("side", Math.Max(0, current - 3), 20);
                return;
            }
            if (sideGrabbing) return;   // não troca a lista debaixo de quem está movendo uma faixa

            // Ao abrir: a seleção começa na faixa que toca. Em atualizações por mudança: fica na faixa movida; se foi removida,
            // na anterior (ou na seguinte)
            int cursor = sideNeedsCurrent || sideTracks.Count == 0
                ? Math.Clamp(current - offset, 0, Math.Max(0, list.Count - 1))
                : QueueSelection.Choose(sideTracks, sideCursor, sideOffset, list, offset, sideSelectHint, current - offset);
            sideNeedsCurrent = false;
            sideSelectHint = null;

            sideTracks = list;
            sideOffset = offset;
            sideCurrent = current;
            sideCursor = cursor;
            if (queuePanelOpen) RenderQueuePanel();
        }
        else if (kind == "mininext")
        {
            // A faixa que toca ficou fora desta janela (a posição guardada estava velha) ou a seguinte está logo depois dela:
            // pergunta de novo, começando na que toca
            bool outside = current >= 0 && (current < offset || (current + 1 >= offset + list.Count && message.Bool("has_more")));
            miniNextCurrent = Math.Max(0, current);
            if (outside)
            {
                ((IScreenHost)this).RequestMiniNext();
                return;
            }

            int nextIndex = current + 1 - offset;
            miniWindow?.Panel.OnNextTrack(current >= 0 && nextIndex >= 0 && nextIndex < list.Count ? list[nextIndex] : null);
        }
        else if (kind == "mini")
        {
            miniWindow?.Panel.OnQueue(list, offset, current);
        }
        else if (kind == "desktop")
        {
            desktopWindow?.OnQueue(list, offset, current);
        }
        else
        {
            queueScreen.SetQueue(list, offset, current);
        }
    }

    /// <summary>Resposta do plugin ao pedido de mover uma faixa da fila.</summary>
    private void OnQueueMoveResult(JsonElement message)
    {
        string? logDir = message.Str("log_dir");
        if (!string.IsNullOrEmpty(logDir)) config.PluginLogDir = logDir;

        if (!message.Bool("ok"))
            ShowToast(loc.Format("toast.reorder_failed", message.Str("error") ?? "?"));

        if (DesktopVisible) desktopWindow!.OnQueueChanged();   // the real order
        if (page == ScreenId.Queue) RequestQueue("screen", 0, 1000);   // mostra a ordem real
        else if (queuePanelOpen && !sideGrabbing) RequestQueue("side", Math.Max(0, sideCurrent - 3), 20);
    }

    private void OnEventMessage(string? name)
    {
        switch (name)
        {
            case "lyrics_ready":
                // O MusicBee pode avisar várias vezes; só busca de novo se ainda não temos uma letra sincronizada.
                if (lyrics == null || !lyrics.IsSynced) RequestLyrics();
                break;
            case "library_changed":
                library.Invalidate();
                // the app's own library (a scan or a MusicBee import finished): the open library shows the new songs now
                if (client.IsLocal && (page == ScreenId.Library || DesktopVisible) && !library.Loading) ((IScreenHost)this).ReloadLibrary();
                break;
            case "queue_changed":
                if (MiniVisible) miniWindow!.Panel.OnQueueChanged();
                if (DesktopVisible) desktopWindow!.OnQueueChanged();
                if (page == ScreenId.Queue) { if (!queueScreen.IsGrabbing) RequestQueue("screen", 0, 1000); }
                else if (queuePanelOpen) { if (!sideGrabbing) RequestQueue("side", Math.Max(0, sideCurrent - 3), 20); }
                else if (bioOpen) RequestQueue("bio", Math.Max(0, neighborCurrent - 4), 12);
                break;
            case "playlists_changed":
                if (page == ScreenId.Library) client.Send(new { cmd = "get_playlists" });
                break;
        }
    }

    /// <summary>Chamado depois de cada mensagem de estado.</summary>
    private void AfterState(bool trackChanged)
    {
        if (trackChanged)
        {
            if (bioOpen)
            {
                if (!string.Equals(state.Track?.Artist, bioArtist, StringComparison.OrdinalIgnoreCase)) FillBio();
                RequestQueue("bio", Math.Max(0, neighborCurrent - 4), 12);
            }
            if (queuePanelOpen) RequestQueue("side", Math.Max(0, sideCurrent - 2), 20);
            RefreshArtistBackground();
            CurrentPage()?.PlayingChanged();
        }
    }

    // ================================================================ biografia do artista

    private bool bioOpen;
    private int bioVersion;
    private ShapedImage? bioPicture;
    private string? bioArtist;

    /// <summary>Fundo do painel (transparente por padrão; ajustável), sombra nos textos para continuar legível e botões de pulo.</summary>
    private void ApplyBioPanel()
    {
        byte alpha = (byte)Math.Round(Math.Clamp(config.BioBackground, 0, 0.95) * 255);
        BioPanel.Background = new SolidColorBrush(Color.FromArgb(alpha, 0x14, 0x14, 0x18));
        BioPanel.BorderBrush = Brushes.Transparent;
        BioPanel.CornerRadius = new CornerRadius(Math.Max(0, T.Glass.CornerRadius));
        QueuePanel.Background = BioPanel.Background;
        QueuePanel.BorderBrush = Brushes.Transparent;
        QueuePanel.CornerRadius = BioPanel.CornerRadius;
        SidePanel.Background = BioPanel.Background;
        SidePanel.BorderBrush = Brushes.Transparent;
        SidePanel.CornerRadius = BioPanel.CornerRadius;

        DropShadowEffect shadow = new() { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9 };
        shadow.Freeze();
        BioName.Effect = shadow;
        BioText.Effect = shadow;
        BioQueueTitle.Effect = shadow;
        QueuePanelTitle.Effect = shadow;
        InfoTitle.Effect = shadow;

        BioArtistButtonText.Text = loc["bio.go_artist_short"];
        BioAlbumButtonText.Text = loc["bio.go_album_short"];
        BioQueueButtonText.Text = loc["bio.go_queue_short"];
        BioQueueButtonText.Foreground = Solid(T.Colors.Text);
        BioQueueButton.BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 255, 255, 255));
        BioArtistButtonText.Foreground = Solid(T.Colors.Text);
        BioAlbumButtonText.Foreground = Solid(T.Colors.Text);
        Brush outline = new SolidColorBrush(Color.FromArgb(0x59, 255, 255, 255));
        BioArtistButton.BorderBrush = outline;
        BioAlbumButton.BorderBrush = outline;
    }

    private string TrackArtistName(TrackInfo t) => !string.IsNullOrWhiteSpace(t.AlbumArtist) ? t.AlbumArtist : t.Artist;

    private void JumpToArtist()
    {
        if (state.Track is not TrackInfo t) return;
        libraryScreen.RequestJump(TrackArtistName(t), null);
        Navigate(ScreenId.Library);
    }

    private bool soundtrackDetailsAsked;

    /// <summary>
    /// Once the library is read: what every soundtrack album is for and its franchise, from what is kept (the folders'
    /// soundtrack.json, the cache), whatever page is open. The mini player and the phone then group the franchises at once,
    /// without the library's Soundtracks page opened first. Nothing is looked up online here.
    /// </summary>
    private void AskSoundtrackDetailsOnce()
    {
        if (soundtrackDetailsAsked || !library.Loaded || !client.IsLocal || !connected) return;
        soundtrackDetailsAsked = true;
        var albums = library.AllTracks.Where(t => t.Category == "soundtracks" && t.Album.Trim().Length > 0)
            .GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                LibTrack t = g.First();
                return new { album = g.Key, genre = t.Genre, type = t.SoundtrackType, title = t.SoundtrackFor, franchise = t.Franchise, folder = LibraryService.FolderOf(g) };
            }).ToList();
        if (albums.Count > 0) client.Send(new { cmd = "soundtrack_info", albums, franchises = Array.Empty<string>(), offline = true });
    }

    /// <summary>The library on a composer's or a franchise's page (its category shown first).</summary>
    private void JumpToGroup(string category, string name)
    {
        if (library.Categories.Contains(category) && library.Category != category)
        {
            library.SetCategory(category);
            config.LibraryCategory = category;
        }
        libraryScreen.RequestJump(name, null);
        Navigate(ScreenId.Library);
    }

    void IScreenHost.OpenAlbumInLibrary(string artist, string album, string category, string firstUrl)
    {
        if (category.Length > 0 && library.Categories.Contains(category) && library.Category != category)
        {
            library.SetCategory(category);
            config.LibraryCategory = category;
        }
        // the name it is listed under there (a franchise, a composer), found by its songs
        if (firstUrl.Length > 0 && library.Albums.FirstOrDefault(a => a.Tracks.Any(t => t.Url == firstUrl)) is AlbumInfo listed) artist = listed.Artist;
        libraryScreen.RequestJump(artist, album, backOut: true);
        Navigate(ScreenId.Library);
    }

    private void JumpToAlbum()
    {
        if (state.Track is not TrackInfo t) return;
        if (string.IsNullOrWhiteSpace(t.Album))
        {
            ShowToast(loc["toast.no_album"]);
            return;
        }
        libraryScreen.RequestJump(TrackArtistName(t), t.Album);
        Navigate(ScreenId.Library);
    }

    /// <summary>Com a biografia aberta, A pergunta para onde pular.</summary>
    private void OpenBioJumpMenu()
    {
        if (state.Track is not TrackInfo t) return;

        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc.Format("bio.go_artist", TrackArtistName(t)), Activate = JumpToArtist },
        };
        // classical: its composer; a soundtrack: its franchise (or the game, show or film), as the library lists them
        if (library.Find(t.Url) is LibTrack known)
        {
            if (known.Category == "classical" && known.Composer.Length > 0)
                items.Add(new PopupItem { Label = loc.Format("bio.go_composer", known.Composer), Activate = () => JumpToGroup("classical", known.Composer) });
            string franchise = known.Franchise.Length > 0 ? known.Franchise : known.SoundtrackFor;
            if (known.Category == "soundtracks" && franchise.Length > 0)
                items.Add(new PopupItem { Label = loc.Format("bio.go_franchise", franchise), Activate = () => JumpToGroup("soundtracks", franchise) });
        }
        if (!string.IsNullOrWhiteSpace(t.Album))
            items.Add(new PopupItem { Label = loc.Format("bio.go_album", t.Album), Activate = JumpToAlbum });

        items.Add(ArtistFavItem(TrackArtistName(t)));
        items.Add(new PopupItem { Label = loc["artistinfo.menu"], Activate = () => ShowArtistInfoTv(TrackArtistName(t)) });
        if (AlbumFavItem(t.Url) is PopupItem albumFav) items.Add(albumFav);
        items.Add(new PopupItem { Label = loc["bio.go_queue"], Activate = () => Navigate(ScreenId.Queue) });

        // Editar a romanização do título, do artista ou do álbum que estão tocando
        List<string> names = new() { t.Title, t.Artist, t.Album };
        if (names.Any(Romanizer.NeedsRomanization))
            items.Add(new PopupItem { Label = loc["roman.edit"], Activate = () => ((IScreenHost)this).EditRomanization(names) });

        menuPopup.Show(loc["bio.jump"], items);
    }


    // ---- artista e álbum favoritos (guardados no Music Player)

    private PopupItem ArtistFavItem(string artist) => new()
    {
        Label = loc["library.artist_favorite"],
        Value = () => HeartStyle.Glyph(ArtistMarks.Current.IsFavorite(artist)),
        KeepOpen = true,
        Change = _ => ArtistMarks.Current.Toggle(artist),
        Activate = () => ArtistMarks.Current.Toggle(artist),
    };

    private PopupItem? AlbumFavItem(string url)
    {
        AlbumInfo? album = library.AlbumOf(url);
        if (album == null) return null;
        return new PopupItem
        {
            Label = loc["library.album_favorite"],
            Value = () => HeartStyle.Glyph(AlbumMarks.Current.IsFavorite(album)),
            KeepOpen = true,
            Change = _ => AlbumMarks.Current.SetFavorite(album, !AlbumMarks.Current.IsFavorite(album)),
            Activate = () => AlbumMarks.Current.SetFavorite(album, !AlbumMarks.Current.IsFavorite(album)),
        };
    }

    /// <summary>Comando "favoritar o álbum" para a faixa que está tocando.</summary>
    private void ToggleFavoriteAlbumPlaying()
    {
        AlbumInfo? album = state.Track == null ? null : library.AlbumOf(state.Track.Url);
        if (album == null)
        {
            ShowToast(loc["toast.album_not_found"]);
            return;
        }
        bool value = !AlbumMarks.Current.IsFavorite(album);
        AlbumMarks.Current.SetFavorite(album, value);
        ShowToast(loc[value ? "toast.album_favorited" : "toast.album_unfavorited"]);
    }

    private string BioLanguage() => config.Language == "auto" ? loc.Language : config.Language;

    /// <summary>A direita abre: o "Tocando agora" desliza para a esquerda e a biografia entra pela direita.</summary>
    private void OpenBio()
    {
        if (bioOpen || queuePanelOpen || state.Track == null || page != ScreenId.NowPlaying) return;
        bioOpen = true;

        if (bioPicture == null)
        {
            bioPicture = new ShapedImage(150, screenTheme.ArtistShape);
            BioPictureHost.Child = bioPicture;
        }

        BioPanel.Visibility = Visibility.Visible;
        FillBio();
        RequestQueue("bio", Math.Max(0, neighborCurrent - 4), neighborCurrent < 0 ? 30 : 12);

        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        BioShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(620, 0, Motion.TvMs(420)) { EasingFunction = ease });
        NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-500, Motion.TvMs(420)) { EasingFunction = ease });
        NowPlayingPage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.4, Motion.TvMs(420)));
        RefreshHints();
    }

    private void CloseBio(bool immediate = false)
    {
        if (!bioOpen) return;
        bioOpen = false;
        bioVersion++;

        CubicEase ease = new() { EasingMode = EasingMode.EaseInOut };
        int ms = immediate ? 1 : 380;

        DoubleAnimation slideOut = new(620, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
        slideOut.Completed += (_, _) => { if (!bioOpen) BioPanel.Visibility = Visibility.Collapsed; };
        BioShift.BeginAnimation(TranslateTransform.XProperty, slideOut);

        if (!immediate)
        {
            NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Motion.TvMs(ms)) { EasingFunction = ease });
            NowPlayingPage.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Motion.TvMs(ms)));
        }
        RefreshHints();
    }

    private void ScrollBio(double delta)
    {
        SmoothScroll.By(BioScroll, delta);
    }

    private void FillBio()
    {
        TrackInfo? t = state.Track;
        if (t == null || bioPicture == null) return;

        bioArtist = t.Artist;
        string name = string.IsNullOrWhiteSpace(t.Artist) ? loc["np.unknown_artist"] : t.Artist;
        BioName.Text = BioNameText(name);
        BioName.Foreground = Solid(T.Colors.Text);
        BioText.Foreground = Solid(T.Colors.TextSecondary);
        BioQueueTitle.Text = loc["bio.queue"].ToUpperInvariant();
        BioQueueTitle.Foreground = Solid(T.Colors.TextDim);
        BioText.Text = loc["bio.loading"];
        SmoothScroll.Reset(BioScroll);
        ApplyBioPanel();

        bioPicture.SetShape(screenTheme.ArtistShape);
        bioPicture.Source = Cover.Source;       // a capa do álbum, até a foto do artista chegar
        UpdateBioNeighbors();
        _ = LoadBioAsync(t.Artist);
    }

    private async Task LoadBioAsync(string artist)
    {
        artist = ArtistService.BioName(artist);   // (the main artist: no "feat. …")
        int version = ++bioVersion;
        if (string.IsNullOrWhiteSpace(artist))
        {
            BioText.Text = loc["bio.none"];
            return;
        }

        ArtistData? data = await artists.GetAsync(artist, BioLanguage(), config.AudioDbKey);
        if (version != bioVersion || !bioOpen) return;

        string text = data?.Bio ?? loc["bio.none"];
        if (data != null && config.ShowBioSource && !string.IsNullOrEmpty(data.BioSource) && data.Bio != null) text += "\n\n— " + data.BioSource;
        BioText.Text = text;

        if (data?.Thumb != null && bioPicture != null) bioPicture.Source = data.Thumb;
    }

    private void UpdateBioNeighbors()
    {
        if (!bioOpen) return;

        LibTrack? At(int offsetFromCurrent)
        {
            int i = neighborCurrent - neighborOffset + offsetFromCurrent;
            return neighborCurrent >= 0 && i >= 0 && i < neighborTracks.Count ? neighborTracks[i] : null;
        }

        LibTrack? previous = At(-1), next = At(1);
        (string Key, LibTrack? Track) first = ("bio.previous", previous), second = ("bio.next", next);

        // Primeira da fila: em vez de um "anterior" vazio, mostra as duas próximas.
        // Última da fila: mostra as duas anteriores.
        if (previous == null && next != null)
        {
            first = ("bio.next", next);
            second = ("bio.next", At(2));
        }
        else if (next == null && previous != null)
        {
            first = ("bio.previous", At(-2));
            second = ("bio.previous", previous);
        }

        BioPrevHost.Content = first.Track == null ? null : BuildNeighborCard(first.Key, first.Track);
        BioNextHost.Content = second.Track == null ? null : BuildNeighborCard(second.Key, second.Track);
    }

    private FrameworkElement BuildNeighborCard(string labelKey, LibTrack? track)
    {   // track nunca é nulo aqui; o tipo anulável é só por compatibilidade
        Border card = new()
        {
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0x16, 255, 255, 255)),
        };

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Border coverHost = new() { Width = 46, Height = 46, CornerRadius = new CornerRadius(4), ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) };
        Image image = new() { Stretch = Stretch.UniformToFill };
        coverHost.Child = image;
        grid.Children.Add(coverHost);

        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = loc[labelKey], FontSize = 12, Foreground = Solid(T.Colors.TextDim) });
        texts.Children.Add(new TextBlock
        {
            Text = track == null ? "—" : track.DisplayTitle,
            FontSize = 16,
            Foreground = Solid(T.Colors.Text),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (track != null)
        {
            texts.Children.Add(new TextBlock
            {
                Text = track.Artist,
                FontSize = 13,
                Foreground = Solid(T.Colors.TextSecondary),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        card.Child = grid;

        if (track != null)
        {
            string key = track.CoverUrl.Length > 0 ? track.CoverUrl : track.Url;
            covers.Request(key, bitmap => { if (bitmap != null) image.Source = bitmap; });
        }
        return card;
    }

    // ================================================================ fundo com fotos do artista

    private readonly DispatcherTimer artistTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly List<(BitmapSource Blurred, double Luminance)> artistFrames = new();
    private int artistFrameIndex;
    private string? artistBackgroundName;
    private long artistWithoutPhotosUntil;
    private string? artistWithoutPhotos;   // artista que já se sabe que NÃO tem fotos de fundo (não procurar de novo, senão ele chama a si mesmo sem parar)
    private int artistBackgroundVersion;
    private int artistFramesRadius = -1;

    private string BackgroundMode() => (config.BackgroundMode ?? T.Background.Mode).ToLowerInvariant();

    /// <summary>True quando o modo é "artista" e já há fotos prontas (o fundo vem delas, não da capa).</summary>
    private bool ArtistFramesActive => BackgroundMode() == "artist" && artistFrames.Count > 0;

    private async void RefreshArtistBackground()
    {
        if (BackgroundMode() != "artist")
        {
            artistTimer.Stop();
            artistFrames.Clear();
            artistBackgroundName = null;
            artistWithoutPhotos = null;
            return;
        }

        string? name = ThemeArtist;   // the song's artist, or the video's while a video is open
        if (string.IsNullOrWhiteSpace(name)) return;
        // a soundtrack: the game's, show's or film's pictures and its franchise's turn instead of the composer's photos
        List<string> ostPictures = videoTheme ? new() : SoundtrackPictures();
        if (ostPictures.Count > 0) name = "ost:" + string.Join("|", ostPictures);
        if (name == artistWithoutPhotos && Environment.TickCount64 < artistWithoutPhotosUntil) return;   // já sabemos: sem fotos, o fundo é a capa desfocada (por 5 min)

        int radius = config.BlurRadius ?? T.Background.BlurRadius;
        if (name == artistBackgroundName && artistFrames.Count > 0 && artistFramesRadius == radius) return;

        artistBackgroundName = name;
        int version = ++artistBackgroundVersion;
        try
        {
            CrashLog.Mark("fundo do artista: buscando " + name);
            List<BitmapSource> source;
            if (ostPictures.Count > 0)
            {
                source = ostPictures.Select(f => CellHelper.FileImage(f, 1280)).OfType<BitmapSource>().ToList();
            }
            else
            {
                ArtistData? data = await artists.GetAsync(name, BioLanguage(), config.AudioDbKey);
                source = data?.Fanart.ToList() ?? new List<BitmapSource>();
            }
            if (version != artistBackgroundVersion) return;
            CrashLog.Mark("fundo do artista: " + source.Count + " foto(s) lida(s)");

            if (source.Count == 0)
            {
                // Sem fotos desse artista: volta para a capa desfocada.
                // (ATENÇÃO: aqui NÃO se chama ApplyBackground(): ele chama RefreshArtistBackground(), que cairia de novo neste ponto,
                // e as duas se chamavam até estourar a pilha e derrubar o programa, sem erro nenhum. Era isso que travava.)
                artistWithoutPhotos = name;
                artistWithoutPhotosUntil = Environment.TickCount64 + 300_000;   // depois de 5 min tenta de novo (as fotos podem ter chegado)
                artistTimer.Stop();
                artistFrames.Clear();
                if (ThemeBlur != null) { blurBuiltRadius = -1; RebuildBlur(); }
                return;
            }

            // Desfoca cada foto fora da thread de UI (imagem reduzida a 640 px: a intensidade é a mesma da capa)
            var frames = await Task.Run(() =>
            {
                List<(BitmapSource, double)> result = new();
                foreach (BitmapSource photo in source)
                {
                    CrashLog.Mark("fundo do artista: desfocando " + photo.PixelWidth + "x" + photo.PixelHeight);
                    BlurSource small = ImageTools.ToBlurSource(photo, 640);
                    result.Add((ImageTools.Blur(small, radius), ImageTools.Analyze(photo).Luminance));
                }
                return result;
            });
            if (version != artistBackgroundVersion) return;

            artistFrames.Clear();
            artistFrames.AddRange(frames);
            artistFramesRadius = radius;
            artistFrameIndex = 0;
            CrashLog.Mark("fundo do artista: mostrando");
            ShowArtistFrame();

            artistTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(config.ArtistRotateSeconds, 5, 120));
            if (artistFrames.Count > 1) artistTimer.Start(); else artistTimer.Stop();
        }
        catch
        {
            // sem internet ou imagem inválida: mantém o fundo atual
        }
    }

    /// <summary>
    /// The pictures kept beside a soundtrack that is playing (soundtrack-background, franchise-background, then the covers,
    /// in its folder or the one above, for disc folders), for the rotating background. Empty for anything else.
    /// </summary>
    private List<string> SoundtrackPictures()
    {
        if (state.Track?.Url is not string url || library.Find(url)?.Category != "soundtracks") return new();
        return SoundtrackPicturesFor(url);
    }

    /// <summary>The soundtrack pictures beside this song's file (soundtrack-*, franchise-*), the wide ones first.</summary>
    private static List<string> SoundtrackPicturesFor(string url) => SoundtrackArt.For(url);

    private void ShowArtistFrame()
    {
        if (artistFrames.Count == 0) return;
        (BitmapSource blurred, double luminance) = artistFrames[artistFrameIndex % artistFrames.Count];

        BgImage.Source = blurred;
        BackgroundDef b = T.Background;
        double dim = Math.Clamp(b.DimMin + (b.DimMax - b.DimMin) * luminance + config.DimBoost, 0, 0.95);
        DimLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(dim, Motion.TvMs(900)));
    }

    private void AdvanceArtistFrame()
    {
        if (artistFrames.Count < 2 || BackgroundMode() != "artist") return;
        artistFrameIndex = (artistFrameIndex + 1) % artistFrames.Count;
        ShowArtistFrame();
    }

    // ================================================================ tela de abertura

    private bool splashActive;
    private long splashStart;

    private void StartSplash()
    {
        if (!config.ShowSplash)
        {
            SplashLayer.Visibility = Visibility.Collapsed;
            return;
        }

        splashActive = true;
        splashStart = Environment.TickCount64;
        ApplySplashStyle();
        SplashTitle.Text = SplashTitleText();
        SplashSub.Text = AppMode.Movies ? loc["splash.m_ready"] : loc["status.connecting"];

        SplashTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(900)));
        SplashSub.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(1200)) { BeginTime = TimeSpan.FromMilliseconds(500) });
        SplashLine.BeginAnimation(WidthProperty, new DoubleAnimation(0, 280, Motion.TvMs(1100))
        {
            BeginTime = TimeSpan.FromMilliseconds(250),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void UpdateSplash()
    {
        if (!splashActive) return;

        long elapsed = Environment.TickCount64 - splashStart;
        bool ready = connected || AppMode.Movies;   // o Media Center não espera o MusicBee
        SplashSub.Text = AppMode.Movies ? loc["splash.m_ready"]   // Media Center: nothing to connect to
            : ready ? loc["splash.ready"] : (string.IsNullOrEmpty(config.Token) ? loc["status.waiting"] : loc["status.connecting"]);

        // Fica pelo menos ~2 s; sai quando conectou (ou desiste de esperar depois de 6 s).
        if (elapsed > 2000 && (ready || elapsed > 6000)) HideSplash();
    }

    private bool exiting;

    private string SplashTitleText() => string.IsNullOrWhiteSpace(config.SplashTitle) ? (AppMode.Movies ? AppMode.Name : loc["menu.title"]) : config.SplashTitle;

    private static Color? ParseColor(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(text.Trim());
        }
        catch
        {
            return null;
        }
    }

    private static string SplashImagePath(string kind) => System.IO.Path.Combine(AppConfig.DataDir, kind switch
    {
        "cover" => "splash_cover.jpg",
        "artist" => "splash_artist.jpg",
        _ => "collage.jpg",   // o mosaico do menu já é guardado em disco
    });

    /// <summary>Media Center's splash screen: a film's backdrop, a different one each time (null: none in the library).</summary>
    private ImageSource? RandomBackdrop()
    {
        if (videoLibrary == null) return null;
        List<string> backdrops = videoLibrary.Items.Select(i => i.Fanart).Concat(videoLibrary.Shows.Values.Select(s => s.Fanart))
            .Where(p => !string.IsNullOrEmpty(p) && System.IO.File.Exists(p)).Select(p => p!).Distinct().ToList();
        if (backdrops.Count == 0) return null;
        return HtpcVideo.Ui.ImageLoader.Load(backdrops[Random.Shared.Next(backdrops.Count)], 1280);
    }

    /// <summary>Media Center's splash screen: a wall of the library's posters (shuffled), drawn once into one picture.</summary>
    private ImageSource? PosterCollage()
    {
        if (videoLibrary == null) return null;
        List<string> posters = videoLibrary.Items.Where(i => !i.IsSeries).Select(i => i.Poster)
            .Concat(videoLibrary.Shows.Values.Select(s => s.Poster))
            .Where(p => !string.IsNullOrEmpty(p) && System.IO.File.Exists(p)).Select(p => p!).Distinct()
            .OrderBy(_ => Random.Shared.Next()).Take(30).ToList();
        if (posters.Count == 0) return null;
        const int columns = 10, rows = 3, w = 192, h = 288;   // 1920 × 864, filled (repeated when there are fewer posters)
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, columns * w, rows * h));
            for (int n = 0; n < columns * rows; n++)
            {
                BitmapSource? poster = HtpcVideo.Ui.ImageLoader.Load(posters[n % posters.Count], w);
                if (poster == null) continue;
                // a staggered wall: every other column a half poster lower
                double x = (n % columns) * w, y = (n / columns) * h - ((n % columns) % 2 == 1 ? h / 2.0 : 0);
                dc.DrawImage(poster, new Rect(x, y, w, h));
                if ((n % columns) % 2 == 1 && n / columns == rows - 1)
                    dc.DrawImage(poster, new Rect(x, y + h, w, h));   // the half left at the bottom
            }
        }
        RenderTargetBitmap bitmap = new(columns * w, rows * h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Cores, imagem de fundo e destaque da tela de abertura/despedida, conforme as opções.</summary>
    private void ApplySplashStyle()
    {
        SplashLayer.Background = new SolidColorBrush(ParseColor(config.SplashColor) ?? Color.FromRgb(0x0A, 0x0A, 0x0E));
        Color text = ParseColor(config.SplashTextColor) ?? Colors.White;
        SplashTitle.Foreground = new SolidColorBrush(text);
        SplashSub.Foreground = new SolidColorBrush(Color.FromArgb(0x99, text.R, text.G, text.B));
        SplashLine.Background = new SolidColorBrush(ParseColor(config.SplashLineColor) ?? accent);

        ImageSource? image = null;
        bool blurred = false;
        if (AppMode.Movies && config.SplashBackground is "posters" or "backdrop")
        {
            try
            {
                image = config.SplashBackground == "posters" ? PosterCollage() : RandomBackdrop();
                blurred = image != null;
            }
            catch (Exception ex)
            {
                CrashLog.Write("tela de abertura: pôsteres", ex);
            }
        }
        else if (config.SplashBackground != "color" && !AppMode.Movies)
        {
            try
            {
                string path = SplashImagePath(config.SplashBackground);
                if (System.IO.File.Exists(path))
                {
                    BitmapImage bitmap = new();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 1600;
                    bitmap.UriSource = new Uri(path);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    image = bitmap;
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("tela de abertura: imagem", ex);
            }
        }
        SplashImage.Source = image;
        SplashImage.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
        // blurred (a little bigger, so the blur's soft edges stay off screen)
        SplashImage.Effect = blurred ? new System.Windows.Media.Effects.BlurEffect { Radius = 26, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance } : null;
        SplashImage.RenderTransformOrigin = new Point(0.5, 0.5);
        SplashImage.RenderTransform = blurred ? new ScaleTransform(1.08, 1.08) : null;
        SplashShade.Opacity = Math.Clamp(config.SplashImageDim, 0, 0.95);
        SplashShade.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Guarda a capa tocando agora (para servir de fundo da próxima abertura). Roda fora do caminho crítico.</summary>
    private void SaveSplashCover(ImageSource? cover)
    {
        if (cover is not BitmapSource bitmap || config.SplashBackground != "cover") return;
        Dispatcher.BeginInvoke(new Action(() => SaveSplashImage(bitmap, "cover")), DispatcherPriority.ApplicationIdle);
    }

    private static void SaveSplashImage(BitmapSource bitmap, string kind)
    {
        try
        {
            System.IO.Directory.CreateDirectory(AppConfig.DataDir);
            JpegBitmapEncoder encoder = new() { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            string path = SplashImagePath(kind);
            string temp = path + ".tmp";
            using (System.IO.FileStream file = System.IO.File.Create(temp)) encoder.Save(file);
            System.IO.File.Move(temp, path, true);
        }
        catch
        {
            // não é essencial
        }
    }

    /// <summary>Guarda uma foto do artista que toca agora, para o fundo da tela de abertura.</summary>
    private async Task SaveSplashArtistAsync(string? name)
    {
        if (config.SplashBackground != "artist" || string.IsNullOrWhiteSpace(name)) return;
        try
        {
            ArtistData? data = await artists.GetAsync(name, BioLanguage(), config.AudioDbKey);
            BitmapSource? photo = data?.Fanart.FirstOrDefault() ?? data?.Thumb;
            if (photo != null) SaveSplashImage(photo, "artist");
        }
        catch
        {
            // sem foto: fica a anterior
        }
    }

    /// <summary>Mostra a tela de abertura por um instante, para ver como as opções ficaram.</summary>
    private void PreviewSplash()
    {
        if (exiting) return;
        ApplySplashStyle();
        SplashTitle.BeginAnimation(OpacityProperty, null);
        SplashSub.BeginAnimation(OpacityProperty, null);
        SplashLine.BeginAnimation(WidthProperty, null);
        SplashTitle.Opacity = 1;
        SplashSub.Opacity = 1;
        SplashLine.Width = 280;
        SplashLine.Opacity = 1;
        SplashTitle.Text = SplashTitleText();
        SplashSub.Text = loc["splash.ready"];
        SplashLayer.BeginAnimation(OpacityProperty, null);
        SplashLayer.Visibility = Visibility.Visible;
        SplashLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(300)));

        DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(2400) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(500));
            fade.Completed += (_, _) => { if (!splashActive && !exiting) SplashLayer.Visibility = Visibility.Collapsed; };
            SplashLayer.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    /// <summary>Sair do programa: pelo mini player some com o fade dele; pelo principal mostra a tela de despedida e esmaece.</summary>
    private void BeginExit()
    {
        if (exiting) return;
        exiting = true;

        bool fromMini = miniWindow is { IsVisible: true } && (MiniFocused || !IsVisible);
        if (fromMini)
        {
            miniWindow!.PopOut(() => Close());
            return;
        }

        if (!config.ExitSplash || !IsVisible)
        {
            Close();
            return;
        }

        splashActive = false;
        SplashTitle.BeginAnimation(OpacityProperty, null);
        SplashSub.BeginAnimation(OpacityProperty, null);
        SplashLine.BeginAnimation(WidthProperty, null);
        ApplySplashStyle();
        SplashTitle.Text = string.IsNullOrWhiteSpace(config.SplashGoodbye) ? loc["splash.goodbye"] : config.SplashGoodbye;
        SplashSub.Text = "";
        SplashTitle.Opacity = 0;
        SplashLine.Width = 0;
        SplashLayer.BeginAnimation(OpacityProperty, null);
        SplashLayer.Visibility = Visibility.Visible;

        DoubleAnimation layerIn = new(0, 1, TimeSpan.FromMilliseconds(380));
        SplashLayer.BeginAnimation(OpacityProperty, layerIn);
        SplashTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(520)) { BeginTime = TimeSpan.FromMilliseconds(180) });
        SplashLine.BeginAnimation(WidthProperty, new DoubleAnimation(0, 280, Motion.TvMs(700))
        {
            BeginTime = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

        // depois de um momento, o texto esmaece e a janela fecha
        DispatcherTimer hold = new() { Interval = TimeSpan.FromMilliseconds(1250) };
        hold.Tick += (_, _) =>
        {
            hold.Stop();
            DoubleAnimation textOut = new(0, TimeSpan.FromMilliseconds(380));
            textOut.Completed += (_, _) => Close();
            SplashTitle.BeginAnimation(OpacityProperty, textOut);
            SplashLine.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Motion.TvMs(380)));
        };
        hold.Start();
    }

    private void HideSplash()
    {
        if (!splashActive) return;
        splashActive = false;

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(650));
        fade.Completed += (_, _) => { if (!splashActive) SplashLayer.Visibility = Visibility.Collapsed; };
        SplashLayer.BeginAnimation(OpacityProperty, fade);
        RefreshHints();
    }
}
