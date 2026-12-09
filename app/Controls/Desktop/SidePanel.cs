using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The panel at the right of the desktop window, with two tabs. **Queue:** the song playing marked (and kept in view
/// when it changes), a double click plays a song, a right click gives its menu, a song dragged up or down goes where it
/// is let go. **Playlists:** the player's playlists; one opened shows its songs (play, shuffle, play from a song,
/// queue them).
/// </summary>
public sealed class SidePanel : DockPanel
{
    private readonly IDesktopHost host;
    private DesktopLook look;
    private readonly TextBlock queueTab = new() { FontSize = 15, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 18, 0) };
    private readonly TextBlock playlistsTab = new() { FontSize = 15, Cursor = Cursors.Hand };
    private readonly TextBlock count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 0, 0, 2) };
    private readonly TextBlock status = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 40, 16, 0), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly QueueList queueList;
    private readonly Grid body = new();

    // ---- playlists
    private readonly FilterList playlistList;
    private readonly DockPanel playlistView = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock playlistName = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 0, 0) };
    private readonly DeskButton playlistBack, playlistPlay, playlistShuffle;
    private readonly TrackList playlistTracks;
    private List<PlaylistInfo> playlists = new();
    private PlaylistInfo? openPlaylist;
    private bool playlistsAsked;
    private int queueCount;

    public SidePanel(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        Width = Math.Clamp(host.Config.DesktopQueueWidth, 260, 560);

        queueList = new QueueList(host, look);
        queueList.Moved += (from, to) => host.Send(new { cmd = "queue_move_item", @from, to });
        queueList.Jump += index => host.Send(new { cmd = "queue_jump", index, keep = host.Config.QueueJumpKeepsPrevious, in_place = true });
        queueList.Remove += index => host.Send(new { cmd = "queue_remove", index });

        playlistList = new FilterList(look);
        playlistList.Chosen += i => { if (i >= 0 && i < playlists.Count) OpenPlaylist(playlists[i]); };
        playlistList.MenuAsked += (i, at) =>
        {
            if (i < 0 || i >= playlists.Count) return;
            PlaylistInfo p = playlists[i];
            DeskMenu.Show(at, this.look, new List<DeskMenu.Item>
            {
                new(host.Loc["desktop.open"], () => OpenPlaylist(p), "queue"),
                new(host.Loc["desktop.play"], () => host.Send(new { cmd = "play_playlist", url = p.Url }), "play"),
                DeskMenu.Item.Line,
                // renamed (a name typed in a small card) or deleted (asked first)
                new(host.Loc["playlist.rename"], () => DeskPrompt.Show(at, this.look, host.Loc["playlist.rename"], p.Name, name =>
                {
                    host.Send(new { cmd = "playlist_rename", url = p.Url, name });
                    AskPlaylistsSoon();
                }), "lyrics"),
                new(host.Loc["playlist.delete"], () => DeskMenu.Show(at, this.look, new List<DeskMenu.Item>
                {
                    new(host.Loc.Format("playlist.delete_ask", p.Name), null),
                    new(host.Loc["tags.cancel"], null, "clear"),
                    new(host.Loc["playlist.delete"], () =>
                    {
                        host.Send(new { cmd = "playlist_delete", url = p.Url });
                        AskPlaylistsSoon();
                    }, "clear"),
                }), "clear"),
            });
        };
        playlistTracks = new TrackList(host, look);
        playlistBack = new DeskButton("back", 16, look.SecondaryBrush, tooltip: host.Loc["desktop.back"]);
        playlistBack.Click += ClosePlaylist;
        playlistPlay = new DeskButton("play", 14, look.TextBrush, tooltip: host.Loc["desktop.play"]);
        playlistPlay.Click += () => { if (playlistTracks.Urls.Count > 0) host.PlayTracks(playlistTracks.Urls, 0); };
        playlistShuffle = new DeskButton("shuffle", 15, look.TextBrush, tooltip: host.Loc["desktop.shuffle"]);
        playlistShuffle.Click += () => { if (playlistTracks.Urls.Count > 0) host.QueueWith(Screens.QueueMode.Shuffle, playlistTracks.Urls); };
        DockPanel playlistHead = new() { Margin = new Thickness(8, 0, 10, 6) };
        DockPanel.SetDock(playlistBack, Dock.Left);
        StackPanel playlistButtons = new() { Orientation = Orientation.Horizontal };
        playlistButtons.Children.Add(playlistPlay);
        playlistButtons.Children.Add(playlistShuffle);
        DockPanel.SetDock(playlistButtons, Dock.Right);
        playlistHead.Children.Add(playlistBack);
        playlistHead.Children.Add(playlistButtons);
        playlistHead.Children.Add(playlistName);
        DockPanel.SetDock(playlistHead, Dock.Top);
        playlistView.Children.Add(playlistHead);
        playlistView.Children.Add(playlistTracks);

        DockPanel head = new() { Margin = new Thickness(18, 16, 14, 10) };
        StackPanel tabs = new() { Orientation = Orientation.Horizontal };
        tabs.Children.Add(queueTab);
        tabs.Children.Add(playlistsTab);
        DockPanel.SetDock(count, Dock.Right);
        head.Children.Add(count);
        // on the playlists tab: a new playlist (its name typed in a small card)
        newPlaylist = new DeskButton("queue_add", 15, look.SecondaryBrush, tooltip: host.Loc["playlist.new"]) { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        newPlaylist.Click += () => DeskPrompt.Show(newPlaylist, this.look, host.Loc["playlist.new"], "", name =>
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            host.Send(new { cmd = "playlist_create", name = name.Trim(), urls = Array.Empty<string>() });
            AskPlaylistsSoon();
        });
        DockPanel.SetDock(newPlaylist, Dock.Right);
        head.Children.Add(newPlaylist);
        head.Children.Add(tabs);
        DockPanel.SetDock(head, Dock.Top);
        Children.Add(head);
        queueTab.MouseLeftButtonUp += (_, _) => SetTab("queue");
        playlistsTab.MouseLeftButtonUp += (_, _) => SetTab("playlists");

        body.Children.Add(queueList);
        body.Children.Add(playlistList);
        body.Children.Add(playlistView);
        body.Children.Add(status);
        Children.Add(body);
        Restyle(look);
        ShowQueue(new List<LibTrack>(), 0, -1);
        SetTab(host.Config.DesktopSideTab, save: false);
    }

    public bool Dragging => queueList.IsDragging;
    private bool OnPlaylistsTab => host.Config.DesktopSideTab == "playlists";

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        Background = look.PanelBrush;
        newPlaylist.SetLook(look.SecondaryBrush, look.HoverBrush);
        count.Foreground = look.DimBrush;
        count.FontFamily = look.Font;
        status.Foreground = look.DimBrush;
        status.FontFamily = look.Font;
        playlistName.Foreground = look.TextBrush;
        playlistName.FontFamily = look.TitleFont;
        playlistBack.SetLook(look.SecondaryBrush, look.HoverBrush);
        playlistPlay.SetLook(look.TextBrush, look.HoverBrush);
        playlistShuffle.SetLook(look.TextBrush, look.HoverBrush);
        queueList.Restyle(look);
        playlistList.Restyle(look);
        playlistTracks.Restyle(look);
        PaintTabs();
    }

    private string? shownTab;

    private void SetTab(string tab, bool save = true)
    {
        tab = tab == "playlists" ? "playlists" : "queue";
        bool changed = shownTab != null && shownTab != tab;
        shownTab = tab;
        if (save)
        {
            host.Config.DesktopSideTab = tab;
            host.SaveConfig();
        }
        PaintTabs();
        bool lists = tab == "playlists";
        newPlaylist.Visibility = lists ? Visibility.Visible : Visibility.Collapsed;
        queueList.Visibility = lists ? Visibility.Collapsed : Visibility.Visible;
        playlistList.Visibility = lists && openPlaylist == null ? Visibility.Visible : Visibility.Collapsed;
        playlistView.Visibility = lists && openPlaylist != null ? Visibility.Visible : Visibility.Collapsed;
        if (lists && !playlistsAsked) AskPlaylists();
        // (the tab's list slides in from its side: the playlists from the right, the queue from the left)
        if (changed)
        {
            UIElement shown = !lists ? queueList : openPlaylist == null ? playlistList : playlistView;
            DeskAnim.SlideIn(shown, lists ? 26 : -26);
        }
        UpdateStatus();
    }

    private void PaintTabs()
    {
        queueTab.Text = host.Loc["desktop.queue"];
        playlistsTab.Text = host.Loc["desktop.playlists"];
        bool lists = OnPlaylistsTab;
        foreach ((TextBlock tab, bool on) in new[] { (queueTab, !lists), (playlistsTab, lists) })
        {
            tab.Foreground = on ? look.TextBrush : look.DimBrush;
            tab.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            tab.FontFamily = look.TitleFont;
        }
    }

    private void UpdateStatus()
    {
        if (!OnPlaylistsTab)
        {
            count.Text = queueCount > 0 ? host.Loc.Format("desktop.songs", queueCount) : "";
            status.Text = queueCount == 0 ? host.Loc["mini.queue_empty"] : "";
        }
        else if (openPlaylist == null)
        {
            count.Text = playlists.Count > 0 ? playlists.Count.ToString() : "";
            status.Text = !playlistsAsked || playlists.Count > 0 ? "" : host.Loc["desktop.no_playlists"];
        }
        else
        {
            count.Text = playlistTracks.Urls.Count > 0 ? host.Loc.Format("desktop.songs", playlistTracks.Urls.Count) : "";
            status.Text = "";
        }
        status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- queue

    /// <summary>The queue arrived (from the player).</summary>
    public void ShowQueue(List<LibTrack> tracks, int offset, int current)
    {
        queueList.SetQueue(tracks, offset, current);
        queueCount = tracks.Count;
        UpdateStatus();
    }

    // ---------------------------------------------------------------- playlists

    private DeskButton newPlaylist = null!;

    /// <summary>The list asked again a moment after a change (the engine answers the change first).</summary>
    private void AskPlaylistsSoon()
    {
        System.Windows.Threading.DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(300) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            AskPlaylists();
        };
        later.Start();
    }

    private void AskPlaylists()
    {
        playlistsAsked = true;
        host.Send(new { cmd = "get_playlists" });
    }

    /// <summary>The player's playlists arrived.</summary>
    public void OnPlaylists(List<PlaylistInfo> list)
    {
        playlists = list;
        playlistList.SetItems(list.Select(p => new FilterItem(p.Name, 0)).ToList(), -1, keepOffset: true);
        playlistList.Select(-1, reveal: false);
        UpdateStatus();
    }

    /// <summary>A playlist's songs arrived.</summary>
    public void OnPlaylistTracks(string url, List<LibTrack> tracks)
    {
        if (openPlaylist == null || openPlaylist.Url != url) return;
        // (the same playlist again, after a change: it stays where it was scrolled)
        playlistTracks.SetTracks(tracks, keepPlace: playlistTracks.PlaylistUrl == url && playlistTracks.Urls.Count > 0);
        UpdateStatus();
    }

    /// <summary>A playlist changed in the player: the list (and the one open) asked again.</summary>
    public void OnPlaylistChanged(string? url)
    {
        if (!playlistsAsked) return;
        AskPlaylists();
        if (openPlaylist != null && (url == null || url == openPlaylist.Url))
            host.Send(new { cmd = "get_playlist_tracks", url = openPlaylist.Url, offset = 0, limit = 10000 });
    }

    private void OpenPlaylist(PlaylistInfo p)
    {
        openPlaylist = p;
        playlistName.Text = p.Name;
        playlistTracks.SetTracks(new List<LibTrack>());
        playlistTracks.PlaylistUrl = p.Url;
        host.Send(new { cmd = "get_playlist_tracks", url = p.Url, offset = 0, limit = 10000 });
        SetTab("playlists");
        Slide(playlistView, 28);   // (in from the right)
    }

    /// <summary>A page of the panel coming in sideways (a playlist opening: from the right; back: from the left).</summary>
    private static void Slide(FrameworkElement e, double from)
    {
        TranslateTransform move = new(from, 0);
        e.RenderTransform = move;
        TimeSpan time = TimeSpan.FromMilliseconds(240);
        System.Windows.Media.Animation.CubicEase ease = new() { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        e.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(from, 0, time) { EasingFunction = ease });
    }

    /// <summary>Keys for the open playlist's songs (Delete, Alt+Up/Down).</summary>
    public bool HandleKey(Key key, ModifierKeys mods) => openPlaylist != null && playlistView.Visibility == Visibility.Visible && playlistTracks.HandleKey(key, mods);

    private void ClosePlaylist()
    {
        openPlaylist = null;
        playlistTracks.PlaylistUrl = null;
        SetTab("playlists");
        Slide(playlistList, -28);   // (back: in from the left)
    }

    public void SetPlaying(string? url) => playlistTracks.SetPlaying(url);
}

