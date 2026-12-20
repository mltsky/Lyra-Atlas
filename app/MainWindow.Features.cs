using System.Windows;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Recursos da grande atualização: busca, edição de tags, letras sincronizadas à mão, sons da interface e controles DirectInput.
public partial class MainWindow
{
    private readonly SoundService sound = new();
    private readonly Romanizer romanizer = new();
    private readonly NameTranslator translator = new();   // translated names for the tag tools (file names, tags)
    private TextEntryPopup textEntry = null!;
    private TagEditorScreen tagEditor = null!;
    private LyricsSyncScreen lyricsSync = null!;
    private ReviewScreen reviewScreen = null!;   // the review of new music (MainWindow.Review.cs)

    // ================================================================ host: busca, edição, letras

    void IScreenHost.ShowTextEntry(string title, string initial, Action<string> onAccept, Action<string>? onChanged, Action? onCancel)
    {
        ActiveEntry.Show(title, initial, onAccept, onChanged, onCancel);   // o teclado do mini player, se ele tem o foco
        RefreshHints();
    }

    void IScreenHost.ShowImagePicker(string title, IReadOnlyList<PickerItem> items, Action<int> onPicked, bool wide) =>
        imagePicker.Show(title, items, onPicked, 0, wide);

    void IScreenHost.StartSearch()
    {
        Navigate(ScreenId.Library);
        // Espera a tela terminar de aparecer e pede o texto (a busca vale para a aba atual)
        Dispatcher.BeginInvoke(new Action(() => libraryScreen.OpenSearch()), DispatcherPriority.Background);
    }

    void IScreenHost.EditTags(IReadOnlyList<LibTrack> tracks, bool wholeAlbum, string heading)
    {
        if (!connected)
        {
            ShowToast(loc["toast.not_connected"]);
            return;
        }
        if (tracks.Count == 0) return;

        tagEditor.Begin(tracks, wholeAlbum, heading);
        Navigate(ScreenId.TagEditor);
    }

    void IScreenHost.SyncLyrics()
    {
        if (state.Track is not TrackInfo track) return;
        if (lyrics == null || lyrics.IsSynced || lyrics.Lines.Count == 0)
        {
            ShowToast(loc["sync.need_unsynced"]);
            return;
        }

        lyricsSync.Begin(track.Url, track.Title, track.Artist, track.Album, lyrics.Lines.Select(l => l.Text).ToList());
        Navigate(ScreenId.LyricsSync);
    }

    void IScreenHost.ResyncLyrics()
    {
        if (state.Track is not TrackInfo track) return;
        if (lyrics is not { IsSynced: true } || lyrics.Lines.Count == 0)
        {
            ShowToast(loc["sync.need_synced"]);
            return;
        }

        lyricsSync.BeginResync(track.Url, track.Title, track.Artist, track.Album, lyrics.Lines.Select(l => l.Text).ToList());
        Navigate(ScreenId.LyricsSync);
    }

    void IScreenHost.EditSyncedLyrics()
    {
        if (state.Track is not TrackInfo track) return;
        if (lyrics is not { IsSynced: true } || lyrics.Lines.Count == 0)
        {
            ShowToast(loc["sync.need_synced"]);
            return;
        }

        bool words = lyrics.Lines.Any(l => l.Words is { Count: > 0 });
        lyricsSync.BeginEdit(track.Url, track.Title, track.Artist, track.Album, lyrics.Lines.Select(l => (l.TimeMs, l.Text)).ToList(), words);
        Navigate(ScreenId.LyricsSync);
    }

    double IScreenHost.PositionMs => NpPosition;
    double IScreenHost.DurationMs => NpDuration;
    bool IScreenHost.IsPlaying => NpPlaying;

    void IScreenHost.SeekTo(double ms)
    {
        state.SetPosition(ms);
        client.Send(new { cmd = "seek", position = (int)ms });
    }

    void IScreenHost.TogglePlayPause() => TogglePlayPause();

    void IScreenHost.ReloadLibrary()
    {
        library.Invalidate();
        library.EnsureLoaded(client);
    }

    // ================================================================ mensagens do plugin (edição de tags e capas)

