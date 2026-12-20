using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Theming;

namespace HtpcPlayer.Screens;

public enum ScreenId { NowPlaying, Menu, Library, Playlists, Queue, Settings, Controls, TagEditor, LyricsSync, Videos, Review }

/// <summary>O que fazer com músicas escolhidas numa lista.</summary>
public enum QueueMode { Now, Next, Last, Shuffle }

/// <summary>Formato da foto do artista.</summary>
public enum ShapeKind { Circle, Squircle, Rounded, Square }

/// <summary>Aparência da biblioteca já resolvida: o que o usuário escolheu, ou o padrão do tema.</summary>
public sealed record LibraryLook(
    string ArtistsView, int ArtistsScale,
    string AlbumsView, int AlbumsScale,
    string TracksView, int TracksScale,
    string AlbumCaption, string AlbumCaptionBackground, string AlbumCaptionAlign,
    bool AlbumShowArtist, bool AlbumShowMeta, bool AlbumTrackCovers, int CoverRadius,
    int AlbumTracksScale = 100, bool TracksCovers = true)
{
    public bool ArtistsAsList => ArtistsView == "list";
    public bool AlbumsAsList => AlbumsView == "list";
    public bool TracksCompact => TracksView == "compact";
    public bool CaptionOverlay => AlbumCaption == "overlay";
    public bool CaptionCentered => AlbumCaptionAlign == "center";

    public static LibraryLook From(LibraryDef d, AppConfig c) => new(
        c.ArtistsView ?? d.ArtistsView, Math.Clamp(c.ArtistsScale ?? d.ArtistsScale, 50, 220),
        c.AlbumsView ?? d.AlbumsView, Math.Clamp(c.AlbumsScale ?? d.AlbumsScale, 50, 220),
        c.TracksView ?? d.TracksView, Math.Clamp(c.TracksScale ?? d.TracksScale, 50, 220),
        c.AlbumCaption ?? d.AlbumCaption, c.AlbumCaptionBackground ?? d.AlbumCaptionBackground, c.AlbumCaptionAlign ?? d.AlbumCaptionAlign,
        c.AlbumShowArtist ?? d.AlbumShowArtist, c.AlbumShowMeta ?? d.AlbumShowMeta, c.AlbumTrackCovers ?? d.AlbumTrackCovers,
        Math.Clamp(c.LibraryCoverRadius ?? d.CoverRadius, 0, 40),
        Math.Clamp(c.AlbumTracksScale ?? c.TracksScale ?? d.AlbumTracksScale, 50, 220), c.TracksCovers ?? d.TracksCovers);
}

/// <summary>Cores, fonte e formas das telas cheias (recalculadas quando o tema, a capa ou as configurações mudam).</summary>
public sealed class ScreenTheme
{
    public Color Text { get; }
    public Color Secondary { get; }
    public Color Dim { get; }
    public Color Accent { get; }
    public FontFamily Font { get; }

    /// <summary>Fonte dos títulos, abas e itens do menu (a do título do tema, se ele pedir para valer em todas as telas).</summary>
    public FontFamily TitleFont { get; }
    public ShapeKind ArtistShape { get; }
    public ScreensDef Def { get; }
    public LibraryLook Look { get; }
    public UiDef Ui { get; }

    public Brush TextBrush { get; }
    public Brush SecondaryBrush { get; }
    public Brush DimBrush { get; }
    public Brush AccentBrush { get; }

    public Color PanelFill { get; }        // menus de contexto
    public Color PanelStroke { get; }

    /// <summary>Como o item selecionado é marcado: o estilo do usuário, ou o do tema (barra, bolinha, preenchimento, degradê...).</summary>
    public SelectionMark Mark { get; }
    /// <summary>The outline of a chosen card, tile or cover: the accent, moving when Selection motion is on.</summary>
    public Brush FrameBrush => Mark.Frame;

