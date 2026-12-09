namespace HtpcPlayer.Theming;

// Modelo do theme.json. Todos os campos têm padrão: um tema só precisa declarar o que quer mudar.

public sealed class ThemeDefinition
{
    public string Name { get; set; } = "Theme";
    public string Author { get; set; } = "";
    public string IconPack { get; set; } = "material";
    public BackgroundDef Background { get; set; } = new();
    public GlassDef Glass { get; set; } = new();
    public ColorsDef Colors { get; set; } = new();
    public FontsDef Fonts { get; set; } = new();
    public LayoutDef Layout { get; set; } = new();
    public ScreensDef Screens { get; set; } = new();
    public EffectsDef Effects { get; set; } = new();
    public UiDef Ui { get; set; } = new();
}

/// <summary>Comportamento e acabamento da interface inteira (todas as telas), não só do Tocando agora.</summary>
public sealed class UiDef
{
    public string Transition { get; set; } = "slide";     // troca de tela: slide (lado) | rise (sobe) | fade | none
    public int TransitionMs { get; set; } = 260;          // duração da troca
    public string TabStyle { get; set; } = "underline";   // abas da biblioteca: underline | pill | plain
    public bool EdgeFade { get; set; } = true;            // esmaece as bordas de listas e áreas rolantes cortadas (cabeçalho, rodapé)
    public int EdgeFadeSize { get; set; } = 40;           // tamanho do esmaecimento (px)
    public string HintPosition { get; set; } = "left";    // guias de botões: left | center | right
    public string SoundPack { get; set; } = "modern";     // the theme's sound pack (a folder in Sounds; "modern" comes with the app)
    public bool TitleFontOnScreens { get; set; }          // usa fonts.titleFamily nos títulos, abas e itens de menu de TODAS as telas
}

/// <summary>Efeitos animados do tema (todos desligados por padrão). O usuário pode ligar/desligar os brilhos nas configurações.</summary>
public sealed class EffectsDef
{
    public bool Sparkles { get; set; }                  // brilhos cintilantes
    public string SparkleStyle { get; set; } = "sparkle"; // sparkle | bokeh | stars | dust (poeira de fada)
    public int SparkleCount { get; set; } = 36;
    public string SparkleColor { get; set; } = "accent"; // accent | white | #RRGGBB
    public double SparkleSize { get; set; } = 1.0;       // multiplicador
    public double SparkleSpeed { get; set; } = 1.0;      // multiplicador
    public double SparkleOpacity { get; set; } = 0.8;
    public string SparkleLayer { get; set; } = "front";  // front (sobre a interface, sem bloquear cliques) | back (atrás do conteúdo)
    public bool ShimmerTitle { get; set; }              // um reflexo de luz atravessa o título da faixa de tempos em tempos
}

public sealed class BackgroundDef
{
    public string Mode { get; set; } = "blur";       // blur | colors | solid
    public int BlurRadius { get; set; } = 60;
    public double DimMin { get; set; } = 0.35;        // capa escura -> pouco escurecimento
    public double DimMax { get; set; } = 0.72;        // capa clara  -> mais escurecimento
    public double Scale { get; set; } = 1.15;         // amplia a imagem borrada para esconder as bordas
    public string SolidColor { get; set; } = "#101010";
    public double ColorsDim { get; set; } = 0.20;     // escurecimento no modo "colors"
    public double ColorsDarken { get; set; } = 0.60;  // quanto as cores da capa são escurecidas
}

public sealed class GlassDef
{
    public double Opacity { get; set; } = 0.07;       // 0 = sem painel
    public double BorderOpacity { get; set; } = 0.14;
    public double CornerRadius { get; set; } = 0;     // 0 = estilo Metro (quadrado)
    public bool CoverBorder { get; set; } = true;
}

public sealed class ColorsDef
{
    public string Text { get; set; } = "#FFFFFF";
    public string TextSecondary { get; set; } = "#CCFFFFFF";
    public string TextDim { get; set; } = "#80FFFFFF";
    public string Accent { get; set; } = "auto";      // "auto" = cor da capa, ou #RRGGBB fixo
    public string FallbackAccent { get; set; } = "#3AA0FF";
    public string Favorite { get; set; } = "#FF4D6A";
}