    private bool OnTagMessage(string? type, System.Text.Json.JsonElement m)
    {
        // the releases a lookup found: the desktop's picker (list and details), when the desktop is up
        if (desktopWindow != null && DesktopVisible)
        {
            if (type == "mb_error" && desktopWindow.ReleasePicker.IsOpen)
            {
                desktopWindow.ReleasePicker.OnFailed(MbErrorText(m.Str("error") ?? ""));
                return true;
            }
            if (type == "mb_peek_result") { desktopWindow.ReleasePicker.OnPeek(m); return true; }
            if (type == "mb_candidates") { mbLastCandidates = m.Clone(); desktopWindow.ShowReleasePicker(m, false, m.Str("group_id") ?? ""); return true; }
        }
        // the desktop mode's tag editor, while open, takes the editing's answers (not a song's details asked elsewhere)
        if (type is not null and not "tags" && desktopWindow != null && desktopWindow.TagEditor.OnMessage(type, m)) return true;
        if (type == "tags") desktopWindow?.TagEditor.OnMessage(type, m);
        switch (type)
        {
            case "tags":
                if (techUrl != null && m.Str("url") == techUrl)
                {
                    techUrl = null;
                    OnTechInfo(m);
                }
                tagEditor.OnTags(m);
                return true;
            case "job_started":
                if (awaitingShortcutUndo && m.Str("kind") is "undo" or "redo")
                {
                    awaitingShortcutUndo = false;
                    shortcutUndoJob = m.Str("job_id");
                }
                return true;
            case "job_progress": tagEditor.OnJobProgress(m); return true;
            case "job_done":
                // (Ctrl+Z / Ctrl+Alt+Z: the last change undone or redone, from anywhere)
                if (m.Str("job_id") is string jobId && jobId == shortcutUndoJob)
                {
                    shortcutUndoJob = null;
                    ShowToast(loc[m.Str("kind") == "redo" ? "tags.redone" : "tags.undone"]);
                    ((IScreenHost)this).ReloadLibrary();
                    return true;
                }
                tagEditor.OnJobDone(m);
                return true;
            case "cover_search_started": return true;
            case "cover_current": tagEditor.OnCoverCurrent(m); return true;
            case "cover_candidates": tagEditor.OnCoverCandidates(m); return true;
            case "cover_search_done": tagEditor.OnCoverSearchDone(); return true;
            case "cover_downloaded": return true;
            case "cover_apply_failed": tagEditor.OnCoverFailed(m); return true;
            case "cover_saved": ShowToast(loc.Format("tags.cover_saved", System.IO.Path.GetFileName(m.Str("path") ?? ""))); return true;
            case "backups": tagEditor.OnBackups(m); return true;
            case "fingerprint_result": tagEditor.OnFingerprint(m); return true;
        }
        return false;
    }

    // ================================================================ sons da interface

    /// <summary>Aplica as opções de som (e carrega o pacote: o do usuário ou o do tema).</summary>
    private void ApplySoundConfig()
    {
        sound.Enabled = config.SoundEnabled;
        sound.Volume = config.SoundVolume;
        sound.MoveSounds = config.SoundMove;

        if (SoundService.IsRetired(config.SoundPack)) config.SoundPack = null;   // the old synthesized packs are gone
        string pack = SoundService.Resolve(config.SoundPack ?? T.Ui.SoundPack);
        if (!string.Equals(sound.Pack, pack, StringComparison.OrdinalIgnoreCase)) sound.LoadPack(pack);
    }

    /// <summary>Um som para cada ação de navegação (só em menus e listas; no Tocando agora as setas controlam volume e busca).</summary>
    private void PlayActionSound(InputAction action)
    {
        if (!sound.Enabled) return;

        bool inMenus = page != ScreenId.NowPlaying || menuPopup.IsOpen || imagePicker.IsOpen || textEntry.IsOpen
                       || ratePopupOpen || queuePanelOpen || bioOpen || InfoOpen;
        switch (action)
        {
            case InputAction.Up:
            case InputAction.Down:
            case InputAction.Left:
            case InputAction.Right:
                if (inMenus) sound.Play(UiSound.Move);
                break;
            case InputAction.Accept:
                if (inMenus) sound.Play(UiSound.Select);
                break;
            case InputAction.Back:
                if (inMenus) sound.Play(UiSound.Back);
                break;
            case InputAction.PrevTrack:
            case InputAction.NextTrack:
                if (page == ScreenId.Library && !textEntry.IsOpen && !menuPopup.IsOpen) sound.Play(UiSound.Tab);
                break;
            case InputAction.Menu:
            case InputAction.OpenMainMenu:
            case InputAction.GoSettings:
            case InputAction.GoLibrary:
            case InputAction.GoQueue:
                sound.Play(UiSound.Open);
                break;
        }
    }

