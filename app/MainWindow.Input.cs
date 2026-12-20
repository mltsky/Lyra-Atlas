using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

// Entrada (teclado e controle), atalhos personalizáveis, pop-up de nota, guias de botão e telas de configuração.
public partial class MainWindow
{
    private InputAction? capture;       // ação cujo atalho está sendo regravado (aguardando uma tecla/botão)
    private DateTime captureUntil;
    private bool ratePopupOpen;
    private int ratePreview;
    private List<string> rateRows = new();      // linhas do pop-up de nota: track, album, heart
    private int rateRow;
    private AlbumInfo? rateAlbum;
    private int albumPreview, albumInitial;
    private bool heartPreview, heartInitial, rateHeart;

    // ================================================================ entrada

    private double GlyphSize(double baseSize) => baseSize * config.GlyphScale;

    private void SetLastInput(bool pad)
    {
        if (lastInputIsPad == pad) return;
        lastInputIsPad = pad;
        RefreshHints(); // os guias trocam na hora entre teclado e controle
        CurrentPage()?.Restyle();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        // Combinações com Alt chegam como Key.System; a tecla de verdade está em SystemKey.
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        if (InputMap.IsModifierKey(key)) return;

        // Alt+Enter alterna o modo de janela. Qualquer outra combinação com Alt é do Windows (Alt+Tab, Alt+F4...)
        // e NÃO pode virar comando do player (era isso que abria as configurações ao trocar de janela).
        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            if (key == Key.Enter)
            {
                SetFullscreen(!isFullscreen);
                e.Handled = true;
            }
            return;
        }

        // F9: painel de diagnóstico (fixo, não faz parte dos atalhos personalizáveis)
        if (key == Key.F9 && modifiers == ModifierKeys.None && MiniFocused)
        {
            config.MiniDebug = !config.MiniDebug;
            config.Save();
            e.Handled = true;
            return;
        }
        if (key == Key.F9 && modifiers == ModifierKeys.None)
        {
            DebugText.Visibility = DebugText.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (DebugText.Visibility == Visibility.Visible) DebugText.Text = BuildDebugText();
            e.Handled = true;
            return;
        }

        if (splashActive && !MiniFocused)
        {
            HideSplash();
            e.Handled = true;
            return;
        }

        SetLastInput(pad: false);

        // Caixa de texto aberta (a do player ou a do mini player): as teclas viram texto (a caixa é de verdade, com IME);
        // só Enter, Esc e ↑↓ são nossos
        TextEntryPopup entry = ActiveEntry;
        if (entry.IsOpen)
        {
            if (key == Key.Enter && modifiers == ModifierKeys.None) { entry.Confirm(); e.Handled = true; }
            else if (key == Key.Escape && modifiers == ModifierKeys.None) { entry.Cancel(); e.Handled = true; }
            else if (key is Key.Up or Key.Down && modifiers == ModifierKeys.None)
            {
                entry.HandleAction(key == Key.Up ? InputAction.Up : InputAction.Down);
                e.Handled = true;
            }
            return;
        }

        if (capture is InputAction target)
        {
            e.Handled = true;
            if (key == Key.Escape && modifiers == ModifierKeys.None)
            {
                EndCapture();
                return;
            }
            input.SetBinding(target, pad: false, InputMap.KeyString(key, modifiers));
            EndCapture();
            return;
        }

        if (ratePopupOpen && TryDigit(key, out int digit))
        {
            if (RateActive == "album") albumPreview = digit * 2;
            else ratePreview = digit * 2;
            RefreshRatePopup();
            CloseRatePopup(apply: true);
            e.Handled = true;
            return;
        }

        List<InputAction> actions = input.ForKey(InputMap.KeyString(key, modifiers));
        if (actions.Count == 0) return;
        e.Handled = true;
        if (IsInputLatched("key:" + key)) return;   // ainda é o mesmo aperto que trocou de modo/tela

        // A tecla da letra: toque rápido liga/desliga; segurar abre as opções da letra
        if (!MiniFocused && CanHoldLyrics() && actions.Contains(InputAction.ToggleLyrics))
        {
            if (e.IsRepeat) return;
            BeginHold("key:" + key);
            foreach (InputAction other in actions)
                if (other != InputAction.ToggleLyrics) Dispatch(other);
            return;
        }

        // Favoritar: toque favorita; segurar bane a faixa
        if (CanHoldFavorite() && actions.Contains(InputAction.ToggleFavorite))
        {
            if (e.IsRepeat) return;
            BeginFavHold("key:" + key);
            foreach (InputAction other in actions)
                if (other != InputAction.ToggleFavorite) Dispatch(other);
            return;
        }

