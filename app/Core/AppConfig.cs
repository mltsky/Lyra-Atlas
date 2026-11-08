using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HtpcPlayer.Core;

/// <summary>Configuração do usuário, em %AppData%\HtpcPlayer\config.json.</summary>
public sealed class AppConfig
{
    // ---- Conexão com o plugin do MusicBee
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 8765;
    public string Token { get; set; } = "";
    public bool AutoConnect { get; set; } = true;        // lê porta/token de bridge.json, gravado pelo plugin

    // ---- MusicBee
    public bool LaunchMusicBee { get; set; } = true;
    public string LaunchMode { get; set; } = "minimized"; // minimized | hidden | normal
    public string MusicBeePath { get; set; } = "";

    // ---- Janela
    public bool Fullscreen { get; set; }
    public bool RememberWindow { get; set; } = true;
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    // ---- Aparência (null = usar o valor do tema)
    public string Language { get; set; } = "auto";
    public string Theme { get; set; } = "metro-dark";
    public string IconPack { get; set; } = "";
    public string MenuFont { get; set; } = "";            // "" = a do tema; vale para menus, biblioteca e configurações
    public string LyricsFont { get; set; } = "";          // "" = a do tema
    public string? BackgroundMode { get; set; }           // blur | colors | solid
    public int? BlurRadius { get; set; }
    public double DimBoost { get; set; }                  // somado ao escurecimento do tema (-0.4 a +0.4)
    public int? CoverRadius { get; set; }                 // cantos da capa do álbum
    public bool? RoundBars { get; set; }                  // barras de progresso/volume arredondadas
    public double? ScreenDim { get; set; }                // escurecimento atrás das telas cheias (null = o do tema)
    public string ArtistShape { get; set; } = "circle";   // circle | squircle | rounded (foto do artista)
    public int ArtistRotateSeconds { get; set; } = 15;    // troca de foto no fundo "artista"
    public bool ShowVolume { get; set; } = true;
    public string RatingMode { get; set; } = "popup";     // popup | inline
    public bool ShowHints { get; set; } = true;
    public bool ShowSplash { get; set; } = true;
    public bool MinimizeToTray { get; set; }               // minimizar o player principal esconde a janela e deixa um ícone na bandeja
    public string SplashTitle { get; set; } = "";          // vazio = o nome do programa
    public string SplashBackground { get; set; } = "color"; // color | cover (última capa tocada) | artist (última foto de artista) | collage (último mosaico do menu)
    public string SplashColor { get; set; } = "#0A0A0E";   // cor de fundo
    public string SplashTextColor { get; set; } = "";      // vazio = branco
    public string SplashLineColor { get; set; } = "";      // vazio = cor de destaque do tema
    public double SplashImageDim { get; set; } = 0.5;      // escurecimento sobre a imagem de fundo
    public string SplashGoodbye { get; set; } = "";        // vazio = "Até logo"
    public bool ExitSplash { get; set; } = true;          // tela de despedida com fade ao sair do player principal
    public string StartScreen { get; set; } = "menu";      // menu | nowplaying
    public bool UppercaseMenus { get; set; }               // menu principal, categorias e títulos em MAIÚSCULAS
    public bool UppercaseTabs { get; set; }                // abas da biblioteca em MAIÚSCULAS
    public string QueueAddMode { get; set; } = "ask";      // ask | next | last
    public bool VolumeSmooth { get; set; } = true;         // volume com rampa suave e aceleração ao segurar
    public double BioBackground { get; set; }              // opacidade do fundo do painel de biografia (0 = transparente)
    public string SortArtists { get; set; } = "name";
    public bool SortArtistsDesc { get; set; }
    public string SortAlbums { get; set; } = "artist";
    public bool SortAlbumsDesc { get; set; }
    public string SortTracks { get; set; } = "title";
    public bool SortTracksDesc { get; set; }

    // Segunda ordenação (desempate): "none" = sem segunda
    public string SortArtists2 { get; set; } = "none";
    public bool SortArtists2Desc { get; set; }
    public string SortAlbums2 { get; set; } = "none";
    public bool SortAlbums2Desc { get; set; }
    public string SortTracks2 { get; set; } = "none";
    public bool SortTracks2Desc { get; set; }