/// <summary>A playlist's songs: a double click plays from one, a right click gives play from here, play next, add to the queue.</summary>
public sealed class TrackList : DeskScroller
{
    private const double RowHeight = DeskTrackRow.Size, Pad = 4;
    private readonly IDesktopHost host;
    private DesktopLook look;
    private List<LibTrack> tracks = new();
    private readonly Dictionary<int, DeskTrackRow> live = new();
    private readonly Stack<DeskTrackRow> pool = new();
    private string? playingUrl;
    private int selected = -1;

    public List<string> Urls { get; private set; } = new();

    public TrackList(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        // an open playlist's songs are dragged into a new order (as the queue's)
        MouseMove += OnDragMove;
        MouseLeftButtonUp += OnDragEnd;
        LostMouseCapture += (_, _) => { if (dragging) EndDrag(apply: false); };
    }

    // ---- dragging (an open playlist only)
    private int pressed = -1, dropAt = -1;
    private double pressY, grabY, dragY;
    private bool dragging;

    private double TopOf(int i)
    {
        int slot = i;
        if (dragging && pressed >= 0 && i != pressed)
        {
            if (i > pressed) slot--;
            if (slot >= dropAt) slot++;
        }
        return Pad + slot * RowHeight;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (pressed < 0 || e.LeftButton != MouseButtonState.Pressed) return;
        double y = e.GetPosition(this).Y;
        if (!dragging)
        {
            if (Math.Abs(y - pressY) < 6) return;
            dragging = true;
        }
        dragY = y;
        if (y < 30) ScrollBy(-18);
        else if (y > ActualHeight - 30) ScrollBy(18);
        dropAt = Math.Clamp((int)Math.Floor((y + Offset - Pad) / RowHeight), 0, Math.Max(0, tracks.Count - 1));
        Layout();
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (pressed < 0) return;
        EndDrag(apply: dragging);
        e.Handled = true;
    }