    public ScreenTheme(Color text, Color secondary, Color dim, Color accent, FontFamily font, ShapeKind artistShape,
        ScreensDef def, LibraryLook look, string? highlightOverride = null, FontFamily? titleFont = null, UiDef? ui = null)
    {
        Text = text;
        Secondary = secondary;
        Dim = dim;
        Accent = accent;
        Font = font;
        TitleFont = titleFont ?? font;
        Ui = ui ?? new UiDef();
        ArtistShape = artistShape;
        Def = def;
        Look = look;

        TextBrush = Frozen(text);
        SecondaryBrush = Frozen(secondary);
        DimBrush = Frozen(dim);
        AccentBrush = Frozen(accent);

        Mark = new SelectionMark(SelectionMark.Parse(string.IsNullOrWhiteSpace(highlightOverride) ? def.Highlight : highlightOverride),
            accent, def.HighlightOpacity);

        PanelFill = ThemeService.ParseColor(def.PanelColor, Color.FromArgb(0xF2, 0x14, 0x14, 0x18));
        PanelStroke = ThemeService.ParseColor(def.PanelBorder, Color.FromArgb(0x30, 255, 255, 255));
    }

    private static Brush Frozen(Color c)
    {
        SolidColorBrush b = new(c);
        b.Freeze();
        return b;
    }
}

/// <summary>O que as telas precisam do restante do aplicativo.</summary>
/// <summary>What the mini player shows of the video playing in the background.</summary>
public sealed record BackgroundVideoState(string Title, string Sub, double PositionMs, double DurationMs, bool Playing);

public interface IScreenHost
{
    AppConfig Config { get; }
    Localizer Loc { get; }

    /// <summary>Ícone do botão/tecla que faz a ação (null = as setas/direcional). Null se não houver atalho.</summary>
    FrameworkElement? HintGlyph(InputAction? action, double size);
    InputMap Input { get; }
    ScreenTheme Style { get; }
    LibraryService Library { get; }
    CoverCache Covers { get; }
    ArtistService Artists { get; }
    TrackInfo? CurrentTrack { get; }
    bool PadActive { get; }
    string ButtonStyle { get; }

    void Send(object payload);
    void EnsureLibrary();
    /// <summary>Search lyrics ↔ search music, and the songs found by their lyrics.</summary>
    LyricSearch Lyrics { get; }
    /// <summary>
    /// A button in the open text box (and RT / Tab) that switches something about what is typed (search lyrics ↔ search
    /// music); the label and the box's title follow it. Called right after ShowTextEntry.
    /// </summary>
    void SetEntryToggle(Func<string> label, Action toggle, Func<string>? title = null);
    /// <summary>Autofill for the open text box (called right after ShowTextEntry): see TextEntryPopup.SetSuggestions.</summary>
    void SetEntrySuggestions(Action<string, Action<IReadOnlyList<string>>> provider, Func<string, string, string> apply);
    /// <summary>The library on an album's page (its category shown first).</summary>
    void OpenAlbumInLibrary(string artist, string album, string category, string firstUrl);
    void Navigate(ScreenId id);
    void GoBack();
    void PlayTracks(IReadOnlyList<string> urls, int startIndex);

    /// <summary>Segue a opção "botão de adicionar à fila": pergunta (menu) ou adiciona direto no fim / como próxima.</summary>
    void AddToQueue(IReadOnlyList<string> urls);
    void QueueWith(QueueMode mode, IReadOnlyList<string> urls);
    void SetFavorite(string url, bool value);

    /// <summary>Nota de uma faixa qualquer (meios pontos, 0 a 10), não só a que está tocando.</summary>
    void SetTrackRating(string url, int halves);
    void SetBan(string url, bool value);

    /// <summary>Procura fotos do artista na internet, deixa escolher uma e guarda a escolhida.</summary>
    void ChooseArtistPicture(string artist);

    /// <summary>Procura imagens de fundo para a página do artista e guarda a escolhida.</summary>
    void ChooseArtistBackground(string artist);

    /// <summary>A gallery of a game's, movie's, show's or franchise's covers (or backgrounds) from its sources; the one chosen is kept.</summary>
    void ChooseSoundtrackPicture(SoundtrackPictureRequest request);
    /// <summary>"Find the right game (movie, show, franchise)…": every site's results for a name, to choose the right one.</summary>
    void FindSoundtrack(SoundtrackFindRequest request);

    /// <summary>A group's soundtrack sources (games, movies, shows, anime, franchises): on or off, and their order.</summary>
    void SoundtrackSourcesMenu(string group, Action? back = null, int selected = 0);