    // Aparência da biblioteca. null = o padrão do tema.
    public string? ArtistsView { get; set; }               // grid | list
    public int? ArtistsScale { get; set; }                 // % (50–200)
    public string? AlbumsView { get; set; }                // grid | list
    public int? AlbumsScale { get; set; }
    public string? TracksView { get; set; }                // list | compact
    public int? TracksScale { get; set; }
    public int? AlbumTracksScale { get; set; }             // tamanho na página do álbum (null = igual à aba Faixas)
    public bool? TracksCovers { get; set; }                // capa ao lado de cada faixa na aba Faixas
    public string? AlbumCaption { get; set; }              // below | overlay
    public string? AlbumCaptionBackground { get; set; }    // color | dark | none
    public string? AlbumCaptionAlign { get; set; }         // left | center
    public bool? AlbumShowArtist { get; set; }
    public bool? AlbumShowMeta { get; set; }               // ano · tipo de lançamento
    public double KeyboardOpacity { get; set; } = 0.96;     // transparência do painel do teclado na tela (0,3 a 1)
    public double KeyboardDim { get; set; } = 0.7;          // quanto o resto da tela escurece atrás do teclado
    public string KeyboardLayout { get; set; } = "center";  // center | bottom (largura da tela, colado na base)
    public int KeyboardKeyHeight { get; set; } = 40;        // altura das teclas do teclado na base da tela (px)
    public bool KeyboardKeyBg { get; set; } = true;         // o fundo pequeno de cada tecla
    public string MenuBlur { get; set; } = "off";           // off | screen (tela inteira) | card (só atrás do cartão do menu)
    public string KeyboardBlur { get; set; } = "off";       // off | screen | card (só atrás do cartão do teclado)
    public double MenuCardOpacity { get; set; } = 1.0;      // opacidade do cartão dos menus (0,2 a 1)
    public bool QueueJumpKeepsPrevious { get; set; } = true;   // escolher uma faixa da fila NÃO apaga as anteriores (vão para o fim)
    public bool ShowToasts { get; set; } = true;               // avisos de texto (toasts) e mensagens do mini player
    public bool FavoriteHoldBans { get; set; } = true;         // segurar o botão de favoritar bane a faixa
    public bool MenuHeaderOptionsWord { get; set; } = true;   // "Opções de faixa" (true) ou só "Faixa" (false) no cabeçalho
    public bool MenuHeaderUppercase { get; set; }             // cabeçalhos dos menus em MAIÚSCULAS
    public string MenuHeader { get; set; } = "item";        // item (nome do item selecionado) | kind (Faixa/Álbum/Artista ou a categoria) | off
    public bool MenuGroupRatings { get; set; }              // no menu de favoritos/nota: notas juntas, favoritos depois e banir por último
    public bool LyricsDefaultOn { get; set; }               // o Tocando agora abre com a letra ligada
    public bool BioFavoriteButton { get; set; } = true;     // R3 no painel do artista favorita o artista
    public bool BioGallery { get; set; } = true;            // → de novo, no painel do artista, abre a galeria de imagens
    public bool QueueTechInfo { get; set; } = true;         // ← de novo, no painel da fila, mostra as informações técnicas do arquivo
    public bool ShowDevSettings { get; set; }               // mostra as opções de desenvolvimento/diagnóstico
    public bool SettingsGroupMarker { get; set; } = true;   // subcategorias das configurações com destaque (sem seta)
    public bool MenuFlattenSingle { get; set; } = true;     // categoria com um só item: o item aparece direto no menu (sem submenu)
    public bool MenuScroll { get; set; } = true;            // menus com muitas opções rolam, com altura fixa
    public int MenuMaxRows { get; set; } = 10;              // quantas opções aparecem antes de rolar
    public bool MiniKeyboardFlush { get; set; }             // no mini, o teclado encosta nas laterais/base da janela
    public string HeartColor { get; set; } = "theme";       // theme | album | white: cor dos corações (favoritos)
    public bool BackToLibrary { get; set; } = true;         // Voltar no "Tocando agora" (aberto pela biblioteca) volta à biblioteca
    public string RatePopupMode { get; set; } = "track";    // track | album | both: o que o pop-up de nota avalia
    public bool RatePopupFavorite { get; set; }             // mostra "favoritar o álbum" no pop-up de nota
    public string ArtistFilter { get; set; } = "all";       // all | favorites: filtra a aba Artistas
    public string UiCapitalize { get; set; } = "off";       // off | words | second: maiúscula nas palavras dos rótulos da interface
    public string KeyboardCapitalize { get; set; } = "off"; // off | words (toda palavra) | second (palavras depois da primeira)
    public bool KeyboardTopFade { get; set; }               // a borda de cima do teclado some em degradê
    public bool MiniDebug { get; set; }                     // tela de diagnóstico no mini (para capturas)
    public bool FavoritesTab { get; set; } = true;         // aba "Favoritos" (álbuns favoritos) na biblioteca
    public string AlbumFilter { get; set; } = "all";       // all | favorites | rated: filtra a aba Álbuns e a busca
    public bool? AlbumTrackCovers { get; set; }            // capa em cada linha da lista de faixas do álbum

