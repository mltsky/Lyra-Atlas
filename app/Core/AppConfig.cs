using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using HtpcPlayer.Core.Local;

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

    // ---- Player engine: the app's own (standalone, the default) or MusicBee through its plugin
    public string PlayerMode { get; set; } = "standalone";   // standalone | musicbee
    public bool StandaloneSetupDone { get; set; }             // the first-run offer (import from MusicBee, folders) was answered
    public List<string> MusicFolders { get; set; } = new();   // folders the standalone library scans (besides MusicBee's files)
    public bool ScanOnStart { get; set; } = true;             // look for new, changed and removed files when the app opens
    public bool MusicBeeImportPlaylists { get; set; } = true; // MusicBee's playlists come in with its library (off: only the songs)
    public bool MusicBeeSyncOnStart { get; set; } = true;     // bring in what is new in MusicBee when the app opens (after one import)
    public string MusicBeeSyncMethod { get; set; } = "export"; // export (MusicBee's XML export, or MusicBee itself if it is open) | launch (opens MusicBee hidden, syncs, closes it)
    public string MusicBeeXmlPath { get; set; } = "";         // "" = found by itself (iTunes Music Library.xml in MusicBee's library folder)
    public bool MusicBeeImported { get; set; }                // a MusicBee library was imported at least once
    public string ReplayGain { get; set; } = "none";          // none | track | album (standalone engine)
    public List<string> CustomTags { get; set; } = new();     // tags of one's own (Settings › Tags and files › Custom tags)
    public double ReplayGainPreamp { get; set; }               // dB added to the ReplayGain
    public double ReplayGainDefault { get; set; } = -7;        // dB for songs without ReplayGain tags
    public bool ReplayGainPeakProtect { get; set; } = true;    // never louder than the song's peak allows (no clipping)

    // ---- Settings › Sound (the app's own player)
    public string AudioDriver { get; set; } = "vlc";           // vlc | vlc_directsound | vlc_waveout | wasapi | wasapi_exclusive | asio | directsound | waveout
    public string? AudioDevice { get; set; }                   // the device's id ("" / null: the default)
    public int AudioBits { get; set; } = 32;                   // 16 | 24 | 32 (floating point)
    public int AudioSampleRate { get; set; }                   // 0: each song's (exclusive, ASIO) or the device's; or a fixed rate
    public int AudioResampleQuality { get; set; } = -1;        // -1: VLC's own; 0..4 SoX quick..very high
    public int AudioBufferMs { get; set; } = 300;
    public bool AudioLoadToMemory { get; set; }
    public string AudioChannels { get; set; } = "auto";        // auto | stereo | mono
    public string AudioUpmix { get; set; } = "off";            // off | quad | 5.1 | 7.1
    public double CrossfadeSec { get; set; }                   // 0: off
    public bool CrossfadeKeepAlbums { get; set; } = true;      // an album's songs in a row are not cross-faded
    public bool CrossfadeOnSkip { get; set; }
    public bool VolumeLog { get; set; }                        // the volume slider along a logarithmic curve
    public bool RemoteApi { get; set; } = true;               // control API for other apps on this computer only (http://127.0.0.1:port/api)
    public int RemoteApiPort { get; set; } = AppMode.Movies ? 8976 : 8975;   // Media Center has its own port (both can run at once)
    public string RemoteApiToken { get; set; } = "";          // "" = none (only this computer can reach it anyway)
    public bool PhoneRemote { get; set; }                     // the phone remote (Android app) on the home network: off until turned on
    public int PhoneRemotePort { get; set; } = 8977;          // its port (the phone finds the computer by itself on UDP 8978)
    public List<PairedPhone> PairedPhones { get; set; } = new();   // phones paired with a code (only a hash of each one's key is kept)
    public bool ShareNowPlaying { get; set; } = true;         // what is playing goes to Windows' media overlay, media keys and other apps
    public Dictionary<string, string> TagFieldNames { get; set; } = new(); // own tag names for disc_name, release_type, media_type, label, mood, publisher

    // ---- Tags and files (Music Player's own engine)
    public List<string>? UnwantedTags { get; set; }            // tag fields removed by "Clean the tags" (null = TagTools.DefaultUnwanted)
    public List<string> UnwantedTagsExtra { get; set; } = new(); // fields the user added to the list (shown beside the common ones)
    public string CleanAuto { get; set; } = "new";             // off | new (new music: the new-music folder and MusicBrainz) | edited (also every song saved in the tag editor)
    public bool CleanId3v1 { get; set; } = true;               // the old ID3v1 tag goes too
    public bool TidyYear { get; set; } = true;                 // the year as 4 digits (2016-05-13 → 2016)
    public bool TidySpaces { get; set; } = true;               // "_" and "%20" become spaces
    public bool TidyCaseWords { get; set; } = true;            // Feat → feat, Vs → vs, Dj → DJ, Mc → MC
    public bool TidyPublisherToLabel { get; set; } = true;     // the publisher becomes the label (when there is no label)
    public bool TidyTrimSpaces { get; set; } = true;           // no double spaces, nothing at the ends
    public bool TidyTrackNumbers { get; set; } = true;         // track and disc numbers without leading zeros ("03" → "3")
    public bool TidyReleaseType { get; set; } = true;          // release types capitalized (album → Album, ep → EP, dj-mix → DJ-mix)
    public string OrganizePattern { get; set; } = @"%albumartist%\%album%\$num(%track%,2). %title%";
    public List<string> OrganizePatterns { get; set; } = new(); // the user's own patterns (beside TagTools.Patterns)
    public string OrganizeRoot { get; set; } = "";             // "" = the first music folder
    public bool OrganizeMove { get; set; } = true;             // move the files (off: copy them, the originals stay)
    public bool OrganizeCleanFolders { get; set; } = true;     // folders left empty (or with only pictures and .cue/.log/.m3u) are deleted
    public bool OrganizeAfterEdit { get; set; }                // a song saved in the tag editor goes to its place by itself
    public bool MbConfirm { get; set; } = true;                // MusicBrainz: show what it found and the changes first (off: the best match is applied by itself, when sure)
    public string? AcoustIdKey { get; set; }                   // the key for naming songs by their sound (acoustid.org, free)
    public List<string> TagSourcesOff { get; set; } = new();    // the sites switched off for downloading tags (musicbrainz | vgmdb | discogs)
    public bool MbCover { get; set; } = true;                  // the cover from the Cover Art Archive (when the song has none, or always with MbCoverReplace)
    public bool MbCoverReplace { get; set; }
    public bool MbFullDate { get; set; }                       // the full release date (2016-02-14) instead of only the year
    public bool MbOriginalYear { get; set; } = true;           // the year of the first release (not of this edition)
    public bool MbGenres { get; set; } = true;                 // the genres MusicBrainz users gave the album (when the song has none)
    public bool MbArtistCredits { get; set; } = true;          // the artist as credited ("Kanye West feat. Rihanna"), not only the main one
    public bool MbIds { get; set; }                            // write the MusicBrainz IDs (MUSICBRAINZ_ALBUMID...) into the files
    public List<string> MbFields { get; set; } = new() { "title", "artist", "album", "album_artist", "year", "track_no", "disc_no", "label", "release_type", "media_type", "disc_name", "genre" };
    public string InboxFolder { get; set; } = "";              // the new-music folder ("" = none)
    public bool InboxWatch { get; set; } = true;               // watch it while the app is open (off: only "Look now" and when the app opens)
    public bool InboxMusicBrainz { get; set; } = true;         // new music is looked up on MusicBrainz (automatic, only sure matches)
    public bool InboxOrganize { get; set; } = true;
    // ---- library categories: modern (the default), classical, soundtracks
    public Dictionary<string, string> FolderCategories { get; set; } = new(StringComparer.OrdinalIgnoreCase);   // music folder → classical | soundtracks
    public Dictionary<string, string> CategoryRoots { get; set; } = new();     // classical | soundtracks → where organized music goes ("" = its first folder)
    public Dictionary<string, string> CategoryPatterns { get; set; } = new();  // classical | soundtracks → naming pattern
    public Dictionary<string, List<FieldRule>> CategoryRules { get; set; } = new();   // classical | soundtracks → their own field rules (modern: OrganizeRules)
    public Dictionary<string, string> CategoryInbox { get; set; } = new();     // classical | soundtracks → its new music folder
    public List<string>? UnwantedTagsClassical { get; set; }   // null = the modern list without the fields classical music uses
    public string LibraryTriggers { get; set; } = "category";
    public string LibraryCategory { get; set; } = "modern";
    public string ComposerPeriod { get; set; } = "all";
    public Dictionary<string, TabView> TabViews { get; set; } = new();   // each tab's own view ("classical/library.works", and its pages: ".../artistalbums")
    public List<string> HiddenTabs { get; set; } = new() { "classical/library.tracks", "soundtracks/library.st_composers" };   // library tabs turned off ("category/tab")
    public string PillStyle { get; set; } = "highlight";      // the library's category and period buttons: highlight (the lists' selection style) | a selection style | text
    public string PillColor { get; set; } = "category";       // category (each one's color) | text | accent | #RRGGBB
    public string ReviewButtonStyle { get; set; } = "highlight";   // the review's main button (Add now): same choices
    public string ReviewButtonColor { get; set; } = "category";
    public bool LibrarySearchBackground { get; set; } = true;   // the search button's background (off: only the magnifier and the text)
    public Dictionary<string, string> LastTabs { get; set; } = new();   // each category's last tab ("classical" → "library.works")
    public string LibrarySearchButton { get; set; } = "bar";  // a search for the mouse at the top right of the library: bar | icon | off
    public string? DiscogsToken { get; set; }                  // Discogs' personal token (its search needs one; discogs.com › Settings › Developers)
    public bool WorkInfo { get; set; } = true;
    // ---- soundtracks found and filled in by themselves
    public bool AutoSoundtracks { get; set; } = true;          // songs that look like soundtracks (release type, genre, album name) are in Soundtracks
    public bool AutoClassical { get; set; }                    // songs of the Classical genre (or with a work) are in Classical
    public bool SoundtrackLookup { get; set; } = true;         // each soundtrack's game, movie or show, its year and franchise, looked up online
    public bool SoundtrackCovers { get; set; } = true;         // and their covers (and the franchises' pictures)
    public bool SoundtrackDescriptions { get; set; } = true;   // and their descriptions
    public bool SoundtrackWriteTags { get; set; }              // up to 2.0.14 (now SoundtrackStore = "tags")
    public string? SoundtrackStore { get; set; } = "folder";    // where what is found (and changed by hand) is kept: folder (soundtrack.json in the album's folder) | app | tags
    public string? RawgKey { get; set; }                        // rawg.io › API (free key): games' names, years, descriptions, backgrounds
    public string? ScreenScraperDevId { get; set; }             // screenscraper.fr: a developer account (asked on its forum)
    public string? ScreenScraperDevPassword { get; set; }
    public string? ScreenScraperUser { get; set; }              // your own account (more requests a day), optional
    public string? ScreenScraperPassword { get; set; }
    public string? TvdbKey { get; set; }                        // TheTVDB, Fanart.tv, OMDb: shared with Media Center (and the Videos' settings)
    public string? TvdbPin { get; set; }
    public string? FanartKey { get; set; }
    public string? OmdbKey { get; set; }
    public Dictionary<string, List<string>> SoundtrackSourceOrder { get; set; } = new();   // games, movies, shows, anime, franchises → their sources in order
    public List<string> SoundtrackSourcesOff { get; set; } = new();                       // "games:rawg"
    public bool CategoryCaps { get; set; }                     // the category and period names in capitals
    public bool CategoryTextColors { get; set; } = true;       // names and lines in their category's color (off: the theme's); the marks of where you are keep it
    public bool SettingsSearchCategory { get; set; } = true;   // "Search" first in the settings' list (off: only the button and Ctrl+F)
    public string SoundtrackPictures { get; set; } = "title";  // the titles' and franchises' pictures: title (the game's, movie's... cover) | album (the album's)
    public string? IgdbClientId { get; set; }                  // IGDB (games, franchises): a Twitch app's client ID and secret
    public string? IgdbClientSecret { get; set; }
    public string? SteamGridDbKey { get; set; }                // SteamGridDB (game covers)
    public string? TmdbKey { get; set; }                       // TMDB (movies; empty: the Videos' key)                 // works' dates, catalogue numbers and descriptions (MusicBrainz, Wikidata, Wikipedia)        // the composers' period filter (all, baroque, classical, romantic...)    // the category the library shows (remembered)  // LT / RT in the library: category (switch) | letters (jump by letter)
    public bool MbClassical { get; set; } = true;              // MusicBrainz fills composer, work, movement and conductor
    public bool InboxReview { get; set; } = true;              // new music waits in the review (off: it is processed by itself, as before)
    public string RemovedFolder { get; set; } = "";   // where albums moved out of the library go ("": "Removed from library" beside the first music folder)
    public string InboxRefused { get; set; } = "move";         // refused releases: leave (stay, not offered again) | move (to the folder's "_Refused") | recycle (Recycle Bin)
    public string OpenFolderWith { get; set; } = "explorer";   // "Open the file's folder": explorer (Windows) | app (the app's own file browser)            // new music goes into the library's folders (off: it stays, only cleaned and added)
    // ---- lyrics from the internet (Music Player's own engine)
    public bool LyricsDownload { get; set; } = true;           // a song that starts without lyrics gets them in the background
    public string LyricsSaveAs { get; set; } = "lrc";          // lrc (a .lrc next to the song; .txt for plain text) | embed (in the song's lyrics tag) | both
    public List<string> LyricsSources { get; set; } = new(LyricsFinder.AllSources);   // the order they are tried in
    public List<string> LyricsSourcesOff { get; set; } = new();
    public bool LyricsPreferSynced { get; set; } = true;
    public bool LyricsAutoToast { get; set; }                  // a message when lyrics fetched by themselves were (or weren't) found (searching by hand always says)
    public string LyricsSkipGenres { get; set; } = "Classical; Instrumental";   // songs of these genres are not looked up by themselves
    public int LyricsRetryDays { get; set; } = 30;             // a song nothing was found for is tried again after this many days (0 = never)
    public bool InboxLyrics { get; set; } = true;
    /// <summary>New music with a MusicBrainz release gets its booklet scans from the Cover Art Archive (a "Booklet" folder).</summary>
    public bool InboxBooklets { get; set; } = true;              // new music gets its lyrics too
    public List<FieldRule> OrganizeRules { get; set; } = FieldRule.Defaults();   // extras for fields in file names ("Album" → "Studio Albums")
    // names in other forms (written into the tags by "Clean the tags", and after MusicBrainz)
    public string NamesArtist { get; set; } = "keep";          // keep | romanized | translated (translated falls back to the romanization)
    public string NamesTitle { get; set; } = "keep";
    public string NamesAlbum { get; set; } = "keep";
    public bool NamesAlbumArtistOriginal { get; set; } = true; // when the artist changes form, the album artist keeps (or gets) the original name
    public bool NamesSort { get; set; }                        // artist sort and album artist sort = their Latin forms
    public bool NamesKeepInTags { get; set; }                  // the title's romanization in ROMANIZED and its translation in TRANSLATED
    public string TranslateLanguage { get; set; } = "en";      // what "translated" means: en, pt, es, ja... ("app" = the app's language)
    public bool TranslateLatin { get; set; }                   // names already in Latin letters are translated too (off: only other scripts)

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
    /// <summary>The "Album colors" background: soft glows ("glow") or a straight gradient ("gradient").</summary>
    public string ColorsStyle { get; set; } = "glow";
    /// <summary>How its colors are picked from the cover: "palette", "main", "vivid", "deep".</summary>
    public string ColorsPick { get; set; } = "palette";
    public string? BackgroundMode { get; set; }           // blur | colors | solid
    public int? BlurRadius { get; set; }
    public double DimBoost { get; set; }                  // somado ao escurecimento do tema (-0.4 a +0.4)
    public int? CoverRadius { get; set; }                 // cantos da capa do álbum
    public bool? RoundBars { get; set; }                  // barras de progresso/volume arredondadas
    public double? ScreenDim { get; set; }                // escurecimento atrás das telas cheias (null = o do tema)
    public string? ClassicalArtistShape { get; set; }          // Classical's composers and performers: their own picture shape (null: the general one)
    public string ArtistShape { get; set; } = "circle";   // circle | squircle | rounded (foto do artista)
    public int ArtistRotateSeconds { get; set; } = 15;    // troca de foto no fundo "artista"
    public bool ShowVolume { get; set; } = true;
    public string RatingMode { get; set; } = "popup";     // popup | inline
    public bool ShowHints { get; set; } = true;
    public bool ShowSplash { get; set; } = true;
    public bool StartInTray { get; set; }                  // abrir escondido na bandeja (sem tela de abertura); também com --tray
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
    public string MoviesStartScreen { get; set; } = "home";   // Media Center: home | library
    public bool MoviesHomeTitle { get; set; } = true;          // Media Center' home: the app's name at the top
    public string MoviesShelfStyle { get; set; } = "standard"; // standard | bold (bigger posters with their titles, on a panel)
    public string MoviesPillStyle { get; set; } = "solid";     // the chosen button on the home screen: solid | glass (see-through)
    public List<string> MoviesHiddenHome { get; set; } = new(); // home screen buttons turned off (library, favorites, movies, search, exit...)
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
    public bool GenresTab { get; set; }                     // the Genres tab of the modern library (TV mode), with its sub-genres
    public bool FavoritesTab { get; set; } = true;         // aba "Favoritos" (álbuns favoritos) na biblioteca
    public string AlbumFilter { get; set; } = "all";       // all | favorites | rated: filtra a aba Álbuns e a busca
    public bool? AlbumTrackCovers { get; set; }            // capa em cada linha da lista de faixas do álbum

    public int? LibraryCoverRadius { get; set; }           // canto das capas na biblioteca (null = tema)
    public string TrackPlayMode { get; set; } = "from_here";  // from_here | only_track: o que A faz numa faixa da lista
    public string SelectionMotion { get; set; } = "off";      // off | pulse | wave | sweep: the selection marks and card outlines moving
    public bool MiniParticles { get; set; } = true;            // the mini player shows the particles too (when the theme or the settings have them)
    public string? HighlightStyle { get; set; }               // estilo da marca de seleção (null = o do tema)
    public string? SparkleStyle { get; set; }                 // sparkle | bokeh | stars | dust (null = o do tema)
    public bool PluginShortTitles { get; set; }               // usa o título curto dos itens de plugin ("Watch Music Video")
    public string? VideoSearchQuery { get; set; }             // texto de busca do vídeo (null = o padrão). Campos: {artist} {title} {album} {year}
    public bool NowPlayingVideoButton { get; set; } = true;          // botão de vídeo na fileira de controles do Tocando agora
    public bool VideoPausesMusic { get; set; } = true;        // pausa a música enquanto um vídeo (plugin) toca dentro do player
    public bool YoutubeSmartMatch { get; set; } = true;       // music video: the results scored (artist's channel, "official video", length...); unsure: the top 3 to choose
    public bool YoutubeRememberPicks { get; set; } = true;    // the video chosen for a song plays next time (youtube-picks.json)
    public bool YoutubeUseTvApp { get; set; } = true;         // music videos play in YouTube's TV app (false: the embedded player)
    public bool YoutubeTvAdBlock { get; set; } = true;        // YouTube's TV app without the ads
    public bool MenuShowYoutube { get; set; } = true;         // "YouTube" (the TV app) in the main menu
    public string? LastSeenVersion { get; set; }              // the version last started: a newer one shows "What's new"
    public string ResumeSong { get; set; } = "paused";        // the app's own engine at the start: the song where it was (paused | play | off: from its start)
    public bool ShowWhatsNew { get; set; } = true;            // "What's new" after an update
    public bool VideoButtonMigrated { get; set; }             // 2.15: the Now Playing video button turned on once (it's built in now)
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
    public string MiniPivot { get; set; } = "bottom-right";    // the point that stays put when the mini player changes size (9 points)
    public bool MiniRelative { get; set; }                     // place and size follow the screen's resolution (instead of exact units)
    public double? MiniRelX { get; set; }                      // the pivot's place, as a share of the screens (0 to 1), for MiniRelative
    public double? MiniRelY { get; set; }
    public double? MiniRefHeight { get; set; }                 // the screen's height when MiniRelative was turned on (the size is kept in proportion)
    public bool MiniAllDesktops { get; set; }                  // the mini player follows to every virtual desktop
    public bool MiniOpenNoFocus { get; set; }                  // opened from outside (command line, control API): without taking the keyboard
    public bool MiniResizeEdges { get; set; }                  // the card's edges can be dragged to resize it (it keeps its shape)
    public bool MiniCtrlResize { get; set; } = true;           // Ctrl + / Ctrl - / Ctrl 0 resize the mini player
    public bool MiniBorder { get; set; }                       // the thin light line around the card
    public string MiniHotkey { get; set; } = "Ctrl+Alt+M";
    public string MiniBackground { get; set; } = "cover";      // cover (capa desfocada) | colors (cores do álbum) | artist (foto do artista) | none
    public double MiniDim { get; set; } = 0.55;                // quanto escurecer o fundo (0 a 0,9)
    public bool MiniAnimations { get; set; } = true;
    /// <summary>The TV mode's animations (off: everything appears at once, nothing slides or fades).</summary>
    public bool TvAnimations { get; set; } = true;
    /// <summary>The desktop window's animations.</summary>
    public bool DesktopAnimations { get; set; } = true;
    public double MiniAnimSpeed { get; set; } = 1.0;           // 0,5 (lento) a 2,5 (rápido)
    public bool MiniShowPin { get; set; } = true;             // o alfinete de "sempre por cima" no cabeçalho
    public bool MiniShowName { get; set; } = true;            // o nome ("Mini player" / da página) no cabeçalho
    public bool MiniMenuShowsTrack { get; set; } = true;     // the playing song (title, artist) at the top of the mini player's menu
    public bool MiniEpisodesWide { get; set; } = true;       // Media Center: the mini mode's episodes in their own shape (wide pictures), as in the library
    public bool MiniStartsOnVideo { get; set; }               // Media Center: the mini mode opens on the video playing (not on Now watching)
    public bool MiniHidesMain { get; set; } = true;           // ao abrir o mini player, esconde o player principal
    public bool MiniReturnsToMain { get; set; }               // ao fechar o mini player, volta ao principal (sempre; senão só se ele estava em foco)
    public bool MiniLyricsOverlay { get; set; }               // a letra aparece SOBRE a capa (com um escurecimento transparente), em vez de escondê-la
    public bool MiniLyricsSingleLine { get; set; }         // letra de uma linha só (embaixo do volume e sobre a capa)
    public bool MiniLyricsItalic { get; set; }             // letra em itálico no mini player
    public bool MiniLyricsThree { get; set; }              // the mini player's Lyrics page: only three lines (before, sung, next)

    // ---- the desktop mode (the window for the mouse)
    public string DesktopTheme { get; set; } = "app";      // app (the app's theme, over the cover blurred) | dark | light
    public string DesktopCategory { get; set; } = "modern";
    public double DesktopFilterWidth { get; set; } = 250;  // the filter column's width
    public string DesktopFilterKind { get; set; } = "artists";   // artists (composers, franchises) | genres
    /// <summary>The desktop library's letter bar: "albums" (beside them), "artists" (beside the artists' panel) or "off".</summary>
    public string DesktopLetterBar { get; set; } = "albums";
    /// <summary>The desktop library's left panel: a search icon beside its tabs (to find a name in it).</summary>
    public bool DesktopFilterSearch { get; set; } = true;
    /// <summary>The desktop mode's short messages (a song added, a setting saved...) at the bottom of its window.</summary>
    public bool DesktopToasts { get; set; } = true;
    /// <summary>Music dropped on a window waits in the review (which opens) instead of going straight into the library.</summary>
    public bool DropReview { get; set; }
    /// <summary>"Recently added" and "Top 25 most played" kept up to date by themselves (off: left as they are).</summary>
    public bool AutoPlaylists { get; set; } = true;
    /// <summary>How many songs "Recently added" holds.</summary>
    public int AutoRecentCount { get; set; } = 100;
    /// <summary>The control panel's volume bar always shown (off: it slides out under the mouse).</summary>
    public bool DesktopVolumeShown { get; set; }
    /// <summary>A disc's chapter name in the control panel, at the right edge of the seek bar's line.</summary>
    public bool DesktopChapterName { get; set; } = true;
    /// <summary>The review's "move into place as they're added", as last chosen.</summary>
    public bool ReviewOrganize { get; set; }
    public double ReviewListWidth { get; set; } = 400;
    /// <summary>The desktop library's left panel shown (off: the albums take the whole width; the panel's button brings it back).</summary>
    public bool DesktopLeftPanel { get; set; } = true;
    /// <summary>The taskbar's preview shows the playing song's card (cover, title, artist, album) instead of the window.</summary>
    public bool TaskbarCard { get; set; } = true;

    // ---- the quick search (a bar over everything, from a shortcut)
    public string QuickSearchHotkey { get; set; } = "Ctrl+Alt+Space";
    public string QuickSearchSize { get; set; } = "medium";      // small | medium | large
    public bool QuickSearchTopmost { get; set; } = true;
    public string QuickSearchCorners { get; set; } = "round";    // round | square
    // the floating lyrics: the line being sung on its own over everything (its shortcut, where it was left, its look)
    public string FloatingLyricsHotkey { get; set; } = "";
    public double FloatingLyricsWidth { get; set; } = 900;
    public bool FloatingLyricsItalic { get; set; }
    public bool FloatingLyricsRoman { get; set; } = true;   // the romanized line under it (a song in another script)
    public bool DesktopBioPerformer { get; set; }                 // classical: the biography shows who plays it, not the composer
    public bool ShowBannedPictures { get; set; } = true;          // banned pictures still listed (faded) in the artist's gallery
    public bool QuickSearchRomanized { get; set; } = true;        // a name's romanization under it in the quick search
    public string QuickSearchBlur { get; set; } = "light";       // off | light | strong
    public double QuickSearchDim { get; set; } = 0.45;           // how dark the screen behind gets
    /// <summary>The desktop mode's side panels hide when the mouse leaves them and come back at the window's edge.</summary>
    public bool DesktopPanelsOnHover { get; set; }
    /// <summary>How long (seconds) a side panel stays after the mouse leaves it (shown on hover).</summary>
    public double DesktopPanelsHideSeconds { get; set; } = 0.35;
    /// <summary>The open album: its cover beside the songs.</summary>
    public bool DesktopAlbumCover { get; set; } = true;
    /// <summary>The open album: its genre where the rating was (the rating moves after the title).</summary>
    public bool DesktopAlbumGenre { get; set; }
    public bool MiniAlbumKind { get; set; }                  // mini player's album lists: the genre (a soundtrack's kind) after the artist
    public bool DesktopClassicalComposer { get; set; }       // album panel, classical: the composer at the right, before the songs' count
    public bool DesktopClassicalHideArtist { get; set; }     // album panel, classical: no performer under the songs
    public bool DesktopMediaRight { get; set; }              // album panel: the media (CD, Vinyl…) at the right, before the count
    public bool DesktopMediaChip { get; set; }               // …in a small rounded card
    public string DesktopFormatBadge { get; set; } = "off";  // album panel: FLAC · 24-bit/96 kHz badge: off | right | cover
    /// <summary>The format badge shows the bitrate too (FLAC · 24-bit/96 kHz · 2411 kbps).</summary>
    public bool DesktopScoreKind { get; set; } = true;     // a soundtrack's kind (score / licensed) on the right of its panel
    public bool DesktopFormatBitrate { get; set; } = true;
    /// <summary>The open album's cover fills the panel's corner, touching its edges (off: a squircle with room around it).</summary>
    public bool DesktopAlbumCoverEdge { get; set; }
    /// <summary>The open album: its cover, blurred, behind the whole panel.</summary>
    public bool DesktopAlbumCoverBehind { get; set; }
    /// <summary>How blurred that cover is (6 to 90).</summary>
    public double DesktopAlbumBehindBlur { get; set; } = 45;
    /// <summary>…and how dark over it (0 to 0.9).</summary>
    public double DesktopAlbumBehindDim { get; set; } = 0.55;
    /// <summary>The left panel's tabs list a "Nothing" row for the albums without that tag.</summary>
    public bool DesktopTagNothing { get; set; } = true;
    /// <summary>The albums of an artist in groups by their type (Albums, EPs, Singles, Live…), with headers.</summary>
    public bool GroupByReleaseType { get; set; }
    /// <summary>Lyrics with no times of their own don't follow the song (a scrollbar instead).</summary>
    public bool LyricsNoAutoScroll { get; set; }
    /// <summary>Floating lyrics: where they were left (screen pixels; null = the first time, bottom centre).</summary>
    public double? FloatingLyricsX { get; set; }
    public double? FloatingLyricsY { get; set; }
    /// <summary>Floating lyrics: a shadow under the letters, so they read over anything.</summary>
    public bool FloatingLyricsShadow { get; set; } = true;
    /// <summary>Floating lyrics: kept over every other window (off: they sit among the windows like any other).</summary>
    public bool FloatingLyricsOnTop { get; set; } = true;
    public double FloatingLyricsSize { get; set; } = 34;
    /// <summary>The mini player's own particles (null: the desktop's choice).</summary>
    public string? MiniSparkleStyle { get; set; }
    /// <summary>How many particles: 1 is the usual count, up to 4 (a lot).</summary>
    public double SparkleAmount { get; set; } = 1;
    /// <summary>Soulseek keeps sharing while Lyra is open, even when nothing is being searched for.</summary>
    public bool SoulseekAlwaysShare { get; set; }
    /// <summary>The desktop tools menu has "Delete the converted videos" (the media server's).</summary>
    public bool ServerCleanupInTools { get; set; } = true;
    /// <summary>A DVD opens its menu (off: its first title plays).</summary>
    public bool DvdOpenMenu { get; set; } = true;
    /// <summary>The video library's romanized names: smaller and fainter under the name.</summary>
    public bool VideoRomanFaint { get; set; } = true;
    /// <summary>The open album: under its genre, smaller, its secondary genres (the genre tag's names after the first comma).</summary>
    public bool DesktopSecondaryGenres { get; set; } = true;
    /// <summary>The left panel's genres: only each album's first genre (off: every genre of its genre tag).</summary>
    public bool DesktopGenreFirstOnly { get; set; }
    /// <summary>A genre's description (Wikipedia, or written) in a bubble when the mouse stays on it in the left panel.</summary>
    public bool DesktopGenreInfo { get; set; } = true;
    /// <summary>The open album's line shows its media (CD, Vinyl, Digital…) after its type.</summary>
    public bool DesktopShowMedia { get; set; }
    /// <summary>An artist's biography in a bubble when the mouse stays on them in the left panel.</summary>
    public bool DesktopArtistBio { get; set; } = true;
    /// <summary>Classical's Works view in the desktop library: a text list grouped by composer (instead of covers).</summary>
    public bool DesktopWorksList { get; set; } = true;
    /// <summary>Genres with their sub-genres (the desktop library's Genre tab: a genre opens to show the ones under it).</summary>
    public bool DesktopGenreTree { get; set; } = true;
    /// <summary>The desktop Now Playing's biography, a soundtrack playing: the game, film or show it's from (else the artist).</summary>
    public bool DesktopBioTitle { get; set; } = true;
    /// <summary>Lyrics in another script (Japanese, Korean, Russian...): each line's romanization, small, under it.</summary>
    public bool RomanizeLyrics { get; set; }
    /// <summary>Romanized lyrics: only the romanization shown, not the line in its own script (every mode).</summary>
    public bool RomanizeLyricsOnly { get; set; }
    /// <summary>The romanization's size under a line, beside the line's own (0.4 to 1).</summary>
    public double RomanizeLyricsSize { get; set; } = 0.62;
    /// <summary>Each genre's parent chosen by hand (genre → parent; "" = top level). The others are guessed.</summary>
    public Dictionary<string, string> GenreParents { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool GenreRollUp { get; set; } = true;   // a song tagged with a sub-genre also counts under its parent genre
    public string DesktopSort { get; set; } = "artist";
    /// <summary>The desktop albums' second sort (within the first: "none", or a field), and its direction.</summary>
    public string DesktopSort2 { get; set; } = "none";
    public bool DesktopSort2Desc { get; set; }    // the albums: artist | title | year | type | tracks
    public bool DesktopSortDesc { get; set; }
    public bool DesktopClassicalWorks { get; set; }        // classical: the works in place of the albums
    public double? DesktopLeft { get; set; }
    public double? DesktopTop { get; set; }
    public double DesktopWidth { get; set; }
    public double DesktopHeight { get; set; }
    public bool DesktopMaximized { get; set; }
    public bool DesktopOnStart { get; set; }
    public string DesktopView { get; set; } = "library";   // library | nowplaying
    public string DesktopNowTab { get; set; } = "lyrics";  // Now playing: lyrics | bio
    public bool DesktopQueueOpen { get; set; } = true;     // the queue at the right
    public double DesktopQueueWidth { get; set; } = 330;
    public string DesktopSideTab { get; set; } = "queue";  // the side panel: queue | playlists
    public bool DesktopCoverBehind { get; set; } = true;   // the app's look: the song's cover blurred behind the window
    /// <summary>The desktop mode's picture behind: the song's cover ("cover") or the artist's picture ("artist").</summary>
    public string DesktopBackdropSource { get; set; } = "cover";
    /// <summary>How blurred the desktop mode's picture behind is, 0 (sharp) to 100.</summary>
    public double DesktopBlurAmount { get; set; } = 60;
    public string DesktopCoverSize { get; set; } = "medium";
    public bool VersionFolders { get; set; } = true;       // an album of another release version goes to its own folder ("Album - Deluxe")
    public bool VersionButtonsEditionOnly { get; set; }
    public bool SongVersionBadge { get; set; } = true;     // a song with other versions (remix, live...) shows a small chip with its kind
    public bool BundleByVersion { get; set; }              // albums with the same name and another release version (tag) become one, with buttons
    public bool BundleByMedia { get; set; }                // ... another media type (CD, Vinyl, Digital)
    public bool BundleByFormat { get; set; }               // ... another file format (FLAC, MP3)
    public string AlbumSplit { get; set; } = "media";          // what else tells same-named albums apart: none | media | release | edition | folder
    public bool HideMusicBee { get; set; }                       // the MusicBee settings and imports hidden (the app's own player only)
    public double DesktopZoom { get; set; } = 1.0;   // Ctrl + / Ctrl − (and Ctrl + wheel): the covers and posters bigger or smaller (0.6 to 1.8)   // the wall's covers: small | medium | large
    public string DesktopAlbumClick { get; set; } = "open";    // a click on a cover: open (a double click plays) | play (a double click opens)
    public bool DesktopPlayingMark { get; set; } = true;   // the album playing marked on its cover
    public double DesktopLyricsSize { get; set; } = 20;
    public bool DesktopLyricsItalic { get; set; }
    public string DesktopStart { get; set; } = "last";     // open in the desktop mode at startup: last (if closed in it) | always | never
    public string DesktopClose { get; set; } = "auto";
    // (2.4)
    public bool DesktopTabCard { get; set; } = true;       // the chosen view tab on a card (off: bold and underlined only)
    public bool DesktopCaps { get; set; }                  // the tabs and categories in capitals
    public bool DesktopGlow { get; set; }                  // a glow on what is chosen or playing
    public bool DesktopQueueLibrary { get; set; } = true;  // the side panel shown with the library
    public bool DesktopQueueNow { get; set; }              // ... and with Now playing
    public bool DesktopCaptionYear { get; set; } = true;   // under a cover: the year
    public bool DesktopCaptionType { get; set; }           // under a cover: the release type
    public string DesktopAlbumGap { get; set; } = "normal";    // tight | normal | wide
    public string DesktopDetailCover { get; set; } = "left";   // an opened album's cover: left | right
    public bool DesktopShowMediaType { get; set; }         // an opened album: its type (game, movie, EP...) at the right
    public string DesktopRoman { get; set; } = "below";    // songs' romanized or translated names: below | after | off
    public bool DesktopArtistPics { get; set; } = true;    // the filter column's pictures
    public string DesktopArtistShape { get; set; } = "circle"; // circle | squircle
    public string DesktopArtistPicSize { get; set; } = "medium"; // small | medium | large
    public bool DesktopFilterCounts { get; set; }          // how many albums, beside each name
    public List<string> DesktopFilterTabs { get; set; } = new();   // the filter column's tabs besides the artists: tags (genre, year...)
    public bool DesktopLyricsThree { get; set; }           // Now playing: only three lines of the lyrics
    public bool DesktopSmallSplash { get; set; } = true;   // starting in the desktop mode: a small square splash in the middle of the screen
    public bool DesktopSkipSplash { get; set; } = true;    // starting in the desktop mode: no splash screen
    // (2.5)
    public bool DesktopTrackDot { get; set; } = true;      // an opened album: the dot between a song's number and its title
    public Dictionary<string, List<string>> DesktopFilterTabsBy { get; set; } = new();   // the filter column's tabs, per category
    public Dictionary<string, string> DesktopFilterKindBy { get; set; } = new();         // the tab shown, per category
    public List<string> TagGroupsFolded { get; set; } = new();                           // the tag editor's groups folded away ("classical", "sort"...)
    public Dictionary<string, string> DesktopPanelSpots { get; set; } = new();           // a floating panel ("settings", "tags"...) → where it was left ("x,y" from the middle)
    public bool DesktopLyricsWhite { get; set; }           // Now playing: the line sung in white (else the accent)
    public bool DesktopLyricsGlow { get; set; }            // ... glowing
    public bool DesktopParticles { get; set; } = true;     // the theme's particles (sparkles, bokeh...) in the desktop window
    public bool DesktopTint { get; set; }                  // the song's cover's colors mixed over the look
    public string DesktopCorners { get; set; } = "soft";   // square | soft | round
    public string DesktopSpectrum { get; set; } = "off";   // the visualizer: off | bottom | controls (in the controls strip) | full (behind everything)
    public bool SpectrumMirrored { get; set; }            // the bands run out from the middle to both sides
    public bool SpectrumCentred { get; set; }             // the bars grow from a middle line, up and down
    public bool DesktopWaveBar { get; set; }                   // the position bar moves with the sound, as waves
    public string DesktopWaveStyle { get; set; } = "wave";     // wave | bars
    public string DesktopWaveHeight { get; set; } = "medium"; // low | medium | high
    public string DesktopSpectrumStyle { get; set; } = "bars";
    public string DesktopSpectrumColors { get; set; } = "accent";
    public double DesktopSpectrumOpacity { get; set; } = 0.35;
    public double DesktopSpectrumHeight { get; set; } = 140;
    public bool DesktopMixMigrated { get; set; }           // (2.5: the blurred cover once only for the app's look)
    public string DesktopSettingsTab { get; set; } = "look";
    // (2.5, second part)
    public bool DesktopReflection { get; set; } = true;    // an opened album: its cover's reflection below it
    public bool DesktopAlbumLyrics { get; set; } = true;   // an opened album: the line sung, under the song playing
    public bool DesktopHighRes { get; set; }               // the wall's covers in high resolution
    public bool DesktopLines { get; set; } = true;         // faint lines between the panels (moving as the selection motion)
    public bool DesktopBarColors { get; set; } = true;     // the playback bar in the cover's colors
    public string DesktopTypeJump { get; set; } = "artist_album";   // letters typed in the library: the artist's first album | an artist (filter) | an album
    public bool DesktopStrongNumbers { get; set; }
    public bool DesktopGlassBlur { get; set; } = true;     // the cards (settings, menus, editors) blur what's behind them; off: they only darken it
    public bool DesktopVideosByArtist { get; set; }        // the Videos tab: music videos, live shows and DVDs grouped by artist
    public List<string> AlbumVideoExcluded { get; set; } = new();   // "artist|album|video id": videos marked "not part of this album"
    public bool DesktopTheater { get; set; }               // the Videos tab: theater mode (black around a video playing, no colors)
    public string VideoResumeAsk { get; set; } = "ask";    // a video watched halfway: "ask" (continue or from the start), "resume", "start"
    public bool DesktopVideoHideBar { get; set; }          // the Videos tab: the playback bar hidden
    public bool DesktopShowLoved { get; set; } = true;
    /// <summary>The playback bar in light, pastel tones of the cover's colors (dark text), in any look.</summary>
    public bool DesktopBarLight { get; set; }
    public bool DesktopBarBright { get; set; }             // the playback bar's colors brighter (still saturated)
    public bool DiscCoversRechecked { get; set; }          // once: the covers of multi-disc songs read again (disc artwork)
    public bool DesktopHighlightComplement { get; set; }   // the highlight color of an open album: the cover color's opposite on the color wheel
    public bool DesktopDiscCovers { get; set; } = true;    // an opened album of several discs: the cover changes to the disc's own (its files' artwork)
    public bool DesktopDiscChips { get; set; } = true;     // a multi-disc album: a small button for each disc under the cover (a click shows that disc's own cover)
    // listening: the history, Last.fm, Discord, and the artist panel's sections
    public bool LastFmScrobble { get; set; }                  // songs listened to (and the one playing) go to Last.fm
    public string LastFmArtist { get; set; } = "both";        // the artist sent: "track" (the song's), "album" (the album artist) or "both" (the artist and the album-artist field)
    public bool LastFmComposerClassical { get; set; }         // a song in a folder set as Classical is sent with its composer as the artist
    public bool LastFmLove { get; set; } = true;              // a song loved here is loved on Last.fm too
    public string LastFmKey { get; set; } = "";               // the person's own Last.fm API key and secret (last.fm/api/account/create)
    public string LastFmSecret { get; set; } = "";
    public string LastFmUser { get; set; } = "";
    public string LastFmSession { get; set; } = "";           // what Last.fm gave back at sign-in, encrypted for this Windows user (never the password)
    public bool ListenBrainzScrobble { get; set; }            // songs listened to (and the one playing) go to ListenBrainz
    public string ListenBrainzToken { get; set; } = "";       // the person's ListenBrainz user token, encrypted for this Windows user
    public string ListenBrainzUser { get; set; } = "";
    public bool HideDiscordIcon { get; set; }                 // the top bar's Discord, Last.fm and ListenBrainz icons (their switches stay in Settings)
    public bool HideLastFmIcon { get; set; }
    public bool HideListenBrainzIcon { get; set; }
    public bool DiscordPresence { get; set; }                 // the song playing on the person's Discord profile
    public string DiscordFormat { get; set; } = "{albumartist} - {title}";   // the Discord line: {albumartist} {artist} {title} {album} {year} {genre}
    public string DiscordAppId { get; set; } = "";            // the person's own Discord application ID (discord.com/developers/applications)
    public bool AutoEditions { get; set; }                    // an edition named in an album title ("(Deluxe Edition)") goes to the Edition tag and is shown small after the title; the same for a song's "(Remix)"
    public bool DesktopAlbumLanguage { get; set; } = true;    // the album panel names the album's language under its artwork
    public bool AutoSortTags { get; set; }                    // saving tags fills the empty sort tags from their names (artist sort from artist...)
    public bool LanguageTagSeeded { get; set; }               // the LANGUAGE tag was added to the custom tags once
    public bool DesktopFavArtistsOnly { get; set; }           // the artists list shows only the loved artists
    public bool StatsArtwork { get; set; } = true;            // the listening stats show the covers (artists, albums, songs)
    public bool DesktopArtistHeader { get; set; } = true;     // one artist picked on the left: a card over the albums (their facts, biography, top songs, credits)
    public string LibraryRetag { get; set; } = "picker";      // looking up the tags of songs already in the library: picker (the release picker, as the tag editor's search) | page (a "Tag lookups" page, apart from New music)
    public string ImgurClientId { get; set; } = "";           // Discord covers: the person's own free Imgur client ID (the album art is uploaded once per album)
    public bool ArtistPanelHeart { get; set; } = true;
    public bool ArtistPanelBio { get; set; } = true;
    public bool ArtistPanelFacts { get; set; } = true;        // country, years active
    public bool ArtistPanelCredits { get; set; } = true;      // songs they wrote, conducted or are featured on
    public bool ArtistPanelTop { get; set; } = true;          // their most played songs and albums here
    public bool ArtistPanelCovers { get; set; } = true;       // covers of their songs
    public bool DesktopAltCovers { get; set; } = true;     // an opened album: the other pictures in its folder (not the booklet's)
    // the equalizer (the app's own player; with MusicBee only on and off, its own equalizer)
    public string AlbumVideosBackup { get; set; } = "";   // the video library's backup made before the albums' videos were moved (to undo it)
    public bool EqEnabled { get; set; }
    public double AudioBalance { get; set; }                  // left (-1) to right (1); 0 = centered
    public double EqPreamp { get; set; }
    public double[] EqBands { get; set; } = new double[10];
    public string EqPreset { get; set; } = "flat";                                   // the preset chosen (its key; "" = changed by hand)
    public Dictionary<string, double[]> EqUserPresets { get; set; } = new();         // presets of your own: preamp then 10 bands
    public Dictionary<string, string> EqAlbumPresets { get; set; } = new();          // an album → its preset
    public bool EqAuto { get; set; } = true;                                          // switch to an album's preset when it plays
    public string EqDefaultPreset { get; set; } = "";                                // for albums without one ("" = keep the current)     // an opened album: a loved song's heart always shown
    public bool DesktopBarLyrics { get; set; }             // the playback bar: the line sung, beside the song
    public bool DesktopJumpMigrated { get; set; }         // (2.6.1: typing jumps to the artist's first album)         // an opened album: clearer song numbers
    public bool DesktopDeepColors { get; set; } = true;    // the light look: the opened album and the playback bar still in the cover's deep colors
    public bool MiniShowDesktop { get; set; } = true;      // the mini player's menu: "Desktop mode"     // the close button: auto (as the TV window: "minimize to the tray") | exit | tray               // the app was closed in the desktop mode: it opens in it
    public bool MiniProgressDot { get; set; } = true;      // bolinha no fim da barra de progresso
    public bool MiniVolumePercent { get; set; }            // mostra a porcentagem do volume
    public bool MiniLyricsBelow { get; set; }              // lista de letras rolando abaixo da barra de volume
    public bool MiniNextCover { get; set; } = true;        // capa no cartão "A seguir"
    public string MiniNextBackground { get; set; } = "glass";   // glass | match | black
    /// <summary>The TV mode's shortcut while a video plays in the mini mode: on, the video goes on in the TV mode's player; off, the TV mode's main menu.</summary>
    /// <summary>Classical's third tab in the mini player (and the phone): the periods (each with its composers) instead of the works.</summary>
    public bool ClassicalPeriodsTab { get; set; }
    public bool MiniVideoToTv { get; set; }
        public double MiniVideoScale { get; set; } = 1.0;      // the floating video's size (the mini player as a video), apart from the card's
    public double MiniScale { get; set; } = 1.0;           // tamanho da janela (0,6 a 1,8)
    public bool MiniShowMainEntry { get; set; } = true;    // "Abrir o player principal" no menu do mini
    public bool MiniHoldBackForMain { get; set; } = true;  // segurar "voltar" abre o player principal
    public bool MiniVolumeAlways { get; set; }                // a barra de volume fica sempre visível no "Tocando agora" do mini player
    /// <summary>The mini player's Now Playing: the line sung and the next one under the volume bar (with the cover shown).</summary>
    public bool MiniLyricsSnippet { get; set; } = true;
    /// <summary>The mini player's lyrics: their size, as a share of the usual (0,7 to 1,6).</summary>
    public double MiniLyricsScale { get; set; } = 1.0;
    /// <summary>The mini player's blurred background: how strong the blur is, as a share of the usual (0,25 to 2).</summary>
    public double MiniBlur { get; set; } = 1.0;
    public bool MiniLyrics { get; set; }                    // a letra no lugar da capa     // atalho global (vale mesmo em segundo plano); vazio = sem atalho
    // Menu principal e destaque
    public bool MenuShowSearch { get; set; } = true;           // "Buscar" no menu principal
    public bool MenuShowQueue { get; set; } = true;            // "Fila" no menu principal
    public bool MenuHoldForMini { get; set; } = true;          // segurar "voltar" (círculo/B) no menu principal abre o mini player
    public bool AccentFromAlbum { get; set; }                  // a cor de destaque vem da capa, em tom pastel (mais clara e menos saturada)
    public bool SoftwareRendering { get; set; }                // desenha pela CPU em vez da placa de vídeo (vale ao reiniciar)
    public bool? EdgeFade { get; set; }                        // esmaece o que é cortado nas bordas das listas (null = o do tema)
    public int? EdgeFadeSize { get; set; }
    public bool EdgeBlur { get; set; }                         // what the edges cut also goes out of focus (with the fade)
    public string? HintPosition { get; set; }                  // left | center | right
    public bool HintFit { get; set; } = true;                  // the button guide gets smaller when it is wider than the screen
    public string ControllerMode { get; set; } = "auto";       // auto | xinput | directinput (PlayStation e genéricos)
    public bool RememberTabSelection { get; set; } = true; // lembra o artista/álbum aberto ao trocar de aba

    // Menu principal
    public string? MenuAlign { get; set; }                 // left | center | right (null = tema)
    public string MenuTitle { get; set; } = "htpc";        // htpc | music | musicbee | hidden
    public string MenuBackground { get; set; } = "default"; // default | artists | collage
    public string? JellyfinUrl { get; set; }     // Jellyfin / Emby server (for the import): its address, an API key, the user (empty: the first administrator)
    public string? JellyfinKey { get; set; }
    public string? JellyfinUser { get; set; }
    public string? PlexUrl { get; set; }         // Plex server: its address and the X-Plex-Token
    public string? PlexToken { get; set; }
    public Dictionary<string, string> ImportedPlayers { get; set; } = new();   // other players imported from (itunes, mediamonkey…) → when
    public string HomeStyle { get; set; } = "list";          // the home screen: list (the classic menu) | hub (tiles and shelves) | shelf (the menu across the top)
    public bool SoundtrackCoversRechecked { get; set; }      // 2.0.24: the soundtrack albums' cached covers dropped once (they could be the game's art)
    public string SettingsSearchButton { get; set; } = "bar";   // the settings' search at the top right, for the mouse: bar | icon | off
    // ---- library backups (Settings › Player and library › Backups)
    public string BackupAuto { get; set; } = "daily";        // off | daily | weekly
    public int BackupKeep { get; set; } = 10;                 // the automatic ones kept (the ones made by hand stay)
    public bool BackupBeforeImport { get; set; } = true;      // one before importing from MusicBee or another player
    public bool BackupPictures { get; set; }                  // the artists' pictures and the soundtrack art too (bigger)
    public string BackupFolder { get; set; } = "";            // "" = LibraryBackups in the app's data folder
    public bool SettingsShowPath { get; set; } = true;     // the new settings styles: "Settings › Appearance › Library" as the title (off: just "Settings")
    public string SettingsStyle { get; set; } = "list";      // the settings screen: list (two columns) | tiles | preview (one list and a live preview) | cards (a rail and cards)
    public bool ShowBuildTag { get; set; } = true;         // mostra a versão no título das configurações

    // Fundos das páginas da biblioteca
    public string ArtistPageBackground { get; set; } = "photo";   // off | photo
    public string AlbumPageBackground { get; set; } = "cover";    // off | cover | colors
    public bool AlbumPageHqCover { get; set; } = true;            // the album page loads the cover in high quality (1200 px)

    // Biografia
    /// <summary>The artist pictures' sources (site and kind) shown in the gallery.</summary>
    public bool GallerySource { get; set; } = true;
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
    public double SpectrumGain { get; set; } = 1;                // both modes: how tall for the same sound
    public double SpectrumFall { get; set; } = 0.88;             // both modes: how slowly the bars come down
    public bool SpectrumPeaks { get; set; }                      // both modes: the recent tops marked
    public bool SpectrumOnMenu { get; set; }                     // também no menu principal

    public string PluginLogDir { get; set; } = "";         // pasta do log do plugin (vem do bridge.json)
    public bool OpenNowPlayingOnPlay { get; set; } = true; // ao escolher música na biblioteca, abre o "Tocando agora"
    public string AudioDbKey { get; set; } = "";
    public List<string> ArtistPictureSources { get; set; } = new();      // the order of the artist-picture sites ("" = the default)
    public List<string> ArtistPictureSourcesOff { get; set; } = new();   // the ones switched off          // chave pessoal do TheAudioDB (opcional)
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
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppMode.Id);

    public static string ConfigPath => Path.Combine(DataDir, "config.json");
    public static string BridgeFilePath => Path.Combine(DataDir, "bridge.json");

    public static AppConfig Load()
    {
        if (File.Exists(ConfigPath))
        {
            try
            {
                AppConfig loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Options) ?? new AppConfig();
                loaded.Keys.Pull();   // TheAudioDB's key, shared with Media Center (HtpcShared\keys.json)
                if (loaded.SoundtrackWriteTags) { loaded.SoundtrackStore = "tags"; loaded.SoundtrackWriteTags = false; }   // 2.0.14's "write into the tags"
                // the folders' categories: any letter case finds them (as when they were set), and the log says what was read
                loaded.FolderCategories = new Dictionary<string, string>(loaded.FolderCategories ?? new(), StringComparer.OrdinalIgnoreCase);
                loaded.CategoryRoots ??= new();
                loaded.CategoryInbox ??= new();
                if (!loaded.VideoButtonMigrated) { loaded.NowPlayingVideoButton = true; loaded.VideoButtonMigrated = true; }   // 2.15: built in now
                CrashLog.Mark("categorias das pastas: " + (loaded.FolderCategories.Count == 0 ? "nenhuma"
                    : string.Join(", ", loaded.FolderCategories.Select(kv => kv.Key + " = " + kv.Value))));
                return loaded;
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

    private HtpcVideo.SharedKeys? keys;

    /// <summary>The site keys kept in the file both apps read.</summary>
    [JsonIgnore]
    private HtpcVideo.SharedKeys Keys => keys ??= new HtpcVideo.SharedKeys(new HtpcVideo.SharedKeys.Field[]
    {
        new("theaudiodb", () => AudioDbKey, v => AudioDbKey = v),
        new("tmdb", () => TmdbKey ?? "", v => TmdbKey = v),
        new("tvdb", () => TvdbKey ?? "", v => TvdbKey = v),
        new("tvdb_pin", () => TvdbPin ?? "", v => TvdbPin = v),
        new("fanart", () => FanartKey ?? "", v => FanartKey = v),
        new("omdb", () => OmdbKey ?? "", v => OmdbKey = v),
        new("igdb_id", () => IgdbClientId ?? "", v => IgdbClientId = v),
        new("igdb_secret", () => IgdbClientSecret ?? "", v => IgdbClientSecret = v),
        new("steamgriddb", () => SteamGridDbKey ?? "", v => SteamGridDbKey = v),
        new("rawg", () => RawgKey ?? "", v => RawgKey = v),
    });

    public void Save()
    {
        if (Invalid) return;
        Keys.Push();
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

/// <summary>
/// An extra for a field in file names: when <see cref="Field"/> (an Mp3tag name: releasetype, album, genre...) is
/// <see cref="When"/> ("" or "*" = any value), it becomes <see cref="Becomes"/>, where {value} is the value, {plural} its
/// plural (Album → Albums, EP → EPs, Remix → Remixes), {upper} / {lower} / {caps} the value in capitals, small letters or
/// capitalized. The first rule that fits wins.
/// </summary>
public sealed class FieldRule
{
    public string Field { get; set; } = "";
    public string When { get; set; } = "";
    public string Becomes { get; set; } = "{value}";

    /// <summary>Release types as folder names: Studio Albums, Live Albums, EPs, Singles, Compilations...</summary>
    public static List<FieldRule> Defaults() => new()
    {
        new FieldRule { Field = "releasetype", When = "Album", Becomes = "Studio {plural}" },
        new FieldRule { Field = "releasetype", When = "Live", Becomes = "Live Albums" },
        new FieldRule { Field = "releasetype", When = "*", Becomes = "{plural}" },
    };

    /// <summary>Each category's own starting rules: modern's release types; soundtracks' kinds as folder names (Game → Games); none for classical.</summary>
    public static List<FieldRule> DefaultsFor(string category) => category switch
    {
        "modern" => Defaults(),
        "soundtracks" => new()
        {
            new FieldRule { Field = "soundtracktype", When = "Game", Becomes = "Games" },
            new FieldRule { Field = "soundtracktype", When = "Movie", Becomes = "Movies" },
            new FieldRule { Field = "soundtracktype", When = "TV", Becomes = "TV Shows" },
            new FieldRule { Field = "soundtracktype", When = "Anime", Becomes = "Anime" },
        },
        _ => new(),
    };
}

/// <summary>A library tab's own view (null = the general setting, or the theme's).</summary>
public sealed class TabView
{
    public string? View { get; set; }          // grid | cards | list | names | works | shelves | compact
    public int? Scale { get; set; }            // % (50–220)
    public bool? Pictures { get; set; }        // pictures on the rows
    public string? Aspect { get; set; }        // the pictures' shape (games, shows, franchises): own | 1:1 | 2:3 | 3:4 | 4:3 | 16:9
    public string? Sort { get; set; }
    public bool SortDesc { get; set; }
    public string? Sort2 { get; set; }
    public bool Sort2Desc { get; set; }
}

/// <summary>A phone paired with the phone remote: its name and a hash of the key it was given (the key itself is never kept).</summary>
public sealed class PairedPhone
{
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime Added { get; set; }
    public DateTime? LastSeen { get; set; }
}
