using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// The quick search: a bar over everything (its shortcut, Settings › General › Quick search), the screen behind it
/// darkened (and blurred, if chosen). Typing lists artists, releases, works, franchises and tracks as you type; codes
/// narrow it: \c classical, \a artists, \t tracks, \r releases, \w works, \f franchises. ↑↓ choose, Enter plays,
/// Shift+Enter adds to the queue, Ctrl+Enter shows it in the app, Esc (or a click outside) closes.
/// </summary>
public sealed class QuickSearchWindow : Window
{
    private readonly IScreenHost host;
    private readonly Action<string> showInApp;
    private readonly TextBox box = new();
    private readonly TextBlock hint = new();
    private readonly StackPanel list = new();
    private readonly Border card = new();
    private List<QuickSearch.Result> results = new();
    private int chosen;
    private bool closing;

    private AppConfig C => host.Config;
    private string L(string key) => host.Loc[key];

    public QuickSearchWindow(IScreenHost host, Action<string> showInApp)
    {
        this.host = host;
        this.showInApp = showInApp;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = C.QuickSearchTopmost;
        Title = "Lyra — " + L("quick.title");

        // only the bar: the screen behind it blurred (and tinted) inside the bar, nothing else (a click outside closes it)
        Grid root = new();

        double width = C.QuickSearchSize switch { "small" => 520, "large" => 880, _ => 680 };
        double font = C.QuickSearchSize switch { "small" => 17, "large" => 24, _ => 20 };
        double radius = C.QuickSearchCorners == "square" ? 0 : 16;

        box.FontSize = font;
        box.Foreground = Brushes.White;
        box.CaretBrush = Brushes.White;
        box.Background = Brushes.Transparent;
        box.BorderThickness = new Thickness(0);
        box.Padding = new Thickness(4, 0, 4, 0);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.TextChanged += (_, _) => { drill.Clear(); Refresh(); };
        box.PreviewKeyDown += OnKey;
        hint.Text = L("quick.hint");
        hint.FontSize = font;
        hint.Foreground = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255));
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(8, 0, 0, 0);

        Grid field = new() { Height = font * 2.4, Margin = new Thickness(16, 4, 16, 4) };
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        field.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock glass = new() { Text = "⌕", FontSize = font * 1.1, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 10, 0) };
        field.Children.Add(glass);
        Grid.SetColumn(hint, 1);
        Grid.SetColumn(box, 1);
        field.Children.Add(hint);
        field.Children.Add(box);

        StackPanel inside = new();
        inside.Children.Add(field);
        list.Margin = new Thickness(8, 0, 8, 8);
        inside.Children.Add(list);
        card.Child = inside;
        card.Width = width;
        card.CornerRadius = new CornerRadius(radius);
        // (blurred: the glass is tinted as dark as "Darken behind" says; not blurred: a solid dark card)
        byte tint = C.QuickSearchBlur == "off" ? (byte)0xF0 : (byte)0x30;   // (blurred: the blur itself carries the tint)
        card.Background = new SolidColorBrush(Color.FromArgb(tint, 0x14, 0x14, 0x18));
        card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        card.BorderThickness = new Thickness(1);
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        card.VerticalAlignment = VerticalAlignment.Top;
        root.Children.Add(card);
        Content = root;

        Deactivated += (_, _) =>
        {
            if (rowMenu != null) return;   // (a click went to the row's own menu: that is not leaving the search)
            CloseNow();
        };
        SourceInitialized += (_, _) => ApplyBlur();
        SizeToContent = SizeToContent.Height;
        SizeChanged += (_, _) => ClipToCard();
        Loaded += (_, _) =>
        {
            TranslateTransform move = new(0, -14);
            card.RenderTransform = move;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            Activate();
            box.Focus();
            Keyboard.Focus(box);
        };
        Refresh();
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    /// <summary>Shown on the screen the mouse is on, centered, a fifth of the way down.</summary>
    public void ShowOnMouseScreen()
    {
        Opacity = 0;
        RECT r = new() { Left = 0, Top = 0, Right = (int)SystemParameters.PrimaryScreenWidth, Bottom = (int)SystemParameters.PrimaryScreenHeight };
        if (GetCursorPos(out POINT p))
        {
            MONITORINFO info = new() { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(MonitorFromPoint(p, 2), ref info)) r = info.rcWork;
        }
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = card.Width;
        Left = -32000;
        Show();   // (shown first, so its screen's scale is known)
        PresentationSource? source = PresentationSource.FromVisual(this);
        double sx = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1, sy = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
        Left = (r.Left + (r.Right - r.Left) / 2.0) * sx - Width / 2;
        Top = r.Top * sy + (r.Bottom - r.Top) * sy * 0.2;
        Activate();
        box.Focus();
        Keyboard.Focus(box);
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    /// <summary>The window cut to the card's rounded shape, so the blur behind it stays inside the card.</summary>
    /// <summary>A window of ours given rounded corners (it cannot be see-through, or the glass would not work).</summary>
    private void RoundWindow(IntPtr hwnd, FrameworkElement what, double radius)
    {
        try
        {
            if (hwnd == IntPtr.Zero || what.ActualWidth < 1) return;
            PresentationSource? source = PresentationSource.FromVisual(what);
            double dx = source?.CompositionTarget?.TransformToDevice.M11 ?? 1, dy = source?.CompositionTarget?.TransformToDevice.M22 ?? 1;
            int w = (int)Math.Ceiling(what.ActualWidth * dx), h = (int)Math.Ceiling(what.ActualHeight * dy);
            int round = (int)(radius * 2 * dx);
            SetWindowRgn(hwnd, CreateRoundRectRgn(0, 0, w + 1, h + 1, round, round), true);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("quick search menu shape: " + ex.Message);
        }
    }

    private void ClipToCard()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            PresentationSource? source = PresentationSource.FromVisual(this);
            double dx = source?.CompositionTarget?.TransformToDevice.M11 ?? 1, dy = source?.CompositionTarget?.TransformToDevice.M22 ?? 1;
            int w = (int)Math.Ceiling(ActualWidth * dx), h = (int)Math.Ceiling(ActualHeight * dy);
            int round = (int)(card.CornerRadius.TopLeft * 2 * dx);
            IntPtr region = round > 0 ? CreateRoundRectRgn(0, 0, w + 1, h + 1, round, round) : CreateRoundRectRgn(0, 0, w + 1, h + 1, 0, 0);
            SetWindowRgn(hwnd, region, true);   // (the window owns the region now)
        }
        catch (Exception ex)
        {
            CrashLog.Mark("quick search shape: " + ex.Message);
        }
    }

    // ---- going into a result: an artist's albums, an album's (or a work's) tracks; ← or Backspace back

    private readonly Stack<(string Title, List<QuickSearch.Result> Items, int Chosen)> drill = new();

    private static bool CanOpen(QuickSearch.Result r) => r.Kind is not (QuickSearch.Kind.Track or QuickSearch.Kind.Lyrics);

    private void Open(QuickSearch.Result r)
    {
        List<QuickSearch.Result> items = r.Kind == QuickSearch.Kind.Artist || r.Kind == QuickSearch.Kind.Franchise
            ? r.Tracks.GroupBy(t => (t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist) + "\u0001" + t.Album, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ToList())
                .OrderBy(g => g[0].Year).ThenBy(g => g[0].Album)
                .Select(g => new QuickSearch.Result(QuickSearch.Kind.Release, g[0].Album, (g[0].Year.Length >= 4 ? g[0].Year[..4] + " · " : "") + host.Loc.Format("quick.songs", g.Count), g))
                .ToList()
            : r.Tracks.Select(t => new QuickSearch.Result(QuickSearch.Kind.Track, (t.TrackNo > 0 ? t.TrackNo + ".  " : "") + t.DisplayTitle, t.Artist, new List<LibTrack> { t })).ToList();
        drill.Push((r.Title, items, chosen));
        chosen = 0;
        Refresh(slide: 1);
    }

    private bool Back()
    {
        if (drill.Count == 0) return false;
        chosen = drill.Pop().Chosen;
        Refresh(slide: -1);
        return true;
    }

    private string? lyricsAsked;                      // (\l: the words asked last, and the songs found for them)
    private List<QuickSearch.Result>? lyricsFound;

    private void Refresh() => Refresh(0);

    private void Refresh(int slide)
    {
        hint.Visibility = box.Text.Length == 0 && drill.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        list.Children.Clear();
        rowBoxes.Clear();
        CloseRowMenu();
        if (slide != 0)
        {
            // (going in slides the list from the right, back from the left)
            TranslateTransform move = new(slide * 30, 0);
            list.RenderTransform = move;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            list.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slide * 30, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
        }
        if (drill.Count > 0)
        {
            (string title, List<QuickSearch.Result> items, _) = drill.Peek();
            results = items;
            chosen = Math.Clamp(chosen, 0, Math.Max(0, results.Count - 1));
            Border back = new()
            {
                Padding = new Thickness(12, 4, 12, 6), Cursor = Cursors.Hand, Background = Brushes.Transparent,
                Child = new TextBlock { Text = "‹  " + title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis },
            };
            back.MouseLeftButtonUp += (_, _) => Back();
            list.Children.Add(back);
            for (int i = 0; i < results.Count && i < 60; i++) list.Children.Add(Row(results[i], i));
            return;
        }
        QuickSearch.Query q = QuickSearch.Parse(box.Text);
        // the codes, while none or only codes are typed
        if (q.Text.Length == 0)
        {
            results = new();
            WrapPanel codes = new() { Margin = new Thickness(10, 0, 10, 8) };
            foreach ((string code, string key) in new[] { ("\\c", "quick.code_c"), ("\\a", "quick.code_a"), ("\\t", "quick.code_t"), ("\\r", "quick.code_r"), ("\\w", "quick.code_w"), ("\\f", "quick.code_f"), ("\\l", "quick.code_l") })
            {
                bool on = box.Text.Split(' ').Contains(code);
                Border chip = new()
                {
                    CornerRadius = new CornerRadius(C.QuickSearchCorners == "square" ? 2 : 10), Padding = new Thickness(9, 4, 10, 5), Margin = new Thickness(0, 0, 6, 6),
                    Background = new SolidColorBrush(on ? Color.FromArgb(0x60, 255, 255, 255) : Color.FromArgb(0x22, 255, 255, 255)), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = code + "  " + L(key), FontSize = 12.5, Foreground = Brushes.White },
                };
                string c = code;
                chip.MouseLeftButtonUp += (_, _) =>
                {
                    box.Text = (box.Text.TrimEnd() + " " + c + " ").TrimStart();
                    box.CaretIndex = box.Text.Length;
                    box.Focus();
                };
                codes.Children.Add(chip);
            }
            list.Children.Add(codes);
            return;
        }
        if (q.Lyrics)
        {
            // \l: the songs whose lyrics have the words (asked of the engine; shown when they come)
            if (q.Text != lyricsAsked)
            {
                lyricsAsked = q.Text;
                lyricsFound = null;
                string asked = q.Text;
                host.Lyrics.AskQuick(asked, hits => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (asked != lyricsAsked) return;
                    lyricsFound = hits.Select(h => host.Library.Find(h.Key) is LibTrack t
                            ? new QuickSearch.Result(QuickSearch.Kind.Lyrics, t.DisplayTitle + (t.Artist.Length > 0 ? "  —  " + t.Artist : ""), h.Value, new List<LibTrack> { t })
                            : null)
                        .Where(r => r != null).Select(r => r!).Take(40).ToList();
                    if (IsVisible) Refresh();
                })));
            }
            if (lyricsFound == null)
            {
                results = new();
                list.Children.Add(new TextBlock { Text = L(host.Lyrics.Available ? "quick.lyrics_searching" : "quick.lyrics_unavailable"), FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), Margin = new Thickness(12, 2, 12, 10) });
                return;
            }
            results = lyricsFound;
        }
        else results = QuickSearch.Find(host.Library.AllTracks, q);
        chosen = Math.Clamp(chosen, 0, Math.Max(0, results.Count - 1));
        if (results.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = L("quick.none"), FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), Margin = new Thickness(12, 2, 12, 10) });
            return;
        }
        rowBoxes.Clear();
        QuickSearch.Kind? lastKind = null;
        for (int i = 0; i < results.Count; i++)
        {
            QuickSearch.Result r = results[i];
            if (r.Kind != lastKind)
            {
                lastKind = r.Kind;
                list.Children.Add(new TextBlock
                {
                    Text = L("quick.kind_" + r.Kind.ToString().ToLowerInvariant()), FontSize = 11.5, FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)), Margin = new Thickness(12, 8, 12, 3),
                });
            }
            list.Children.Add(Row(r, i));
        }
    }

    // every drawn row, in the results' own order, so a menu can be put beside one and the chosen one repainted
    private readonly List<Border> rowBoxes = new();

    private FrameworkElement RowAt(int index) => index >= 0 && index < rowBoxes.Count ? rowBoxes[index] : card;

    /// <summary>The row chosen, without building the list again (which would throw away the row a menu sits beside).</summary>
    private void Pick(int index)
    {
        chosen = index;
        for (int i = 0; i < rowBoxes.Count; i++)
            rowBoxes[i].Background = i == chosen
                ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255))
                : Brushes.Transparent;
    }

    private FrameworkElement Row(QuickSearch.Result r, int index)
    {
        bool on = index == chosen;
        DockPanel row = new();
        string detail = r.Kind switch
        {
            QuickSearch.Kind.Artist => host.Loc.Format("quick.songs", r.Detail),
            QuickSearch.Kind.Franchise => host.Loc.Format("quick.albums", r.Detail),
            _ => r.Detail,
        };
        TextBlock d = new() { Text = detail, FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = card.Width * 0.45 };
        if (CanOpen(r))
        {
            // (› opens it: an artist's albums, an album's tracks)
            TextBlock into = new() { Text = "›", FontSize = 18, Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), Margin = new Thickness(12, -3, 0, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Padding = new Thickness(6, 0, 2, 0) };
            into.MouseLeftButtonUp += (_, e) => { e.Handled = true; chosen = index; Open(r); };
            DockPanel.SetDock(into, Dock.Right);
            row.Children.Add(into);
        }
        DockPanel.SetDock(d, Dock.Right);
        row.Children.Add(d);
        // the name, with its romanization under it when it has one (Settings › General › Quick search)
        StackPanel names = new() { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = r.Title, FontSize = 15, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
        if (C.QuickSearchRomanized && Roman(r.Title) is { Length: > 0 } roman)
            names.Children.Add(new TextBlock
            {
                Text = roman, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)),
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
            });
        row.Children.Add(names);
        Border b = new()
        {
            Child = row, Padding = new Thickness(12, 7, 12, 8), CornerRadius = new CornerRadius(C.QuickSearchCorners == "square" ? 0 : 9),
            Background = on ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) : Brushes.Transparent, Cursor = Cursors.Hand,
        };
        b.MouseEnter += (_, _) => { if (index != chosen) b.Background = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)); };
        b.MouseLeave += (_, _) => { if (index != chosen) b.Background = Brushes.Transparent; };
        while (rowBoxes.Count < index) rowBoxes.Add(b);   // (headings never take a place of their own)
        if (rowBoxes.Count == index) rowBoxes.Add(b);
        else rowBoxes[index] = b;
        b.MouseLeftButtonUp += (_, _) =>
        {
            chosen = index;
            Act(Keyboard.Modifiers);
        };
        // a right click: everything that can be done with the row, beside the row itself
        b.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Pick(index);
            RowMenu(b, false);
        };
        return b;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key == Key.System ? e.SystemKey : e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                if (rowMenu != null) { CloseRowMenu(); break; }   // (the row's menu first)
                if (Back()) break;
                if (box.Text.Length > 0) box.Text = "";
                else CloseNow();
                break;
            // → opens an artist's albums or an album's tracks; on a track, its queue options beside the row
            case Key.Right when box.CaretIndex == box.Text.Length || drill.Count > 0:
                e.Handled = true;
                if (chosen >= 0 && chosen < results.Count && CanOpen(results[chosen])) Open(results[chosen]);
                else RowMenu(RowAt(chosen), true);
                break;
            case Key.Tab:
                e.Handled = true;
                if (chosen >= 0 && chosen < results.Count && CanOpen(results[chosen])) Open(results[chosen]);
                break;
            case Key.Left when drill.Count > 0:
            case Key.Back when drill.Count > 0:
                e.Handled = true;
                Back();
                break;
            case Key.Down:
            case Key.Up:
                e.Handled = true;
                if (results.Count == 0) return;
                chosen = (chosen + (e.Key == Key.Down ? 1 : -1) + results.Count) % results.Count;
                Refresh();
                break;
            case Key.Enter:
                e.Handled = true;
                Act(Keyboard.Modifiers);
                break;
        }
    }

    /// <summary>A name's romanization, when it has one worth showing.</summary>
    private string? Roman(string name) => Romanizer.NeedsRomanization(name) ? host.Romanizer.TryGet(name) : null;

    private Window? rowMenu;

    private void CloseRowMenu()
    {
        if (rowMenu == null) return;
        Window gone = rowMenu;
        rowMenu = null;
        gone.Close();
    }

    /// <summary>
    /// What can be done with the chosen row: only the queue (the right arrow on a song) or everything (a right click).
    /// It is the quick search's own card again, drawn beside the row, and it slides to the row's left when there is no
    /// room on the right.
    /// </summary>
    private void RowMenu(FrameworkElement at, bool queueOnly)
    {
        CloseRowMenu();
        if (chosen < 0 || chosen >= results.Count) return;
        QuickSearch.Result r = results[chosen];
        List<string> urls = r.Tracks.Select(t => t.Url).ToList();
        if (urls.Count == 0) return;

        double radius = C.QuickSearchCorners == "square" ? 0 : 9;
        StackPanel rows = new();
        byte tint = C.QuickSearchBlur == "off" ? (byte)0xF4 : (byte)0x30;   // (blurred: the blur itself carries the tint)
        Border menuCard = new()
        {
            Child = rows,
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(radius + 3),
            Background = new SolidColorBrush(Color.FromArgb(tint, 0x14, 0x14, 0x18)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            MinWidth = 200,
        };
        // a window of its own, set up exactly like the search card's window — that is what lets Windows frost it the
        // same way (a popup never took the blur)
        Window menu = new()
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, Background = Brushes.Transparent,
            Topmost = Topmost, Owner = this, Content = menuCard,
        };
        rowMenu = menu;
        menu.MouseRightButtonUp += (_, _) => CloseRowMenu();

        void Add(string key, Action run)
        {
            TextBlock text = new() { Text = L(key), FontSize = 14.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            Border item = new()
            {
                Child = text, Padding = new Thickness(12, 7, 14, 8), Cursor = Cursors.Hand,
                CornerRadius = new CornerRadius(radius), Background = Brushes.Transparent,
            };
            item.MouseEnter += (_, _) => item.Background = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255));
            item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
            item.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                CloseRowMenu();
                run();
            };
            rows.Children.Add(item);
        }

        if (!queueOnly)
            Add("quick.play", () =>
            {
                host.Send(new { cmd = "play_tracks", urls, start_index = 0 });
                CloseNow();
            });
        Add("quick.play_next", () =>
        {
            host.Send(new { cmd = "queue_next", urls });
            host.ShowToast(host.Loc.Format("quick.queued", r.Title));
        });
        Add("quick.add_queue", () =>
        {
            host.Send(new { cmd = "queue_last", urls });
            host.ShowToast(host.Loc.Format("quick.queued", r.Title));
        });
        if (!queueOnly)
        {
            if (CanOpen(r)) Add("quick.open", () => Open(r));
            Add("quick.show_in_app", () =>
            {
                CloseNow();
                showInApp(r.Title);
            });
        }
        // beside the row, level with it, and on its left when there is no room on the right
        Point corner = at.PointToScreen(new Point(at.ActualWidth, 0));
        Point mine = at.PointToScreen(new Point(0, 0));
        menu.SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(menu).Handle;
            BlurFor(handle);
            menuCard.SizeChanged += (_, _) => RoundWindow(handle, menuCard, radius + 3);
        };
        menu.Show();
        menu.UpdateLayout();
        double onRight = corner.X + 10;
        menu.Left = onRight + menu.ActualWidth + 10 > SystemParameters.VirtualScreenWidth ? mine.X - menu.ActualWidth - 10 : onRight;
        menu.Top = Math.Min(corner.Y - 6, SystemParameters.VirtualScreenHeight - menu.ActualHeight - 8);
        if (PresentationSource.FromVisual(menuCard) is HwndSource source) RoundWindow(source.Handle, menuCard, radius + 3);
    }

    /// <summary>The chosen result: played (Enter), added to the queue (Shift), or shown in the app (Ctrl).</summary>
    private void Act(ModifierKeys mods)
    {
        if (chosen < 0 || chosen >= results.Count) return;
        QuickSearch.Result r = results[chosen];
        // an artist: Enter shows their albums (Shift queues all, Ctrl shows them in the app; Alt+Enter plays all)
        if (r.Kind == QuickSearch.Kind.Artist && mods == ModifierKeys.None)
        {
            Open(r);
            return;
        }
        List<string> urls = r.Tracks.Select(t => t.Url).ToList();
        if (mods.HasFlag(ModifierKeys.Control))
        {
            CloseNow();
            showInApp(r.Title);
            return;
        }
        if (mods.HasFlag(ModifierKeys.Shift))
        {
            host.Send(new { cmd = "queue_last", urls });
            host.ShowToast(host.Loc.Format("quick.queued", r.Title));
        }
        else if (r.Kind == QuickSearch.Kind.Track && drill.Count > 0)
            // (a track inside an album: the album plays from it)
            host.Send(new { cmd = "play_tracks", urls = results.Select(x => x.Tracks[0].Url).ToList(), start_index = chosen });
        else if (r.Kind == QuickSearch.Kind.Track)
            host.Send(new { cmd = "play_now", url = urls[0] });
        else
            host.Send(new { cmd = "play_tracks", urls, start_index = 0 });
        CloseNow();
    }

    private void CloseNow()
    {
        if (closing) return;
        closing = true;
        CloseRowMenu();
        DoubleAnimation fade = new(Opacity, 0, TimeSpan.FromMilliseconds(110));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    // ---- the blur behind (Windows' own): off, light (blurred), strong (acrylic: blurred and tinted)

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref CompositionData data);

    private void ApplyBlur() => BlurFor(new WindowInteropHelper(this).Handle);

    /// <summary>The same glass as the card, on any window of ours (the row's menu is a window of its own).</summary>
    private void BlurFor(IntPtr hwnd)
    {
        if (C.QuickSearchBlur == "off" || hwnd == IntPtr.Zero) return;
        try
        {
            int alpha = (int)(Math.Clamp(C.QuickSearchDim, 0, 0.9) * 255);
            AccentPolicy accent = new()
            {
                AccentState = C.QuickSearchBlur == "strong" ? 4 : 3,   // (acrylic : blur behind)
                GradientColor = (alpha << 24) | 0x181414,   // (the card's dark tint, as dark as "Darken behind")
            };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                CompositionData data = new() { Attribute = 19, Data = ptr, SizeOfData = size };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark("quick search blur: " + ex.Message);
        }
    }
}