    public int? LibraryCoverRadius { get; set; }           // canto das capas na biblioteca (null = tema)
    public string TrackPlayMode { get; set; } = "from_here";  // from_here | only_track: o que A faz numa faixa da lista
    public string? HighlightStyle { get; set; }               // estilo da marca de seleção (null = o do tema)
    public string? SparkleStyle { get; set; }                 // sparkle | bokeh | stars | dust (null = o do tema)
    public bool PluginShortTitles { get; set; }               // usa o título curto dos itens de plugin ("Watch Music Video")
    public string? VideoSearchQuery { get; set; }             // texto de busca do vídeo (null = o padrão). Campos: {artist} {title} {album} {year}
    public bool NowPlayingVideoButton { get; set; }           // botão de vídeo na fileira de controles do Tocando agora
    public bool VideoPausesMusic { get; set; } = true;        // pausa a música enquanto um vídeo (plugin) toca dentro do player
    public bool MouseHoverSelect { get; set; } = true;        // passar o mouse seleciona o item
    public bool MouseHideIdle { get; set; } = true;           // esconde o ponteiro depois de alguns segundos parado
    public bool MouseNavButton { get; set; } = true;          // botão de voltar/menu na tela quando o mouse se mexe
    public bool? Sparkles { get; set; }                       // brilhos cintilantes (null = o do tema)
    // Busca, edição de tags, som e interface (null = o padrão do tema)
    public bool SearchLive { get; set; } = true;               // a lista filtra enquanto você digita
    public bool ConfirmTagSave { get; set; } = true;           // pergunta antes de gravar tags nos arquivos
    public bool SoundEnabled { get; set; } = true;
    public double SoundVolume { get; set; } = 0.35;
    public string? SoundPack { get; set; }                     // null = o do tema
    public bool SoundMove { get; set; } = true;                // som ao mover a seleção
    public bool SoundStartup { get; set; } = true;
    public int LyricsSyncOffsetMs { get; set; } = 220;         // compensa o tempo de reação ao marcar as linhas
    public string? Transition { get; set; }                    // slide | rise | fade | none
    public int? TransitionMs { get; set; }
    public string? TabStyle { get; set; }                      // underline | pill | plain
    // Romanização: mostra o nome romanizado (menor e mais apagado) ao lado do original
    public bool RomanizeEnabled { get; set; } = true;
    public bool RomanizeOnline { get; set; } = true;           // consulta online para kanji/hanzi (guardada em disco); desligada: só hangul, kana, cirílico e grego
    public string RomanizeStyle { get; set; } = "dot";         // dot (nome · romanização) | paren (nome (romanização))
    public bool RomanizeNowPlaying { get; set; } = true;
    public bool RomanizeArtists { get; set; } = true;
    public bool RomanizeAlbums { get; set; } = true;
    public bool RomanizeTracks { get; set; } = true;           // aba Faixas e página do álbum
    public bool RomanizeQueue { get; set; } = true;
    // Mini player (painel flutuante)
    public bool MiniTopmost { get; set; } = true;              // sempre por cima das outras janelas
    public double? MiniLeft { get; set; }                      // canto superior esquerdo do cartão (null = canto inferior direito da tela)
    public double? MiniTop { get; set; }
    public string MiniHotkey { get; set; } = "Ctrl+Alt+M";
    public string MiniBackground { get; set; } = "cover";      // cover (capa desfocada) | colors (cores do álbum) | artist (foto do artista) | none
    public double MiniDim { get; set; } = 0.55;                // quanto escurecer o fundo (0 a 0,9)
    public bool MiniAnimations { get; set; } = true;
    public double MiniAnimSpeed { get; set; } = 1.0;           // 0,5 (lento) a 2,5 (rápido)
    public bool MiniShowPin { get; set; } = true;             // o alfinete de "sempre por cima" no cabeçalho
    public bool MiniShowName { get; set; } = true;            // o nome ("Mini player" / da página) no cabeçalho
    public bool MiniHidesMain { get; set; } = true;           // ao abrir o mini player, esconde o player principal
    public bool MiniReturnsToMain { get; set; }               // ao fechar o mini player, volta ao principal (sempre; senão só se ele estava em foco)
    public bool MiniLyricsOverlay { get; set; }               // a letra aparece SOBRE a capa (com um escurecimento transparente), em vez de escondê-la
    public bool MiniLyricsSingleLine { get; set; }         // letra de uma linha só (embaixo do volume e sobre a capa)
    public bool MiniLyricsItalic { get; set; }             // letra em itálico no mini player
    public bool MiniProgressDot { get; set; } = true;      // bolinha no fim da barra de progresso
    public bool MiniVolumePercent { get; set; }            // mostra a porcentagem do volume
    public bool MiniLyricsBelow { get; set; }              // lista de letras rolando abaixo da barra de volume
    public bool MiniNextCover { get; set; } = true;        // capa no cartão "A seguir"
    public string MiniNextBackground { get; set; } = "glass";   // glass | match | black
    public double MiniScale { get; set; } = 1.0;           // tamanho da janela (0,6 a 1,8)
    public bool MiniShowMainEntry { get; set; } = true;    // "Abrir o player principal" no menu do mini
    public bool MiniHoldBackForMain { get; set; } = true;  // segurar "voltar" abre o player principal
    public bool MiniVolumeAlways { get; set; }                // a barra de volume fica sempre visível no "Tocando agora" do mini player
    public bool MiniLyrics { get; set; }                    // a letra no lugar da capa     // atalho global (vale mesmo em segundo plano); vazio = sem atalho
    // Menu principal e destaque
    public bool MenuShowSearch { get; set; } = true;           // "Buscar" no menu principal
    public bool MenuShowQueue { get; set; } = true;            // "Fila" no menu principal
    public bool MenuHoldForMini { get; set; } = true;          // segurar "voltar" (círculo/B) no menu principal abre o mini player
    public bool AccentFromAlbum { get; set; }                  // a cor de destaque vem da capa, em tom pastel (mais clara e menos saturada)
    public bool SoftwareRendering { get; set; }                // desenha pela CPU em vez da placa de vídeo (vale ao reiniciar)
    public bool? EdgeFade { get; set; }                        // esmaece o que é cortado nas bordas das listas (null = o do tema)
    public int? EdgeFadeSize { get; set; }
    public string? HintPosition { get; set; }                  // left | center | right
    public string ControllerMode { get; set; } = "auto";       // auto | xinput | directinput (PlayStation e genéricos)
    public bool RememberTabSelection { get; set; } = true; // lembra o artista/álbum aberto ao trocar de aba

