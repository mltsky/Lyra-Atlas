using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Painel lateral da fila (←), visualizador de espectro, fechar o MusicBee ao sair, devolver o foco depois de abrir o
// MusicBee, banir faixas e escolher a foto de um artista.
public partial class MainWindow
{
    // ================================================================ fila lateral (esquerda)

    private bool queuePanelOpen;
    private List<LibTrack> sideTracks = new();
    private int sideOffset;
    private int sideCurrent = -1;
    private int sideCursor;
    private readonly List<TrackRow> sideRows = new();
    private bool sideGrabbing;
    private bool sideNeedsCurrent;   // o painel acabou de abrir: a primeira lista põe a seleção na faixa que toca
    private int? sideSelectHint;     // para onde acabamos de mandar a faixa selecionada
    private int sideGrabOrigin;
    private List<LibTrack>? sideSnapshot;
    private int sideSnapshotCurrent;

    /// <summary>A seta para a esquerda abre a fila: o "Tocando agora" desliza para a direita e a fila entra pela esquerda.</summary>
    private void OpenQueuePanel()
    {
        if (queuePanelOpen || bioOpen || state.Track == null || page != ScreenId.NowPlaying) return;
        queuePanelOpen = true;
        sideNeedsCurrent = true;

        ApplyBioPanel();
        QueuePanelTitle.Text = MenuCase(loc["menu.queue"]);
        QueuePanelTitle.Foreground = Solid(T.Colors.Text);
        QueuePanel.Visibility = Visibility.Visible;
        RenderQueuePanel();
        RequestQueue("side", Math.Max(0, sideCurrent - 3), sideCurrent < 0 ? 40 : 20);

        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        QueueShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-620, 0, Motion.TvMs(420)) { EasingFunction = ease });
        NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(520, Motion.TvMs(420)) { EasingFunction = ease });
        NowPlayingPage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.4, Motion.TvMs(420)));
        RefreshHints();
    }

    private void CloseQueuePanel(bool immediate = false)
    {
        if (!queuePanelOpen) return;
        queuePanelOpen = false;
        sideGrabbing = false;
        sideSnapshot = null;

        CubicEase ease = new() { EasingMode = EasingMode.EaseInOut };
        int ms = immediate ? 1 : 380;

        DoubleAnimation slideOut = new(-620, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
        slideOut.Completed += (_, _) => { if (!queuePanelOpen) QueuePanel.Visibility = Visibility.Collapsed; };
        QueueShift.BeginAnimation(TranslateTransform.XProperty, slideOut);

        if (!immediate)
        {
            NpShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Motion.TvMs(ms)) { EasingFunction = ease });
            NowPlayingPage.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Motion.TvMs(ms)));
        }
        RefreshHints();
    }

    private void RenderQueuePanel(bool reveal = true)
    {
        QueuePanelList.Children.Clear();
        sideRows.Clear();
        sideCursor = Math.Clamp(sideCursor, 0, Math.Max(0, sideTracks.Count - 1));

        for (int i = 0; i < sideTracks.Count; i++)
        {
            int index = i;
            TrackRow row = new() { Height = 56 };
            row.Bind(sideTracks[i], i == sideCursor, sideOffset + i == sideCurrent, null, this, grabbed: sideGrabbing && i == sideCursor, rowHeight: 56, showCover: true, place: RomanPlace.Queue);
            row.MouseLeftButtonUp += (_, _) =>
            {
                sideCursor = index;
                QueuePanelAccept();
            };
            row.MouseMove += (_, e) =>
            {
                if (sideGrabbing || sideCursor == index || !MouseNav.Hover(e)) return;
                sideCursor = index;
                RenderQueuePanel(reveal: false);
            };
            QueuePanelList.Children.Add(row);
            sideRows.Add(row);
        }

        if (sideRows.Count == 0 || !reveal) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (sideCursor < sideRows.Count) SmoothScroll.Reveal(QueuePanelScroll, sideRows[sideCursor], QueuePanelList);
        }));
    }

    private void MoveQueueCursor(int delta)
    {
        if (sideTracks.Count == 0) return;
        sideCursor = Math.Clamp(sideCursor + delta, 0, sideTracks.Count - 1);
        RenderQueuePanel();
    }

    /// <summary>A pula para a faixa selecionada na fila lateral.</summary>
    private void QueuePanelAccept()
    {
        if (sideTracks.Count == 0 || sideCursor >= sideTracks.Count) return;
        if (sideGrabbing) { EndSideGrab(commit: true); return; }
        client.Send(new { cmd = "queue_jump", index = sideOffset + sideCursor, keep = config.QueueJumpKeepsPrevious, in_place = true });
    }

    // ---- ações e reordenação na fila lateral (as mesmas da tela "Fila")

    private bool SideHasSelection => sideTracks.Count > 0 && sideCursor < sideTracks.Count;
    private int SideAbsolute => sideOffset + sideCursor;

    /// <summary>Só dá para mover faixas que vêm DEPOIS da que está tocando (limite do MusicBee); para as outras, "tocar a seguir".</summary>
    private bool SideCanMove()
    {
        if (!SideHasSelection) return false;
        if (SideAbsolute <= sideCurrent)
        {
            ShowToast(loc["queue.only_upcoming"]);
            return false;
        }
        return true;
    }

    private void OpenSideTrackOptions()
    {
        if (!SideHasSelection || sideGrabbing) return;
        LibTrack track = sideTracks[sideCursor];

        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["queue.opt_play"], Activate = () => client.Send(new { cmd = "queue_jump", index = SideAbsolute, keep = config.QueueJumpKeepsPrevious, in_place = true }) },
            new PopupItem { Label = loc["queue.opt_next"], Activate = SideMoveNext },
            new PopupItem { Label = loc["queue.opt_end"], Activate = SideMoveEnd },
            new PopupItem { Label = loc["queue.opt_reorder"], Activate = BeginSideGrab },
            new PopupItem { Label = loc[track.Favorite ? "queue.opt_unfavorite" : "queue.opt_favorite"], Activate = SideFavorite },
            new PopupItem { Label = loc[track.Banned ? "queue.opt_unban" : "queue.opt_ban"], Activate = SideBan },
        };
        string sideArtist = string.IsNullOrWhiteSpace(track.AlbumArtist) ? track.Artist : track.AlbumArtist;
        if (!string.IsNullOrWhiteSpace(sideArtist)) items.Add(ArtistFavItem(sideArtist));
        if (AlbumFavItem(track.Url) is PopupItem sideAlbum) items.Add(sideAlbum);
        items.Add(new PopupItem { Label = loc["queue.opt_remove"], Activate = SideRemove });
        items.AddRange(PluginItems(PluginContext.FromTrack(track)));
        menuPopup.Show(track.DisplayTitle, items);
    }

    private void SideMoveNext()
    {
        if (!SideHasSelection || sideCurrent < 0 || SideAbsolute == sideCurrent) return;
        int source = SideAbsolute;
        int target = source > sideCurrent ? sideCurrent + 1 : sideCurrent;
        sideSelectHint = target;
        client.Send(new { cmd = "queue_move_item", @from = source, to = target });
        ShowToast(loc["queue.moved_next"]);
    }

    private void SideMoveEnd()
    {
        if (!SideCanMove()) return;
        sideSelectHint = sideOffset + sideTracks.Count - 1;
        client.Send(new { cmd = "queue_move_item", @from = SideAbsolute, to = int.MaxValue / 2 });
        ShowToast(loc["queue.moved_end"]);
    }

    private void SideRemove()
    {
        if (!SideHasSelection) return;
        int absolute = SideAbsolute;
        client.Send(new { cmd = "queue_remove", index = absolute });

        // A lista já mostra a remoção e a seleção vai para a faixa ANTERIOR (se era a primeira, para a seguinte)
        List<LibTrack> updated = new(sideTracks);
        updated.RemoveAt(sideCursor);
        sideTracks = updated;
        if (absolute < sideCurrent) sideCurrent--;
        sideCursor = sideCursor > 0 ? sideCursor - 1 : 0;
        RenderQueuePanel();
    }

    public void SideFavorite()
    {
        if (!SideHasSelection) return;
        LibTrack track = sideTracks[sideCursor];
        track.Favorite = !track.Favorite;
        if (track.Favorite) track.Banned = false;
        SetFavoriteCore(track.Url, track.Favorite);
        RenderQueuePanel();
    }

    public void SideBan()
    {
        if (!SideHasSelection) return;
        LibTrack track = sideTracks[sideCursor];
        track.Banned = !track.Banned;
        if (track.Banned) track.Favorite = false;
        SetBanCore(track.Url, track.Banned);
        RenderQueuePanel();
    }

    private void BeginSideGrab()
    {
        if (!SideCanMove()) return;
        sideGrabbing = true;
        sideGrabOrigin = SideAbsolute;
        sideSnapshot = new List<LibTrack>(sideTracks);
        sideSnapshotCurrent = sideCurrent;
        RenderQueuePanel();
        RefreshHints();
    }

    /// <summary>Move a faixa agarrada só na tela; o MusicBee é avisado (um comando) quando você solta.</summary>
    private void MoveSideGrabbed(int direction)
    {
        int i = sideCursor, j = i + direction;
        if (j < 0 || j >= sideTracks.Count) return;
        if (sideOffset + j <= sideCurrent) return;   // não passa da faixa que toca

        (sideTracks[i], sideTracks[j]) = (sideTracks[j], sideTracks[i]);
        sideCursor = j;
        RenderQueuePanel();
    }

    private void EndSideGrab(bool commit)
    {
        if (!sideGrabbing) return;
        sideGrabbing = false;

        if (commit)
        {
            int destination = SideAbsolute;
            if (destination != sideGrabOrigin)
            {
                sideSelectHint = destination;
                client.Send(new { cmd = "queue_move_item", @from = sideGrabOrigin, to = destination });
            }
        }
        else if (sideSnapshot != null)
        {
            sideTracks = sideSnapshot;
            sideCurrent = sideSnapshotCurrent;
            sideCursor = Math.Clamp(sideGrabOrigin - sideOffset, 0, Math.Max(0, sideTracks.Count - 1));
        }

        sideSnapshot = null;
        RenderQueuePanel();
        RefreshHints();
    }

    // ================================================================ visualizador de espectro

    private AudioSpectrum? spectrum;
    private SpectrumView? spectrumView;

    private void StopSpectrum()
    {
        if (!desktopSpectrumOn) spectrum?.Stop();   // (the desktop window's visualizer still reads it)
        if (spectrumView != null) spectrumView.Visibility = Visibility.Collapsed;
    }

    /// <summary>Liga/desliga e posiciona o visualizador conforme as configurações e a tela aberta.</summary>
    private void ApplySpectrum()
    {
        string placement = config.SpectrumPlacement;
        if (placement == "off")
        {
            StopSpectrum();
            return;
        }

        spectrum ??= new AudioSpectrum();
        if (!spectrum.Running && !spectrum.Start(config.SpectrumBands))
        {
            config.SpectrumPlacement = "off";
            ShowToast(loc["toast.spectrum_failed"]);
            return;
        }
        spectrum.SetBands(config.SpectrumBands);

        spectrumView ??= new SpectrumView(spectrum);
        spectrumView.Shape = config.SpectrumStyle;
        spectrumView.ColorMode = config.SpectrumColors;
        spectrumView.BarOpacity = config.SpectrumOpacity;
        spectrumView.Gain = config.SpectrumGain;
        spectrumView.Fall = config.SpectrumFall;
        spectrumView.ShowPeaks = config.SpectrumPeaks;
        spectrumView.Accent = accent;
        spectrumView.Secondary = stats is { Palette.Length: > 1 } ? stats.Palette[1] : cSecondary;

        Panel host = placement switch
        {
            "top" => SpectrumTop,
            "middle" => SpectrumMiddle,
            "background" => SpectrumBackground,
            _ => SpectrumBottom,
        };
        if (!ReferenceEquals(spectrumView.Parent, host))
        {
            (spectrumView.Parent as Panel)?.Children.Remove(spectrumView);
            host.Children.Add(spectrumView);
        }
        SpectrumBottom.Height = config.SpectrumHeight;
        SpectrumTop.Height = config.SpectrumHeight;
        SpectrumMiddle.Height = config.SpectrumHeight;
        spectrumView.LayoutTransform = placement == "top" ? new ScaleTransform(1, -1) : Transform.Identity;

        bool showHere = page == ScreenId.NowPlaying || (page == ScreenId.Menu && config.SpectrumOnMenu);
        spectrumView.Visibility = showHere ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================ fechar o MusicBee ao sair

    private void QuitMusicBeeIfWanted()
    {
        if (!config.CloseMusicBeeOnExit || !connected || client.IsLocal) return;
        try
        {
            client.Send(new { cmd = "quit_musicbee" });
            Thread.Sleep(350);   // dá tempo de a mensagem sair antes de a conexão fechar
        }
        catch
        {
            // já desconectado
        }
    }

    // ================================================================ devolver o foco depois de abrir o MusicBee

    private readonly DispatcherTimer focusGuard = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private long focusGuardEnd;

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);

    /// <summary>
    /// Traz a janela principal para a frente e com o foco (por cima da barra de tarefas e das outras janelas), mesmo quando o
    /// Windows normalmente só a deixaria piscando na barra: emprega o truque de ligar a fila de entrada à da janela da frente.
    /// </summary>
    private void ForceForeground()
    {
        try
        {
            IntPtr mine = new WindowInteropHelper(this).Handle;
            if (mine == IntPtr.Zero || !IsVisible) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

            IntPtr foreground = GetForegroundWindow();
            uint foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
            uint myThread = GetCurrentThreadId();
            bool attached = foregroundThread != 0 && foregroundThread != myThread && AttachThreadInput(myThread, foregroundThread, true);

            ShowWindow(mine, 9);   // SW_RESTORE
            BringWindowToTop(mine);
            SetForegroundWindow(mine);
            if (attached) AttachThreadInput(myThread, foregroundThread, false);

            bool wasTopmost = Topmost;
            Topmost = true;   // só para vencer a regra de foco; volta ao normal em seguida
            Topmost = wasTopmost;
            Activate();
            Focus();
        }
        catch (Exception ex)
        {
            CrashLog.Write("trazer a janela para a frente", ex);
        }
    }
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    /// <summary>O MusicBee costuma roubar o foco ao abrir; durante ~30 s, se for ele quem está na frente, o foco volta para cá.</summary>
    private void BeginFocusGuard()
    {
        if (!config.KeepFocusAfterLaunch) return;
        focusGuardEnd = Environment.TickCount64 + 30000;
        focusGuard.Start();
    }

    private void OnFocusGuardTick(object? sender, EventArgs e)
    {
        if (Environment.TickCount64 > focusGuardEnd)
        {
            focusGuard.Stop();
            return;
        }
        if (!IsLoaded || WindowState == WindowState.Minimized) return;

        IntPtr foreground = GetForegroundWindow();
        IntPtr mine = new WindowInteropHelper(this).Handle;
        if (foreground == IntPtr.Zero || foreground == mine) return;

        // Só disputa o foco com o MusicBee (se o usuário abriu outra coisa de propósito, deixa)
        GetWindowThreadProcessId(foreground, out uint pid);
        try
        {
            if (!Process.GetProcessById((int)pid).ProcessName.Equals("MusicBee", StringComparison.OrdinalIgnoreCase)) return;
        }
        catch
        {
            return;
        }

        uint foregroundThread = GetWindowThreadProcessId(foreground, out _);
        uint myThread = GetCurrentThreadId();
        if (foregroundThread != myThread) AttachThreadInput(myThread, foregroundThread, true);
        SetForegroundWindow(mine);
        Activate();
        if (foregroundThread != myThread) AttachThreadInput(myThread, foregroundThread, false);
    }

    // ================================================================ banir

    private void ToggleBanCurrent()
    {
        if (state.Track is not TrackInfo t) return;
        SetBanCore(t.Url, !t.Banned);
    }

    private void SetBanCore(string url, bool value)
    {
        client.Send(new { cmd = "set_ban", urls = new[] { url }, value });
        if (state.Track is TrackInfo current && current.Url == url)
        {
            state.Track = current with { Banned = value, Favorite = value ? false : current.Favorite };
            RefreshControls();
            RefreshTrackText();
        }
        ShowToast(loc[value ? "toast.banned" : "toast.unbanned"]);
    }

    // ================================================================ foto do artista

    private ImagePicker imagePicker = null!;

    // ---- a foto que o MusicBee já tem (último recurso quando não há foto escolhida nem baixada)
    private readonly Dictionary<string, TaskCompletionSource<string[]>> pictureWaiters = new(StringComparer.OrdinalIgnoreCase);

    private async Task<byte[]?> MusicBeePictureAsync(string artist)
    {
        if (!connected) return null;

        TaskCompletionSource<string[]> waiter;
        lock (pictureWaiters)
        {
            if (!pictureWaiters.TryGetValue(artist, out waiter!))
            {
                waiter = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                pictureWaiters[artist] = waiter;
                _ = Dispatcher.BeginInvoke(new Action(() => client.Send(new { cmd = "get_artist_picture", artist })));
            }
        }

        Task finished = await Task.WhenAny(waiter.Task, Task.Delay(8000)).ConfigureAwait(false);
        lock (pictureWaiters) pictureWaiters.Remove(artist);
        if (finished != waiter.Task) return null;

        foreach (string path in waiter.Task.Result)
        {
            try
            {
                if (File.Exists(path))
                {
                    long size = new FileInfo(path).Length;
                    if (size is > 1000 and < 12_000_000) return await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                }
                else if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    byte[]? downloaded = await ArtistService.DownloadAsync(path).ConfigureAwait(false);
                    if (downloaded != null) return downloaded;
                }
            }
            catch
            {
                // arquivo ilegível: tenta o próximo
            }
        }
        return null;
    }

    private void OnArtistPictureMessage(JsonElement message)
    {
        string artist = message.Str("artist") ?? "";
        string[] paths = message.Arr("paths").Select(p => p.GetString() ?? "").Where(p => p.Length > 0).ToArray();

        TaskCompletionSource<string[]>? waiter;
        lock (pictureWaiters) pictureWaiters.TryGetValue(artist, out waiter);
        waiter?.TrySetResult(paths);
    }

    // ---- escolher a foto (ou a imagem de fundo) do artista
    /// <summary>The artist-picture sites in the user's order (all of them, the new ones last).</summary>
    private List<string> ArtistPictureSourceOrder()
    {
        List<string> order = config.ArtistPictureSources.Where(id => HtpcVideo.CoverSearch.ArtistSources.Contains(id)).Distinct().ToList();
        order.AddRange(HtpcVideo.CoverSearch.ArtistSources.Where(id => !order.Contains(id)));
        return order;
    }

    /// <summary>
    /// Looks for pictures of the artist on the sites in the user's order (Settings: the sites can be reordered and switched
    /// off), shows them to choose from, and keeps the chosen one. query: look with another name (typed, or the romanization)
    /// instead of the artist's own. In the picker, the options button offers another search and the list of sites.
    /// </summary>
    private async Task ChooseArtistPictureAsync(string artist, bool background, string? query = null)
    {
        string name = string.IsNullOrWhiteSpace(query) ? artist : query.Trim();
        ShowToast(loc["picture.searching"]);
        List<HtpcVideo.CoverResult> results;
        try
        {
            HtpcVideo.VideoSettings vs = videoLibrary.Settings;
            results = await HtpcVideo.CoverSearch.ArtistPicturesAsync(name, background, ArtistPictureSourceOrder(),
                id => !config.ArtistPictureSourcesOff.Contains(id), config.AudioDbKey, vs.FanartKey, vs.DiscogsToken);
        }
        catch
        {
            results = new List<HtpcVideo.CoverResult>();
        }

        // the small pictures first (quick to show); the full one is downloaded once chosen
        byte[]?[] thumbs = await Task.WhenAll(results.Select(r => HtpcVideo.MetadataService.GetBytesAsync(r.ThumbUrl)));
        List<PickerItem> items = new();
        List<HtpcVideo.CoverResult> usable = new();
        for (int i = 0; i < results.Count; i++)
        {
            if (thumbs[i] is not byte[] bytes) continue;
            try
            {
                items.Add(new PickerItem(results[i].Source + " · " + results[i].Label, ImageTools.DecodeUntrusted(bytes, background ? 640 : 420)));
                usable.Add(results[i]);
            }
            catch
            {
                // imagem inválida: ignora
            }
        }

        if (items.Count == 0)
        {
            ShowToast(loc.Format("picture.none_for", name));
            ArtistPictureSearchMenu(artist, background);   // something else to look for, or other sites
            return;
        }

        imagePicker.MoreOptions = () => ArtistPictureSearchMenu(artist, background);
        imagePicker.MoreOptionsText = "☰  " + loc["picture.search_more"];
        string title = loc.Format(background ? "picture.title_background" : "picture.title", artist);
        if (!name.Equals(artist, StringComparison.OrdinalIgnoreCase)) title += "  ·  " + loc.Format("picture.searched_as", name);
        async void Picked(int index)
        {
            byte[]? full = await HtpcVideo.MetadataService.GetBytesAsync(usable[index].FullUrl) ?? thumbs[results.IndexOf(usable[index])];
            bool saved = full != null && (background
                ? artists.SetCustomBackground(artist, full)
                : artists.SetCustomPicture(artist, full));
            if (!saved)
            {
                ShowToast(loc["picture.save_failed"]);   // imagem corrompida ou arquivo em uso: nada foi alterado
                return;
            }
            ShowToast(loc["picture.saved"]);

            // Atualiza tudo o que mostra esse artista
            if (bioOpen && string.Equals(bioArtist, artist, StringComparison.OrdinalIgnoreCase)) FillBio();
            artistBackgroundName = null; artistWithoutPhotos = null;
            RefreshArtistBackground();
            if (page == ScreenId.Library) libraryScreen.DataChanged();
        }
        // in desktop mode the choice shows in that window (the TV picker lives in the main window, which is hidden there)
        if (DesktopVisible && desktopWindow != null)
        {
            Controls.Desktop.DeskPicturePicker.Show(desktopWindow, desktopWindow.Look, title, loc["tags.cancel"],
                items.Select(i => (i.Label, i.Image)).ToList(), Picked, wide: background,
                more: ("☰  " + loc["picture.search_more"], () => ArtistPictureSearchMenu(artist, background)));
            return;
        }
        imagePicker.Show(title, items, index => Picked(index), wide: background);
    }

    /// <summary>
    /// Other ways to find the artist's picture: another name (typed), the romanization or the name in brackets, and the
    /// list of sites (their order, and which ones are used).
    /// </summary>
    private void ArtistPictureSearchMenu(string artist, bool background)
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["picture.search_other"],
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["picture.search_other"].TrimEnd('…'), romanizer.TryGet(artist) ?? artist,
                    text => _ = ChooseArtistPictureAsync(artist, background, text), null, null),
            },
        };
        foreach (string other in ArtistNameCandidates(artist).Where(n => !n.Equals(artist, StringComparison.OrdinalIgnoreCase)))
        {
            string n = other;
            items.Add(new PopupItem { Label = loc.Format("picture.search_as", n), Activate = () => _ = ChooseArtistPictureAsync(artist, background, n) });
        }
        items.Add(new PopupItem { Label = loc["picture.sources"], Activate = () => ArtistPictureSourcesMenu(() => ArtistPictureSearchMenu(artist, background)) });
        menuPopup.Show(loc.Format(background ? "picture.title_background" : "picture.title", artist), items, 0);
    }

    /// <summary>The artist-picture sites: A switches one on or off, ← → move it up or down the list.</summary>
    private void ArtistPictureSourcesMenu(Action? back = null, int selected = 0)
    {
        List<string> order = ArtistPictureSourceOrder();
        HtpcVideo.VideoSettings vs = videoLibrary.Settings;
        List<PopupItem> items = new();
        for (int i = 0; i < order.Count; i++)
        {
            string id = order[i];
            int index = i;
            string? missing = id switch
            {
                "fanart" when vs.FanartKey.Trim().Length == 0 => loc["picture.needs_fanart"],
                "discogs" when vs.DiscogsToken.Trim().Length == 0 => loc["picture.needs_discogs"],
                _ => null,
            };
            items.Add(new PopupItem
            {
                Label = $"{i + 1}.  {HtpcVideo.CoverSearch.ArtistSourceNames[id]}",
                Value = () => missing ?? loc[config.ArtistPictureSourcesOff.Contains(id) ? "value.off" : "value.on"],
                KeepOpen = false,
                Activate = () =>
                {
                    if (!config.ArtistPictureSourcesOff.Remove(id)) config.ArtistPictureSourcesOff.Add(id);
                    config.Save();
                    ArtistPictureSourcesMenu(back, index);
                },
                Change = d =>
                {
                    int to = Math.Clamp(index + d, 0, order.Count - 1);
                    if (to == index) return;
                    order.RemoveAt(index);
                    order.Insert(to, id);
                    config.ArtistPictureSources = order;
                    config.Save();
                    ArtistPictureSourcesMenu(back, to);
                },
            });
        }
        if (back != null) items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = back });
        menuPopup.Show(loc["picture.sources_title"], items, selected);
    }
}
