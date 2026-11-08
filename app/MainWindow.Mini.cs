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
// Aceita comandos de outras execuções (ex.: "HtpcPlayer.exe --toggle-mini", de um atalho, do Game Bar ou de um script).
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

    private List<MiniSetting> BuildMiniSettings()
    {
        string[] backgrounds = { "cover", "colors", "artist", "none" };
        string[] hotkeys = { "Ctrl+Alt+M", "Ctrl+Alt+P", "Ctrl+Shift+M", "Win+Shift+M", "" };

        return new List<MiniSetting>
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
            new("settings.mini_scale", () => $"{(int)Math.Round(config.MiniScale * 100)}%", d =>
            {
                config.MiniScale = Math.Round(Math.Clamp(config.MiniScale + d * 0.05, 0.6, 1.8), 2);
                ApplyMiniScale();
            }, null, "look"),
            new("settings.mini_animations", () => OnOff(config.MiniAnimations), d => config.MiniAnimations = !config.MiniAnimations, null, "look"),
            new("settings.mini_anim_speed", () => config.MiniAnimSpeed.ToString("0.##", CultureInfo.CurrentCulture) + "×", d =>
                config.MiniAnimSpeed = Math.Round(Math.Clamp(config.MiniAnimSpeed + d * 0.25, 0.5, 2.5), 2), null, "look"),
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
            new("settings.menu_header", () => loc["value.header_" + config.MenuHeader], d =>
                config.MenuHeader = CycleOption(new[] { "item", "kind", "off" }, config.MenuHeader, d), null, "look"),
            new("settings.menu_header_options_word", () => OnOff(config.MenuHeaderOptionsWord), d => config.MenuHeaderOptionsWord = !config.MenuHeaderOptionsWord, null, "look"),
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
            new("settings.mini_lyrics_overlay", () => OnOff(config.MiniLyricsOverlay), d => config.MiniLyricsOverlay = !config.MiniLyricsOverlay, null, "playing"),
            new("settings.mini_lyrics_italic", () => OnOff(config.MiniLyricsItalic), d => config.MiniLyricsItalic = !config.MiniLyricsItalic, null, "playing"),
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
                if (MiniVisible) PositionMini();
            }, "window"),

            // ---- aba "Comportamento"
            new("settings.mini_hides_main", () => OnOff(config.MiniHidesMain), d => config.MiniHidesMain = !config.MiniHidesMain, null, "behavior"),
            new("settings.mini_returns_to_main", () => OnOff(config.MiniReturnsToMain), d => config.MiniReturnsToMain = !config.MiniReturnsToMain, null, "behavior"),
            new("settings.mini_show_main_entry", () => OnOff(config.MiniShowMainEntry), d => config.MiniShowMainEntry = !config.MiniShowMainEntry, null, "behavior"),
            new("settings.mini_hold_back_main", () => OnOff(config.MiniHoldBackForMain), d => config.MiniHoldBackForMain = !config.MiniHoldBackForMain, null, "behavior"),
            new("settings.mini_debug", () => OnOff(config.MiniDebug), d => config.MiniDebug = !config.MiniDebug, null, "behavior"),
            new("settings.mini_hotkey", () => string.IsNullOrEmpty(config.MiniHotkey) ? loc["value.off"] : config.MiniHotkey, d =>
            {
                int at = Array.IndexOf(hotkeys, config.MiniHotkey);
                config.MiniHotkey = hotkeys[Wrap(at < 0 ? 0 : at, hotkeys.Length, d)];
                ApplyMiniHotkey();
            }, () => ((IScreenHost)this).ShowTextEntry(loc["mini.hotkey_prompt"], config.MiniHotkey, text =>
            {
                config.MiniHotkey = text.Trim();
                ApplyMiniHotkey();
                RefreshSettings();
            }), "behavior"),
        };
    }

    // ================================================================ início

    private void InitMini()
    {
        IsVisibleChanged += (_, _) => RevealMainFade();
        InitTray();
        miniHotkey.Pressed += () => Dispatcher.BeginInvoke(new Action(ToggleMini));
        ApplyMiniHotkey();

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
                menuScreen.EndHoldVisual();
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

    private void ToggleMini()
    {
        if (MiniVisible && !miniClosing) HideMini();
        else ShowMini();
    }

    private void ShowMini(string? query = null)
    {
        miniWindow ??= CreateMini();
        miniClosing = false;

        bool wasVisible = miniWindow.IsVisible;
        if (!wasVisible)
        {
            // Entrar no mini player esconde o player principal (opção)
            mainWasActive = IsActive;
            if (config.MiniHidesMain && IsVisible)
            {
                mainHiddenByMini = true;
                FadeMainOut();
            }

            ApplyMiniScale();
            miniWindow.Topmost = config.MiniTopmost;
            miniWindow.Show();
            miniWindow.PopIn();
            miniWindow.Panel.OnShown();
        }
        else
        {
            miniWindow.BeginAnimation(OpacityProperty, null);
            miniWindow.Opacity = 1;
        }

        BringMiniToFront();
        if (query != null) miniWindow.Panel.SearchFor(query);
        UpdatePadActive();
    }

    private MiniWindow CreateMini()
    {
        MiniWindow window = new(this);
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
            // Guarda onde o cartão está (as configurações mostram os valores ao vivo)
            config.MiniLeft = Math.Round(window.Left + MiniWindow.Margin);
            config.MiniTop = Math.Round(window.Top + MiniWindow.Margin);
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
            if (restore) ShowMain();
            else if (!IsVisible) EnsureTray();   // nenhuma janela à vista: o programa continua na bandeja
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

        bool fromMini = config.MiniHoldBackForMain && MiniFocused && !miniWindow!.Panel.Entry.IsOpen && !miniWindow.Panel.Popup.IsOpen && miniWindow.Panel.IsMenuPage;
        bool fromMain = !MiniFocused && config.MenuHoldForMini && page == ScreenId.Menu && capture == null
                        && !menuPopup.IsOpen && !textEntry.IsOpen && !imagePicker.IsOpen;
        if (!fromMini && !fromMain) return false;

        if (miniHoldSource == source) return true;   // tecla repetindo
        miniHoldSource = source;
        miniHoldFired = false;
        miniHoldToMain = fromMini;
        if (fromMini) miniWindow!.Panel.BeginHoldVisual(MiniHoldMs);
        else menuScreen.BeginHoldVisual(MiniHoldMs);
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
        else menuScreen.EndHoldVisual();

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
        menuScreen?.EndHoldVisual();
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
        double fit = Math.Min((work.Width - MiniWindow.Margin * 2) / MiniWindow.CardWidth, (work.Height - MiniWindow.Margin * 2) / MiniWindow.CardHeight);
        return Math.Max(0.4, Math.Min(config.MiniScale, fit));
    }

    private void ApplyMiniScale()
    {
        if (miniWindow == null) return;
        miniWindow.SetScale(MiniEffectiveScale());
        PositionMini();
    }

    private void PositionMini()
    {
        if (miniWindow == null) return;
        double cardW = MiniWindow.CardWidth * MiniEffectiveScale(), cardH = MiniWindow.CardHeight * MiniEffectiveScale();

        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        Rect work = SystemParameters.WorkArea;

        double x = config.MiniLeft ?? work.Right - cardW - 20;
        double y = config.MiniTop ?? work.Bottom - cardH - 20;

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
            config.MiniLeft ??= Math.Round(work.Right - MiniWindow.CardWidth * MiniEffectiveScale() - 20);
            config.MiniTop ??= Math.Round(work.Bottom - MiniWindow.CardHeight * MiniEffectiveScale() - 20);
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
            }
        }

        bool acted = false;
        foreach ((string key, string value) in parsed)
        {
            switch (key)
            {
                case "--toggle-mini": ToggleMini(); acted = true; break;
                case "--mini": case "--show-mini": ShowMini(); acted = true; break;
                case "--hide-mini": HideMini(); acted = true; break;
                case "--search": ShowMini(value); acted = true; break;
                case "--mini-only":
                    ShowMini();
                    if (firstStart && IsVisible) WindowState = WindowState.Minimized;   // (se a opção de esconder o principal está desligada)
                    acted = true;
                    break;
                case "--play-pause": ((IScreenHost)this).PlayerAction(InputAction.PlayPause); acted = true; break;
                case "--next": ((IScreenHost)this).PlayerAction(InputAction.NextTrack); acted = true; break;
                case "--previous": case "--prev": ((IScreenHost)this).PlayerAction(InputAction.PrevTrack); acted = true; break;
                case "--show": ShowMain(); acted = true; break;
                case "--mini-pos": case "--topmost": acted = true; break;
            }
        }

        // Abrir o programa de novo, sem argumentos: traz a janela principal para a frente
        if (!acted && !firstStart) ShowMain();
    }

    /// <summary>Quando o player principal reaparece (por qualquer caminho), a cobertura some com um fade.</summary>
    private void RevealMainFade()
    {
        if (!IsVisible || mainHiddenByMini || FadeCover.Opacity < 0.01) return;
        int ms = config.MiniAnimations ? (int)(260 / Math.Max(0.25, config.MiniAnimSpeed)) : 0;
        double from = FadeCover.Opacity;
        FadeCover.BeginAnimation(OpacityProperty, null);
        FadeCover.Opacity = 0;
        if (ms > 0) FadeCover.BeginAnimation(OpacityProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(ms)));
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
            if (mainHiddenByMini) Hide();
        };
        FadeCover.BeginAnimation(OpacityProperty, cover);
    }

    private void ShowMain()
    {
        mainHiddenByMini = false;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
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