public sealed class FontsDef
{
    public string Family { get; set; } = "Segoe UI Light";
    public string TitleFamily { get; set; } = "";     // vazio = igual a Family
    public int TitleSize { get; set; } = 46;
    public int ArtistSize { get; set; } = 18;
    public int AlbumSize { get; set; } = 17;
    public bool ArtistUppercase { get; set; } = true;
    public int LyricsSize { get; set; } = 30;
    public string LyricsAlign { get; set; } = "left"; // left | center
}

public sealed class LayoutDef
{
    public string CoverSide { get; set; } = "left";   // left | right
    public int CoverSize { get; set; } = 560;
    public int ControlSize { get; set; } = 30;
    public bool RoundBars { get; set; } = false;
    public int ControlButtonSize { get; set; } = 54;  // lado de cada botão da fileira
    public int PlayButtonSize { get; set; } = 78;     // diâmetro do botão de play
    public int ControlSpacing { get; set; } = 10;     // espaço entre os botões
}

/// <summary>Aparência das telas cheias (menu, configurações, biblioteca, fila, menus de contexto). O usuário pode sobrepor nas configurações.</summary>
public sealed class ScreensDef
{
    public double Dim { get; set; } = 0.60;                     // escurecimento atrás das telas
    public string Highlight { get; set; } = "both";             // como marcar o item selecionado: bar | fill | both | none
    public double HighlightOpacity { get; set; } = 0.30;        // opacidade do preenchimento do selecionado
    public int RowRadius { get; set; } = 4;                     // canto das linhas de lista
    public string PanelColor { get; set; } = "#F2141418";       // fundo dos menus de contexto
    public string PanelBorder { get; set; } = "#30FFFFFF";
    public int PanelRadius { get; set; } = 14;
    public string MenuAlign { get; set; } = "left";             // menu principal: left | center
    public int MenuItemSize { get; set; } = 40;                 // tamanho da fonte das entradas do menu
    public int MenuItemHeight { get; set; } = 78;
    public bool MenuCard { get; set; } = true;                  // cartão "tocando agora" no menu
    public int TitleSize { get; set; } = 34;                    // títulos das telas e abas
    public int SettingsTitleSize { get; set; } = 42;
    public int SettingsCategorySize { get; set; } = 26;
    public int SettingsRowSize { get; set; } = 20;
    public int PageMarginX { get; set; } = 90;                  // margem lateral das telas
    public LibraryDef Library { get; set; } = new();
}

public sealed class LibraryDef
{
    public string ArtistsView { get; set; } = "grid";           // grid | list
    public int ArtistsScale { get; set; } = 100;                // % do tamanho base
    public string AlbumsView { get; set; } = "grid";            // grid | list
    public int AlbumsScale { get; set; } = 100;
    public string TracksView { get; set; } = "list";            // list | compact
    public int TracksScale { get; set; } = 100;
    public int AlbumTracksScale { get; set; } = 100;            // tamanho das linhas na página do álbum (separado da aba Faixas)
    public bool TracksCovers { get; set; } = true;              // capa ao lado de cada faixa na aba Faixas
    public string AlbumCaption { get; set; } = "below";         // legenda do álbum: below (abaixo da capa) | overlay (sobre a capa)
    public string AlbumCaptionBackground { get; set; } = "color"; // color (cor da capa) | dark (preto transparente) | none
    public string AlbumCaptionAlign { get; set; } = "left";     // left | center
    public bool AlbumShowArtist { get; set; } = true;
    public bool AlbumShowMeta { get; set; } = true;             // ano · tipo de lançamento
    public bool AlbumTrackCovers { get; set; } = false;         // capa em cada linha da lista de faixas do álbum
    public int CoverRadius { get; set; } = 0;                   // canto das capas e fotos na biblioteca (0 = quadrado)
}
