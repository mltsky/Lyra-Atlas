using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Lyrics;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Mini player: um painel flutuante, sem borda, que abre por cima de tudo (atalho global, linha de comando ou tecla F10),
// com o próprio menu, biblioteca, fila, biografia e configurações. Ao abrir, esconde o player principal.
// Aceita comandos de outras execuções (ex.: "Lyra.exe --toggle-mini", de um atalho, do Game Bar ou de um script).
public partial class MainWindow
{
    private const int MiniHoldMs = 600;

    private MiniWindow? miniWindow;
    private readonly GlobalHotkey miniHotkey = new();
    private bool appClosing;
    private bool miniClosing;            // a janela está animando a saída
    private bool mainHiddenByMini;       // o player principal foi escondido ao abrir o mini
    private bool mainWasActive;          // o principal estava em foco quando o mini abriu (F10, configurações...)
    private List<MiniSetting>? miniSettings;

    // segurar "voltar" no menu do mini player
    private readonly DispatcherTimer miniHoldTimer = new() { Interval = TimeSpan.FromMilliseconds(MiniHoldMs) };
    private string? miniHoldSource;
    private bool miniHoldFired;
    private bool miniHoldToMain;         // true: do mini player para o principal · false: do menu principal para o mini player

    private bool MiniVisible => miniWindow is { IsVisible: true };

    /// <summary>A janela do mini player é a que tem o foco agora (teclado e controle vão para ela).</summary>
    private bool MiniFocused => miniWindow is { IsVisible: true, IsActive: true } && !miniClosing;

    private TextEntryPopup ActiveEntry => MiniFocused ? miniWindow!.Panel.Entry : textEntry;

    // ================================================================ host (usado pelas páginas)

    PlayerState IScreenHost.Player => state;
    LyricsDoc? IScreenHost.CurrentLyrics => lyrics;
    bool IScreenHost.MiniTopmost => config.MiniTopmost;
    void IScreenHost.ToggleMiniTopmost() => ToggleMiniTopmost();
    void IScreenHost.DragMiniWindow() => miniWindow?.DragMove();
    void IScreenHost.ExitMiniMode() => HideMini();
    void IScreenHost.SetTrackRating(string url, int halves)
    {
        client.Send(new { cmd = "set_rating", urls = new[] { url }, value = RatingText(halves) });
        if (state.Track is TrackInfo t && t.Url == url)
        {
            state.Track = t with { Rating = halves == 0 ? "" : RatingText(halves) };
            RefreshStars();
        }
    }

    void IScreenHost.SetRating(int halves) => SetRatingValue(halves);   // em meios pontos (0 a 10)
    IReadOnlyList<MiniSetting> IScreenHost.MiniSettings
    {
        get
        {
            List<MiniSetting> all = miniSettings ??= BuildMiniSettings();
            // Media Center: nothing about songs (lyrics, ratings, the next track, album covers, the heart...)
            if (AppMode.Movies) all = all.FindAll(x => x.Group != "playing" && !MusicMiniSettings.Contains(x.LabelKey));
            else all = all.FindAll(x => x.LabelKey is not ("settings.m.mini_start_video" or "settings.m.mini_episodes_wide"));
            if (AppMode.Movies) all = all.FindAll(x => x.LabelKey != "settings.mini_menu_track");
            return config.ShowDevSettings ? all : all.FindAll(x => x.LabelKey != "settings.mini_debug");
        }
    }

    private int miniNextCurrent;   // posição (na fila) da faixa que tocava na última resposta: a próxima pergunta começa ali

    void IScreenHost.RequestMiniNext()
    {
        queueRequests.Enqueue("mininext");
        client.Send(new { cmd = "get_queue", offset = Math.Max(0, miniNextCurrent), limit = 3 });
    }

    void IScreenHost.RequestMiniQueue(int offset, int limit)
    {
        queueRequests.Enqueue("mini");
        client.Send(new { cmd = "get_queue", offset, limit });
    }

    /// <summary>Segurar "voltar" no menu do mini player: abre o player principal e fecha o mini.</summary>
    void IScreenHost.OpenMainFromMini()
    {
        HideMini(allowReturn: false);
        ShowMain();
    }

