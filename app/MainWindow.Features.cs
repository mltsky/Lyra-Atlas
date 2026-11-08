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
    private TextEntryPopup textEntry = null!;
    private TagEditorScreen tagEditor = null!;
    private LyricsSyncScreen lyricsSync = null!;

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

    double IScreenHost.PositionMs => state.PositionMs;
    double IScreenHost.DurationMs => state.DurationMs;
    bool IScreenHost.IsPlaying => state.IsPlaying;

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
            case "job_started": return true;
            case "job_progress": tagEditor.OnJobProgress(m); return true;
            case "job_done": tagEditor.OnJobDone(m); return true;
            case "cover_search_started": return true;
            case "cover_candidates": tagEditor.OnCoverCandidates(m); return true;
            case "cover_search_done": tagEditor.OnCoverSearchDone(); return true;
            case "cover_downloaded": return true;
            case "cover_apply_failed": tagEditor.OnCoverFailed(m); return true;
            case "backups": tagEditor.OnBackups(m); return true;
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

        string pack = config.SoundPack ?? T.Ui.SoundPack;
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

    /// <summary>Chegaram romanizações novas (ou as opções mudaram): refaz os textos que mostram nomes.</summary>
    private void OnRomanizationUpdated()
    {
        CrashLog.Mark("romanização: atualizando os nomes");
        try
        {
            RefreshTrackText();
            if (page is ScreenId.Library or ScreenId.Queue) CurrentPage()?.PlayingChanged();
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
        romanizer.Updated += OnRomanizationUpdated;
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
        bool known = Version.TryParse(pluginVersion, out Version? version);
        if (known && version! >= MinPluginVersion) return;

        CrashLog.Mark("plugin do MusicBee desatualizado: " + (pluginVersion ?? "sem versão"));
        ShowToast(loc.Format("plugin.outdated", pluginVersion ?? "?", MinPluginVersion.ToString(3)));
        RefreshSettings();
    }

    // ================================================================ esmaecimento das bordas cortadas

    /// <summary>Liga/desliga e dimensiona o esmaecimento das bordas cortadas (a opção do usuário ou a do tema).</summary>
    private void ApplyEdgeFade() =>
        EdgeFade.Configure(config.EdgeFade ?? T.Ui.EdgeFade, config.EdgeFadeSize ?? T.Ui.EdgeFadeSize);

    /// <summary>Registra as áreas rolantes da janela (uma vez, ao iniciar).</summary>
    private void AttachEdgeFades()
    {
        EdgeFade.Attach(SettingsScroll);
        EdgeFade.Attach(CategoryScroll);
        EdgeFade.Attach(QueuePanelScroll);
        EdgeFade.Attach(BioScroll);
    }

    // ================================================================ guias de botões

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
