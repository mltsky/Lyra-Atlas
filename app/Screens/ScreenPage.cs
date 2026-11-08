using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Theming;

namespace HtpcPlayer.Screens;

public enum ScreenId { NowPlaying, Menu, Library, Playlists, Queue, Settings, Controls, TagEditor, LyricsSync }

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

    void ShowToast(string text);

    /// <summary>Ações dos plugins para uma faixa, álbum ou artista (vazio se não houver nenhuma).</summary>
    List<PopupItem> PluginItems(PluginContext context);
    void RefreshHints();
    void RequestQueue();
    void ExitApp();

    // ---- busca, edição de tags, letras sincronizadas

    /// <summary>Caixa de texto com teclado na tela (controle) ou digitação normal (teclado).</summary>
    void ShowTextEntry(string title, string initial, Action<string> onAccept, Action<string>? onChanged = null, Action? onCancel = null);

    /// <summary>Escolha de uma imagem entre várias (capas encontradas na internet, por exemplo).</summary>
    void ShowImagePicker(string title, IReadOnlyList<PickerItem> items, Action<int> onPicked, bool wide = false);

    /// <summary>Abre a biblioteca já pedindo o texto da busca.</summary>
    void StartSearch();

    /// <summary>Edição de tags de uma faixa ou de um álbum inteiro.</summary>
    void EditTags(IReadOnlyList<LibTrack> tracks, bool wholeAlbum, string heading);

    /// <summary>Sincroniza a letra (sem tempos) da faixa que está tocando.</summary>
    void SyncLyrics();

    /// <summary>Edita (tempos e texto) a letra sincronizada da faixa que está tocando.</summary>
    void EditSyncedLyrics();

    /// <summary>Ressincroniza a letra que já tem tempos (refaz o tempo de cada linha, como na sincronização normal).</summary>
    void ResyncLyrics();

    double PositionMs { get; }
    double DurationMs { get; }
    bool IsPlaying { get; }
    void SeekTo(double ms);
    void TogglePlayPause();

    /// <summary>Romanização de nomes (japonês, chinês, coreano, russo...).</summary>
    Romanizer Romanizer { get; }

    /// <summary>A romanização está ligada para este lugar?</summary>
    bool RomanizationOn(RomanPlace place);

    /// <summary>Edita a romanização dos nomes dados (escolhe qual, se houver mais de um) e guarda a edição.</summary>
    void EditRomanization(IReadOnlyList<string> names);

    /// <summary>Recarrega a biblioteca inteira do MusicBee (depois de desfazer uma edição, por exemplo).</summary>
    void ReloadLibrary();

    // ---- mini player (painel flutuante)
    PlayerState Player { get; }
    HtpcPlayer.Lyrics.LyricsDoc? CurrentLyrics { get; }
    bool MiniTopmost { get; }
    void ToggleMiniTopmost();
    void DragMiniWindow();
    void ExitMiniMode();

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