        // Menu do mini player: "voltar" é toque (volta) ou segurar (abre o player principal)
        bool backHeld = TryBeginMiniBackHold("key:" + key, actions);
        foreach (InputAction action in actions)
        {
            if (backHeld && action == InputAction.Back) continue;
            Dispatch(action);
            if (action == InputAction.Back) LatchInput("key:" + key);   // segurar não repete o "voltar" nem começa o gesto de segurar na tela nova
        }
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        EndHold("key:" + key);
    }

    private static bool TryDigit(Key key, out int digit)
    {
        digit = -1;
        if (key >= Key.D0 && key <= Key.D5) digit = key - Key.D0;
        else if (key >= Key.NumPad0 && key <= Key.NumPad5) digit = key - Key.NumPad0;
        return digit >= 0;
    }

    private void OnPadButton(string name)
    {
        if (splashActive && !MiniFocused)
        {
            HideSplash();
            return;
        }

        SetLastInput(pad: true);

        if (capture is InputAction target)
        {
            input.SetBinding(target, pad: true, name);
            EndCapture();
            return;
        }

        List<InputAction> actions = input.ForPad(name);
        if (actions.Count > 0 && IsInputLatched("pad:" + name)) return;   // ainda é o mesmo aperto que trocou de modo/tela

        // O botão da letra (triângulo/Y): toque rápido liga/desliga a letra; segurar abre as opções dela
        if (!MiniFocused && CanHoldLyrics() && actions.Contains(InputAction.ToggleLyrics))
        {
            BeginHold("pad:" + name);
            foreach (InputAction other in actions)
                if (other != InputAction.ToggleLyrics) Dispatch(other);
            return;
        }

        if (CanHoldFavorite() && actions.Contains(InputAction.ToggleFavorite))
        {
            BeginFavHold("pad:" + name);
            foreach (InputAction other in actions)
                if (other != InputAction.ToggleFavorite) Dispatch(other);
            return;
        }

        bool backHeld = TryBeginMiniBackHold("pad:" + name, actions);
        foreach (InputAction action in actions)
        {
            if (backHeld && action == InputAction.Back) continue;
            Dispatch(action);
            if (action == InputAction.Back) LatchInput("pad:" + name);
        }
    }

    private void OnPadReleased(string name) => EndHold("pad:" + name);

    // ================================================================ segurar o botão da letra

    private readonly DispatcherTimer holdTimer = new() { Interval = TimeSpan.FromMilliseconds(550) };
    private string? holdSource;
    private bool holdFired;

    private bool CanHoldLyrics() => page == ScreenId.NowPlaying && !VideoInFront && !ratePopupOpen && !menuPopup.IsOpen && !imagePicker.IsOpen && !queuePanelOpen && !InfoOpen && capture == null;

    // ---- segurar o botão de favoritar: bane a faixa selecionada (ou a que toca)
    private readonly DispatcherTimer favHoldTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string? favHoldSource;
    private bool favHoldFired;

    private bool CanHoldFavorite()
    {
        if (!config.FavoriteHoldBans || capture != null || VideoInFront || textEntry.IsOpen || menuPopup.IsOpen || imagePicker.IsOpen || ratePopupOpen || bioOpen || InfoOpen) return false;
        if (MiniFocused) return miniWindow != null && !miniWindow.Panel.Entry.IsOpen && !miniWindow.Panel.Popup.IsOpen;
        return true;
    }

    private void BeginFavHold(string source)
    {
        favHoldSource = source;
        favHoldFired = false;
        favHoldTimer.Stop();
        favHoldTimer.Start();
    }

    private void EndFavHold(string source)
    {
        if (favHoldSource != source) return;
        favHoldTimer.Stop();
        favHoldSource = null;
        bool fired = favHoldFired;
        favHoldFired = false;
        if (!fired) Dispatch(InputAction.ToggleFavorite);   // foi só um toque
    }

    private void OnFavHoldTimer(object? sender, EventArgs e)
    {
        favHoldTimer.Stop();
        if (favHoldSource == null) return;
        favHoldFired = true;
        Dispatch(InputAction.ToggleBan);
    }

    private void BeginHold(string source)
    {
        holdSource = source;
        holdFired = false;
        holdTimer.Stop();
        holdTimer.Start();
    }

    // ---- "trava" de entrada: depois que um aperto de voltar trocou de tela/modo, o MESMO aperto não vale de novo
    //      (é preciso soltar e apertar outra vez para começar o gesto de segurar)
    private readonly Dictionary<string, long> inputLatch = new();

    private void LatchInput(string source) => inputLatch[source] = Environment.TickCount64;

    private bool IsInputLatched(string source)
    {
        if (!inputLatch.TryGetValue(source, out long last)) return false;
        long now = Environment.TickCount64;
        if (now - last > 700)
        {
            inputLatch.Remove(source);   // sem eventos há um tempo: o botão foi solto (talvez em outra janela)
            return false;
        }
        inputLatch[source] = now;   // tecla repetindo: continua travada
        return true;
    }

    private void EndHold(string source)
    {
        inputLatch.Remove(source);
        EndMiniBackHold(source);   // o gesto de segurar "voltar" no menu do mini player
        EndFavHold(source);
        if (holdSource != source) return;
        holdTimer.Stop();
        holdSource = null;
        bool fired = holdFired;
        holdFired = false;
        if (!fired) Dispatch(InputAction.ToggleLyrics);   // foi só um toque
    }

    private void OnHoldTimer(object? sender, EventArgs e)
    {
        holdTimer.Stop();
        if (holdSource == null) return;
        holdFired = true;
        menuPopup.Show(loc["lyrics_options.title"], LyricsOptionItems());
    }

    private void CancelHold()
    {
        CancelMiniHold();
        favHoldTimer.Stop();
        favHoldSource = null;
        favHoldFired = false;
        holdTimer.Stop();
        holdSource = null;
        holdFired = false;
    }

    /// <summary>Opções rápidas da letra (as mesmas das Configurações → Letras).</summary>
    private List<PopupItem> LyricsOptionItems()
    {
        List<PopupItem> items = LyricsOptionItemsCore();
        // Letra sem tempos: dá para sincronizá-la à mão (a música toca e você marca cada linha)
        if (lyrics is { IsSynced: false } && lyrics.Lines.Count > 0)
            items.Add(new PopupItem { Label = loc["sync.menu_item"], Activate = () => ((IScreenHost)this).SyncLyrics() });
        else if (lyrics is { IsSynced: true } && lyrics.Lines.Count > 0)
        {
            items.Add(new PopupItem { Label = loc["sync.menu_edit"], Activate = () => ((IScreenHost)this).EditSyncedLyrics() });
            items.Add(new PopupItem { Label = loc["sync.menu_resync"], Activate = () => ((IScreenHost)this).ResyncLyrics() });
        }
        // lyrics from the internet, and sharing these (Music Player's own engine)
        if (!AppMode.Movies && client.IsLocal && state.Track?.Url is string trackUrl && trackUrl.Length > 0)
        {
            items.Add(new PopupItem
            {
                Label = loc["lyr.find_one"],
                Activate = () =>
                {
                    ShowToast(loc["lyr.searching"]);
                    client.Send(new { cmd = "lyrics_search", url = trackUrl });
                },
            });
            items.Add(new PopupItem
            {
                Label = loc["lyr.none_mark"], Value = () => NoLyricsMarks.Has(trackUrl) ? "✓" : "",
                KeepOpen = true, Activate = () => SetNoLyrics(trackUrl, !NoLyricsMarks.Has(trackUrl)),
            });
            if (lyrics is { Lines.Count: > 0 })
                items.Add(new PopupItem { Label = loc["lyr.share"], Activate = () => AskShareLyrics(trackUrl) });
        }
        return items;
    }

    private List<PopupItem> LyricsOptionItemsCore() => new()
    {
        // romanized lyrics: off → under each line → only them (← →), and keeping them (A)
        new PopupItem
        {
            Label = loc["settings.romanize_lyrics"],
            Value = RomanLyricsValue,
            KeepOpen = true,
            Change = d => { CycleRomanLyrics(d); config.Save(); },
            Activate = () => Dispatcher.BeginInvoke(new Action(RomanLyricsSaveMenu)),
            Detail = loc["roman.lyrics_menu_help"],
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_style"],
            Value = () => loc["lyrics." + config.LyricsStyle],
            Change = _ => { config.LyricsStyle = config.LyricsStyle == "scroll" ? "focus" : "scroll"; ConfigureLyrics(); },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_size"],
            Value = () => config.LyricsScale.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            Change = d => { config.LyricsScale = Math.Round(Math.Clamp(config.LyricsScale + d * 0.05, 0.4, 1.8), 2); ConfigureLyrics(); },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_align"],
            Value = () => loc["value.align_" + config.LyricsAlign],
            Change = d =>
            {
                config.LyricsAlign = CycleOption(new[] { "theme", "left", "center", "right" }, config.LyricsAlign, d);
                ConfigureLyrics();
            },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_font"],
            Value = () => FontLabel(config.LyricsFont),
            Change = d =>
            {
                CycleFont(d, config.LyricsFont, value => config.LyricsFont = value);
                ConfigureLyrics();
            },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_highlight"],
            Value = () => HighlightLabel(config.LyricsHighlight),
            Change = d =>
            {
                config.LyricsHighlight = CycleOption(HighlightChoices, config.LyricsHighlight, d);
                ConfigureLyrics();
            },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_unfocused"],
            Value = () => $"{(int)Math.Round(config.LyricsUnfocusedOpacity * 100)}%",
            Change = d =>
            {
                config.LyricsUnfocusedOpacity = Math.Round(Math.Clamp(config.LyricsUnfocusedOpacity + d * 0.05, 0.1, 1.0), 2);
                ConfigureLyrics();
            },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_italic"],
            Value = () => OnOff(config.LyricsItalic),
            Change = _ => { config.LyricsItalic = !config.LyricsItalic; ConfigureLyrics(); },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_bold"],
            Value = () => OnOff(config.LyricsBoldCurrent),
            Change = _ => { config.LyricsBoldCurrent = !config.LyricsBoldCurrent; ConfigureLyrics(); },
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_offset"],
            Value = () => config.LyricsOffsetMs + " ms",
            Change = d => config.LyricsOffsetMs = Math.Clamp(config.LyricsOffsetMs + d * 100, -5000, 5000),
        },
        new PopupItem
        {
            Label = loc["settings.lyrics_extras"],
            Value = () => OnOff(config.LyricsHidesExtras),
            Change = _ => { config.LyricsHidesExtras = !config.LyricsHidesExtras; UpdateLyricsVisibility(); },
        },
    };

    private void Dispatch(InputAction action)
    {
        if (capture != null) return;
        if (BookletTakes(action)) return;   // (a booklet open over everything)
        if (WhatsNewTakes(action)) return;   // ("What's new" over everything)

        // Filme / DVD tocando (VLC): é modal; só a tela cheia continua funcionando
        if (moviePlayer is { IsOpen: true, InBackground: false })
        {
            if (action == InputAction.ToggleWindowMode) SetFullscreen(!isFullscreen);
            else if (action == InputAction.DesktopMode) ShowDesktop();   // (the video goes on in the desktop mode's Videos tab)
            else HandleMovieAction(action);
            return;
        }

        // a video playing in the background: play/pause (and the media keys' volume) are the video's.
        // (LB/RB stay with the screens: tabs, songs.)
        if (VideoInBackground && !MiniVisible
            && action is (InputAction.PlayPause or InputAction.VolumeUp or InputAction.VolumeDown or InputAction.ToggleMute)
            && VideoPlayerAction(action))
            return;

        // Media Center: sem MusicBee, os atalhos das telas de música não fazem nada
        if (AppMode.Movies && (action is InputAction.MiniPlayer or InputAction.GoLibrary or InputAction.GoPlaylists or InputAction.GoQueue
            || (action == InputAction.Search && page != ScreenId.Videos)))
            return;

        // the modes' shortcuts (Settings › Controls; the desktop mode's settings › Keys)
        if (action == InputAction.DesktopMode)
        {
            ShowDesktop();
            return;
        }
        // (each mode's shortcut goes to that mode only: pressed in it again, nothing happens; no going back and forth)
        if (action == InputAction.TvMode)
        {
            if (MiniFocused || (MiniVisible && !IsVisible))
            {
                // a video in the mini mode: to the TV mode's video player (setting), else the TV mode's main menu
                bool video = config.MiniVideoToTv && moviePlayer is { IsOpen: true, InBackground: true };
                ((IScreenHost)this).OpenMainFromMini();
                if (video)
                {
                    moviePlayer.BringBack();
                    RefreshHints();
                }
                else Navigate(ScreenId.Menu);
            }
            return;
        }

        // Mini player: opens it (pressed in it, nothing: closing it is the TV or desktop shortcut's, or its own button)
        if (action == InputAction.MiniPlayer)
        {
            if (!MiniVisible || miniClosing) ShowMini(focus: true);
            return;
        }

        if (MiniFocused)
        {
            DispatchMini(action);
            return;
        }

        if (action == InputAction.ToggleWindowMode)
        {
            SetFullscreen(!isFullscreen);
            return;
        }

        // Vídeo aberto (plugin): é modal
        if (VideoInFront)
        {
            HandleVideoAction(action);
            return;
        }

        PlayActionSound(action);

        // Caixa de texto com teclado na tela: modal, recebe tudo
        if (textEntry.IsOpen)
        {
            textEntry.HandleAction(action);
            return;
        }

        if (ratePopupOpen)
        {
            HandleRatePopupAction(action);
            return;
        }

        // Escolha de foto aberta: modal
        if (imagePicker.IsOpen)
        {
            imagePicker.HandleAction(action);
            return;
        }

        // Menu de contexto aberto: é modal e recebe tudo
        if (menuPopup.IsOpen)
        {
            menuPopup.HandleAction(action);
            return;
        }

        // Atalhos diretos: funcionam em qualquer tela
        switch (action)
        {
            case InputAction.Menu: ToggleSettings(); return;
            case InputAction.OpenMainMenu: ToggleMenu(); return;
            case InputAction.GoNowPlaying: Navigate(HomeScreen); return;
            case InputAction.GoLibrary: Navigate(ScreenId.Library); return;
            case InputAction.GoPlaylists:
                Navigate(ScreenId.Library);
                libraryScreen.ShowPlaylists();   // as playlists agora são uma aba da biblioteca (da categoria Moderna)
                return;
            case InputAction.GoQueue: Navigate(ScreenId.Queue); return;
            case InputAction.GoSettings: Navigate(ScreenId.Settings); return;
            case InputAction.GoVideos:
                // on an artist's page: that artist's videos; anywhere else: the Videos page
                if (page == ScreenId.Library && libraryScreen.ArtistOnPage is string pageArtist && ((IScreenHost)this).ArtistVideoCount(pageArtist) > 0)
                    ((IScreenHost)this).OpenArtistVideos(pageArtist);
                else Navigate(ScreenId.Videos);
                return;
        }

        switch (page)
        {
            case ScreenId.NowPlaying:
                HandleNowPlayingAction(action);
                return;
            case ScreenId.Settings:
                HandleSettingsAction(action);
                return;
            case ScreenId.Controls:
                HandleControlsAction(action);
                return;
            default:
                if (CurrentPage()?.HandleAction(action) == true) return;
                if (action == InputAction.Back) GoBack();
                return;
        }
    }

    private void HandleNowPlayingAction(InputAction action)
    {
        if (InfoOpen)
        {
            HandleInfoAction(action);
            return;
        }

        // Reordenando na fila lateral: só ↑↓ movem, A solta, B/← → cancelam
        if (queuePanelOpen && sideGrabbing)
        {
            switch (action)
            {
                case InputAction.Up: MoveSideGrabbed(-1); break;
                case InputAction.Down: MoveSideGrabbed(1); break;
                case InputAction.Accept: EndSideGrab(commit: true); break;
                case InputAction.Back:
                case InputAction.Left:
                case InputAction.Right:
                    EndSideGrab(commit: false);
                    break;
            }
            return;
        }

        // Com a fila lateral aberta, os botões de faixa valem para a faixa SELECIONADA nela
        if (queuePanelOpen)
        {
            switch (action)
            {
                case InputAction.TrackOptions: OpenSideTrackOptions(); return;
                case InputAction.RemoveItem: SideRemove(); return;
                case InputAction.ToggleFavorite: SideFavorite(); return;
                case InputAction.ToggleBan: SideBan(); return;
                case InputAction.ToggleLyrics:    // o mesmo botão (Y) também é "remover" aqui
                case InputAction.ToggleShuffle:   // e o X é "opções da faixa"
                    return;
            }
        }

        switch (action)
        {
            // ← abre a fila (painel da esquerda) e → abre a biografia (painel da direita); cada um fecha com o seu oposto.
            case InputAction.Left:
                if (bioOpen) CloseBio();
                else if (queuePanelOpen) { if (config.QueueTechInfo) ShowTechInfo(); else CloseQueuePanel(); }   // ← de novo: informações do arquivo
                else OpenQueuePanel();
                break;
            case InputAction.Right:
                if (queuePanelOpen) CloseQueuePanel();
                else if (bioOpen) { if (config.BioGallery) OpenArtistGallery(); }   // → de novo: galeria de imagens do artista
                else OpenBio();
                break;
            case InputAction.Up:
                if (queuePanelOpen) MoveQueueCursor(-1);
                else if (bioOpen) ScrollBio(-90);
                else AdjustVolume(0.05);
                break;
            case InputAction.Down:
                if (queuePanelOpen) MoveQueueCursor(1);
                else if (bioOpen) ScrollBio(90);
                else AdjustVolume(-0.05);
                break;
            case InputAction.Accept:
                if (queuePanelOpen) QueuePanelAccept();
                else if (bioOpen) OpenBioJumpMenu();
                else TogglePlayPause();
                break;
            case InputAction.Back:
                // Círculo / B / Esc: fecha o painel aberto; senão abre o menu principal
                if (queuePanelOpen) CloseQueuePanel();
                else if (bioOpen) CloseBio();
                else if (returnToLibrary && config.BackToLibrary) Navigate(ScreenId.Library);   // voltou de onde veio
                else ToggleMenu();
                break;

            case InputAction.PlayPause: TogglePlayPause(); break;
            case InputAction.PrevTrack: client.Send(new { cmd = "prev" }); break;
            case InputAction.NextTrack: client.Send(new { cmd = "next" }); break;
            case InputAction.SeekBack: Seek(-5000); break;
            case InputAction.SeekForward: Seek(5000); break;

            case InputAction.ToggleLyrics: ToggleLyrics(); break;
            case InputAction.ToggleShuffle: ActivateButton(1); break;
            case InputAction.CycleRepeat: ActivateButton(5); break;
            case InputAction.ToggleFavorite:
                if (bioOpen && config.BioFavoriteButton) FavoriteBioArtist();   // R3 no painel do artista favorita o artista
                else ToggleFavorite();
                break;
            case InputAction.ToggleFavoriteAlbum: ToggleFavoriteAlbumPlaying(); break;
            case InputAction.RateTrack: OpenRatePopup(); break;
            case InputAction.ToggleBan: ToggleBanCurrent(); break;
            case InputAction.Options: OpenNowPlayingOptions(); break;   // Select / O: opções da faixa tocando (nota, favorito, plugins...)

            case InputAction.VolumeUp: AdjustVolume(0.05); break;
            case InputAction.VolumeDown: AdjustVolume(-0.05); break;
            case InputAction.ToggleMute:
                state.Mute = !state.Mute;
                client.Send(new { cmd = "set_mute", value = state.Mute });
                RefreshVolume();
                break;

            case InputAction.LyricsScrollUp:
                if (bioOpen) ScrollBio(-90);
                else if (lyricsOn) LyricsPanel.ScrollBy(-110);
                break;
            case InputAction.LyricsScrollDown:
                if (bioOpen) ScrollBio(90);
                else if (lyricsOn) LyricsPanel.ScrollBy(110);
                break;
        }
    }

    // ================================================================ botões da tela "Tocando agora"

    private void ActivateButton(int index)
    {
        // a video playing in the background: the video button opens it again
        if (VideoInBackground && index == 7)
        {
            ShowVideoFull();
            return;
        }
        switch (index)
        {
            case 0:
                ToggleLyrics();
                break;
            case 1:
                state.Shuffle = !state.Shuffle;
                client.Send(new { cmd = "set_shuffle", value = state.Shuffle });
                RefreshControls();
                break;
            case 2:
                client.Send(new { cmd = "prev" });
                break;
            case 3:
                TogglePlayPause();
                break;
            case 4:
                client.Send(new { cmd = "next" });
                break;
            case 5:
                CycleRepeat();
                break;
            case 6:
                ToggleFavorite();
                break;
            case 7:
                RunQuickVideo();   // botão de vídeo (opção em Complementos)
                break;
        }
    }

    // ================================================================ pop-up de nota

    private void OpenRatePopup()
    {
        if (state.Track == null || ratePopupOpen) return;

        ratePopupOpen = true;
        ratePreview = state.Track.Banned ? -1 : CurrentRating();   // faixa banida: começa na opção de banir (A tira o banimento)
        RateTitle.Text = loc["rate.title"];
        RateTrackText.Text = state.Track.Title;

        // O que o pop-up avalia: a faixa, o álbum ou os dois (e, opcional, o coração do álbum)
        string mode = config.RatePopupMode;
        rateAlbum = mode != "track" || config.RatePopupFavorite ? library.AlbumOf(state.Track.Url) : null;
        rateRows = new List<string>();
        if (mode != "album" || rateAlbum == null) rateRows.Add("track");
        if (mode != "track" && rateAlbum != null) rateRows.Add("album");
        rateHeart = config.RatePopupFavorite && rateAlbum != null;
        rateRow = 0;
        albumInitial = albumPreview = rateAlbum == null ? 0 : AlbumMarks.Current.HalvesOf(rateAlbum);
        heartInitial = heartPreview = rateAlbum != null && AlbumMarks.Current.IsFavorite(rateAlbum);

        bool showTrack = rateRows.Contains("track");
        RateStars.Visibility = RateValue.Visibility = showTrack ? Visibility.Visible : Visibility.Collapsed;
        RateTitle.Text = loc[showTrack ? "rate.title" : "rate.album"];
        if (!showTrack && rateAlbum != null) RateTrackText.Text = rateAlbum.Title;
        RateAlbumBlock.Visibility = rateRows.Contains("album") ? Visibility.Visible : Visibility.Collapsed;
        // o atalho de favoritar, escrito no próprio pop-up, ao lado do coração
        RateHeartBlock.Visibility = rateHeart ? Visibility.Visible : Visibility.Collapsed;
        if (rateHeart)
        {
            string? heartBinding = lastInputIsPad ? input.PrimaryPad(InputAction.ToggleFavorite) : input.PrimaryKey(InputAction.ToggleFavorite);
            RateHeartHost.Content = heartBinding == null ? null
                : lastInputIsPad ? ButtonGlyph.ForPad(heartBinding, config.ButtonStyle, GlyphSize(26)) : ButtonGlyph.ForKey(heartBinding, GlyphSize(26));
            RateHeartText.Text = loc["hint.rate_heart"];
            RateHeartText.Foreground = RateTrackText.Foreground;
        }

        // um só coração, à direita das estrelas (na linha da faixa, ou na do álbum se só ele aparece)
        if (rateHeartHost.Parent is Panel oldParent) oldParent.Children.Remove(rateHeartHost);
        if (rateHeart) (showTrack ? RateStars : RateAlbumStars).Children.Add(rateHeartHost);
        RateAlbumLabel.Text = rateAlbum == null ? "" : loc["rate.album"] + ": " + rateAlbum.Title;
        RefreshRatePopup();

        PopupLayer.Visibility = Visibility.Visible;
        PopupLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.TvMs(180)));

        DoubleAnimation grow = new(0.88, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 },
        };
        RateScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        RateScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        UpdateFocus();
        RefreshHints();
    }

    private void CloseRatePopup(bool apply)
    {
        if (!ratePopupOpen) return;
        ratePopupOpen = false;

        if (apply)
        {
            if (rateRows.Contains("track"))
            {
                if (ratePreview < 0) ToggleBanCurrent();   // a opção "banir": liga ou desliga o banimento da faixa
                else SetRatingValue(ratePreview);
            }
            if (rateAlbum != null)
            {
                if (rateRows.Contains("album") && albumPreview != albumInitial)
                {
                    AlbumMarks.Current.SetHalves(rateAlbum, albumPreview);
                    ShowToast(albumPreview == 0 ? loc["toast.rating_cleared"] : loc.Format("toast.rated", RatingText(albumPreview)));
                }
                if (rateHeart && heartPreview != heartInitial)
                {
                    AlbumMarks.Current.SetFavorite(rateAlbum, heartPreview);
                    ShowToast(loc[heartPreview ? "toast.album_favorited" : "toast.album_unfavorited"]);
                }
            }
        }

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(150));
        fade.Completed += (_, _) => { if (!ratePopupOpen) PopupLayer.Visibility = Visibility.Collapsed; };
        PopupLayer.BeginAnimation(OpacityProperty, fade);

        UpdateFocus();
        RefreshHints();
    }

    private void RefreshRatePopup()
    {
        Color on = accent;
        Color off = cDim;
        Color red = Color.FromRgb(230, 90, 90);
        bool banSelected = ratePreview < 0;
        bool banned = state.Track?.Banned == true;

        for (int i = 0; i < rateIcons.Count; i++)
        {
            rateIcons[i].Set(Math.Clamp(ratePreview - i * 2, 0, 2), on, off);
            AnimateScale(rateHosts[i], ratePreview > 0 && i == (ratePreview - 1) / 2 ? 1.12 : 1.0);
        }

        // O ícone de banir: vermelho quando selecionado; meio apagado e avermelhado se a faixa já está banida
        SetIconColor(rateBanIcon, banSelected ? red : banned ? Color.FromArgb(0xA0, red.R, red.G, red.B) : off);
        AnimateScale(rateBanHost, banSelected ? 1.12 : 1.0);

        RateValue.Text = banSelected
            ? loc[banned ? "rate.unban" : "rate.ban"]
            : ratePreview == 0 ? loc["rate.none"] : $"{RatingText(ratePreview)} / 5";

        // Estrelas do álbum e coração: a linha ativa fica mais forte
        for (int i = 0; i < rateAlbumIcons.Count; i++)
        {
            rateAlbumIcons[i].Set(Math.Clamp(albumPreview - i * 2, 0, 2), on, off);
            AnimateScale(rateAlbumHosts[i], albumPreview > 0 && i == (albumPreview - 1) / 2 ? 1.12 : 1.0);
        }
        RateAlbumValue.Text = albumPreview == 0 ? loc["rate.none"] : $"{RatingText(albumPreview)} / 5";
        rateHeartIcon.SetKind(heartPreview ? "favorite" : "favorite_off");
        SetIconColor(rateHeartIcon, heartPreview ? HeartColor() : off);

        bool many = rateRows.Count > 1;
        string active = RateActive;
        RateStars.Opacity = RateValue.Opacity = !many || active == "track" ? 1 : 0.4;
        RateAlbumBlock.Opacity = !many || active == "album" ? 1 : 0.4;
    }

    private string RateActive => rateRow >= 0 && rateRow < rateRows.Count ? rateRows[rateRow] : "track";

    /// <summary>← → na linha ativa do pop-up de nota.</summary>
    private void RateStep(int delta)
    {
        switch (RateActive)
        {
            case "album":
                albumPreview = Math.Clamp(albumPreview + delta, 0, 10);
                break;
            default:
                ratePreview = Math.Clamp(ratePreview + delta, -1, 10);   // -1 = a opção de banir, depois de "sem nota"
                break;
        }
        RefreshRatePopup();
    }

    private void HandleRatePopupAction(InputAction action)
    {
        bool many = rateRows.Count > 1;
        switch (action)
        {
            case InputAction.Up when many:
                rateRow = (rateRow - 1 + rateRows.Count) % rateRows.Count;
                RefreshRatePopup();
                break;
            case InputAction.Down when many:
                rateRow = (rateRow + 1) % rateRows.Count;
                RefreshRatePopup();
                break;
            case InputAction.Left:
            case InputAction.Down:
                RateStep(-1);
                break;
            case InputAction.Right:
            case InputAction.Up:
                RateStep(1);
                break;
            case InputAction.ToggleFavorite:        // o coração (favoritar o álbum) ao lado das estrelas
            case InputAction.ToggleFavoriteAlbum:
                if (rateHeart)
                {
                    heartPreview = !heartPreview;
                    RefreshRatePopup();
                }
                break;
            case InputAction.Accept:
            case InputAction.RateTrack:   // apertar o atalho de nota de novo confirma
                CloseRatePopup(apply: true);
                break;
            case InputAction.Back:
            case InputAction.Menu:
                CloseRatePopup(apply: false);
                break;
        }
    }

    // ================================================================ guias de botão

    private void RefreshHints()
    {
        HintBar.Children.Clear();
        HintBar.Visibility = config.ShowHints ? Visibility.Visible : Visibility.Collapsed;
        // once the guides are in place: smaller when they don't fit the screen
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(FitHintBar));
        if (!config.ShowHints) return;

        if (capture is InputAction waiting)
        {
            HintText(loc.Format("controls.press", ActionLabel(waiting)));
            return;
        }

        if (textEntry.IsOpen) return;   // o teclado na tela tem o próprio guia de botões, dentro dele


        if (ratePopupOpen)
        {
            HintNav("hint.choose");
            if (rateHeart) HintAction(InputAction.ToggleFavorite, "hint.rate_heart");
            HintAction(InputAction.Left, "hint.rate_ban");
            HintAction(InputAction.Accept, "hint.confirm");
            HintAction(InputAction.Back, "hint.cancel");
            return;
        }

        switch (page)
        {
            case ScreenId.Settings:
                HintNav("hint.move");
                HintAction(InputAction.Accept, inOptions ? "hint.apply" : "hint.open");
                HintAction(InputAction.Search, "hint.search");
                if (SettingsStyle == "cards" && CardTabs().Count > 1) HintAction(InputAction.PrevTrack, "hint.settings_pages");   // LB / RB: the submenus as tabs
                HintAction(InputAction.Back, "hint.back");
                break;
            case ScreenId.Controls:
                HintNav("hint.move");
                HintAction(InputAction.Accept, "hint.rebind");
                HintAction(InputAction.Left, "hint.reset");
                HintAction(InputAction.Back, "hint.back");
                break;
            case ScreenId.NowPlaying:
                if (InfoOpen)
                {
                    if (infoMode == InfoMode.Gallery)
                    {
                        HintNav("hint.choose");
                        HintAction(InputAction.PrevTrack, "hint.gallery_prev");
                        HintAction(InputAction.NextTrack, "hint.gallery_next");
                        HintAction(InputAction.Accept, galleryPreview ? "hint.close" : "hint.view_image");
                        HintAction(InputAction.TrackOptions, galleryBannedView ? "hint.gallery_allow" : "hint.gallery_ban");
                        if (!galleryPreview) HintAction(InputAction.ToggleLyrics, galleryBannedView ? "hint.gallery_show_allowed" : "hint.gallery_show_banned");
                        if (!galleryPreview) HintAction(InputAction.Back, "hint.close");
                    }
                    else
                    {
                        HintAction(InputAction.Up, "hint.scroll_up");
                        HintAction(InputAction.Back, "hint.close");
                    }
                    break;
                }
                if (queuePanelOpen)
                {
                    if (sideGrabbing)
                    {
                        HintAction(InputAction.Up, "hint.move_up");
                        HintAction(InputAction.Down, "hint.move_down");
                        HintAction(InputAction.Accept, "hint.drop");
                        HintAction(InputAction.Back, "hint.cancel");
                        break;
                    }
                    HintAction(InputAction.Accept, "hint.play");
                    HintAction(InputAction.TrackOptions, "hint.track_options");
                    HintAction(InputAction.RemoveItem, "hint.remove");
                    if (config.QueueTechInfo) HintAction(InputAction.Left, "hint.tech_info");
                    HintAction(InputAction.Right, "hint.close");
                    break;
                }
                if (bioOpen)
                {
                    HintAction(InputAction.Left, "hint.close");
                    if (config.BioGallery) HintAction(InputAction.Right, "hint.gallery");
                    if (config.BioFavoriteButton) HintAction(InputAction.ToggleFavorite, "hint.fav_artist");
                    HintAction(InputAction.Accept, "hint.jump");
                    HintAction(InputAction.Up, "hint.scroll_up");
                    HintAction(InputAction.Down, "hint.scroll_down");
                    HintAction(InputAction.Back, "hint.close");
                    break;
                }
                HintAction(InputAction.Accept, "hint.play_pause");
                HintAction(InputAction.Left, "hint.queue");
                HintAction(InputAction.Right, "hint.artist");
                HintAction(InputAction.ToggleLyrics, "hint.lyrics_hold");
                HintAction(InputAction.Options, "hint.track_options");
                HintAction(InputAction.ToggleFavorite, "hint.love");
                HintAction(InputAction.RateTrack, "hint.rate");
                HintAction(InputAction.PrevTrack, "hint.prev");
                HintAction(InputAction.NextTrack, "hint.next");
                HintAction(InputAction.Back, "hint.menu");
                HintAction(InputAction.Menu, "hint.settings");
                break;
            default:
                HintNav("hint.move");
                ScreenPage? screen = CurrentPage();
                if (screen != null)
                    foreach ((InputAction action, string labelKey) in screen.Hints) HintAction(action, labelKey);
                break;
        }
    }

    private void HintAction(InputAction action, string labelKey)
    {
        string? binding = lastInputIsPad ? input.PrimaryPad(action) : input.PrimaryKey(action);
        if (binding == null) return;

        FrameworkElement glyph = lastInputIsPad
            ? ButtonGlyph.ForPad(binding, config.ButtonStyle, GlyphSize(26))
            : ButtonGlyph.ForKey(binding, GlyphSize(26));
        AddHint(glyph, loc[labelKey]);
    }

    FrameworkElement? IScreenHost.HintGlyph(InputAction? action, double size)
    {
        if (action is not InputAction a)
            return lastInputIsPad ? ButtonGlyph.ForPad("DPad", config.ButtonStyle, size) : ButtonGlyph.ForKey("Up+Down+Left+Right", size);

        string? binding = lastInputIsPad ? input.PrimaryPad(a) : input.PrimaryKey(a);
        if (binding == null) return null;
        return lastInputIsPad ? ButtonGlyph.ForPad(binding, config.ButtonStyle, size) : ButtonGlyph.ForKey(binding, size);
    }

    private void HintNav(string labelKey)
    {
        FrameworkElement glyph = lastInputIsPad
            ? ButtonGlyph.ForPad("DPad", config.ButtonStyle, GlyphSize(26))
            : ButtonGlyph.ForKey("Up+Down+Left+Right", GlyphSize(26));
        AddHint(glyph, loc[labelKey]);
    }

    private void HintText(string text)
    {
        HintBar.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 16,
            Foreground = Solid(T.Colors.TextSecondary),
            VerticalAlignment = VerticalAlignment.Center,
        });
    }

    private void AddHint(FrameworkElement glyph, string label)
    {
        StackPanel item = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 26, 0) };
        glyph.VerticalAlignment = VerticalAlignment.Center;
        item.Children.Add(glyph);
        item.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 15,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = Solid(T.Colors.TextDim),
            VerticalAlignment = VerticalAlignment.Center,
        });
        HintBar.Children.Add(item);
    }

    // ================================================================ ações das configurações

    private void CycleTheme(int delta)
    {
        List<ThemeInfo> all = themes.Discover();
        if (all.Count == 0) return;

        int current = all.FindIndex(t => t.Id.Equals(theme.Id, StringComparison.OrdinalIgnoreCase));
        theme = all[Wrap(Math.Max(current, 0), all.Count, delta)];
        config.Theme = theme.Id;

        ApplyTheme();
        RefreshAll();
    }

    private void CycleIcons(int delta)
    {
        List<string> options = new() { "" };
        options.AddRange(themes.DiscoverIconPackIds());

        int current = Math.Max(0, options.FindIndex(o => o.Equals(config.IconPack, StringComparison.OrdinalIgnoreCase)));
        config.IconPack = options[Wrap(current, options.Count, delta)];

        ApplyTheme();
        RefreshAll();
    }

    private void CycleLanguage(int delta)
    {
        List<string> options = new() { "auto" };
        options.AddRange(Localizer.Available());

        int current = Math.Max(0, options.FindIndex(o => o.Equals(config.Language, StringComparison.OrdinalIgnoreCase)));
        config.Language = options[Wrap(current, options.Count, delta)];

        loc.Load(config.Language);
        ConfigureLyrics();
        RefreshAll();
    }

    private void CycleBackground(int delta)
    {
        string?[] options = AppMode.Movies ? new string?[] { null, "blur", "colors", "solid" } : new string?[] { null, "blur", "artist", "colors", "solid" };
        int current = Array.IndexOf(options, config.BackgroundMode);
        config.BackgroundMode = options[Wrap(Math.Max(current, 0), options.Length, delta)];
        ApplyBackground();
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
        }
        catch
        {
            // sem Explorer disponível: ignora
        }
    }

    // ================================================================ personalizar controles

    private sealed class BindingRow
    {
        public InputAction? Action { get; init; }   // null = linha "restaurar tudo"
        public Border Host { get; } = new();
        public TextBlock Label { get; } = new();
        public StackPanel Keys { get; } = new() { Orientation = Orientation.Horizontal };
        public StackPanel Pads { get; } = new() { Orientation = Orientation.Horizontal };
    }

    private readonly List<BindingRow> bindingRows = new();
    private int bindingIndex;

    /// <summary>Media Center: shortcuts of the music screens (no use there), left out of the controls page.</summary>
    private static readonly HashSet<InputAction> MusicOnlyActions = new()
    {
        InputAction.DesktopMode, InputAction.SearchLyricsToggle, InputAction.ScanLibrary,
        InputAction.MiniPlayer, InputAction.GoLibrary, InputAction.GoPlaylists, InputAction.GoQueue, InputAction.ToggleFavoriteAlbum,
        InputAction.ToggleBan, InputAction.RateTrack, InputAction.QueueAdd, InputAction.PlayNext, InputAction.RemoveItem,
    };

    /// <summary>An action's name; Media Center names some for videos ("Video options" instead of "Track options").</summary>
    private string ActionLabel(InputAction action) =>
        AppMode.Movies && loc.Has("action.m." + action) ? loc["action.m." + action] : loc["action." + action];

    private void BuildControlsPage()
    {
        bindingRows.Clear();
        ControlsList.Children.Clear();

        foreach (InputAction action in Enum.GetValues<InputAction>())
            if (!(AppMode.Movies && MusicOnlyActions.Contains(action)) && !InputMap.DesktopOnly.Contains(action))
                AddBindingRow(new BindingRow { Action = action });
        AddBindingRow(new BindingRow { Action = null });

        RefreshControlsPage();
    }

    private void AddBindingRow(BindingRow row)
    {
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });

        row.Label.FontSize = 17;
        row.Label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(row.Keys, 1);
        Grid.SetColumn(row.Pads, 2);
        grid.Children.Add(row.Label);
        grid.Children.Add(row.Keys);
        grid.Children.Add(row.Pads);

        row.Host.Child = grid;
        row.Host.Padding = new Thickness(14, 4, 14, 4);
        row.Host.BorderThickness = new Thickness(3, 0, 0, 0);
        row.Host.Cursor = Cursors.Hand;
        row.Host.Background = new SolidColorBrush(Colors.Transparent);
        row.Host.BorderBrush = new SolidColorBrush(Colors.Transparent);

        int index = bindingRows.Count;
        row.Host.MouseLeftButtonUp += (_, _) =>
        {
            bindingIndex = index;
            ActivateBindingRow();
        };

        bindingRows.Add(row);
        ControlsList.Children.Add(row.Host);
    }

    private void RefreshControlsPage()
    {
        if (bindingRows.Count == 0) return;

        ControlsTitle.Text = loc["controls.title"];

        Brush text = Solid(T.Colors.Text);
        Brush secondary = Solid(T.Colors.TextSecondary);
        Color selectedFill = Color.FromArgb(0x26, 255, 255, 255);

        for (int i = 0; i < bindingRows.Count; i++)
        {
            BindingRow row = bindingRows[i];
            bool selected = i == bindingIndex;

            row.Keys.Children.Clear();
            row.Pads.Children.Clear();

            if (row.Action is InputAction action)
            {
                row.Label.Text = ActionLabel(action);
                foreach (string key in input.KeysOf(action))
                {
                    FrameworkElement glyph = ButtonGlyph.ForKey(key, GlyphSize(24));
                    glyph.Margin = new Thickness(0, 0, 6, 0);
                    row.Keys.Children.Add(glyph);
                }
                foreach (string pad in input.PadsOf(action))
                {
                    FrameworkElement glyph = ButtonGlyph.ForPad(pad, config.ButtonStyle, GlyphSize(24));
                    glyph.Margin = new Thickness(0, 0, 6, 0);
                    row.Pads.Children.Add(glyph);
                }

                bool waiting = capture == action;
                if (waiting) row.Label.Text += "  …";
            }
            else
            {
                row.Label.Text = loc["controls.reset_all"];
            }

            row.Label.Foreground = selected ? text : secondary;
            AnimateColor(row.Host.Background, selected ? selectedFill : Colors.Transparent, 140);
            AnimateColor(row.Host.BorderBrush, selected ? accent : Colors.Transparent, 140);
        }

        bindingRows[bindingIndex].Host.BringIntoView();
    }

    private void HandleControlsAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up: bindingIndex = Wrap(bindingIndex, bindingRows.Count, -1); break;
            case InputAction.Down: bindingIndex = Wrap(bindingIndex, bindingRows.Count, 1); break;
            case InputAction.Accept: ActivateBindingRow(); return;
            case InputAction.Left:
                // restaura só a ação selecionada
                if (bindingRows[bindingIndex].Action is InputAction selected)
                {
                    input.ResetAction(selected);
                    input.SaveTo(config);
                }
                break;
            case InputAction.Back:
                GoBack();
                return;
        }

        RefreshControlsPage();
    }

    private void ActivateBindingRow()
    {
        if (bindingRows[bindingIndex].Action is InputAction action)
        {
            // Aguarda a próxima tecla ou botão (cancela com Esc ou depois de 8 s)
            capture = action;
            captureUntil = DateTime.UtcNow.AddSeconds(8);
        }
        else
        {
            input.ResetAll();
            input.SaveTo(config);
            config.Save();
        }

        RefreshControlsPage();
        RefreshHints();
    }

    private void EndCapture()
    {
        capture = null;
        input.SaveTo(config);
        config.Save();
        RefreshControlsPage();
        RefreshHints();
    }
}