    // ================================================================ romanização

    Romanizer IScreenHost.Romanizer => romanizer;

    bool IScreenHost.RomanizationOn(RomanPlace place) => config.RomanizeEnabled && place switch
    {
        RomanPlace.NowPlaying => config.RomanizeNowPlaying,
        RomanPlace.Artists => config.RomanizeArtists,
        RomanPlace.Albums => config.RomanizeAlbums,
        RomanPlace.Tracks => config.RomanizeTracks,
        RomanPlace.Queue => config.RomanizeQueue,
        _ => false,
    };

    void IScreenHost.EditRomanization(IReadOnlyList<string> names)
    {
        List<string> candidates = names.Where(Romanizer.NeedsRomanization).Select(n => n.Trim()).Distinct().ToList();
        if (candidates.Count == 0)
        {
            ShowToast(loc["roman.nothing"]);
            return;
        }
        if (candidates.Count == 1)
        {
            EditRomanizationOf(candidates[0]);
            return;
        }

        // Mais de um nome (título, artista, álbum): escolhe qual editar
        List<PopupItem> items = candidates.Select(name => new PopupItem
        {
            Label = name,
            Value = () => romanizer.Current(name) ?? "—",
            Activate = () => EditRomanizationOf(name),
        }).ToList();
        menuPopup.Show(loc["roman.pick"], items);
    }

    void IScreenHost.EditTranslation(IReadOnlyList<string> names)
    {
        List<string> candidates = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();
        if (candidates.Count == 0) return;
        void Edit(string name)
        {
            string lang = TranslateLanguage();
            ((IScreenHost)this).ShowTextEntry(loc.Format("trans.edit_prompt", name, lang), translator.Current(name, lang) ?? "", value =>
            {
                translator.SetCustom(name, value);
                ShowToast(loc[value.Trim().Length == 0 ? "trans.reset" : "trans.saved"]);
            });
        }
        if (candidates.Count == 1)
        {
            Edit(candidates[0]);
            return;
        }
        List<PopupItem> items = candidates.Select(name => new PopupItem
        {
            Label = name,
            Value = () => translator.Current(name, TranslateLanguage()) ?? "—",
            Activate = () => Edit(name),
        }).ToList();
        menuPopup.Show(loc["trans.pick"], items);
    }

    string? Controls.Desktop.IDesktopHost.RomanizationOf(string name) => romanizer.Current(name);

    void Controls.Desktop.IDesktopHost.SetRomanization(string name, string value)
    {
        romanizer.SetCustom(name, value);
        ShowToast(loc[value.Trim().Length == 0 ? "roman.reset" : "roman.saved"]);
    }

    /// <summary>Pede o novo texto da romanização de UM nome (vazio = automática, "-" = não mostrar).</summary>
    private void EditRomanizationOf(string name)
    {
        string current = romanizer.Current(name) ?? "";
        ((IScreenHost)this).ShowTextEntry(loc.Format("roman.edit_prompt", name), current, value =>
        {
            romanizer.SetCustom(name, value);
            ShowToast(loc[value.Trim().Length == 0 ? "roman.reset" : "roman.saved"]);
        });
    }

    /// <summary>Aplica a opção de consulta online e redesenha os nomes (depois de mudar qualquer opção de romanização).</summary>
    private void ApplyRomanization()
    {
        romanizer.UseOnline = config.RomanizeOnline;
        OnRomanizationUpdated();
    }

    private DispatcherTimer? romanBatch;