    /// <summary>
    /// Quanto escurecer uma imagem de fundo de página: o mesmo escurecimento do "Tocando agora"
    /// (adaptativo: imagem clara escurece mais; mais o ajuste do usuário).
    /// </summary>
    double BackdropDim(double luminance);

    /// <summary>Pede ao MusicBee a duração das faixas (a lista de um álbum). A resposta atualiza as linhas.</summary>
    void RequestTrackLengths(IReadOnlyList<string> urls);
    void ShowPopup(string title, IReadOnlyList<PopupItem> items, int selected = 0);

    /// <summary>Recalcula cores/aparência a partir das configurações (depois de mudar o visual da biblioteca, por exemplo).</summary>
    void RefreshStyle();

    /// <summary>Aplica a opção de MAIÚSCULAS (menus e abas) ao texto.</summary>
    string MenuText(string text);
    string TabText(string text);

    /// <summary>Capa da faixa tocando agora (para o cartão do menu).</summary>
    ImageSource? CurrentCover { get; }

    /// <summary>The picture the theme follows: the song's cover, or the video's while a video is open (backdrops, colors).</summary>
    ImageSource? ThemeCover { get; }

    /// <summary>The artist the theme follows (artist-photo backgrounds): the song's, or the video's while a video is open.</summary>
    string? ThemeArtist { get; }

    void ShowToast(string text);

    // ---- Media Center' mini player ("Now watching")
    /// <summary>Films to offer: the ones in progress (latest first), then the newest not watched yet.</summary>
    IReadOnlyList<HtpcVideo.VideoItem> MiniVideoSuggestions();
    /// <summary>Plays a video: the mini player closes and the main window opens on it.</summary>
    void PlayVideoFromMini(HtpcVideo.VideoItem item);
    /// <summary>Plays a video in the mini mode itself (the floating video).</summary>
    void PlayVideoInMini(HtpcVideo.VideoItem item);
    /// <summary>The video open in the player (playing in the background or not), or null.</summary>
    HtpcVideo.VideoItem? PlayingVideo { get; }
    /// <summary>A video's title as the settings ask (translated, original, both; the show's name for an episode).</summary>
    string VideoTitle(HtpcVideo.VideoItem item);
    /// <summary>A video's backdrop (the show's for an episode), or its poster when it has none.</summary>
    string? VideoBackdrop(HtpcVideo.VideoItem item);
    /// <summary>Media Center' video library (for the mini mode's library), or null.</summary>
    HtpcVideo.VideoLibrary? MiniVideoLibrary { get; }

    /// <summary>Ações dos plugins para uma faixa, álbum ou artista (vazio se não houver nenhuma).</summary>
    List<PopupItem> PluginItems(PluginContext context);
    void RefreshHints();
    void RequestQueue();
    void ExitApp();
    /// <summary>YouTube's TV app, over everything (the main menu's "YouTube").</summary>
    void OpenYoutube();

    /// <summary>Finding music: the source add-on's search (Soulseek…); several: which one first.</summary>
    void OpenFindMusic();

    /// <summary>The new music waiting for its review.</summary>
    void OpenReviewScreen();

    /// <summary>One song's lyrics, downloaded again even though it has some.</summary>
    void ForceLyrics(string url);

    /// <summary>An artist renamed in every tag of its songs (artist, album artist, composer). How many changed.</summary>
    int RenameArtistEverywhere(string from, string to);

    /// <summary>These songs' tags cleaned up (the unwanted fields removed).</summary>
    void CleanTags(IReadOnlyList<string> urls);

    /// <summary>A genre renamed in every song that has it. How many songs changed.</summary>
    int RenameGenre(string from, string to);

    /// <summary>The album's artwork saved as a picture file: asks where it goes, then writes it there.</summary>
    void SaveAlbumArt(string url, string suggestedName);