    // Menu principal
    public string? MenuAlign { get; set; }                 // left | center | right (null = tema)
    public string MenuTitle { get; set; } = "htpc";        // htpc | music | musicbee | hidden
    public string MenuBackground { get; set; } = "default"; // default | artists | collage
    public bool ShowBuildTag { get; set; } = true;         // mostra a versão no título das configurações

    // Fundos das páginas da biblioteca
    public string ArtistPageBackground { get; set; } = "photo";   // off | photo
    public string AlbumPageBackground { get; set; } = "cover";    // off | cover | colors

    // Biografia
    public bool ShowBioSource { get; set; } = true;

    // Letras
    public double LyricsUnfocusedOpacity { get; set; } = 0.55;   // opacidade das linhas fora de foco
    public string LyricsHighlight { get; set; } = "text";         // text | accent | #RRGGBB (cor da linha atual)

    // Janela e MusicBee
    public bool CloseMusicBeeOnExit { get; set; }
    public bool KeepFocusAfterLaunch { get; set; } = true;

    // Visualizador de espectro
    public string SpectrumPlacement { get; set; } = "off";       // off | bottom | top | background
    public string SpectrumStyle { get; set; } = "bars";          // bars | mirror | line | dots | blocks
    public string SpectrumColors { get; set; } = "accent";       // accent | gradient | white | rainbow
    public double SpectrumOpacity { get; set; } = 0.55;
    public int SpectrumBands { get; set; } = 48;
    public int SpectrumHeight { get; set; } = 180;
    public bool SpectrumOnMenu { get; set; }                     // também no menu principal