    private void EndDrag(bool apply)
    {
        int from = pressed, to = dropAt;
        bool was = dragging;
        pressed = -1;
        dragging = false;
        dropAt = -1;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (was && apply && PlaylistUrl is string list && from >= 0 && to >= 0 && from != to) MoveSong(list, from, to);
        else Layout();
    }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        SetBarBrush(look.SecondaryBrush);
        foreach (DeskTrackRow r in live.Values) r.Paint(look, IsPlaying(r.Index), r.Index == selected);
    }

    public void SetTracks(List<LibTrack> list, bool keepPlace = false)
    {
        tracks = list;
        Urls = list.Select(t => t.Url).ToList();
        if (!keepPlace) selected = -1;
        foreach (DeskTrackRow r in live.Values) Recycle(r);
        live.Clear();
        if (!keepPlace) ScrollTo(0, animate: false);
        else ClampTarget();
        Layout();
    }

    /// <summary>The open playlist (its songs can be moved and taken out); null for other lists.</summary>
    public string? PlaylistUrl { get; set; }

    /// <summary>A song moved in the playlist: here at once, then in the player.</summary>
    private void MoveSong(string list, int from, int to)
    {
        if (from == to || from < 0 || from >= tracks.Count) return;
        to = Math.Clamp(to, 0, tracks.Count - 1);
        LibTrack t = tracks[from];
        List<LibTrack> now = tracks.ToList();
        now.RemoveAt(from);
        now.Insert(to, t);
        selected = to;
        SetTracks(now, keepPlace: true);
        host.Send(new { cmd = "playlist_move", url = list, @from, to });
    }

    private void RemoveSong(string list, int index)
    {
        if (index < 0 || index >= tracks.Count) return;
        List<LibTrack> now = tracks.ToList();
        now.RemoveAt(index);
        selected = -1;
        SetTracks(now, keepPlace: true);
        host.Send(new { cmd = "playlist_remove", url = list, indices = new[] { index } });
    }

    /// <summary>Delete takes the chosen song out of the open playlist; Alt+Up/Down moves it.</summary>
    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (PlaylistUrl is not string list || selected < 0 || selected >= tracks.Count) return false;
        if (key == Key.Delete && mods == ModifierKeys.None) { RemoveSong(list, selected); return true; }
        if (mods == ModifierKeys.Alt && key is Key.Up or Key.Down)
        {
            MoveSong(list, selected, selected + (key == Key.Up ? -1 : 1));
            return true;
        }
        return false;
    }

    public void SetPlaying(string? url)
    {
        playingUrl = url;
        foreach (DeskTrackRow r in live.Values) r.Paint(look, IsPlaying(r.Index), r.Index == selected);
    }

    private bool IsPlaying(int i) => playingUrl != null && i >= 0 && i < tracks.Count && string.Equals(tracks[i].Url, playingUrl, StringComparison.OrdinalIgnoreCase);

    protected override double ExtentHeight => tracks.Count * RowHeight + Pad * 2;

    protected override void Realize(double scroll, double viewHeight)
    {
        int first = Math.Max(0, (int)((scroll - Pad) / RowHeight) - 2);
        int last = Math.Min(tracks.Count - 1, (int)((scroll + viewHeight - Pad) / RowHeight) + 2);
        foreach (int i in live.Keys.Where(i => (i < first || i > last) && !(dragging && i == pressed)).ToList())
        {
            Recycle(live[i]);
            live.Remove(i);
        }
        for (int i = first; i <= last; i++)
        {
            if (!live.TryGetValue(i, out DeskTrackRow? row))
            {
                row = pool.Count > 0 ? pool.Pop() : MakeRow();
                row.Visibility = Visibility.Visible;
                row.Bind(i, tracks[i], host.Covers);
                live[i] = row;
            }
            row.Paint(look, IsPlaying(i), i == selected);
            row.Width = Math.Max(0, ActualWidth - 14);
            Canvas.SetLeft(row, 6);
            Canvas.SetTop(row, TopOf(i) - scroll);
            Panel.SetZIndex(row, 0);
        }
        if (dragging && live.TryGetValue(pressed, out DeskTrackRow? dragged))
        {
            Canvas.SetTop(dragged, dragY - grabY);
            Panel.SetZIndex(dragged, 10);
        }
    }

    private DeskTrackRow MakeRow()
    {
        DeskTrackRow row = new();
        row.MouseLeftButtonDown += (_, e) =>
        {
            selected = row.Index;
            if (e.ClickCount == 2) host.PlayTracks(Urls, row.Index);
            else if (PlaylistUrl != null)
            {
                pressed = row.Index;
                pressY = e.GetPosition(this).Y;
                grabY = e.GetPosition(row).Y;
                CaptureMouse();
            }
            Layout();
            e.Handled = true;
        };
        row.MouseRightButtonUp += (_, e) =>
        {
            selected = row.Index;
            Layout();
            int index = row.Index;
            string url = tracks[index].Url;
            List<DeskMenu.Item> items = new()
            {
                new(host.Loc["desktop.play_from"], () => host.PlayTracks(Urls, index), "play"),
                new(host.Loc["desktop.play_next"], () => host.QueueWith(Screens.QueueMode.Next, new[] { url }), "queue_next"),
                new(host.Loc["desktop.add_queue"], () => host.QueueWith(Screens.QueueMode.Last, new[] { url }), "queue_add"),
            };
            // a playlist open: its songs moved (up, down, to the top or the end) or taken out of it
            if (PlaylistUrl is string list)
            {
                items.Add(DeskMenu.Item.Line);
                if (index > 0)
                {
                    items.Add(new(host.Loc["playlist.move_up"], () => MoveSong(list, index, index - 1), "up"));
                    items.Add(new(host.Loc["playlist.move_top"], () => MoveSong(list, index, 0), "up"));
                }
                if (index < tracks.Count - 1)
                {
                    items.Add(new(host.Loc["playlist.move_down"], () => MoveSong(list, index, index + 1), "down"));
                    items.Add(new(host.Loc["playlist.move_end"], () => MoveSong(list, index, tracks.Count - 1), "down"));
                }
                items.Add(new(host.Loc["playlist.remove"], () => RemoveSong(list, index), "clear"));
            }
            DeskMenu.Show(row, look, items);
            e.Handled = true;
        };
        row.HeartClicked += t =>
        {
            t.Favorite = !t.Favorite;
            host.SetFavorite(t.Url, t.Favorite);
        };
        row.MouseEnter += (_, _) => row.Hover(look, true);
        row.MouseLeave += (_, _) => row.Hover(look, false);
        Content.Children.Add(row);
        return row;
    }

    private void Recycle(DeskTrackRow row)
    {
        row.Visibility = Visibility.Collapsed;
        pool.Push(row);
    }
}