    /// <summary>Marks a song as having no lyrics (or not): then none are ever looked up for it.</summary>
    void SetNoLyrics(string url, bool value);
    /// <summary>An album's videos (its folder's, linked to its songs, or its folders' in the video library).</summary>
    IReadOnlyList<Controls.Desktop.AlbumVideo> AlbumVideosFor(AlbumInfo album);
    /// <summary>That video is not part of that album: it no longer shows with it (in both modes).</summary>
    void ExcludeAlbumVideo(AlbumInfo album, HtpcVideo.VideoItem item);
    /// <summary>"Watch the music video" for a song (null: no in-app browser, or a plugin already offers it).</summary>
    PopupItem? MusicVideoItem(PluginContext song);
    /// <summary>"What's new": the latest versions' notes.</summary>
    void ShowWhatsNew();
    /// <summary>The equalizer as menu lines (on/off, the preset, by album, the preamp, the bands: ←→ change them).</summary>
    List<Controls.PopupItem> EqualizerItems();
    /// <summary>The quick search's shortcut registered again (after it changed).</summary>
    void ApplyQuickSearchHotkey();

    /// <summary>The floating lyrics shown, or closed when they are already there.</summary>
    void ToggleFloatingLyrics();

    /// <summary>Their shortcut registered again (it changed in the settings), and their look brought up to date.</summary>
    void ApplyFloatingLyrics();
    /// <summary>The romanized lyrics' settings changed: every mode's lyrics follow.</summary>
    void ApplyLyricsRoman();
    /// <summary>The equalizer's settings kept (the menu closed).</summary>
    void SaveEqualizer();
    /// <summary>Writes the settings as they are now.</summary>
    void SaveConfig();

    // ---- busca, edição de tags, letras sincronizadas

    /// <summary>Caixa de texto com teclado na tela (controle) ou digitação normal (teclado).</summary>
    void ShowTextEntry(string title, string initial, Action<string> onAccept, Action<string>? onChanged = null, Action? onCancel = null);

    /// <summary>Escolha de uma imagem entre várias (capas encontradas na internet, por exemplo).</summary>
    void ShowImagePicker(string title, IReadOnlyList<PickerItem> items, Action<int> onPicked, bool wide = false);

    /// <summary>Abre a biblioteca já pedindo o texto da busca.</summary>
    void StartSearch();

    /// <summary>Edição de tags de uma faixa ou de um álbum inteiro.</summary>
    void EditTags(IReadOnlyList<LibTrack> tracks, bool wholeAlbum, string heading);

    /// <summary>The album has a booklet (a booklet folder's pictures, or PDFs).</summary>
    bool HasBooklet(AlbumInfo album);

    /// <summary>Opens the album's booklet over everything.</summary>
    void OpenBooklet(AlbumInfo album);

    /// <summary>Sincroniza a letra (sem tempos) da faixa que está tocando.</summary>
    void SyncLyrics();

    /// <summary>Edita (tempos e texto) a letra sincronizada da faixa que está tocando.</summary>
    void EditSyncedLyrics();

    /// <summary>Ressincroniza a letra que já tem tempos (refaz o tempo de cada linha, como na sincronização normal).</summary>
    void ResyncLyrics();

    double PositionMs { get; }
    double DurationMs { get; }
    bool IsPlaying { get; }

    /// <summary>A video plays in the background: it is the "now playing" (titles, progress, play/pause are its).</summary>
    bool VideoInBackground { get; }

    /// <summary>The background video full screen again.</summary>
    void ShowVideoFull();

    /// <summary>The video playing in the background (null: none).</summary>
    BackgroundVideoState? BackgroundVideo { get; }

    /// <summary>Play/pause, chapters, ±10 s, volume of the background video.</summary>
    void VideoAction(InputAction action);

    void VideoSeek(double ms);
    void SeekTo(double ms);
    void TogglePlayPause();

    /// <summary>Romanização de nomes (japonês, chinês, coreano, russo...).</summary>
    Romanizer Romanizer { get; }

    /// <summary>A romanização está ligada para este lugar?</summary>
    bool RomanizationOn(RomanPlace place);

    /// <summary>Edita a romanização dos nomes dados (escolhe qual, se houver mais de um) e guarda a edição.</summary>
    void EditRomanization(IReadOnlyList<string> names);

    /// <summary>Edit the translation of one of these names (the tag tools' "translated" form).</summary>
    void EditTranslation(IReadOnlyList<string> names);

    /// <summary>Saves edited (synced) lyrics: Music Player asks where (.lrc, in the song file, both); MusicBee's mode writes the .lrc.</summary>
    void SaveEditedLyrics(string url, string text, Action saved);

