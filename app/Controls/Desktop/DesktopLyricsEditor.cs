using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's lyrics editor (a frosted card over the window), with what the TV mode's lyrics screen does:
///  - Sync: the song plays and each line is marked as it starts being sung (Space / Enter / the Mark button); a blank line
///    at the current time ends a verse; Backspace undoes; ← → move 5 s; Delete drops the line waiting; Start over.
///    Lyrics without any (none found) can be pasted first, then synced.
///  - Re-sync: the same, over lyrics that already have times.
///  - Edit: synced lyrics' lines one by one: click or ↑↓ to choose, ← → move its time 0.1 s (Shift: 1 s), Enter plays from
///    just before it, M sets it to now, F2 or a double click edits its text, Insert adds a line, Delete removes it, shift
///    every line (or this one and the next) by an amount.
/// Saved as the TV mode saves: a .lrc beside the song, in the song's tag, or both (the app's own player), a .lrc with MusicBee.
/// </summary>
public sealed class DesktopLyricsEditor : Grid
{
    public enum Mode { Sync, Resync, Edit }

    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 760 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly Grid content = new() { Margin = new Thickness(26, 20, 24, 20) };
    private readonly StackPanel top = new();
    private DeskFloat floating = null!;   // dragged by its heading, left where it was put
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly StackPanel list = new();
    private readonly StackPanel bottom = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock clock = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    // the song's own bar inside the editor: where it is now, and a click (or a drag) anywhere on it jumps there
    private readonly Border seekFill = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border seekTrack = new() { Height = 6, Margin = new Thickness(0, 10, 0, 2), Cursor = Cursors.Hand };
    private bool seeking;
    private readonly TextBlock note = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly List<(Border Row, TextBlock Time, TextBlock Text)> rows = new();

    private Mode mode;
    private List<string> lines = new();
    private List<double> times = new();        // -1: not marked yet
    private List<string> originalLines = new();
    private int index;                         // sync: the next line to mark
    private int sel;                           // edit: the line chosen
    private bool started, dirty, hadWords, trackGone;
    private string url = "", trackTitle = "", artist = "", album = "";
    private (int At, string Text, double Time)? lastDeleted;
    private TextBox? pasteBox;                 // sync with no lyrics yet: they're pasted here first
    private TextBox? lineBox;                  // edit: a line's text being typed
    private TextBox? shiftBox;                 // edit: an amount of seconds to shift by
    private bool shiftAll;
    private bool asking;                       // "unsaved changes" asked
    private string saveAs;