/// <summary>The queue's rows (only those on screen are made).</summary>
public sealed class QueueList : DeskScroller
{
    private const double RowHeight = DeskTrackRow.Size, Pad = 4;

    private readonly IDesktopHost host;
    private DesktopLook look;
    private List<LibTrack> tracks = new();
    private int offset;          // the first song's place in the whole queue
    private int current = -1;    // the song playing's place in the whole queue
    private int selected = -1;   // (in the list)
    private readonly Dictionary<int, DeskTrackRow> live = new();
    private readonly Stack<DeskTrackRow> pool = new();

    // ---- dragging
    private int pressed = -1;
    private double pressY, grabY, dragY;
    private int dropAt = -1;
    public bool IsDragging { get; private set; }

    public event Action<int, int>? Moved;      // from, to (places in the whole queue)
    public event Action<int>? Jump, Remove;

    public QueueList(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        MouseMove += OnDragMove;
        MouseLeftButtonUp += OnDragEnd;
        LostMouseCapture += (_, _) => { if (IsDragging) EndDrag(apply: false); };
    }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        SetBarBrush(look.SecondaryBrush);
        foreach (DeskTrackRow r in live.Values) r.Paint(look, Absolute(r.Index) == current, r.Index == selected);
        foreach (DeskTrackRow r in pool) r.Paint(look, false, false);
    }

    public void SetQueue(List<LibTrack> list, int first, int playing)
    {
        if (IsDragging) return;   // (the list being dragged isn't pulled from under the mouse)
        bool moved = playing != current;
        tracks = list;
        offset = first;
        current = playing;
        selected = Math.Min(selected, tracks.Count - 1);
        foreach (DeskTrackRow r in live.Values) Recycle(r);
        live.Clear();
        ClampTarget();
        Layout();
        // the song playing changed: brought into view (a little below the top)
        if (moved && current >= offset && current - offset < tracks.Count)
        {
            double top = Pad + (current - offset) * RowHeight;
            if (top < Offset || top + RowHeight > Offset + ActualHeight) ScrollTo(top - RowHeight * 2, animate: true);
        }
    }

    private int Absolute(int index) => offset + index;

    protected override double ExtentHeight => tracks.Count * RowHeight + Pad * 2;

    /// <summary>Where a row is drawn: while one is dragged, the others make room for it where it would land.</summary>
    private double TopOf(int i)
    {
        int slot = i;
        if (IsDragging && pressed >= 0 && i != pressed)
        {
            if (i > pressed) slot--;
            if (slot >= dropAt) slot++;
        }
        return Pad + slot * RowHeight;
    }

    protected override void Realize(double scroll, double viewHeight)
    {
        int first = Math.Max(0, (int)((scroll - Pad) / RowHeight) - 2);
        int last = Math.Min(tracks.Count - 1, (int)((scroll + viewHeight - Pad) / RowHeight) + 2);
        if (IsDragging) { first = Math.Max(0, first - 1); last = Math.Min(tracks.Count - 1, last + 1); }
        foreach (int i in live.Keys.Where(i => (i < first || i > last) && !(IsDragging && i == pressed)).ToList())
        {
            Recycle(live[i]);
            live.Remove(i);
        }
        for (int i = first; i <= last; i++)
        {
            if (!live.TryGetValue(i, out DeskTrackRow? row))
            {
                row = pool.Count > 0 ? pool.Pop() : MakeRow();
                row.Visibility = Visibility.Visible;
                row.Bind(i, tracks[i], host.Covers);
                live[i] = row;
            }
            row.Paint(look, Absolute(i) == current, i == selected);
            row.Width = Math.Max(0, ActualWidth - 14);
            Canvas.SetLeft(row, 6);
            Canvas.SetTop(row, TopOf(i) - scroll);
            Panel.SetZIndex(row, 0);
        }
        if (IsDragging && live.TryGetValue(pressed, out DeskTrackRow? dragged))
        {
            Canvas.SetTop(dragged, dragY - grabY);
            Panel.SetZIndex(dragged, 10);
        }
    }

    private DeskTrackRow MakeRow()
    {
        DeskTrackRow row = new();
        row.MouseLeftButtonDown += (_, e) =>
        {
            selected = row.Index;
            if (e.ClickCount == 2)
            {
                Jump?.Invoke(Absolute(row.Index));
                e.Handled = true;
                Layout();
                return;
            }
            pressed = row.Index;
            pressY = e.GetPosition(this).Y;
            grabY = e.GetPosition(row).Y;
            CaptureMouse();
            Layout();
            e.Handled = true;
        };
        row.MouseRightButtonUp += (_, e) =>
        {
            selected = row.Index;
            Layout();
            int abs = Absolute(row.Index);
            List<DeskMenu.Item> items = new() { new(host.Loc["desktop.play_now"], () => Jump?.Invoke(abs), "play") };
            if (current >= 0 && abs != current && abs != current + 1)
                items.Add(new(host.Loc["desktop.play_next"], () => Moved?.Invoke(abs, abs > current ? current + 1 : current), "queue_next"));
            items.Add(DeskMenu.Item.Line);
            items.Add(new(host.Loc["desktop.remove"], () => Remove?.Invoke(abs), "clear"));
            DeskMenu.Show(row, look, items);
            e.Handled = true;
        };
        row.HeartClicked += t =>
        {
            t.Favorite = !t.Favorite;
            host.SetFavorite(t.Url, t.Favorite);
        };
        row.MouseEnter += (_, _) => { if (!IsDragging) row.Hover(look, true); };
        row.MouseLeave += (_, _) => row.Hover(look, false);
        Content.Children.Add(row);
        return row;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (pressed < 0 || e.LeftButton != MouseButtonState.Pressed) return;
        double y = e.GetPosition(this).Y;
        if (!IsDragging)
        {
            if (Math.Abs(y - pressY) < 6) return;
            IsDragging = true;
        }
        dragY = y;
        // near the top or the bottom: the list scrolls by itself
        if (y < 30) ScrollBy(-18);
        else if (y > ActualHeight - 30) ScrollBy(18);
        dropAt = Math.Clamp((int)Math.Floor((y + Offset - Pad) / RowHeight), 0, Math.Max(0, tracks.Count - 1));
        Layout();
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (pressed < 0) return;
        EndDrag(apply: IsDragging);
        e.Handled = true;
    }

    private void EndDrag(bool apply)
    {
        int from = pressed, to = dropAt;
        bool was = IsDragging;
        pressed = -1;
        IsDragging = false;
        dropAt = -1;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (was && apply && from >= 0 && to >= 0 && from != to && from < tracks.Count)
        {
            // shown at once; the player's own order comes back with its answer
            LibTrack t = tracks[from];
            List<LibTrack> reordered = new(tracks);
            reordered.RemoveAt(from);
            reordered.Insert(Math.Clamp(to, 0, reordered.Count), t);
            int absFrom = Absolute(from), absTo = Absolute(to);
            if (current == absFrom) current = absTo;
            else if (absFrom < current && absTo >= current) current--;
            else if (absFrom > current && absTo <= current) current++;
            tracks = reordered;
            selected = -1;   // (moved: no longer marked)
            foreach (DeskTrackRow r in live.Values) Recycle(r);
            live.Clear();
            Moved?.Invoke(absFrom, absTo);
        }
        Layout();
    }

    private void Recycle(DeskTrackRow row)
    {
        row.Visibility = Visibility.Collapsed;
        pool.Push(row);
    }
}