    void IScreenHost.PlayerAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.PlayPause: TogglePlayPause(); break;
            case InputAction.PrevTrack: client.Send(new { cmd = "prev" }); break;
            case InputAction.NextTrack: client.Send(new { cmd = "next" }); break;
            case InputAction.ToggleShuffle: ActivateButton(1); break;
            case InputAction.CycleRepeat: ActivateButton(5); break;
            case InputAction.ToggleFavorite: ToggleFavorite(); break;
            case InputAction.ToggleBan: ToggleBanCurrent(); break;
            case InputAction.VolumeUp: AdjustVolume(0.05); break;
            case InputAction.VolumeDown: AdjustVolume(-0.05); break;
            case InputAction.ToggleMute:
                state.Mute = !state.Mute;
                client.Send(new { cmd = "set_mute", value = state.Mute });
                RefreshVolume();
                break;
        }
    }

    // ================================================================ opções do mini player (Configurações e página do mini)

    private static readonly HashSet<string> MusicMiniSettings = new()
    {
        "settings.mini_background", "settings.heart_color", "settings.menu_group_ratings", "settings.mini_show_main_entry",
    };

    private List<MiniSetting> BuildMiniSettings()
    {
        string[] backgrounds = { "cover", "colors", "artist", "none" };
        string[] hotkeys = { "Ctrl+Alt+M", "Ctrl+Alt+P", "Ctrl+Shift+M", "Win+Shift+M", "" };

        return Tidy(new List<MiniSetting>
        {
            // ---- aba "Aparência"
            new("settings.mini_background", () => loc["value.mbg_" + config.MiniBackground], d =>
            {
                config.MiniBackground = backgrounds[Wrap(Math.Max(0, Array.IndexOf(backgrounds, config.MiniBackground)), backgrounds.Length, d)];
                miniWindow?.Panel.RefreshBackdrop();
            }, null, "look"),
            new("settings.mini_dim", () => $"{(int)Math.Round(config.MiniDim * 100)}%", d =>
            {
                config.MiniDim = Math.Round(Math.Clamp(config.MiniDim + d * 0.05, 0, 0.9), 2);
                miniWindow?.Panel.RefreshBackdrop();
            }, null, "look"),
            new("settings.mini_blur", () => $"{(int)Math.Round(config.MiniBlur * 100)}%", d =>
            {
                config.MiniBlur = Math.Round(Math.Clamp(config.MiniBlur + d * 0.25, 0.25, 2), 2);
                miniWindow?.Panel.RefreshBackdrop();
            }, null, "look"),
            new("settings.mini_lyrics_scale", () => $"{(int)Math.Round(config.MiniLyricsScale * 100)}%", d =>
            {
                config.MiniLyricsScale = Math.Round(Math.Clamp(config.MiniLyricsScale + d * 0.1, 0.7, 1.6), 2);
                MiniLyricsView.Scale = config.MiniLyricsScale;
            }, null, "look"),
            new("settings.mini_scale", () => $"{(int)Math.Round(config.MiniScale * 100)}%", d =>
            {
                config.MiniScale = Math.Round(Math.Clamp(config.MiniScale + d * 0.05, 0.4, 3), 2);
                if (miniWindow != null && !miniWindow.VideoMode)
                {
                    if (MiniVisible) ResizeMiniKeepingPivot(() => miniWindow.SetScale(MiniEffectiveScale()));
                    else ApplyMiniScale();
                }
            }, null, "look"),
            new("settings.mini_video_scale", () => $"{(int)Math.Round(config.MiniVideoScale * 100)}%", d =>
            {
                config.MiniVideoScale = Math.Round(Math.Clamp(config.MiniVideoScale + d * 0.05, 0.4, 3), 2);
                if (miniWindow?.VideoMode == true)
                {
                    if (MiniVisible) ResizeMiniKeepingPivot(() => miniWindow.SetScale(MiniEffectiveScale()));
                    else ApplyMiniScale();
                }
            }, null, "look"),
            new("settings.mini_animations", () => OnOff(config.MiniAnimations), d => { config.MiniAnimations = !config.MiniAnimations; Motion.Mini = config.MiniAnimations; }, null, "look"),
            new("settings.mini_sparkle_style", () => config.MiniSparkleStyle == null ? loc["value.same_as_main"] : loc["value.sparkle_style_" + config.MiniSparkleStyle], d =>
            {
                config.MiniSparkleStyle = CycleChoice(new string?[] { null, "sparkle", "bokeh", "hexagons", "stars", "dust" }, config.MiniSparkleStyle, d);
                ApplyMiniSparkles();
            }, null, "look"),
            new("settings.mini_anim_speed", () => config.MiniAnimSpeed.ToString("0.##", CultureInfo.CurrentCulture) + "×", d =>
                config.MiniAnimSpeed = Math.Round(Math.Clamp(config.MiniAnimSpeed + d * 0.25, 0.5, 2.5), 2), null, "look"),
            new("settings.mini_album_kind", () => OnOff(config.MiniAlbumKind), d => config.MiniAlbumKind = !config.MiniAlbumKind, null, "look"),
            new("settings.mini_show_pin", () => OnOff(config.MiniShowPin), d =>
            {
                config.MiniShowPin = !config.MiniShowPin;
                miniWindow?.Panel.ApplyHeaderOptions();
            }, null, "look"),
            new("settings.menu_opacity", () => $"{(int)Math.Round(config.MenuCardOpacity * 100)}%", d =>
                config.MenuCardOpacity = Math.Round(Math.Clamp(config.MenuCardOpacity + d * 0.05, 0.2, 1.0), 2), null, "look"),
            new("settings.menu_blur", () => loc["value.blur_" + config.MenuBlur], d =>
                config.MenuBlur = CycleOption(new[] { "off", "screen", "card" }, config.MenuBlur, d), null, "look"),
            new("settings.menu_flatten", () => OnOff(config.MenuFlattenSingle), d => config.MenuFlattenSingle = !config.MenuFlattenSingle, null, "look"),
            new(LabelFor("settings.menu_header"), () => loc[(AppMode.Movies && config.MenuHeader == "kind" ? "value.m.header_" : "value.header_") + config.MenuHeader], d =>
                config.MenuHeader = CycleOption(new[] { "item", "kind", "off" }, config.MenuHeader, d), null, "look"),
            new(LabelFor("settings.menu_header_options_word"), () => OnOff(config.MenuHeaderOptionsWord), d => config.MenuHeaderOptionsWord = !config.MenuHeaderOptionsWord, null, "look"),
            new("settings.menu_header_uppercase", () => OnOff(config.MenuHeaderUppercase), d => config.MenuHeaderUppercase = !config.MenuHeaderUppercase, null, "look"),
            new("settings.menu_group_ratings", () => OnOff(config.MenuGroupRatings), d => config.MenuGroupRatings = !config.MenuGroupRatings, null, "look"),
            new("settings.keyboard_blur", () => loc["value.blur_" + config.KeyboardBlur], d =>
                config.KeyboardBlur = CycleOption(new[] { "off", "screen", "card" }, config.KeyboardBlur, d), null, "look"),
            new("settings.keyboard_capitalize", () => loc["value.cap_" + config.KeyboardCapitalize], d =>
                config.KeyboardCapitalize = CycleOption(new[] { "off", "words", "second" }, config.KeyboardCapitalize, d), null, "look"),
            new("settings.ui_capitalize", () => loc["value.cap_" + config.UiCapitalize], d =>
            {
                config.UiCapitalize = CycleOption(new[] { "off", "words", "second" }, config.UiCapitalize, d);
                Localizer.Capitalize = config.UiCapitalize;
            }, null, "look"),
            new("settings.keyboard_top_fade", () => OnOff(config.KeyboardTopFade), d => config.KeyboardTopFade = !config.KeyboardTopFade, null, "look"),
            new("settings.mini_keyboard_flush", () => OnOff(config.MiniKeyboardFlush), d => config.MiniKeyboardFlush = !config.MiniKeyboardFlush, null, "look"),
            new("settings.heart_color", () => loc["value.heart_" + config.HeartColor], d =>
                config.HeartColor = CycleOption(new[] { "theme", "album", "white" }, config.HeartColor, d), null, "look"),
            new("settings.mini_show_name", () => OnOff(config.MiniShowName), d =>
            {
                config.MiniShowName = !config.MiniShowName;
                miniWindow?.Panel.ApplyHeaderOptions();
            }, null, "look"),

            // ---- aba "Tocando agora"
            new("settings.mini_lyrics_mode", () => loc[config.MiniLyrics ? (config.MiniLyricsOverlay ? "value.mlyrics_over" : "value.mlyrics_place") : "value.mlyrics_cover"], d =>
            {
                // the cover (lyrics under the volume bar) → the lyrics over the cover → the lyrics in its place
                int now = !config.MiniLyrics ? 0 : config.MiniLyricsOverlay ? 1 : 2;
                int to = Wrap(now, 3, d);
                config.MiniLyrics = to != 0;
                if (to != 0) config.MiniLyricsOverlay = to == 1;
            }, null, "playing"),
            new("settings.mini_lyrics_snippet", () => OnOff(config.MiniLyricsSnippet), d => config.MiniLyricsSnippet = !config.MiniLyricsSnippet, null, "playing"),
            new("settings.romanize_lyrics", () => RomanLyricsValue(), d => CycleRomanLyrics(d), null, "lyrics"),
            new("settings.roman_lyrics_size", () => $"{(int)Math.Round(config.RomanizeLyricsSize * 100)}%", d =>
            {
                config.RomanizeLyricsSize = Math.Round(Math.Clamp(config.RomanizeLyricsSize + d * 0.05, 0.4, 1.0), 2);
                ApplyLyricsRoman();
            }, null, "lyrics"),
            new("settings.mini_video_to_tv", () => OnOff(config.MiniVideoToTv), d => config.MiniVideoToTv = !config.MiniVideoToTv, null, "playing"),
            new("settings.mini_lyrics_overlay", () => OnOff(config.MiniLyricsOverlay), d => config.MiniLyricsOverlay = !config.MiniLyricsOverlay, null, "playing"),
            new("settings.mini_lyrics_italic", () => OnOff(config.MiniLyricsItalic), d => config.MiniLyricsItalic = !config.MiniLyricsItalic, null, "playing"),
            new("settings.mini_lyrics_three", () => OnOff(config.MiniLyricsThree), d => config.MiniLyricsThree = !config.MiniLyricsThree, null, "playing"),
            new("settings.rate_popup_mode", () => loc["value.ratemode_" + config.RatePopupMode], d =>
                config.RatePopupMode = CycleOption(new[] { "track", "album", "both" }, config.RatePopupMode, d), null, "playing"),
            new("settings.rate_popup_favorite", () => OnOff(config.RatePopupFavorite), d => config.RatePopupFavorite = !config.RatePopupFavorite, null, "playing"),
            new("settings.mini_volume_percent", () => OnOff(config.MiniVolumePercent), d => config.MiniVolumePercent = !config.MiniVolumePercent, null, "playing"),
            new("settings.mini_progress_dot", () => OnOff(config.MiniProgressDot), d => config.MiniProgressDot = !config.MiniProgressDot, null, "playing"),
            new("settings.mini_volume_always", () => OnOff(config.MiniVolumeAlways), d => config.MiniVolumeAlways = !config.MiniVolumeAlways, null, "playing"),
            new("settings.mini_next_cover", () => OnOff(config.MiniNextCover), d => config.MiniNextCover = !config.MiniNextCover, null, "playing"),
            new("settings.mini_next_bg", () => loc["value.mnext_" + config.MiniNextBackground], d =>
            {
                string[] kinds = { "glass", "match", "black" };
                config.MiniNextBackground = kinds[Wrap(Math.Max(0, Array.IndexOf(kinds, config.MiniNextBackground)), kinds.Length, d)];
            }, null, "playing"),

            // ---- aba "Janela"
            new("settings.mini_topmost", () => OnOff(config.MiniTopmost), d => ToggleMiniTopmost(), null, "window"),
            new("settings.mini_x", () => config.MiniLeft is double x ? ((int)x).ToString() : loc["value.auto"], d => NudgeMini(true, d * 20), () => PromptMiniCoordinate(true), "window"),
            new("settings.mini_y", () => config.MiniTop is double y ? ((int)y).ToString() : loc["value.auto"], d => NudgeMini(false, d * 20), () => PromptMiniCoordinate(false), "window"),
            new("settings.mini_reset", () => "…", null, () =>
            {
                config.MiniLeft = null;
                config.MiniTop = null;
                config.MiniRelX = null;
                config.MiniRelY = null;
                if (MiniVisible) PositionMini();
            }, "window"),
            new("settings.mini_pivot", () => loc["value.pivot_" + config.MiniPivot], d =>
                config.MiniPivot = CycleOption(Pivots, config.MiniPivot, d), null, "window"),
            new("settings.mini_relative", () => loc[config.MiniRelative ? "value.mini_relative" : "value.mini_absolute"], d => SetMiniRelative(!config.MiniRelative), null, "window"),
            new("settings.mini_all_desktops", () => OnOff(config.MiniAllDesktops), d =>
            {
                config.MiniAllDesktops = !config.MiniAllDesktops;
                UpdateDesktopWatch();
            }, null, "window"),
            new("settings.mini_resize_edges", () => OnOff(config.MiniResizeEdges), d =>
            {
                config.MiniResizeEdges = !config.MiniResizeEdges;
                if (miniWindow != null) miniWindow.ResizeEdges = config.MiniResizeEdges;
            }, null, "window"),
            new("settings.mini_ctrl_resize", () => OnOff(config.MiniCtrlResize), d => config.MiniCtrlResize = !config.MiniCtrlResize, null, "window"),
            new("settings.mini_border", () => OnOff(config.MiniBorder), d =>
            {
                config.MiniBorder = !config.MiniBorder;
                if (miniWindow != null) miniWindow.ShowBorder = config.MiniBorder;
            }, null, "window"),
            new("settings.mini_particles", () => OnOff(config.MiniParticles), d =>
            {
                config.MiniParticles = !config.MiniParticles;
                ApplyMiniSparkles();
            }, null, "window"),
            new("settings.category_text_colors", () => OnOff(config.CategoryTextColors), d =>
            {
                config.CategoryTextColors = !config.CategoryTextColors;
                miniWindow?.Panel.ReapplyStyle();
                CurrentPage()?.Restyle();
            }, null, "look"),

            // ---- aba "Comportamento"
            new("settings.mini_menu_track", () => OnOff(config.MiniMenuShowsTrack), d => config.MiniMenuShowsTrack = !config.MiniMenuShowsTrack, null, "look"),
            new("settings.m.mini_episodes_wide", () => OnOff(config.MiniEpisodesWide), d => config.MiniEpisodesWide = !config.MiniEpisodesWide, null, "look"),
            new("settings.mini_open_nofocus", () => OnOff(config.MiniOpenNoFocus), d => config.MiniOpenNoFocus = !config.MiniOpenNoFocus, null, "behavior"),
            new("settings.m.mini_start_video", () => OnOff(config.MiniStartsOnVideo), d => config.MiniStartsOnVideo = !config.MiniStartsOnVideo, null, "behavior"),
            new(LabelFor("settings.mini_hides_main"), () => OnOff(config.MiniHidesMain), d => config.MiniHidesMain = !config.MiniHidesMain, null, "behavior"),
            new(LabelFor("settings.mini_returns_to_main"), () => OnOff(config.MiniReturnsToMain), d => config.MiniReturnsToMain = !config.MiniReturnsToMain, null, "behavior"),
            new("settings.mini_show_main_entry", () => OnOff(config.MiniShowMainEntry), d => config.MiniShowMainEntry = !config.MiniShowMainEntry, null, "behavior"),
            new("settings.mini_show_desktop", () => OnOff(config.MiniShowDesktop), d => config.MiniShowDesktop = !config.MiniShowDesktop, null, "behavior"),
            new(LabelFor("settings.mini_hold_back_main"), () => OnOff(config.MiniHoldBackForMain), d => config.MiniHoldBackForMain = !config.MiniHoldBackForMain, null, "behavior"),
            new("settings.mini_debug", () => OnOff(config.MiniDebug), d => config.MiniDebug = !config.MiniDebug, null, "behavior"),
            new("settings.mini_hotkey", () => string.IsNullOrEmpty(config.MiniHotkey) ? loc["value.off"] : config.MiniHotkey, d =>
            {
                int at = Array.IndexOf(hotkeys, config.MiniHotkey);
                config.MiniHotkey = hotkeys[Wrap(at < 0 ? 0 : at, hotkeys.Length, d)];
                ApplyMiniHotkey();
            }, () => ShortcutCapture.Ask(loc["settings.mini_hotkey"], config.MiniHotkey, loc["shortcut.press_hint"], text =>
            {
                config.MiniHotkey = text;
                ApplyMiniHotkey();
                config.Save();
                RefreshSettings();
            }), "behavior"),
        });
    }

    // the mini player's settings, tidied: six tabs (look, menus and keyboard, now playing, lyrics, window, behavior),
    // each in an order that goes from the most used to the least (the debug switch last)
    private static readonly string[][] MiniSettingsOrder =
    {
        new[] { "look", "settings.mini_scale", "settings.mini_video_scale", "settings.mini_background", "settings.mini_dim", "settings.mini_blur",
            "settings.heart_color", "settings.category_text_colors", "settings.mini_show_name", "settings.mini_show_pin",
            "settings.mini_menu_track", "settings.m.mini_episodes_wide", "settings.mini_particles", "settings.mini_sparkle_style", "settings.mini_animations", "settings.mini_anim_speed" },
        new[] { "menus", "settings.menu_opacity", "settings.menu_blur", "settings.menu_flatten", "settings.menu_header", "settings.menu_header_options_word",
            "settings.menu_header_uppercase", "settings.menu_group_ratings", "settings.ui_capitalize", "settings.keyboard_blur",
            "settings.keyboard_capitalize", "settings.keyboard_top_fade", "settings.mini_keyboard_flush" },
        new[] { "playing", "settings.mini_volume_always", "settings.mini_volume_percent", "settings.mini_progress_dot", "settings.mini_next_cover",
            "settings.mini_next_bg", "settings.rate_popup_mode", "settings.rate_popup_favorite", "settings.mini_video_to_tv" },
        new[] { "lyrics", "settings.mini_lyrics_mode", "settings.mini_lyrics_snippet", "settings.romanize_lyrics", "settings.roman_lyrics_size",
            "settings.mini_lyrics_scale", "settings.mini_lyrics_italic", "settings.mini_lyrics_three" },
        new[] { "window", "settings.mini_topmost", "settings.mini_border", "settings.mini_resize_edges", "settings.mini_ctrl_resize",
            "settings.mini_pivot", "settings.mini_relative", "settings.mini_x", "settings.mini_y", "settings.mini_reset", "settings.mini_all_desktops" },
        new[] { "behavior", "settings.mini_hotkey", "settings.mini_hides_main", "settings.mini_returns_to_main", "settings.mini_open_nofocus",
            "settings.mini_hold_back_main", "settings.mini_show_main_entry", "settings.mini_show_desktop", "settings.m.mini_start_video",
            "settings.mini_debug" },
    };

    private static List<MiniSetting> Tidy(List<MiniSetting> all)
    {
        // (the separate "lyrics over the cover" switch is part of the lyrics' place now: one setting, three places)
        all.RemoveAll(x => x.LabelKey == "settings.mini_lyrics_overlay");
        Dictionary<string, (int Tab, int At, string Group)> place = new();
        for (int t = 0; t < MiniSettingsOrder.Length; t++)
            for (int i = 1; i < MiniSettingsOrder[t].Length; i++) place[MiniSettingsOrder[t][i]] = (t, i, MiniSettingsOrder[t][0]);
        // (Media Center's own labels, "settings.m.…", stand where the music player's do)
        (int, int, string) Where(MiniSetting x, int n) =>
            place.TryGetValue(x.LabelKey, out var w) ? w
            : place.TryGetValue(x.LabelKey.Replace("settings.m.", "settings."), out var m) ? m
            : (MiniSettingsOrder.Length, n, x.Group);
        return all
            .Select((x, n) => (x, n, p: Where(x, n)))
            .OrderBy(e => e.p.Item1).ThenBy(e => e.p.Item2).ThenBy(e => e.n)
            .Select(e => e.x with { Group = e.p.Item3 })
            .ToList();
    }

    // ================================================================ início

    private void InitMini()
    {
        IsVisibleChanged += (_, _) => RevealMainFade();
        InitTray();
        // (one way, like the other modes' shortcuts: open, or brought to the front when it is already open)
        miniHotkey.Pressed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (DesktopVisible) ((HtpcPlayer.Controls.Desktop.IDesktopHost)this).SwitchToMini();
            else ShowMini(focus: true);
        }));
        ApplyMiniHotkey();
        InitQuickSearch();
        InitFloatingLyrics();
        UpdateDesktopWatch();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(new Action(OnDisplaysChanged));

        miniHoldTimer.Tick += (_, _) =>
        {
            miniHoldTimer.Stop();
            miniHoldFired = true;
            if (miniHoldSource != null) LatchInput(miniHoldSource);   // o botão ainda está apertado: não vale na tela nova
            if (miniHoldToMain)
            {
                miniWindow?.Panel.EndHoldVisual();
                ((IScreenHost)this).OpenMainFromMini();
            }
            else
            {
                (HomeMenuPage as IHoldBar)?.EndHoldVisual();
                miniHoldSource = null;
                ShowMini();   // do menu principal para o mini player
            }
        };

        // Comandos de outras execuções do programa
        SingleInstance.StartServer(args => Dispatcher.BeginInvoke(new Action(() => ApplyCommandLine(args, firstStart: false))));

        // Argumentos desta execução (ex.: --mini-only)
        ApplyCommandLine(Environment.GetCommandLineArgs().Skip(1).ToArray(), firstStart: true);
    }

    /// <summary>Registra (ou troca) o atalho global. Se outro programa já usa a combinação, avisa.</summary>
    private void ApplyMiniHotkey()
    {
        miniHotkey.Unregister();
        string combo = config.MiniHotkey ?? "";
        if (combo.Length == 0) return;

        if (!miniHotkey.Register(this, combo))
        {
            CrashLog.Mark("atalho global do mini player não registrado: " + combo);
            ShowToast(loc.Format("mini.hotkey_failed", combo));
        }
    }

    // ================================================================ mostrar / esconder

    private void ToggleMini() => ToggleMini(focus: true);

    private void ToggleMini(bool focus)
    {
        if (MiniVisible && !miniClosing) HideMini();
        else ShowMini(focus: focus);
    }

    /// <summary>
    /// Opens the mini player. <paramref name="focus"/> false: it appears (above the other windows) without taking the
    /// keyboard: the game or app in front keeps it (--no-focus, /api/window?action=mini-nofocus, or the setting).
    /// </summary>
    private void ShowMini(string? query = null, bool focus = true)
    {
        miniWindow ??= CreateMini();
        miniClosing = false;

        bool wasVisible = miniWindow.IsVisible;
        if (!wasVisible)
        {
            // Entrar no mini player esconde o player principal (opção)
            mainWasActive = IsActive;
            CrashLog.Mark($"mini: abrindo (esconder o principal: {(config.MiniHidesMain ? "sim" : "não")}, principal visível: {(IsVisible ? "sim" : "não")})");
            if (config.MiniHidesMain && IsVisible)
            {
                mainHiddenByMini = true;
                FadeMainOut();
            }

            ApplyMiniScale();
            miniWindow.Topmost = config.MiniTopmost;
            miniWindow.ShowActivated = focus;
            miniWindow.Show();
            miniWindow.ShowActivated = true;
            miniWindow.PopIn();
            miniWindow.Panel.OnShown();
        }
        else
        {
            miniWindow.BeginAnimation(OpacityProperty, null);
            miniWindow.Opacity = 1;
        }

        if (focus) BringMiniToFront();
        else
        {
            // in front of the other windows, but the keyboard stays where it is
            miniWindow.Topmost = true;
            if (!config.MiniTopmost) miniWindow.Topmost = false;
        }
        if (query != null) miniWindow.Panel.SearchFor(query);
        UpdatePadActive();
        MiniShowsVideo();   // a video in the background: the mini player becomes the small floating video
    }

    private MiniWindow CreateMini()
    {
        MiniWindow window = new(this) { ShowBorder = config.MiniBorder, ResizeEdges = config.MiniResizeEdges };
        Dispatcher.BeginInvoke(new Action(ApplyMiniSparkles));   // once it is miniWindow
        window.Panel.VideoModeChanged += _ => PlaceVideoPicture();   // the picture comes to (or leaves) the Video page, and the window takes its shape
        window.ResizeDragged += (newScale, fx, fy) => SetMiniScale(newScale / RelativeSizeFactor(), (fx, fy));
        window.PreviewKeyDown += OnMiniResizeKey;   // Ctrl + / Ctrl - / Ctrl 0 (before the app's keys)
        window.PreviewKeyDown += OnKeyDown;
        window.PreviewKeyUp += OnKeyUp;
        HookMiniMouse(window);
        window.Activated += (_, _) =>
        {
            UpdatePadActive();
            client.Send(new { cmd = "get_state" });   // sincroniza ao abrir
        };
        window.Deactivated += (_, _) =>
        {
            UpdatePadActive();
            CancelHold();
        };
        window.LocationChanged += (_, _) =>
        {
            // Guarda onde o cartão está (as configurações mostram os valores ao vivo), and its pivot as a share of the screens
            if (window.Left <= -30000) return;
            config.MiniLeft = Math.Round(window.Left + MiniWindow.Margin);
            config.MiniTop = Math.Round(window.Top + MiniWindow.Margin);
            SaveMiniRelative();
        };
        // Alt+F4 no mini player só o fecha (não encerra o aplicativo)
        window.Closing += (_, e) =>
        {
            if (appClosing) return;
            e.Cancel = true;
            HideMini();
        };
        return window;
    }

    /// <summary>Fecha o mini player com uma animação. O principal volta se ele estava em foco ao abrir (ou se a opção pede).</summary>
    private void HideMini(bool allowReturn = true)
    {
        if (miniWindow is not { IsVisible: true } window || miniClosing) return;
        miniClosing = true;

        window.Panel.Entry.Cancel();
        window.Panel.Popup.Close();
        config.MiniLeft = Math.Round(window.Left + MiniWindow.Margin);
        config.MiniTop = Math.Round(window.Top + MiniWindow.Margin);

        bool restore = allowReturn && mainHiddenByMini && (config.MiniReturnsToMain || mainWasActive);
        window.PopOut(() =>
        {
            window.Hide();
            miniClosing = false;
            UpdatePadActive();
            PlaceVideoPicture();   // a video in the background: its picture back on Now Playing
            if (restore) ShowMain();
            else if (miniFromDesktop && allowReturn) ShowDesktop();   // opened from the desktop window: back to it
            else if (!IsVisible && !DesktopVisible) EnsureTray();   // nenhuma janela à vista: o programa continua na bandeja
        });
    }

    /// <summary>Traz a janela para a frente, mesmo com um jogo em primeiro plano (liga "topmost" só pelo instante da ativação).</summary>
    private void BringMiniToFront()
    {
        if (miniWindow == null) return;
        miniWindow.Topmost = true;
        miniWindow.Activate();
        miniWindow.Focus();
        if (!config.MiniTopmost) miniWindow.Topmost = false;   // fica acima das janelas de agora, mas sem fixar
    }

    private void ToggleMiniTopmost()
    {
        config.MiniTopmost = !config.MiniTopmost;
        if (miniWindow != null) miniWindow.Topmost = config.MiniTopmost;
        miniWindow?.Panel.ShowMessage(loc[config.MiniTopmost ? "mini.pinned" : "mini.unpinned"]);
        miniWindow?.Panel.ApplyHeaderOptions();
        RefreshSettings();
    }

    // ================================================================ segurar "voltar" no menu do mini player

    /// <summary>
    /// "Voltar" (círculo/B) é toque OU segurar, em dois lugares: no menu do MINI player, segurar abre o player principal; no menu do
    /// player PRINCIPAL, segurar abre o mini player (opção). Um toque volta, como sempre; uma barra enche durante a espera.
    /// Devolve true se a tecla/botão foi tomada por esse gesto (o "voltar" imediato não deve ser executado).
    /// </summary>
    private bool TryBeginMiniBackHold(string source, List<InputAction> actions)
    {
        if (!actions.Contains(InputAction.Back)) return false;

        bool fromMini = config.MiniHoldBackForMain && MiniFocused && !miniWindow!.Panel.Entry.IsOpen && !miniWindow.Panel.Popup.IsOpen
                        && (miniWindow.Panel.IsMenuPage || miniWindow.Panel.IsMainPage);
        bool fromMain = !MiniFocused && config.MenuHoldForMini && page == ScreenId.Menu && capture == null
                        && !menuPopup.IsOpen && !textEntry.IsOpen && !imagePicker.IsOpen;
        if (!fromMini && !fromMain) return false;

        if (miniHoldSource == source) return true;   // tecla repetindo
        miniHoldSource = source;
        miniHoldFired = false;
        miniHoldToMain = fromMini;
        if (fromMini) miniWindow!.Panel.BeginHoldVisual(MiniHoldMs);
        else (HomeMenuPage as IHoldBar)?.BeginHoldVisual(MiniHoldMs);
        miniHoldTimer.Stop();
        miniHoldTimer.Start();
        return true;
    }

    private void EndMiniBackHold(string source)
    {
        if (miniHoldSource != source) return;
        miniHoldTimer.Stop();
        miniHoldSource = null;
        bool fired = miniHoldFired;
        miniHoldFired = false;

        if (miniHoldToMain) miniWindow?.Panel.EndHoldVisual();
        else (HomeMenuPage as IHoldBar)?.EndHoldVisual();

        if (fired) return;
        if (miniHoldToMain) { if (MiniFocused) DispatchMini(InputAction.Back); }   // foi só um toque
        else Dispatch(InputAction.Back);
    }

    private void CancelMiniHold()
    {
        miniHoldTimer.Stop();
        miniHoldSource = null;
        miniHoldFired = false;
        miniWindow?.Panel.EndHoldVisual();
        (HomeMenuPage as IHoldBar)?.EndHoldVisual();
    }

    // ================================================================ posição (coordenadas exatas, arrastar, linha de comando)

    /// <summary>
    /// Coloca o cartão onde o usuário escolheu (X e Y são o canto superior esquerdo do cartão, em unidades de tela do WPF, que
    /// já consideram a escala do Windows) ou, sem escolha, no canto inferior direito. Nunca deixa a janela totalmente fora da tela.
    /// </summary>
    /// <summary>Escala pedida, limitada para o cartão caber na área útil da tela.</summary>
    private double MiniEffectiveScale()
    {
        Rect work = SystemParameters.WorkArea;
        double cw = miniWindow?.CardW ?? MiniWindow.CardWidth, ch = miniWindow?.CardH ?? MiniWindow.CardHeight;
        double fit = Math.Min((work.Width - MiniWindow.Margin * 2) / cw, (work.Height - MiniWindow.Margin * 2) / ch);
        return Math.Max(0.4, Math.Min(MiniScaleSetting * RelativeSizeFactor(), fit));
    }

    /// <summary>With the size relative to the resolution: how much bigger or smaller this screen is than the one it was set on.</summary>
    private double RelativeSizeFactor() =>
        config.MiniRelative && config.MiniRefHeight is double reference && reference > 100 ? SystemParameters.PrimaryScreenHeight / reference : 1;

    private void ApplyMiniScale()
    {
        if (miniWindow == null) return;
        if (!MiniVisible)
        {
            miniWindow.SetScale(MiniEffectiveScale());
            PositionMini();
            return;
        }
        ResizeMiniKeepingPivot(() => miniWindow.SetScale(MiniEffectiveScale()));
    }

    // ---- the pivot: the point of the card that stays where it is when its size changes (Settings › Mini player › Window)

    private static readonly string[] Pivots = { "bottom-right", "bottom", "bottom-left", "left", "top-left", "top", "top-right", "right", "center" };

    private (double X, double Y) PivotPoint() => config.MiniPivot switch
    {
        "top-left" => (0, 0), "top" => (0.5, 0), "top-right" => (1, 0),
        "left" => (0, 0.5), "center" => (0.5, 0.5), "right" => (1, 0.5),
        "bottom-left" => (0, 1), "bottom" => (0.5, 1),
        _ => (1, 1),
    };

    /// <summary>Changes the card's size (<paramref name="resize"/>) with a point of it staying where it is: the pivot, or the given one.</summary>
    private void ResizeMiniKeepingPivot(Action resize, (double X, double Y)? anchor = null)
    {
        if (miniWindow == null) return;
        (double fx, double fy) = anchor ?? PivotPoint();
        double m = MiniWindow.Margin;
        double w0 = miniWindow.Width - m * 2, h0 = miniWindow.Height - m * 2;
        double px = miniWindow.Left + m + w0 * fx, py = miniWindow.Top + m + h0 * fy;
        resize();
        double w1 = miniWindow.Width - m * 2, h1 = miniWindow.Height - m * 2;
        config.MiniLeft = Math.Round(px - w1 * fx);
        config.MiniTop = Math.Round(py - h1 * fy);
        PositionMini(useRelative: false);
        SaveMiniRelative();
    }

    /// <summary>The size set for what the mini player shows now: the floating video has a size of its own (resizing it
    /// leaves the card's size as it was, and the other way round).</summary>
    private double MiniScaleSetting
    {
        get => miniWindow?.VideoMode == true ? config.MiniVideoScale : config.MiniScale;
        set
        {
            if (miniWindow?.VideoMode == true) config.MiniVideoScale = value;
            else config.MiniScale = value;
        }
    }

    /// <summary>A new size for the mini player (Ctrl + / -, its edges), with a point staying put.</summary>
    private void SetMiniScale(double value, (double X, double Y)? anchor = null)
    {
        MiniScaleSetting = Math.Round(Math.Clamp(value, 0.4, 3), 3);
        if (miniWindow == null) return;
        if (MiniVisible) ResizeMiniKeepingPivot(() => miniWindow.SetScale(MiniEffectiveScale()), anchor);
        else ApplyMiniScale();
    }

    private void OnMiniResizeKey(object sender, KeyEventArgs e)
    {
        if (!config.MiniCtrlResize || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || (Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
        switch (e.Key)
        {
            case Key.OemPlus: case Key.Add: SetMiniScale(MiniScaleSetting + 0.05); break;
            case Key.OemMinus: case Key.Subtract: SetMiniScale(MiniScaleSetting - 0.05); break;
            case Key.D0: case Key.NumPad0: SetMiniScale(1); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- place and size relative to the resolution (Settings › Mini player › Window)

    private void SetMiniRelative(bool on)
    {
        config.MiniRelative = on;
        if (on)
        {
            config.MiniRefHeight = SystemParameters.PrimaryScreenHeight;   // the size now is the size on this screen
            SaveMiniRelative();
        }
        else if (miniWindow != null && MiniVisible)
        {
            // the size it has now becomes its exact size
            MiniScaleSetting = Math.Round(miniWindow.CurrentScale, 3);
        }
        if (MiniVisible) ApplyMiniScale();
    }

    /// <summary>The pivot's place as a share of all the screens (kept up to date for the relative mode).</summary>
    private void SaveMiniRelative()
    {
        if (miniWindow == null || !MiniVisible) return;
        (double fx, double fy) = PivotPoint();
        double m = MiniWindow.Margin;
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        if (vw <= 0 || vh <= 0) return;
        config.MiniRelX = Math.Round((miniWindow.Left + m + (miniWindow.Width - m * 2) * fx - vl) / vw, 5);
        config.MiniRelY = Math.Round((miniWindow.Top + m + (miniWindow.Height - m * 2) * fy - vt) / vh, 5);
    }

    /// <summary>The screens changed (resolution, a monitor added): the mini player is placed and sized again.</summary>
    private void OnDisplaysChanged()
    {
        if (miniWindow == null || !MiniVisible) return;
        miniWindow.SetScale(MiniEffectiveScale());
        PositionMini();
    }

    // ---- every virtual desktop (Settings › Mini player › Window)

    private DispatcherTimer? desktopWatch;

    private void UpdateDesktopWatch()
    {
        if (config.MiniAllDesktops && desktopWatch == null)
        {
            desktopWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            desktopWatch.Tick += (_, _) =>
            {
                if (miniWindow != null && MiniVisible && !VirtualDesktops.IsOnCurrentDesktop(miniWindow))
                    VirtualDesktops.BringHere(miniWindow, activate: false);
            };
            desktopWatch.Start();
        }
        else if (!config.MiniAllDesktops && desktopWatch != null)
        {
            desktopWatch.Stop();
            desktopWatch = null;
        }
    }

    private void PositionMini(bool useRelative = true)
    {
        if (miniWindow == null) return;
        double cardW = miniWindow.CardW * MiniEffectiveScale(), cardH = miniWindow.CardH * MiniEffectiveScale();

        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        Rect work = SystemParameters.WorkArea;

        // its own place for each app (each keeps it in its own settings); by default Music Player's goes bottom right,
        // Media Center' bottom left, so the two never open on top of each other
        double x = config.MiniLeft ?? (AppMode.Movies ? work.Left + 20 : work.Right - cardW - 20);
        double y = config.MiniTop ?? work.Bottom - cardH - 20;
        if (useRelative && config.MiniRelative && config.MiniRelX is double rx && config.MiniRelY is double ry)
        {
            // relative: the pivot at the same share of the screens, whatever their resolution
            (double fx, double fy) = PivotPoint();
            x = vl + rx * vw - cardW * fx;
            y = vt + ry * vh - cardH * fy;
        }

        x = Math.Clamp(x, vl - cardW + 120, vl + vw - 120);
        y = Math.Clamp(y, vt, vt + vh - 80);

        miniWindow.Left = x - MiniWindow.Margin;
        miniWindow.Top = y - MiniWindow.Margin;
    }

    private void MoveMiniTo(double? x, double? y)
    {
        if (x != null) config.MiniLeft = x;
        if (y != null) config.MiniTop = y;
        if (MiniVisible) PositionMini();
    }

    /// <summary>Digita um número exato (X ou Y) para a posição do mini player.</summary>
    private void PromptMiniCoordinate(bool horizontal)
    {
        double current = (horizontal ? config.MiniLeft : config.MiniTop) ?? 0;
        ((IScreenHost)this).ShowTextEntry(loc[horizontal ? "settings.mini_x" : "settings.mini_y"], ((int)current).ToString(), text =>
        {
            if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return;
            if (horizontal) MoveMiniTo(value, null);
            else MoveMiniTo(null, value);
            RefreshSettings();
        });
    }

    private void NudgeMini(bool horizontal, int delta)
    {
        // Sem posição escolhida ainda: parte de onde o cartão aparece (ou apareceria)
        if (config.MiniLeft == null || config.MiniTop == null)
        {
            Rect work = SystemParameters.WorkArea;
            config.MiniLeft ??= AppMode.Movies ? Math.Round(work.Left + 20) : Math.Round(work.Right - (miniWindow?.CardW ?? MiniWindow.CardWidth) * MiniEffectiveScale() - 20);
            config.MiniTop ??= Math.Round(work.Bottom - (miniWindow?.CardH ?? MiniWindow.CardHeight) * MiniEffectiveScale() - 20);
        }

        if (horizontal) config.MiniLeft += delta;
        else config.MiniTop += delta;
        if (MiniVisible) PositionMini();
    }

    // ================================================================ linha de comando

    /// <summary>
    /// Comandos aceitos (na abertura do programa ou enviados de outra execução):
    /// --toggle-mini · --mini · --hide-mini · --mini-only (só o mini player) · --search="texto" ·
    /// --mini-pos=X,Y · --topmost=on|off|toggle · --play-pause · --next · --previous · --show
    /// </summary>
    private void ApplyCommandLine(string[] args, bool firstStart)
    {
        TakeOpenWithFiles(args);   // (songs, folders, playlists: Explorer's "Open with Lyra")
        List<(string Key, string Value)> parsed = new();
        foreach (string raw in args)
        {
            string arg = raw.Trim();
            if (!arg.StartsWith("--")) continue;

            int eq = arg.IndexOf('=');
            string key = (eq > 0 ? arg[..eq] : arg).ToLowerInvariant();
            string value = eq > 0 ? arg[(eq + 1)..].Trim().Trim('"') : "";
            parsed.Add((key, value));
        }

        // Primeiro o que ajusta (posição, topmost); depois as ações (que mostram o painel já no lugar certo)
        foreach ((string key, string value) in parsed)
        {
            switch (key)
            {
                case "--mini-pos":
                    string[] parts = value.Split(',', ';', 'x', ' ');
                    if (parts.Length >= 2
                        && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                        && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                        MoveMiniTo(x, y);
                    break;
                case "--topmost":
                    bool? wanted = value.ToLowerInvariant() switch { "on" or "1" or "true" => true, "off" or "0" or "false" => false, _ => null };
                    if (wanted == null || wanted != config.MiniTopmost) ToggleMiniTopmost();
                    break;
                case "--all-desktops":
                    // the mini player on every virtual desktop: on (also with no value), off, toggle
                    config.MiniAllDesktops = value.ToLowerInvariant() switch
                    {
                        "off" or "0" or "false" => false,
                        "toggle" => !config.MiniAllDesktops,
                        _ => true,
                    };
                    UpdateDesktopWatch();
                    config.Save();
                    break;
            }
        }

        bool acted = false;
        // the mini player without taking the keyboard: --no-focus with any of the mini player's arguments, or the setting
        bool miniFocus = !(config.MiniOpenNoFocus || parsed.Any(p => p.Key is "--no-focus" or "--nofocus"));
        foreach ((string key, string value) in parsed)
        {
            switch (key)
            {
                case "--toggle-mini": ToggleMini(miniFocus); acted = true; break;
                case "--mini": case "--show-mini": ShowMini(focus: miniFocus); acted = true; break;
                case "--mini-nofocus": case "--show-mini-nofocus": ShowMini(focus: false); acted = true; break;
                case "--no-focus": case "--nofocus": acted = true; break;
                case "--hide-mini": HideMini(); acted = true; break;
                case "--search": ShowMini(value); acted = true; break;
                case "--quick-search": OpenQuickSearch(); acted = true; break;
                case "--mini-only":
                    ShowMini(focus: miniFocus);
                    if (firstStart && IsVisible) WindowState = WindowState.Minimized;   // (se a opção de esconder o principal está desligada)
                    acted = true;
                    break;
                case "--play-pause": ((IScreenHost)this).PlayerAction(InputAction.PlayPause); acted = true; break;
                case "--next": ((IScreenHost)this).PlayerAction(InputAction.NextTrack); acted = true; break;
                case "--previous": case "--prev": ((IScreenHost)this).PlayerAction(InputAction.PrevTrack); acted = true; break;
                case "--show": case "--show-main": case "--main": ShowMain(); acted = true; break;
                case "--desktop": case "--show-desktop": ShowDesktop(); acted = true; break;
                // the desktop mode's own: its view, a search, its look, its side panel (each opens the desktop window)
                case "--desktop-view":
                    ShowDesktop();
                    desktopWindow!.SetView(value.ToLowerInvariant() is "now" or "nowplaying" or "now-playing" ? "nowplaying" : "library");
                    acted = true;
                    break;
                case "--desktop-search":
                    ShowDesktop();
                    desktopWindow!.Search(value);
                    acted = true;
                    break;
                case "--desktop-look":
                    if (value.ToLowerInvariant() is "app" or "dark" or "light")
                    {
                        config.DesktopTheme = value.ToLowerInvariant();
                        config.Save();
                        desktopWindow?.RestyleFromOutside();
                    }
                    acted = true;
                    break;
                case "--desktop-queue": case "--desktop-side":
                    ShowDesktop();
                    desktopWindow!.SetQueueOpen(value.ToLowerInvariant() switch { "on" or "1" or "true" => true, "off" or "0" or "false" => false, _ => !desktopWindow.QueueShown });
                    acted = true;
                    break;
                case "--toggle-desktop": ToggleDesktop(); acted = true; break;
                case "--toggle-main":
                    if (IsVisible && WindowState != WindowState.Minimized) { Hide(); EnsureTray(); }
                    else ShowMain();
                    acted = true;
                    break;
                // to the virtual desktop being shown (Win+Tab): the main window, the mini player
                case "--main-here": case "--bring-main":
                    if (!IsVisible || WindowState == WindowState.Minimized) ShowMain();
                    else { VirtualDesktops.BringHere(this, activate: true); ForceForeground(); }
                    acted = true;
                    break;
                case "--mini-here": case "--bring-mini":
                    if (!MiniVisible) ShowMini(focus: miniFocus);
                    else if (miniWindow != null)
                    {
                        VirtualDesktops.BringHere(miniWindow, activate: miniFocus);
                        if (miniFocus) BringMiniToFront();
                    }
                    acted = true;
                    break;
                case "--mini-size":
                    if (double.TryParse(value.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
                        SetMiniScale(size > 5 ? size / 100 : size);
                    acted = true;
                    break;
                case "--exit": case "--quit":
                    if (!firstStart) BeginExit();
                    acted = true;
                    break;
                case "--tray": case "--hidden": case "--minimized": case "--start-hidden": case "--hide": case "--hide-main":
                    // to the tray (the first start does it itself, before the window is seen)
                    if (!firstStart) { Hide(); EnsureTray(); }
                    acted = true;
                    break;
                case "--mini-pos": case "--topmost": case "--all-desktops": acted = true; break;
            }
        }

        // Abrir o programa de novo, sem argumentos: traz a janela principal para a frente (or the desktop window, the mode used last)
        if (!acted && !firstStart)
        {
            if (preferDesktop) ShowDesktop();
            else ShowMain();
        }
        // the app was closed in the desktop mode: it opens in it again
        bool startDesktop = config.DesktopStart switch { "always" => true, "never" => false, _ => config.DesktopOnStart };
        if (!acted && firstStart && startDesktop) Dispatcher.BeginInvoke(new Action(ShowDesktop), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Quando o player principal reaparece (por qualquer caminho), a cobertura some com um fade.</summary>
    private void RevealMainFade()
    {
        if (!IsVisible || mainHiddenByMini || FadeCover.Opacity < 0.01) return;
        int ms = config.MiniAnimations ? (int)(260 / Math.Max(0.25, config.MiniAnimSpeed)) : 0;
        double from = FadeCover.Opacity;
        FadeCover.BeginAnimation(OpacityProperty, null);
        FadeCover.Opacity = 0;
        if (ms > 0) FadeCover.BeginAnimation(OpacityProperty, new DoubleAnimation(from, 0, Motion.MiniMs(ms)));
    }

    /// <summary>O player principal esmaece (uma cobertura da cor do fundo) e só então é escondido.</summary>
    private void FadeMainOut()
    {
        int ms = config.MiniAnimations ? (int)(200 / Math.Max(0.25, config.MiniAnimSpeed)) : 0;
        if (ms <= 0)
        {
            Hide();
            return;
        }

        DoubleAnimation cover = new(1, TimeSpan.FromMilliseconds(ms));
        cover.Completed += (_, _) =>
        {
            if (mainHiddenByMini && IsVisible) Hide();
        };
        FadeCover.BeginAnimation(OpacityProperty, cover);
        // the animation's end does not always come (another animation on the cover, a window that is not drawn):
        // the main window is hidden anyway a moment after
        DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(ms + 150) };
        fallback.Tick += (_, _) =>
        {
            fallback.Stop();
            if (mainHiddenByMini && IsVisible) Hide();
            CrashLog.Mark("mini: principal " + (IsVisible ? "AINDA VISÍVEL" : "escondido"));
        };
        fallback.Start();
    }

    private void ShowMain()
    {
        mainHiddenByMini = false;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        AfterShownFromTray();
        ForceForeground();
    }

    // ================================================================ entrada

    private void UpdatePadActive() => gamepad.WindowActive = IsActive || (miniWindow?.IsActive ?? false);

    /// <summary>Teclado e controle com o mini player em foco.</summary>
    private void DispatchMini(InputAction action)
    {
        if (miniWindow == null) return;

        switch (action)
        {
            case InputAction.Up: case InputAction.Down: case InputAction.Left: case InputAction.Right: sound.Play(UiSound.Move); break;
            case InputAction.Accept: sound.Play(UiSound.Select); break;
            case InputAction.Back: sound.Play(UiSound.Back); break;
        }

        bool handled = miniWindow.Panel.HandleAction(action);
        if (!handled && action == InputAction.Back) HideMini();   // em "Tocando agora", voltar fecha o mini player
    }
}