    public DesktopLyricsEditor(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        saveAs = host.Config.LyricsSaveAs;
        Visibility = Visibility.Collapsed;
        Focusable = true;
        // (it floats: a click away no longer closes it, and the window behind it stays usable)
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        scroll.Content = list;
        SetRow(scroll, 1);
        SetRow(bottom, 2);
        content.Children.Add(top);
        content.Children.Add(scroll);
        content.Children.Add(bottom);
        cardBody.Children.Add(content);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        // a click on the card (not in a text box): the keys are the editor's again
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindTextBox(d) == null && lineBox == null) RefocusSoon();
        };
        Children.Add(card);
        floating = DeskFloat.Make(this, card, host.Config, "lyrics");
        floating.DragBy(top);
        SizeChanged += (_, _) => card.Height = Math.Max(360, ActualHeight * 0.86);
        PreviewKeyDown += OnKey;
        // the bar: a click or a drag on it moves the song
        seekTrack.Child = seekFill;
        void SeekHere(Point at)
        {
            if (host.DurationMs <= 0 || seekTrack.ActualWidth <= 1) return;
            host.SeekTo(Math.Clamp(at.X / seekTrack.ActualWidth, 0, 1) * host.DurationMs);
        }
        seekTrack.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            seeking = seekTrack.CaptureMouse();
            SeekHere(e.GetPosition(seekTrack));
        };
        seekTrack.MouseMove += (_, e) =>
        {
            if (seeking) SeekHere(e.GetPosition(seekTrack));
        };
        seekTrack.MouseLeftButtonUp += (_, _) =>
        {
            if (!seeking) return;
            seeking = false;
            seekTrack.ReleaseMouseCapture();
        };
        timer.Tick += (_, _) => Tick();
    }

    public bool IsOpen => Visibility == Visibility.Visible;
    private AppConfig C => host.Config;
    private string L(string key) => host.Loc[key];

    // ================================================================ opening

    /// <summary>The song playing's lyrics in the editor (false, with a note, when there are none to do this with).</summary>
    public bool Open(Mode how, DesktopLook current)
    {
        if (host.CurrentTrack is not TrackInfo track || track.Url.Length == 0) return false;
        HtpcPlayer.Lyrics.LyricsDoc? doc = host.CurrentLyrics;
        look = current;
        mode = how;
        url = track.Url;
        trackTitle = track.Title;
        artist = track.Artist;
        album = track.Album;
        started = dirty = trackGone = asking = false;
        lastDeleted = null;
        pasteBox = lineBox = shiftBox = null;
        index = sel = 0;
        hadWords = false;
        switch (how)
        {
            case Mode.Sync:
                // lyrics without times, or none (pasted first)
                lines = doc is { IsSynced: false } ? doc.Lines.Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList() : new List<string>();
                if (doc is { IsSynced: true }) lines = doc.Lines.Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
                times = Enumerable.Repeat(-1.0, lines.Count).ToList();
                break;
            case Mode.Resync:
                if (doc is not { IsSynced: true } || doc.Lines.Count == 0) { host.ShowToast(L("sync.need_synced")); return false; }
                lines = doc.Lines.Select(l => l.Text.Trim()).ToList();
                times = Enumerable.Repeat(-1.0, lines.Count).ToList();
                break;
            // the words themselves: lyrics with times keep them; lyrics without are edited as they are; none at all opens
            // the box to paste into
            case Mode.Edit:
                lines = doc?.Lines.Select(l => l.Text.Trim()).ToList() ?? new List<string>();
                times = doc is { IsSynced: true } ? doc.Lines.Select(l => Math.Max(0, l.TimeMs)).ToList() : Enumerable.Repeat(-1.0, lines.Count).ToList();
                hadWords = doc?.Lines.Any(l => l.Words is { Count: > 0 }) ?? false;
                break;
        }
        originalLines = lines.ToList();
        if (how is Mode.Sync or Mode.Edit && lines.Count == 0)
            pasteBox = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MinHeight = 260, FontSize = 14,
            };
        Build();
        Visibility = Visibility.Visible;
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        // (it rises in, fading: no zoom)
        TranslateTransform rise = new(0, 18);
        card.RenderTransform = rise;
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        timer.Start();
        if (pasteBox != null) Dispatcher.BeginInvoke(new Action(() => pasteBox?.Focus()), DispatcherPriority.Input);
        else Focus();
        return true;
    }

    /// <summary>Esc, ✕ or a click outside: with changes not saved, it asks first.</summary>
    public void TryClose()
    {
        if (!IsOpen) return;
        // (a line still being typed counts: it's kept first, then asked about — a click outside closed it unasked)
        if (lineBox != null && sel < lines.Count && lineBox.Text.Trim() != lines[sel])
        {
            lines[sel] = lineBox.Text.Trim();
            dirty = true;
        }
        lineBox = null;
        if ((dirty || started || (mode != Mode.Edit && times.Any(t => t >= 0))) && !asking)
        {
            asking = true;
            Build();
            return;
        }
        Close();
    }

    public void Close()
    {
        if (!IsOpen) return;
        timer.Stop();
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity < 0.05) Visibility = Visibility.Collapsed;
        };
        card.BeginAnimation(OpacityProperty, away);
    }

    // ================================================================ drawing

    private string TitleText => L(mode == Mode.Edit ? "sync.edit_title" : mode == Mode.Resync ? "sync.resync_title" : "sync.title");

    private void Build()
    {
        followed = -1;
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);

        // ---- the heading: what, the song, ✕
        top.Children.Clear();
        DockPanel head = new();
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("desktop.close"));
        close.Click += TryClose;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        (clock.Parent as Panel)?.Children.Remove(clock);   // (the heading before this one still held it)
        (note.Parent as Panel)?.Children.Remove(note);
        clock.FontFamily = look.Font;
        clock.Foreground = look.SecondaryBrush;
        clock.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(clock, Dock.Right);
        head.Children.Add(clock);
        StackPanel names = new();
        names.Children.Add(new TextBlock { Text = TitleText, FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush });
        names.Children.Add(new TextBlock { Text = string.Join("  ·  ", new[] { trackTitle, artist }.Where(s => s.Length > 0)), FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(names);
        top.Children.Add(head);
        note.FontFamily = look.Font;
        top.Children.Add(note);

        // ---- the buttons
        WrapPanel tools = new() { Margin = new Thickness(0, 0, 0, 8) };
        if (pasteBox != null)
        {
            tools.Children.Add(Button(L("lyrics_ed.paste_go"), UsePasted, main: true));
            tools.Children.Add(Button(L("lyrics_ed.open_file") + "…", OpenFile));
        }
        else if (mode == Mode.Edit)
        {
            tools.Children.Add(Button("▶  " + L("lyrics_ed.play_line") + "  (Enter)", Audition));
            tools.Children.Add(Button(L("lyrics_ed.mark_now") + "  (M)", MarkNow));
            tools.Children.Add(Button("−0.1 s  (←)", () => Nudge(-100)));
            tools.Children.Add(Button("+0.1 s  (→)", () => Nudge(100)));
            tools.Children.Add(Button("−1 s", () => Nudge(-1000)));
            tools.Children.Add(Button("+1 s", () => Nudge(1000)));
            tools.Children.Add(Button(L("lyrics_ed.edit_text") + "  (F2)", EditText));
            tools.Children.Add(Button(L("lyrics_ed.insert_line") + "  (Ins)", () => InsertAfter("", edit: true)));
            tools.Children.Add(Button(L("sync.insert_blank"), () => InsertAfter("", edit: false)));
            tools.Children.Add(Button(L("lyrics_ed.delete") + "  (Del)", DeleteLine));
            tools.Children.Add(Button(L("sync.shift_all") + "…", () => AskShift(all: true)));
            tools.Children.Add(Button(L("sync.shift_from_here") + "…", () => AskShift(all: false)));
            tools.Children.Add(Button((host.IsPlaying ? "❚❚  " : "▶  ") + L("lyrics_ed.play_pause") + "  (P)", PlayPause));
            tools.Children.Add(Button(L("lyrics_ed.open_file") + "…", OpenFile));
        }
        else
        {
            tools.Children.Add(Button(started ? L("sync.redo") : "▶  " + L("lyrics_ed.start"), started ? Redo : Start, main: !started));
            if (started)
            {
                tools.Children.Add(Button(L("lyrics_ed.mark") + "  (Space)", Stamp, main: true));
                tools.Children.Add(Button(L("lyrics_ed.blank") + "  (B)", InsertBlank));
                tools.Children.Add(Button(L("lyrics_ed.undo") + "  (⌫)", Undo));
                tools.Children.Add(Button("−5 s  (←)", () => SeekBy(-5000)));
                tools.Children.Add(Button("+5 s  (→)", () => SeekBy(5000)));
                tools.Children.Add(Button(L("sync.delete_current") + "  (Del)", DeleteCurrentLine));
                tools.Children.Add(Button((host.IsPlaying ? "❚❚  " : "▶  ") + L("lyrics_ed.play_pause") + "  (P)", PlayPause));
            }
        }
        top.Children.Add(tools);
        seekTrack.CornerRadius = new CornerRadius(3);
        seekTrack.Background = look.DividerBrush;
        seekFill.CornerRadius = new CornerRadius(3);
        seekFill.Background = look.AccentBrush;
        (seekTrack.Parent as Panel)?.Children.Remove(seekTrack);
        top.Children.Add(seekTrack);
        if (shiftBox != null) top.Children.Add(ShiftRow());

        // ---- the lines (or the box to paste them in)
        list.Children.Clear();
        rows.Clear();
        if (pasteBox != null)
        {
            if (pasteBox.Parent is Border oldPaste) oldPaste.Child = null;
            pasteBox.Foreground = look.TextBrush;
            pasteBox.CaretBrush = look.TextBrush;
            pasteBox.Background = look.HoverBrush;
            pasteBox.FontFamily = look.Font;
            pasteBox.BorderThickness = new Thickness(0);
            pasteBox.Padding = new Thickness(10, 8, 10, 8);
            list.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(8)), ClipToBounds = true, Child = pasteBox });
        }
        else
        {
            for (int i = 0; i < lines.Count; i++) list.Children.Add(Row(i));
        }

        // ---- the foot: unsaved changes asked, or saving
        bottom.Children.Clear();
        WrapPanel foot = new();
        if (asking)
        {
            foot.Children.Add(Label(L("sync.edit_unsaved")));
            foot.Children.Add(Button(L("eq.save"), Save, main: true));
            foot.Children.Add(Button(L("sync.discard"), Close));
            foot.Children.Add(Button(L(mode == Mode.Edit ? "lyrics_ed.keep_editing" : "sync.keep"), () => { asking = false; Build(); }));
        }
        else if (pasteBox == null)
        {
            if (host.LyricsCanEmbed)
            {
                foot.Children.Add(Label(L("lyrics_ed.save_as")));
                Border pick = Button(host.Loc["lyr.save_" + (saveAs is "embed" or "both" ? saveAs : "lrc")] + "  ▾", null);
                pick.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    DeskMenu.Show(pick, look, new[] { "lrc", "embed", "both" }.Select(m => new DeskMenu.Item(
                        host.Loc["lyr.save_" + m] + (m == saveAs ? "  ✓" : ""), () => { saveAs = m; Build(); })).ToList());
                };
                foot.Children.Add(pick);
            }
            foot.Children.Add(Button(L("eq.save") + "  (Ctrl+S)", Save, main: true));
            if (hadWords && mode == Mode.Edit) foot.Children.Add(Label(L("sync.word_timing_lost")));
        }
        bottom.Children.Add(foot);
        Refresh();
        if (lineBox == null && shiftBox == null && pasteBox == null) RefocusSoon();
    }

    private FrameworkElement Row(int i)
    {
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock time = new() { FontSize = 13, FontFamily = look.Font, VerticalAlignment = VerticalAlignment.Center };
        TextBlock text = new() { FontSize = 15, FontFamily = look.Font, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        SetColumn(text, 1);
        g.Children.Add(time);
        g.Children.Add(text);
        Border row = new() { Child = g, Padding = new Thickness(10, 5, 10, 5), CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        if (mode == Mode.Edit && lineBox != null && i == sel)
        {
            // the line's text being typed (Enter keeps it, Esc leaves it as it was)
            (lineBox.Parent as Panel)?.Children.Remove(lineBox);
            lineBox.FontSize = 15;
            lineBox.FontFamily = look.Font;
            lineBox.Foreground = look.TextBrush;
            lineBox.CaretBrush = look.TextBrush;
            lineBox.Background = look.HoverBrush;
            lineBox.BorderThickness = new Thickness(0);
            lineBox.Padding = new Thickness(6, 3, 6, 3);
            text.Visibility = Visibility.Collapsed;
            SetColumn(lineBox, 1);
            g.Children.Add(lineBox);
        }
        int at = i;
        row.MouseLeftButtonDown += (_, e) =>
        {
            // syncing: a click on a line makes it the one waiting for its mark (the song goes back to the line before it)
            if (mode != Mode.Edit)
            {
                if (started && pasteBox == null) { GoToLine(at); e.Handled = true; }
                return;
            }
            if (lineBox != null && at != sel) CommitLine();
            sel = at;
            if (e.ClickCount == 2) EditText();
            else Refresh();
            e.Handled = true;
        };
        rows.Add((row, time, text));
        return row;
    }

    /// <summary>The lines' times and marks, the chosen or waiting line, the line playing (10 times a second too).</summary>
    private void Refresh()
    {
        double now = host.PositionMs;
        int playing = -1;
        if (mode == Mode.Edit)
            for (int i = 0; i < times.Count; i++)
                if (times[i] >= 0 && times[i] <= now) playing = i;
        for (int i = 0; i < rows.Count && i < lines.Count; i++)
        {
            (Border row, TextBlock time, TextBlock text) = rows[i];
            bool chosen = mode == Mode.Edit ? i == sel : started && i == index;
            time.Text = times[i] >= 0 ? Clock(times[i]) : "—";
            time.Foreground = times[i] >= 0 ? look.SecondaryBrush : look.DimBrush;
            text.Text = lines[i].Length > 0 ? lines[i] : "· " + L("sync.blank_line") + " ·";
            text.FontStyle = lines[i].Length > 0 ? FontStyles.Normal : FontStyles.Italic;
            text.Foreground = chosen || i == playing ? look.AccentBrush : lines[i].Length == 0 || (mode != Mode.Edit && times[i] < 0 && i > index) ? look.DimBrush : look.TextBrush;
            text.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
            row.Background = chosen ? look.HoverBrush : Brushes.Transparent;
        }
        clock.Text = Clock(now) + (host.DurationMs > 0 ? " / " + Clock(host.DurationMs) : "");
        seekFill.Width = host.DurationMs > 0 && seekTrack.ActualWidth > 0
            ? Math.Clamp(now / host.DurationMs, 0, 1) * seekTrack.ActualWidth
            : 0;
        note.Foreground = trackGone ? look.AccentBrush : look.DimBrush;
        note.Text = trackGone ? L("lyrics_ed.track_changed")
            : pasteBox != null ? L("lyrics_ed.paste_intro")
            : mode == Mode.Edit ? L("lyrics_ed.edit_intro")
            : !started ? L("lyrics_ed.sync_intro")
            : index >= lines.Count ? L("lyrics_ed.all_marked")
            : host.Loc.Format("sync.progress", index + 1, lines.Count);
    }

    private void Tick()
    {
        if (!IsOpen) return;
        if (!trackGone && host.CurrentTrack?.Url != url)
        {
            // another song: no more marking (what's done can still be saved)
            trackGone = true;
            Build();
        }
        Refresh();
        // the line waiting (sync) or chosen (edit) brought into sight when it changes — not every moment: scrolling away
        // to look at other lines stays where it was scrolled to
        int keep = mode == Mode.Edit ? sel : index;
        if (keep == followed) return;
        followed = keep;
        if (keep >= 0 && keep < rows.Count && lineBox == null) KeepInSight(rows[keep].Row);
    }

    private int followed = -1;   // (the line last brought into sight)

    private void KeepInSight(FrameworkElement row)
    {
        try
        {
            Point p = row.TransformToAncestor(list).Transform(new Point(0, 0));
            double want = p.Y - scroll.ViewportHeight * 0.4;
            if (Math.Abs(want - scroll.VerticalOffset) > row.ActualHeight * 2) scroll.ScrollToVerticalOffset(Math.Max(0, want));
        }
        catch
        {
            // (not laid out yet)
        }
    }

    // ================================================================ keys

    /// <summary>A key the window got while the editor didn't have the focus.</summary>
    public void TakeKey(KeyEventArgs e)
    {
        OnKey(this, e);
        RefocusSoon();
    }

    /// <summary>The keyboard back to the editor (after a text box went away), unless a text box of its own is being typed in.</summary>
    private void RefocusSoon() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (!IsOpen) return;
        if (Keyboard.FocusedElement is TextBox tb && tb.IsVisible && IsAncestorOf(tb)) return;
        Keyboard.Focus(this);
    }), DispatcherPriority.Input);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!IsOpen) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.S && ctrl) { if (pasteBox == null) Save(); e.Handled = true; return; }
        if (e.Key == Key.Escape)
        {
            if (lineBox != null) { lineBox = null; Build(); RefocusSoon(); }
            else if (shiftBox != null) { shiftBox = null; Build(); }
            else TryClose();
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBox) return;   // (typing: the keys are the text's)
        if (trackGone) return;
        bool used = true;
        if (mode == Mode.Edit)
        {
            switch (e.Key)
            {
                case Key.Up: Select(sel - 1); break;
                case Key.Down: Select(sel + 1); break;
                case Key.Left: Nudge(shift ? -1000 : -100); break;
                case Key.Right: Nudge(shift ? 1000 : 100); break;
                case Key.Enter: Audition(); break;
                case Key.M: MarkNow(); break;
                case Key.F2: EditText(); break;
                case Key.Insert: InsertAfter("", edit: true); break;
                case Key.Delete: DeleteLine(); break;
                case Key.P: PlayPause(); break;
                default: used = false; break;
            }
        }
        else if (pasteBox == null)
        {
            switch (e.Key)
            {
                case Key.Space: case Key.Enter: if (started) Stamp(); else Start(); break;
                case Key.B: if (started) InsertBlank(); break;
                case Key.Up: if (started) GoToLine(index - 1); break;
                case Key.Down: if (started) GoToLine(index + 1); break;
                case Key.Back: if (started) Undo(); break;
                case Key.Left: SeekBy(-5000); break;
                case Key.Right: SeekBy(5000); break;
                case Key.Delete: if (started) DeleteCurrentLine(); break;
                case Key.P: PlayPause(); break;
                default: used = false; break;
            }
        }
        else used = false;
        if (used) e.Handled = true;
    }

    // ================================================================ syncing (and re-syncing)

    /// <summary>A lyrics file from the computer (.lrc, .txt, .srt): with times, edited as they are; without, to be synced.</summary>
    private void OpenFile()
    {
        Microsoft.Win32.OpenFileDialog pick = new() { Filter = L("lyrics_ed.file_filter") + "|*.lrc;*.txt;*.srt;*.vtt|*.*|*.*" };
        if (pick.ShowDialog() != true) return;
        string text;
        try { text = System.IO.File.ReadAllText(pick.FileName); }
        catch (Exception ex)
        {
            host.ShowToast(ex.Message);
            return;
        }
        HtpcPlayer.Lyrics.LyricsDoc doc = HtpcPlayer.Lyrics.LyricsParser.Parse(text);
        if (doc.Lines.Count == 0) { host.ShowToast(L("lyrics_ed.file_empty")); return; }
        pasteBox = null;
        if (doc.IsSynced)
        {
            mode = Mode.Edit;
            lines = doc.Lines.Select(l => l.Text.Trim()).ToList();
            times = doc.Lines.Select(l => Math.Max(0, l.TimeMs)).ToList();
        }
        else
        {
            mode = Mode.Sync;
            started = false;
            lines = doc.Lines.Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
            times = Enumerable.Repeat(-1.0, lines.Count).ToList();
        }
        originalLines = lines.ToList();
        index = sel = 0;
        dirty = true;
        Build();
        Focus();
    }

    private void UsePasted()
    {
        if (pasteBox == null) return;
        lines = pasteBox.Text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return;
        times = Enumerable.Repeat(-1.0, lines.Count).ToList();
        originalLines = lines.ToList();
        pasteBox = null;
        Build();
        Focus();
    }

    private void Start()
    {
        host.SeekTo(0);
        if (!host.IsPlaying) host.TogglePlayPause();
        started = true;
        index = 0;
        Build();
        Focus();
    }

    private double NowStamp()
    {
        double t = Math.Max(0, host.PositionMs - C.LyricsSyncOffsetMs);
        if (index > 0 && times[index - 1] >= 0 && t <= times[index - 1]) t = times[index - 1] + 50;
        return t;
    }

    private void Stamp()
    {
        if (index >= lines.Count)
        {
            host.ShowToast(L("sync.all_marked"));
            return;
        }
        times[index] = NowStamp();
        index++;
        lastDeleted = null;
        dirty = true;
        Refresh();
    }

    /// <summary>Syncing: line <paramref name="i"/> waits for its mark now (↑ ↓ or a click). Its time is kept until it's
    /// marked again; the song goes to a moment before it, so it can be marked as it's sung.</summary>
    private void GoToLine(int i)
    {
        if (lines.Count == 0) return;
        index = Math.Clamp(i, 0, lines.Count);
        double back = index > 0 && times[index - 1] >= 0 ? times[index - 1]
            : index < times.Count && times[index] >= 0 ? Math.Max(0, times[index] - 2000) : -1;
        if (back >= 0) host.SeekTo(back);
        lastDeleted = null;
        Refresh();
        if (index < rows.Count) KeepInSight(rows[index].Row);
    }

    private void InsertBlank()
    {
        lines.Insert(index, "");
        times.Insert(index, NowStamp());
        index++;
        dirty = true;
        Build();
    }

    private void DeleteCurrentLine()
    {
        if (index >= lines.Count) return;
        lastDeleted = (index, lines[index], times[index]);
        lines.RemoveAt(index);
        times.RemoveAt(index);
        dirty = true;
        Build();
        host.ShowToast(L("lyrics_ed.line_deleted"));
    }

    private void Undo()
    {
        if (lastDeleted is (int at, string text, double time) && at == index)
        {
            lines.Insert(at, text);
            times.Insert(at, time);
            lastDeleted = null;
            Build();
            return;
        }
        if (index == 0) return;
        index--;
        if (lines[index].Length == 0)
        {
            lines.RemoveAt(index);
            times.RemoveAt(index);
        }
        else times[index] = -1;
        double back = index > 0 && times[index - 1] >= 0 ? Math.Max(0, times[index - 1] - 1500) : 0;
        host.SeekTo(back);
        Build();
    }

    private void Redo()
    {
        lines = originalLines.ToList();
        times = Enumerable.Repeat(-1.0, lines.Count).ToList();
        index = 0;
        started = false;
        dirty = false;
        lastDeleted = null;
        Build();
    }

    private void SeekBy(double ms) =>
        host.SeekTo(Math.Clamp(host.PositionMs + ms, 0, host.DurationMs > 0 ? host.DurationMs : double.MaxValue));

    private void PlayPause()
    {
        host.TogglePlayPause();
        Dispatcher.BeginInvoke(new Action(Build), DispatcherPriority.Background);
    }

    // ================================================================ editing synced lyrics

    private void Select(int i)
    {
        if (lines.Count == 0) return;
        if (lineBox != null) CommitLine();
        sel = Math.Clamp(i, 0, lines.Count - 1);
        Refresh();
        KeepInSight(rows[sel].Row);
    }

    private void Audition()
    {
        if (sel >= times.Count) return;
        // the line itself, with a short run-up — never back into the line before it (a second and a half of run-up landed
        // three lines earlier where the lines come quickly)
        double before = sel > 0 && times[sel - 1] >= 0 ? times[sel - 1] : 0;
        double lead = Math.Clamp(times[sel] - before - 250, 0, 1200);
        host.SeekTo(Math.Max(0, times[sel] - lead));
        if (!host.IsPlaying) host.TogglePlayPause();
    }

    private void Nudge(double ms)
    {
        if (sel >= times.Count) return;
        times[sel] = Math.Max(0, times[sel] + ms);
        Changed();
    }

    private void MarkNow()
    {
        if (sel >= times.Count) return;
        times[sel] = Math.Max(0, host.PositionMs - C.LyricsSyncOffsetMs);
        Changed();
    }

    /// <summary>The lines kept in time order (the chosen one followed).</summary>
    private void Changed(bool rebuild = false)
    {
        dirty = true;
        int[] order = Enumerable.Range(0, lines.Count).OrderBy(i => times[i]).ThenBy(i => i).ToArray();
        if (!order.SequenceEqual(Enumerable.Range(0, lines.Count)))
        {
            int newSel = Array.IndexOf(order, sel);
            lines = order.Select(i => lines[i]).ToList();
            times = order.Select(i => times[i]).ToList();
            sel = Math.Max(0, newSel);
            rebuild = true;
        }
        if (rebuild) Build();
        else Refresh();
    }

    private void EditText()
    {
        if (sel >= lines.Count) return;
        lineBox = new TextBox { Text = lines[sel] };
        lineBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitLine(); e.Handled = true; }
        };
        Build();
        Dispatcher.BeginInvoke(new Action(() => { lineBox?.Focus(); lineBox?.SelectAll(); }), DispatcherPriority.Input);
    }

    private void CommitLine()
    {
        if (lineBox == null) return;
        string text = lineBox.Text.Trim();
        lineBox = null;
        if (sel < lines.Count && text != lines[sel])
        {
            lines[sel] = text;   // (empty: a blank line)
            dirty = true;
        }
        Build();
        RefocusSoon();
    }

    private void InsertAfter(string text, bool edit)
    {
        if (lines.Count == 0)
        {
            lines.Add(text);
            times.Add(Math.Max(0, host.PositionMs));
            sel = 0;
        }
        else
        {
            double next = sel + 1 < times.Count ? times[sel + 1] : times[sel] + 4000;
            lines.Insert(sel + 1, text);
            times.Insert(sel + 1, (times[sel] + next) / 2);
            sel++;
        }
        dirty = true;
        if (edit) EditText();
        else Build();
    }

    private void DeleteLine()
    {
        if (sel >= lines.Count) return;
        lines.RemoveAt(sel);
        times.RemoveAt(sel);
        sel = Math.Clamp(sel, 0, Math.Max(0, lines.Count - 1));
        dirty = true;
        Build();
    }

    private void AskShift(bool all)
    {
        shiftAll = all;
        shiftBox = new TextBox { MinWidth = 120 };
        shiftBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { ApplyShift(); e.Handled = true; }
        };
        Build();
        Dispatcher.BeginInvoke(new Action(() => shiftBox?.Focus()), DispatcherPriority.Input);
    }

    private FrameworkElement ShiftRow()
    {
        WrapPanel row = new() { Margin = new Thickness(0, 0, 0, 8) };
        TextBox box = shiftBox!;
        if (box.Parent is Border oldShift) oldShift.Child = null;
        box.FontSize = 13.5;
        box.FontFamily = look.Font;
        box.Foreground = look.TextBrush;
        box.CaretBrush = look.TextBrush;
        box.Background = look.HoverBrush;
        box.BorderThickness = new Thickness(0);
        box.Padding = new Thickness(8, 6, 8, 6);
        row.Children.Add(Label(L(shiftAll ? "sync.shift_all" : "sync.shift_from_here") + " — " + L("sync.shift_prompt")));
        row.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, ClipToBounds = true, Margin = new Thickness(0, 0, 8, 0) });
        row.Children.Add(Button("OK", ApplyShift, main: true));
        return row;
    }

    private void ApplyShift()
    {
        if (shiftBox == null) return;
        string t = shiftBox.Text.Trim().Replace(',', '.').Replace("s", "", StringComparison.OrdinalIgnoreCase).Replace('−', '-');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) || Math.Abs(seconds) >= 3600)
        {
            host.ShowToast(L("sync.shift_bad"));
            return;
        }
        shiftBox = null;
        for (int i = shiftAll ? 0 : sel; i < times.Count; i++)
            if (times[i] >= 0) times[i] = Math.Max(0, times[i] + seconds * 1000);
        Changed(rebuild: true);
        Focus();
    }

    // ================================================================ saving

    private void Save()
    {
        if (lineBox != null) CommitLine();
        if (!times.Any(t => t >= 0))
        {
            host.ShowToast(L("sync.nothing_marked"));
            return;
        }
        StringBuilder sb = new();
        if (trackTitle.Length > 0) sb.AppendLine($"[ti:{trackTitle}]");
        if (artist.Length > 0) sb.AppendLine($"[ar:{artist}]");
        if (album.Length > 0) sb.AppendLine($"[al:{album}]");
        sb.AppendLine("[by:Lyra]");
        for (int i = 0; i < lines.Count; i++)
        {
            if (times[i] < 0) continue;   // (not marked: left out)
            sb.AppendLine(LrcTime(times[i]) + lines[i]);
        }
        if (saveAs != C.LyricsSaveAs && host.LyricsCanEmbed)
        {
            C.LyricsSaveAs = saveAs;   // (the choice is kept for next time)
            host.SaveConfig();
        }
        host.SaveLyricsText(url, sb.ToString().TrimEnd(), saveAs, () =>
        {
            dirty = false;
            asking = false;
            Close();
        });
    }

    private static string LrcTime(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(ms);
        return $"[{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}]";
    }

    private static string Clock(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
    }

    // ================================================================ parts

    private static TextBox? FindTextBox(DependencyObject d)
    {
        for (DependencyObject? x = d; x != null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is TextBox tb) return tb;
        return null;
    }

    private TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        TextWrapping = TextWrapping.Wrap, MaxWidth = 560,
    };

    private Border Button(string text, Action? run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)),
            Padding = new Thickness(11, 5, 11, 5),
            Margin = new Thickness(0, 2, 6, 2),
            Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock
            {
                Text = text, FontSize = 12.5, FontFamily = look.Font,
                Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
            },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        if (run != null) b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }
}