/// <summary>A song's row in the side panel (the queue, a playlist): its cover, title, artist and length.</summary>
public sealed class DeskTrackRow : Border
{
    public const double Size = 52;

    private readonly Border cover = new() { Width = 38, Height = 38, CornerRadius = new CornerRadius(DesktopLook.R(4)), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock title = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock artist = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), Opacity = 0.62 };
    private readonly Border heart = new() { Padding = new Thickness(4), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
    private DesktopLook? painted;

    /// <summary>The heart (shown under the mouse) was clicked: the song is loved or unloved.</summary>
    public event Action<LibTrack>? HeartClicked;
    public LibTrack? Track => track;
    private readonly TextBlock length = new() { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
    private bool playing, chosen;
    public int Index { get; private set; }
    private LibTrack? track;

    public DeskTrackRow()
    {
        Height = Size - 4;
        CornerRadius = new CornerRadius(DesktopLook.R(5));
        Padding = new Thickness(6, 0, 4, 0);
        Cursor = Cursors.Hand;
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        text.Children.Add(title);
        text.Children.Add(artist);
        Grid.SetColumn(text, 1);
        Grid.SetColumn(heart, 2);
        Grid.SetColumn(length, 3);
        g.Children.Add(cover);
        g.Children.Add(text);
        g.Children.Add(heart);
        g.Children.Add(length);
        Child = g;
        heart.MouseLeftButtonDown += (_, e) => e.Handled = true;
        heart.MouseLeftButtonUp += (_, e) =>
        {
            if (track != null)
            {
                HeartClicked?.Invoke(track);
                PaintHeart();
            }
            e.Handled = true;
        };
    }

    private void PaintHeart()
    {
        if (painted == null || track == null) return;
        heart.Child = DesktopIcons.Make(track.Favorite ? "heart" : "heart_off", 13, track.Favorite ? painted.AccentBrush : painted.SecondaryBrush);
    }

    public void Bind(int index, LibTrack t, CoverCache covers)
    {
        Index = index;
        track = t;
        // (banned: a stop sign before the title, the row fainter: it's skipped when it comes)
        title.Text = t.Banned ? "⊘ " + t.DisplayTitle : t.DisplayTitle;
        Opacity = t.Banned ? 0.5 : 1;
        // "Artist · Album", fainter
        artist.Text = string.Join(" · ", new[] { t.Artist, t.Album }.Where(x => !string.IsNullOrWhiteSpace(x)));
        PaintHeart();
        length.Text = t.Length;
        cover.Background = Brushes.Transparent;
        covers.Request(t.Url, bmp =>
        {
            if (bmp != null && ReferenceEquals(track, t)) cover.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
        });
    }

    public void Paint(DesktopLook look, bool isPlaying, bool isChosen)
    {
        playing = isPlaying;
        chosen = isChosen;
        painted = look;
        title.Foreground = playing ? look.AccentBrush : look.TextBrush;
        title.FontWeight = playing ? FontWeights.SemiBold : FontWeights.Normal;
        title.Effect = playing ? look.Glow : null;
        BorderThickness = new Thickness(1.2);
        BorderBrush = playing && look.Moving != null ? look.Moving : Brushes.Transparent;
        PaintHeart();
        title.FontFamily = artist.FontFamily = length.FontFamily = look.Font;
        artist.Foreground = look.SecondaryBrush;
        length.Foreground = look.DimBrush;
        Background = chosen ? look.HoverBrush : playing ? look.AccentSoft(0x22) : Brushes.Transparent;
        if (cover.Background is not ImageBrush) cover.Background = look.HoverBrush;
    }

    public void Hover(DesktopLook look, bool on)
    {
        // (the heart is always there: loved songs in the accent, the others dim)
        if (chosen) return;
        Background = on ? look.HoverBrush : playing ? look.AccentSoft(0x22) : Brushes.Transparent;
    }
}