    /// <summary>Recarrega a biblioteca inteira do MusicBee (depois de desfazer uma edição, por exemplo).</summary>
    void ReloadLibrary();

    // ---- mini player (painel flutuante)
    PlayerState Player { get; }
    HtpcPlayer.Lyrics.LyricsDoc? CurrentLyrics { get; }
    bool MiniTopmost { get; }
    void ToggleMiniTopmost();
    void DragMiniWindow();
    void ExitMiniMode();

    /// <summary>"Watch the music video" rows for a song: its linked videos whose files are there. Empty: none.</summary>
    IEnumerable<PopupItem> LinkedVideoItems(string trackUrl);

    /// <summary>The tag tools for these songs (MusicBrainz, clean the tags, rename and move): the library's "Tags" menu.</summary>
    IEnumerable<PopupItem> TagToolItems(IReadOnlyList<string> urls, string name, Action? back = null);   // back: the menu its own menus return to

    /// <summary>"Review new music" (with how many releases wait), when the new-music folder is set up.</summary>
    IEnumerable<PopupItem> ReviewItems();

    /// <summary>An action of the review screen on a release (add, mb, cover, category, album, track, ready, later, refuse...).</summary>
    void ReviewAction(string action, string id, string? path = null);

    /// <summary>How many videos (music videos, concerts, DVDs) a music-library artist has. 0: none.</summary>
    int ArtistVideoCount(string artist);

    /// <summary>Opens the artist's videos (Videos page, inside the artist).</summary>
    void OpenArtistVideos(string artist);

    /// <summary>Um comando do player (tocar/pausar, anterior, próxima, favorito, volume...) vindo do mini player.</summary>
    void PlayerAction(InputAction action);

    /// <summary>As opções do mini player (as mesmas aparecem em Configurações e na página de configurações do próprio mini player).</summary>
    IReadOnlyList<MiniSetting> MiniSettings { get; }

    /// <summary>Pede a fila ao MusicBee para a página de fila do mini player (a resposta chega em <c>MiniPanel.OnQueue</c>).</summary>
    void RequestMiniQueue(int offset, int limit);

    /// <summary>Pergunta ao MusicBee qual é a próxima faixa da fila (para o cartão "A seguir" do mini player).</summary>
    void RequestMiniNext();

    /// <summary>Segurar "voltar" no menu do mini player: abre o player principal e esconde o mini.</summary>
    void OpenMainFromMini();
    void HideMiniPlayer();

    /// <summary>Dá nota (0 a 5 estrelas) à faixa que está tocando.</summary>
    void SetRating(int halves);   // nota em meios pontos (0 a 10)
}

/// <summary>Base das telas cheias: recebe as ações de entrada e informa os guias de botão que devem aparecer.</summary>
public abstract class ScreenPage : Grid
{
    protected IScreenHost Host { get; }

    protected ScreenPage(IScreenHost host)
    {
        Host = host;
        SnapsToDevicePixels = true;
    }

    /// <summary>A tela acabou de aparecer.</summary>
    public virtual void OnShow() { }

    /// <summary>A tela vai sair (para parar temporizadores e animações de fundo).</summary>
    public virtual void OnHide() { }

    /// <summary>Cores, fonte ou formato mudaram.</summary>
    public virtual void Restyle() { }

    /// <summary>Os dados (biblioteca, fila, playlists) mudaram.</summary>
    public virtual void DataChanged() { }

    /// <summary>A faixa tocando mudou: por padrão trata como mudança de dados; listas só redesenham as linhas.</summary>
    public virtual void PlayingChanged() => DataChanged();

    /// <summary>Devolve true se a ação foi usada pela tela (senão o aplicativo trata, ex.: "Voltar").</summary>
    public abstract bool HandleAction(InputAction action);

    /// <summary>Atalhos mostrados no rodapé enquanto esta tela está aberta.</summary>
    public virtual IReadOnlyList<(InputAction Action, string LabelKey)> Hints =>
        new List<(InputAction, string)> { (InputAction.Accept, "hint.select"), (InputAction.Back, "hint.back") };

    protected string L(string key) => Host.Loc[key];

    /// <summary>Margem das telas cheias (do tema).</summary>
    protected Thickness PageMargin => new(Host.Style.Def.PageMarginX, 44, Host.Style.Def.PageMarginX, 84);
}