    /// <summary>New romanizations arrive one or two at a time (each line of the lyrics): the screens are redrawn once
    /// they stop coming for a moment, not after each one (the lyrics flashed and jumped while they came).</summary>
    private void OnRomanizationArrived()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (romanBatch == null)
            {
                romanBatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                romanBatch.Tick += (_, _) =>
                {
                    romanBatch.Stop();
                    OnRomanizationUpdated();
                };
            }
            romanBatch.Stop();
            romanBatch.Start();
        }));
    }

    /// <summary>The romanized lyrics' settings, to every mode's lyrics (they're made again).</summary>
    private void ApplyLyricsRoman()
    {
        LyricsRoman.On = config.RomanizeLyrics;
        LyricsRoman.Only = config.RomanizeLyricsOnly;
        LyricsRoman.Scale = Math.Clamp(config.RomanizeLyricsSize, 0.4, 1.0);
        LyricsRoman.Version++;
        LyricsPanel.RefreshRoman();
    }

    void IScreenHost.ApplyLyricsRoman() => ApplyLyricsRoman();

    /// <summary>Chegaram romanizações novas (ou as opções mudaram): refaz os textos que mostram nomes.</summary>
    private void OnRomanizationUpdated()
    {
        CrashLog.Mark("romanização: atualizando os nomes");
        Dispatcher.BeginInvoke(new Action(() =>
        {
            LyricsRoman.Version++;
            LyricsPanel.RefreshRoman();   // (the TV mode's lyrics: the new romanizations under their lines)
        }));
        try
        {
            RefreshTrackText();
            if (page is ScreenId.Library or ScreenId.Queue) CurrentPage()?.PlayingChanged();
            if (page == ScreenId.Videos) videosScreen.Library.Refresh();   // the videos' artists show it too
            if (DesktopVisible) desktopWindow?.RefreshVideoTiles();         // the desktop's own videos page as well
            if (queuePanelOpen) RenderQueuePanel();
        }
        catch (Exception ex)
        {
            CrashLog.Write("romanização (atualizar nomes)", ex);
        }
        CrashLog.Mark("romanização: nomes atualizados");
    }

    /// <summary>Liga a romanização ao resto do aplicativo (depois de as telas existirem).</summary>
    private void InitRomanization()
    {
        romanizer.UseOnline = config.RomanizeOnline;
        romanizer.Updated += OnRomanizationArrived;
        PhoneRomanize = text =>
        {
            try { return romanizer.TryGet(text); }
            catch { return null; }
        };
        Controls.Desktop.LetterBar.Romanize = name =>
        {
            try { return Romanizer.NeedsRomanization(name) ? romanizer.TryGet(name) : null; }
            catch { return null; }
        };
        // the lyrics' lines romanized (Settings: Romanize lyrics), in the mini player and the desktop mode's lyrics
        ColorScape.Style = config.ColorsStyle;
        ColorScape.Pick = config.ColorsPick;
        LyricsRoman.Automatic = romanizer.TryGetLine;
        ApplyLyricsRoman();
        // the tag tools' names in other forms (organizing files, "Clean the tags")
        HtpcPlayer.Core.Local.TagTools.Romanize = romanizer.RomanizeAsync;
        HtpcPlayer.Core.Local.TagTools.Translate = (text, token) => translator.TranslateAsync(text, TranslateLanguage(), token);
        HtpcPlayer.Core.Local.TagTools.FormsDone = translator.Flush;
    }

    /// <summary>The language "translated" names are in (the app's own, when chosen so).</summary>
    private string TranslateLanguage()
    {
        string lang = string.IsNullOrWhiteSpace(config.TranslateLanguage) ? "en" : config.TranslateLanguage.Trim();
        if (lang == "app") lang = loc.Language;
        int dash = lang.IndexOf('-');
        return dash > 0 && !lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? lang[..dash] : lang;
    }

    // ================================================================ versão do plugin do MusicBee

    /// <summary>Versão mínima do plugin para tudo que o app usa (reordenar a fila, edição de tags, fotos do MusicBee...).</summary>
    private static readonly Version MinPluginVersion = new(1, 0, 0);

    private string? pluginVersion;
    private bool helloSeen;
    private readonly DispatcherTimer helloTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    /// <summary>O plugin se apresenta ao conectar ("hello") com a versão dele.</summary>
    private void OnPluginHello(System.Text.Json.JsonElement m)
    {
        helloSeen = true;
        helloTimer.Stop();
        pluginVersion = m.Str("plugin_version");
        CrashLog.Mark("plugin do MusicBee: versão " + (pluginVersion ?? "?"));
        WarnIfPluginOutdated();
    }

    /// <summary>
    /// Ao conectar, espera o "hello": um plugin ANTIGO (anterior a esse aviso) não o envia, e é justamente o caso em que
    /// a reordenação da fila e outros recursos falham com mensagens estranhas do MusicBee.
    /// </summary>
    private void WatchPluginHello(bool connectedNow)
    {
        helloTimer.Stop();
        helloTimer.Tick -= OnHelloTimeout;
        if (!connectedNow) return;

        helloSeen = false;
        pluginVersion = null;
        helloTimer.Tick += OnHelloTimeout;
        helloTimer.Start();
    }

    private void OnHelloTimeout(object? sender, EventArgs e)
    {
        helloTimer.Stop();
        if (!helloSeen) WarnIfPluginOutdated();
    }

    private void WarnIfPluginOutdated()
    {
        if (client.IsLocal) return;   // the app's own engine: no plugin to update
        bool known = Version.TryParse(pluginVersion, out Version? version);
        if (known && version! >= MinPluginVersion) return;

        CrashLog.Mark("plugin do MusicBee desatualizado: " + (pluginVersion ?? "sem versão"));
        ShowToast(loc.Format("plugin.outdated", pluginVersion ?? "?", MinPluginVersion.ToString(3)));
        RefreshSettings();
    }

    // ================================================================ esmaecimento das bordas cortadas

    /// <summary>Liga/desliga e dimensiona o esmaecimento das bordas cortadas (a opção do usuário ou a do tema).</summary>
    private void ApplyEdgeFade() =>
        EdgeFade.Configure(config.EdgeFade ?? T.Ui.EdgeFade, config.EdgeFadeSize ?? T.Ui.EdgeFadeSize, config.EdgeBlur);

    /// <summary>Registra as áreas rolantes da janela (uma vez, ao iniciar).</summary>
    private void AttachEdgeFades()
    {
        EdgeFade.Attach(SettingsScroll);
        EdgeFade.Attach(CategoryScroll);
        EdgeFade.Attach(QueuePanelScroll);
        EdgeFade.Attach(BioScroll);
    }

    // ================================================================ guias de botões

    private bool hintFitHooked;

    /// <summary>
    /// The button guide is never wider than the screen: when its natural width does not fit beside its margins it is scaled
    /// down (a layout scale, so it stays sharp and in place). Done after every change of the guides and of the window's size.
    /// </summary>
    private void FitHintBar()
    {
        if (!hintFitHooked)
        {
            hintFitHooked = true;
            SizeChanged += (_, _) => FitHintBar();
        }
        HintBar.LayoutTransform = System.Windows.Media.Transform.Identity;
        if (!config.HintFit || HintBar.Children.Count == 0 || HintBar.Parent is not FrameworkElement host || host.ActualWidth <= 0) return;
        HintBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double need = HintBar.DesiredSize.Width;
        double room = host.ActualWidth - HintBar.Margin.Left - HintBar.Margin.Right - 24;
        if (need <= room || need <= 0 || room <= 0) return;
        double scale = Math.Max(0.45, room / need);
        HintBar.LayoutTransform = new System.Windows.Media.ScaleTransform(scale, scale);
    }

    /// <summary>Posição das guias de botões: a do usuário ou a do tema (esquerda, centro, direita).</summary>
    private void ApplyHintBar()
    {
        string position = (config.HintPosition ?? T.Ui.HintPosition).ToLowerInvariant();
        HintBar.HorizontalAlignment = position switch
        {
            "center" => HorizontalAlignment.Center,
            "right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };
        HintBar.Margin = position switch
        {
            "center" => new Thickness(0, 0, 0, 22),
            "right" => new Thickness(0, 0, 56, 22),
            _ => new Thickness(56, 0, 0, 22),
        };
    }
}