    public string PluginLogDir { get; set; } = "";         // pasta do log do plugin (vem do bridge.json)
    public bool OpenNowPlayingOnPlay { get; set; } = true; // ao escolher música na biblioteca, abre o "Tocando agora"
    public string AudioDbKey { get; set; } = "";          // chave pessoal do TheAudioDB (opcional)
    public string ButtonStyle { get; set; } = "xbox";     // xbox | playstation
    public string ButtonColors { get; set; } = "color";   // color | mono (guias de botão sem cor)
    public double GlyphScale { get; set; } = 0.9;         // tamanho dos guias de botão (0.6 a 1.4)

    // ---- Letras
    public string LyricsStyle { get; set; } = "scroll";   // scroll | focus
    public double LyricsScale { get; set; } = 1.0;
    public string LyricsAlign { get; set; } = "theme";     // theme | left | center
    public bool LyricsItalic { get; set; }                 // todas as linhas em itálico
    public bool LyricsBoldCurrent { get; set; }            // linha atual em negrito
    public int LyricsOffsetMs { get; set; }               // positivo = letra aparece antes
    public bool LyricsHidesExtras { get; set; } = true;   // esconde volume/estrelas para dar espaço à letra

    // ---- Atalhos (só o que o usuário mudou; o resto vem do padrão). Nome da ação -> lista de teclas/botões
    public Dictionary<string, List<string>> KeyBindings { get; set; } = new();
    public Dictionary<string, List<string>> PadBindings { get; set; } = new();

    [JsonIgnore] public bool CreatedNow { get; private set; }
    [JsonIgnore] public bool Invalid { get; private set; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HtpcPlayer");

    public static string ConfigPath => Path.Combine(DataDir, "config.json");
    public static string BridgeFilePath => Path.Combine(DataDir, "bridge.json");

    public static AppConfig Load()
    {
        if (File.Exists(ConfigPath))
        {
            try
            {
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Options) ?? new AppConfig();
            }
            catch
            {
                // Arquivo com erro de sintaxe: usa o padrão em memória e NÃO sobrescreve o arquivo do usuário.
                return new AppConfig { Invalid = true };
            }
        }

        AppConfig created = new() { CreatedNow = true };
        created.Save();
        return created;
    }

    public void Save()
    {
        if (Invalid) return;
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, Options));
        }
        catch
        {
            // sem permissão de escrita: ignora
        }
    }

    /// <summary>
    /// Lê porta e token de %AppData%\HtpcPlayer\bridge.json, que o plugin grava ao iniciar.
    /// Devolve true se algo mudou. Chamado a cada tentativa de conexão, então um token novo é pego sozinho.
    /// </summary>
    public bool TryApplyBridgeFile()
    {
        if (!AutoConnect) return false;
        try
        {
            if (!File.Exists(BridgeFilePath)) return false;

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(BridgeFilePath));
            JsonElement root = doc.RootElement;

            string token = root.TryGetProperty("token", out JsonElement t) ? t.GetString() ?? "" : "";
            int port = root.TryGetProperty("port", out JsonElement p) && p.TryGetInt32(out int pv) ? pv : Port;
            string host = root.TryGetProperty("host", out JsonElement h) ? h.GetString() ?? Host : Host;
            if (root.TryGetProperty("log_dir", out JsonElement logDir)) PluginLogDir = logDir.GetString() ?? PluginLogDir;
            if (token.Length == 0) return false;

            bool changed = token != Token || port != Port || host != Host;
            Token = token;
            Port = port;
            Host = host;
            return changed;
        }
        catch
        {
            return false;
        }
    }
}
