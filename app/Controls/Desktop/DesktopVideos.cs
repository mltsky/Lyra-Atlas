using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcVideo;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's Videos tab.
/// Browsing: the video library's kinds as tabs, the posters in a grid. The top bar's search filters them. A show is one
/// poster (its episodes inside), a set (two discs of one DVD, videos joined in the TV mode) one poster too, and "By artist"
/// groups the music videos, live shows and DVDs by their artist (a poster per artist, its videos inside).
/// Watching: the picture fills the tab, its controls over it at the bottom (they fade away while it plays and the mouse
/// rests). Space pauses, ← → move 10 seconds, F or a double click is full screen (here, not the TV window), Esc goes back.
/// A disc's menu: the arrows and Enter (or the pad on screen) choose in it.
/// </summary>
public sealed class DesktopVideos : Grid
{
    private readonly IDesktopHost host;
    private DesktopLook look;

    // browsing
    private readonly Grid browse = new();
    private readonly WrapPanel kinds = new() { Margin = new Thickness(24, 14, 24, 4) };
    private readonly Border groupChip = new() { Padding = new Thickness(10, 5, 12, 5), Margin = new Thickness(0, 14, 24, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border theaterChip = new() { Padding = new Thickness(10, 5, 12, 5), Margin = new Thickness(0, 14, 8, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock heading = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(24, 4, 24, 6) };
    private readonly WrapPanel grid = new() { Margin = new Thickness(18, 4, 18, 24) };
    private readonly DeskScrollViewer gridScroll = new();
    private string kind = "all";
    private string query = "";
    private (string Kind, string Key)? inside;   // a show's episodes, a set's videos, an artist's videos

    // watching
    private readonly Grid watch = new() { Visibility = Visibility.Collapsed, Background = Brushes.Black, ClipToBounds = true };
    private readonly Border pictureHost = new();
    private readonly Grid controls = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border topShade = new() { VerticalAlignment = VerticalAlignment.Top, Height = 90, IsHitTestVisible = false };
    private readonly TextBlock watchTitle = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(28, 20, 28, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
    private readonly TextBlock watchSub = new() { FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), Margin = new Thickness(28, 46, 28, 0), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly ThinSlider seek = new();
    private readonly TextBlock time = new() { FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromArgb(0xD0, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly Border playCircle = new() { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Cursor = Cursors.Hand, Margin = new Thickness(10, 0, 10, 0) };
    private readonly ContentControl playIcon = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DeskButton fullButton;
    private readonly Grid discPad = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 30, 40) };
    private readonly UIElement[] overlays;
    private FrameworkElement? picture;
    private VideoItem? watching;
    private string shownPlayKind = "";
    private DateTime lastMove = DateTime.UtcNow;
    private bool overlaysShown = true;
    private Point lastMouse;

    // full screen: the picture and its controls move into a window of their own over the whole screen
    private Window? fullWindow;

    /// <summary>The window's playback bar is shown (it has the video's buttons): the controls over the picture then
    /// only come in full screen.</summary>
    public bool BarShown { get; set; } = true;
    private readonly DeskButton chapterBack, chapterNext;
    private HtpcVideo.Ui.OverlayMenu? playerMenu;   // the player's menu, shown over the picture while open
    private int marksTick;

    public DesktopVideos(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;

        // ---- browsing
        browse.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        browse.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        browse.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        DockPanel top = new();
        DockPanel.SetDock(groupChip, Dock.Right);
        top.Children.Add(groupChip);
        DockPanel.SetDock(theaterChip, Dock.Right);
        top.Children.Add(theaterChip);
        theaterChip.MouseLeftButtonUp += (_, _) =>
        {
            host.Config.DesktopTheater = !host.Config.DesktopTheater;
            host.SaveConfig();
            Fill();
        };
        top.Children.Add(kinds);
        groupChip.MouseLeftButtonUp += (_, _) =>
        {
            host.Config.DesktopVideosByArtist = !host.Config.DesktopVideosByArtist;
            host.SaveConfig();
            inside = null;
            Fill();
        };
        browse.Children.Add(top);
        Grid.SetRow(heading, 1);
        browse.Children.Add(heading);
        gridScroll.Content = grid;
        Grid.SetRow(gridScroll, 2);
        browse.Children.Add(gridScroll);
        Children.Add(browse);

        // ---- watching: the picture, the title over it at the top, the controls over it at the bottom
        watch.Children.Add(pictureHost);
        pictureHost.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) ToggleFullScreen();
            else if (host.VideoInDiscMenu) host.VideoNavigate(0);
            else host.VideoPlayPause();
            e.Handled = true;
        };
        topShade.Background = new LinearGradientBrush(Color.FromArgb(0xA0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90);
        watch.Children.Add(topShade);
        watch.Children.Add(watchTitle);
        watch.Children.Add(watchSub);

        Brush white = Brushes.White;
        controls.Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xC8, 0, 0, 0), 90);
        controls.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        controls.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        controls.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        seek.Margin = new Thickness(24, 0, 24, 2);
        Grid.SetRow(seek, 1);
        controls.Children.Add(seek);
        seek.Changed += (v, final) =>
        {
            if (final && host.VideoLengthMs > 0) host.VideoSeek((long)(v * host.VideoLengthMs));
        };

        DockPanel buttons = new() { Margin = new Thickness(18, 2, 18, 14) };
        DeskButton back = new("back", 18, white, tooltip: host.Loc["desktop.videos_back_list"]);
        back.Click += ShowBrowse;
        DeskButton backTen = new("back10", 20, white, tooltip: "−10 s");
        backTen.Click += () => host.VideoSeek(Math.Max(0, host.VideoTimeMs - 10_000));
        playCircle.Child = playIcon;
        playCircle.MouseLeftButtonUp += (_, e) => { host.VideoPlayPause(); e.Handled = true; };
        playCircle.MouseEnter += (_, _) => playCircle.Opacity = 0.88;
        playCircle.MouseLeave += (_, _) => playCircle.Opacity = 1;
        DeskButton forwardTen = new("fwd10", 20, white, tooltip: "+10 s");
        forwardTen.Click += () => host.VideoSeek(host.VideoTimeMs + 10_000);
        chapterBack = new DeskButton("prev", 18, white, tooltip: host.Loc["desktop.chapter_prev"]) { Visibility = Visibility.Collapsed };
        chapterBack.Click += () => host.VideoChapter(-1);
        chapterNext = new DeskButton("next", 18, white, tooltip: host.Loc["desktop.chapter_next"]) { Visibility = Visibility.Collapsed };
        chapterNext.Click += () => host.VideoChapter(1);
        DeskButton stop = new("stop", 15, white, tooltip: host.Loc["desktop.stop"]);
        stop.Click += () =>
        {
            ExitFullScreen();
            host.VideoStop();
            ShowBrowse();
        };
        fullButton = new DeskButton("fullscreen", 18, white, tooltip: host.Loc["desktop.video_full"]);
        fullButton.Click += ToggleFullScreen;
        DeskButton options = new("settings", 17, white, tooltip: host.Loc["desktop.video_options"]);
        options.Click += OpenOptions;

        StackPanel left = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(back);
        left.Children.Add(time);
        DockPanel.SetDock(left, Dock.Left);
        buttons.Children.Add(left);
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(stop);
        right.Children.Add(options);
        right.Children.Add(fullButton);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        StackPanel middle = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(chapterBack);
        middle.Children.Add(backTen);
        middle.Children.Add(playCircle);
        middle.Children.Add(forwardTen);
        middle.Children.Add(chapterNext);
        buttons.Children.Add(middle);
        Grid.SetRow(buttons, 2);
        controls.Children.Add(buttons);
        watch.Children.Add(controls);

        BuildDiscPad(white);
        watch.Children.Add(discPad);
        overlays = new UIElement[] { controls, topShade, watchTitle, watchSub };

        // the mouse moving shows the controls; resting while it plays, they (and the pointer) fade away
        watch.MouseMove += (_, e) =>
        {
            Point p = e.GetPosition(watch);
            if ((p - lastMouse).Length < 2) return;
            lastMouse = p;
            lastMove = DateTime.UtcNow;
            ShowOverlays(true);
        };
        watch.MouseLeave += (_, _) => lastMove = DateTime.MinValue;
        Children.Add(watch);

        Restyle(look);
    }

    /// <summary>The disc's menu pad: the arrows, Enter in the middle, and the title menu.</summary>
    private void BuildDiscPad(Brush white)
    {
        Border Pad(string icon, uint direction, int row, int column)
        {
            Border b = new()
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x10, 0x14)),
                Child = DesktopIcons.Make(icon, icon == "dot" ? 12 : 20, white), Margin = new Thickness(3),
            };
            b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x30, 0x30, 0x38));
            b.MouseLeave += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x10, 0x14));
            b.MouseLeftButtonUp += (_, e) => { host.VideoNavigate(direction); e.Handled = true; };
            Grid.SetRow(b, row);
            Grid.SetColumn(b, column);
            return b;
        }
        for (int i = 0; i < 3; i++)
        {
            discPad.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            discPad.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        discPad.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        discPad.Children.Add(Pad("up", 1, 0, 1));
        discPad.Children.Add(Pad("back", 3, 1, 0));
        discPad.Children.Add(Pad("dot", 0, 1, 1));
        discPad.Children.Add(Pad("right", 4, 1, 2));
        discPad.Children.Add(Pad("down", 2, 2, 1));
        Border title = new()
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 10, 0, 0), Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x10, 0x14)), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = host.Loc["desktop.disc_menu"], FontSize = 12, Foreground = white },
        };
        title.MouseLeftButtonUp += (_, e) => { host.VideoNavigate(5); e.Handled = true; };
        Grid.SetRow(title, 3);
        Grid.SetColumnSpan(title, 3);
        discPad.Children.Add(title);
    }

    /// <summary>The top bar's search, while this tab is shown.</summary>
    public void SetQuery(string text)
    {
        if (query == text) return;
        query = text;
        if (query.Length > 0) inside = null;
        if (watch.Visibility == Visibility.Visible && query.Length > 0) ShowBrowse();
        else Fill();
    }

    /// <summary>The player's own menu over the picture (as in the TV mode): chapters, their names, parts, audio,
    /// subtitles, the picture's shape, the speed...</summary>
    /// <summary>The control panel's video options button, which the options menu opens over.</summary>
    public Func<FrameworkElement?>? MenuAnchor { get; set; }

    public void OpenOptions()
    {
        if (playerMenu != null || watch.Visibility != Visibility.Visible) return;
        if (host.OpenVideoOptions() is not HtpcVideo.Ui.OverlayMenu menu) return;
        // drawn like the desktop mode's own menus: small, at the bottom right, in the window's look
        menu.Compact = true;
        Color Of(Brush b, Color fallback) => b is SolidColorBrush sb ? sb.Color : fallback;
        Color divider = Of(look.DividerBrush, Color.FromArgb(0x30, 255, 255, 255));
        menu.SetStyle(new HtpcVideo.Ui.VideoStyle
        {
            Text = look.TextBrush, Secondary = look.SecondaryBrush, Dim = look.DimBrush,
            Accent = Of(look.AccentBrush, Color.FromRgb(0x3A, 0x8D, 0xFF)),
            Panel = look.Light ? Color.FromArgb(0xF6, 0xF7, 0xF7, 0xF9) : Color.FromArgb(0xF4, 0x1B, 0x1B, 0x21),
            PanelStroke = Color.FromArgb(0x40, divider.R, divider.G, divider.B),
            PanelRadius = DesktopLook.R(12), RowRadius = DesktopLook.R(6), CardOpacity = 0.97,
            Font = look.Font, TitleFont = look.TitleFont,
        });
        // the frosted glass of the desktop mode's other menus (Settings › Look › blur; without it, their plain tint)
        // (what's behind it is the video's picture: the menu itself isn't in it, so the glass never shows the menu)
        menu.SetBackdrop(new DeskGlass(pictureHost, menu.Card, look, DesktopLook.R(12), 22));
        playerMenu = menu;
        Panel.SetZIndex(menu, 50);
        watch.Children.Add(menu);
        // over its button on the control panel, a little above it, where the chapters open too
        if (MenuAnchor?.Invoke() is FrameworkElement anchor && anchor.IsVisible && watch.ActualWidth > 0)
        {
            try
            {
                Point p = anchor.TranslatePoint(new Point(anchor.ActualWidth, 0), watch);
                double right = Math.Clamp(watch.ActualWidth - p.X - 6, 8, Math.Max(8, watch.ActualWidth - 200));
                double bottom = Math.Clamp(watch.ActualHeight - p.Y + 18, 12, Math.Max(12, watch.ActualHeight - 120));
                menu.PlaceCompact(new Thickness(0, 0, right, bottom));
            }
            catch (InvalidOperationException)
            {
                // (not in the same window: the usual place)
            }
        }
        lastMove = DateTime.UtcNow;
        menu.Closed += OnPlayerMenuClosed;
        Focus();
    }

    private void OnPlayerMenuClosed()
    {
        if (playerMenu is not { } menu) return;
        menu.Closed -= OnPlayerMenuClosed;
        // (after its fade) back to the player
        DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(220) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            if (menu.IsOpen) return;
            watch.Children.Remove(menu);
            playerMenu = null;
            host.ReturnVideoOptions();
        };
        later.Start();
    }

    /// <summary>A name to type, in a small card over the picture (Enter keeps it, Esc leaves it as it was).</summary>
    public void AskText(string title, string initial, Action<string> accept)
    {
        TextBox box = new()
        {
            Text = initial, FontSize = 15, FontFamily = look.Font, Padding = new Thickness(8, 6, 8, 6), MinWidth = 380,
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(0),
            CaretBrush = Brushes.White,
        };
        StackPanel content = new() { Margin = new Thickness(22, 18, 22, 18) };
        content.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 10) });
        content.Children.Add(box);
        content.Children.Add(new TextBlock { Text = host.Loc["desktop.text_hint"], FontSize = 11.5, FontFamily = look.Font, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), Margin = new Thickness(0, 8, 0, 0) });
        Border card = new()
        {
            Child = content, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x16, 0x16, 0x1A)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        Panel.SetZIndex(card, 60);
        Panel host1 = fullWindow?.Content as Panel ?? watch;
        host1.Children.Add(card);
        void Done(bool keep)
        {
            host1.Children.Remove(card);
            if (keep) accept(box.Text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Done(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Done(false); e.Handled = true; }
        };
        Dispatcher.BeginInvoke(new Action(() => { box.Focus(); box.SelectAll(); }), DispatcherPriority.Input);
    }

    /// <summary>A key while the tab is shown (the window passes them): true when it was used.</summary>
    public bool HandleKey(Key key)
    {
        if (watch.Visibility != Visibility.Visible)
        {
            // browsing: Esc (or Backspace) goes back a level (out of an artist, a show, a set)
            if ((key == Key.Escape || key == Key.Back) && inside != null)
            {
                inside = null;
                Fill();
                return true;
            }
            return false;
        }
        if (playerMenu != null && host.VideoMenuOpen)
        {
            HtpcVideo.Ui.VCmd? cmd = key switch
            {
                Key.Up => HtpcVideo.Ui.VCmd.Up,
                Key.Down => HtpcVideo.Ui.VCmd.Down,
                Key.Left => HtpcVideo.Ui.VCmd.Left,
                Key.Right => HtpcVideo.Ui.VCmd.Right,
                Key.Enter or Key.Space => HtpcVideo.Ui.VCmd.Accept,
                Key.Escape or Key.Back => HtpcVideo.Ui.VCmd.Back,
                Key.PageUp => HtpcVideo.Ui.VCmd.PageUp,
                Key.PageDown => HtpcVideo.Ui.VCmd.PageDown,
                _ => null,
            };
            if (cmd is HtpcVideo.Ui.VCmd c) host.VideoMenuCommand(c);
            return true;
        }
        if (key == Key.O || key == Key.Apps) { OpenOptions(); return true; }
        lastMove = DateTime.UtcNow;
        ShowOverlays(true);
        if (host.VideoInDiscMenu)
        {
            switch (key)
            {
                case Key.Up: host.VideoNavigate(1); return true;
                case Key.Down: host.VideoNavigate(2); return true;
                case Key.Left: host.VideoNavigate(3); return true;
                case Key.Right: host.VideoNavigate(4); return true;
                case Key.Enter: host.VideoNavigate(0); return true;
            }
        }
        switch (key)
        {
            case Key.Space: host.VideoPlayPause(); return true;
            case Key.Left: host.VideoSeek(Math.Max(0, host.VideoTimeMs - 10_000)); return true;
            case Key.Right: host.VideoSeek(host.VideoTimeMs + 10_000); return true;
            case Key.Escape:
                if (fullWindow != null) ExitFullScreen();
                else ShowBrowse();
                return true;
            case Key.F:
            case Key.F11: ToggleFullScreen(); return true;
        }
        return false;
    }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        heading.Foreground = look.TextBrush;
        heading.FontFamily = look.TitleFont;
        gridScroll.BarBrush = look.SecondaryBrush;
        seek.SetLook(new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), look.AccentBrush, Brushes.White);
        playCircle.Background = look.AccentBrush;
        watchTitle.FontFamily = look.TitleFont;
        watchSub.FontFamily = look.Font;
        time.FontFamily = look.Font;
        shownPlayKind = "";
        if (IsVisible) Fill();
    }

    // ================================================================ shown / hidden (the tab)

    /// <summary>The tab is shown: the videos (or the one playing, its picture back here).</summary>
    public void Shown()
    {
        released = false;
        if (host.PlayingVideo is VideoItem now) Watch(now);
        else ShowBrowse();
    }

    /// <summary>The tab is left: the picture goes back to the player (the video keeps playing, its sound on).</summary>
    public void Hidden()
    {
        if (fullWindow != null) return;   // (full screen: it stays there)
        if (playerMenu != null)
        {
            playerMenu.Closed -= OnPlayerMenuClosed;
            watch.Children.Remove(playerMenu);
            playerMenu = null;
            host.ReturnVideoOptions();
        }
        if (picture != null)
        {
            pictureHost.Child = null;
            picture = null;
            host.ReturnVideoPicture();
        }
    }

    /// <summary>The video itself is on screen (not the list of videos, with one playing behind).</summary>
    public bool Watching => watch.Visibility == Visibility.Visible && !released && IsVisible;

    /// <summary>The window goes away (another mode): full screen ends, the picture goes back to the player.</summary>
    public void Release()
    {
        released = true;
        ExitFullScreen();
        Hidden();
    }

    private bool released;   // the window is going: no borrowing the picture again until it's shown

    private void ShowBrowse()
    {
        ExitFullScreen();
        Hidden();
        watch.Visibility = Visibility.Collapsed;
        browse.Visibility = Visibility.Visible;
        Mouse.OverrideCursor = null;
        Fill();
        Appear(browse);
    }

    private void Watch(VideoItem item)
    {
        bool fresh = watch.Visibility != Visibility.Visible;
        watching = item;
        browse.Visibility = Visibility.Collapsed;
        watch.Visibility = Visibility.Visible;
        watchTitle.Text = host.VideoTitle(item);
        watchSub.Text = item.Artist ?? item.Show ?? (item.Year is int y ? y.ToString() : "");
        lastMove = DateTime.UtcNow;
        ShowOverlays(true);
        if (fresh) Appear(watch);
        // the picture from the player (a moment after it opened)
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (watch.Visibility != Visibility.Visible) return;
            picture ??= host.BorrowVideoPicture();
            if (picture != null && !ReferenceEquals(pictureHost.Child, picture))
            {
                (picture.Parent as Panel)?.Children.Remove(picture);
                pictureHost.Child = picture;
            }
        }), DispatcherPriority.Background);
    }

    private static void Appear(FrameworkElement e)
    {
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>10 times a second while the tab is shown: the controls follow the video.</summary>
    public void Tick()
    {
        if (watch.Visibility != Visibility.Visible || released) return;
        if (host.PlayingVideo == null)
        {
            ShowBrowse();
            return;
        }
        if (picture == null) Watch(host.PlayingVideo);
        else if (host.VideoPictureIsNative != picture is System.Windows.Interop.HwndHost)
        {
            // the player changed what it draws in (a disc's menu began or ended): borrow the new one
            pictureHost.Child = null;
            picture = null;
            host.ReturnVideoPicture();
            Watch(host.PlayingVideo);
        }
        // VLC's own window covers whatever is drawn over it: the controls get their own room under it
        bool hwnd = picture is System.Windows.Interop.HwndHost;
        Thickness room = hwnd && controls.Visibility == Visibility.Visible ? new Thickness(0, 0, 0, controls.ActualHeight) : new Thickness(0);
        if (pictureHost.Margin != room) pictureHost.Margin = room;
        bool playing = host.VideoIsPlaying;
        string kindNow = playing ? "pause" : "play";
        if (kindNow != shownPlayKind)
        {
            shownPlayKind = kindNow;
            playIcon.Content = DesktopIcons.Make(kindNow, 22, Brushes.White);
        }
        long now = host.VideoTimeMs, length = host.VideoLengthMs;
        seek.Bold = true;
        if (++marksTick % 10 == 1) seek.SetMarks(host.VideoChapterMarks());   // (once a second)
        if (!seek.Dragging) seek.Value = length > 0 ? (double)now / length : 0;
        time.Text = Clock(now) + "  /  " + Clock(length);
        bool menu = host.VideoInDiscMenu;
        discPad.Visibility = menu ? Visibility.Visible : Visibility.Collapsed;
        // the controls over the picture: full screen, or without the window's bar (it has the video's buttons)
        Visibility own = fullWindow != null || !BarShown ? Visibility.Visible : Visibility.Collapsed;
        if (controls.Visibility != own) controls.Visibility = own;
        chapterBack.Visibility = chapterNext.Visibility = host.VideoHasChapters ? Visibility.Visible : Visibility.Collapsed;

        // resting while it plays (not in a disc's menu, nor over the controls): the controls fade away
        bool rest = playing && !menu && !controls.IsMouseOver && !seek.Dragging && DateTime.UtcNow - lastMove > TimeSpan.FromSeconds(2.5);
        if (rest == overlaysShown) ShowOverlays(!rest);
    }

    private void ShowOverlays(bool show)
    {
        if (show == overlaysShown) return;
        overlaysShown = show;
        foreach (UIElement e in overlays)
        {
            e.IsHitTestVisible = show && e == controls;
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, Motion.DeskMs(show ? 160 : 450)));
        }
        // the pointer hides with them (over the picture only)
        watch.Cursor = show ? null : Cursors.None;
    }

    private static string Clock(long ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    // ================================================================ full screen (in the desktop mode)

    public void ToggleFullScreen()
    {
        if (fullWindow != null) ExitFullScreen();
        else EnterFullScreen();
    }

    private void EnterFullScreen()
    {
        if (fullWindow != null || watch.Visibility != Visibility.Visible) return;
        Window? owner = Window.GetWindow(this);
        Children.Remove(watch);
        fullWindow = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Black, ShowInTaskbar = false,
            Owner = owner, Title = watchTitle.Text, Content = watch, Opacity = 0,
        };
        // the screen the desktop window is on
        if (owner != null)
        {
            fullWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            fullWindow.Left = owner.Left + 20;
            fullWindow.Top = owner.Top + 20;
        }
        fullWindow.SourceInitialized += (_, _) => fullWindow!.WindowState = WindowState.Maximized;
        fullWindow.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase && HandleKey(e.Key)) e.Handled = true;
            else (owner as DesktopWindow)?.ForwardKey(e);   // (the window's own keys too: the TV mode key, the search...)
        };
        fullWindow.Closed += (_, _) => { if (fullWindow != null) ExitFullScreen(); };
        fullButton.SetKind("fullscreen_exit", Brushes.White);
        fullWindow.Show();
        fullWindow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(220)));
        fullWindow.Activate();
    }

    private void ExitFullScreen()
    {
        if (fullWindow == null) return;
        Window w = fullWindow;
        fullWindow = null;
        w.Content = null;
        if (!Children.Contains(watch)) Children.Add(watch);
        fullButton.SetKind("fullscreen", Brushes.White);
        w.Close();
        Window.GetWindow(this)?.Activate();
    }

    // ================================================================ browsing

    private static readonly (string Key, VideoKind[] Kinds)[] Kinds =
    {
        ("all", Array.Empty<VideoKind>()),
        ("music", new[] { VideoKind.MusicVideo }),
        ("live", new[] { VideoKind.Live }),
        ("dvd", new[] { VideoKind.MusicDvd, VideoKind.Disc }),
        ("movies", new[] { VideoKind.Movie }),
        ("shows", new[] { VideoKind.Episode, VideoKind.Anime }),
        ("other", new[] { VideoKind.Other }),
    };

    /// <summary>The artist a music video, live show or DVD is grouped under (null: not grouped).</summary>
    private static string? ArtistOf(VideoItem i) => i.IsMusic && !string.IsNullOrWhiteSpace(i.Artist) ? i.Artist!.Trim() : null;

    private int KindIndex(string key) => Array.FindIndex(Kinds, x => x.Item1 == key);

    /// <summary>The tiles sliding in: from the right (going in, a later tab), the left (back, an earlier tab).</summary>
    private void Slide(int dir) => DeskAnim.SlideIn(grid, dir * 28);

    /// <summary>The tiles made again (the zoom changed).</summary>
    public void RefreshTiles() => Fill();

    private void Fill()
    {
        List<VideoItem> all = host.DesktopVideos.ToList();
        // the kinds' tabs (only those with videos)
        kinds.Children.Clear();
        foreach ((string key, VideoKind[] which) in Kinds)
        {
            if (key != "all" && !all.Any(i => which.Contains(i.EffectiveKind))) continue;
            bool on = kind == key;
            Border tab = new()
            {
                Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(DesktopLook.R(6)), Cursor = Cursors.Hand,
                Background = on ? look.HoverBrush : Brushes.Transparent,
                Child = new TextBlock { Text = look.Tab(host.Loc["desktop.vkind_" + key]), FontSize = 12.5, FontFamily = look.Font, Foreground = on ? look.TextBrush : look.SecondaryBrush, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal },
            };
            string k = key;
            tab.MouseLeftButtonUp += (_, _) => { int dir = KindIndex(k) >= KindIndex(kind) ? 1 : -1; kind = k; inside = null; Fill(); Slide(dir); };
            kinds.Children.Add(tab);
        }
        bool byArtist = host.Config.DesktopVideosByArtist;
        StackPanel chip = new() { Orientation = Orientation.Horizontal };
        chip.Children.Add(DesktopIcons.Make("group", 15, byArtist ? look.AccentBrush : look.SecondaryBrush));
        chip.Children.Add(new TextBlock { Text = host.Loc["desktop.videos_by_artist"], FontSize = 12.5, FontFamily = look.Font, Margin = new Thickness(6, 0, 0, 0), Foreground = byArtist ? look.TextBrush : look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center });
        groupChip.Child = chip;
        bool theater = host.Config.DesktopTheater;
        StackPanel tchip = new() { Orientation = Orientation.Horizontal };
        tchip.Children.Add(DesktopIcons.Make("film", 15, theater ? look.AccentBrush : look.SecondaryBrush));
        tchip.Children.Add(new TextBlock { Text = host.Loc["desktop.theater"], FontSize = 12.5, FontFamily = look.Font, Margin = new Thickness(6, 0, 0, 0), Foreground = theater ? look.TextBrush : look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center });
        theaterChip.Child = tchip;
        theaterChip.CornerRadius = new CornerRadius(14);
        theaterChip.Background = theater ? look.HoverBrush : Brushes.Transparent;
        theaterChip.ToolTip = host.Loc["desktop.set_theater_help"];
        groupChip.CornerRadius = new CornerRadius(14);
        groupChip.Background = byArtist ? look.HoverBrush : Brushes.Transparent;

        VideoKind[] wanted = Kinds.First(k => k.Key == kind).Kinds;
        IEnumerable<VideoItem> items = all.Where(i => wanted.Length == 0 || wanted.Contains(i.EffectiveKind));
        string q = SearchText.Normalize(query);
        if (q.Length > 0) items = items.Where(i => SearchText.Normalize(host.VideoTitle(i) + " " + (i.Artist ?? "") + " " + (i.Show ?? "") + " " + (i.SetName ?? "")).Contains(q, StringComparison.Ordinal));
        List<VideoItem> list = items.ToList();

        grid.Children.Clear();
        string backLabel = "‹  " + host.Loc["desktop.vkind_" + kind];
        switch (inside)
        {
            case ("show", string name):
                heading.Text = name;
                grid.Children.Add(Link(backLabel, () => { inside = null; Fill(); Slide(-1); }));
                foreach (VideoItem e in list.Where(i => i.IsSeries && i.Show == name).OrderBy(i => i.Season ?? 0).ThenBy(i => i.Episode ?? 0))
                    grid.Children.Add(Tile(e, $"S{e.Season ?? 0:00}E{e.Episode ?? 0:00}  " + (e.EpisodeTitle ?? ""), wide: true, () => Play(e)));
                return;
            case ("set", string set):
                heading.Text = set;
                grid.Children.Add(Link(backLabel, () => { inside = null; Fill(); Slide(-1); }));
                foreach (VideoItem e in all.Where(i => string.Equals(i.SetName, set, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.SetOrder ?? 999).ThenBy(i => i.Year ?? 0).ThenBy(i => host.VideoTitle(i), StringComparer.CurrentCultureIgnoreCase))
                    grid.Children.Add(Tile(e, host.VideoTitle(e) + (e.Year is int y ? "\n" + y : ""), Wide(e), () => Play(e)));
                return;
            case ("artist", string artist):
                heading.Text = artist;
                grid.Children.Add(Link(backLabel, () => { inside = null; Fill(); Slide(-1); }));
                AddTiles(list.Where(i => string.Equals(ArtistOf(i), artist, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.Year ?? 9999).ThenBy(i => host.VideoTitle(i), StringComparer.CurrentCultureIgnoreCase), showArtist: false);
                return;
        }

        int count = list.Count(i => !i.IsSeries && i.SetName == null) + list.Where(i => i.IsSeries).Select(i => i.Show).Distinct().Count()
                    + list.Where(i => !i.IsSeries && i.SetName != null).Select(i => i.SetName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        heading.Text = host.Loc.Format("desktop.videos_count", count);

        if (byArtist && q.Length == 0)
        {
            // a poster per artist (its videos inside), then the videos without one (films, shows...)
            foreach (IGrouping<string, VideoItem> g in list.Where(i => ArtistOf(i) != null)
                         .GroupBy(i => ArtistOf(i)!, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                string name = g.Key;
                VideoItem cover = g.FirstOrDefault(i => i.Fanart != null) ?? g.First();
                int n = g.Count();
                grid.Children.Add(Tile(cover, name + "\n" + host.Loc.Format("desktop.videos_n", n), wide: true, () => { inside = ("artist", name); Fill(); Slide(1); },
                    fanartFirst: true, badge: n.ToString(), picture0: ArtistService.PictureFile(name, true) ?? ArtistService.PictureFile(name)));
            }
            AddTiles(list.Where(i => ArtistOf(i) == null).OrderByDescending(i => i.Added), showArtist: true);
        }
        else AddTiles(list.OrderByDescending(i => i.Added), showArtist: true);

        if (grid.Children.Count == 0)
            grid.Children.Add(new TextBlock { Text = host.Loc["desktop.videos_none"], FontSize = 13.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(8, 20, 0, 0) });
    }

    /// <summary>The tiles of those videos: a show once (its episodes inside), a set once (its videos inside).</summary>
    private void AddTiles(IEnumerable<VideoItem> items, bool showArtist)
    {
        HashSet<string> shows = new(StringComparer.OrdinalIgnoreCase), sets = new(StringComparer.OrdinalIgnoreCase);
        List<VideoItem> all = items.ToList();
        foreach (VideoItem i in all)
        {
            if (i.IsSeries)
            {
                if (!shows.Add(i.Show!)) continue;
                string name = i.Show!;
                grid.Children.Add(Tile(i, name, wide: false, () => { inside = ("show", name); Fill(); Slide(1); }));
                continue;
            }
            if (i.SetName is string set)
            {
                if (!sets.Add(set)) continue;
                List<VideoItem> members = host.DesktopVideos.Where(m => string.Equals(m.SetName, set, StringComparison.OrdinalIgnoreCase)).ToList();
                VideoItem cover = members.FirstOrDefault(m => m.Poster != null) ?? i;
                grid.Children.Add(Tile(cover, set + "\n" + host.Loc.Format("desktop.videos_n", members.Count), Wide(cover), () => { inside = ("set", set); Fill(); Slide(1); }, badge: "▣ " + members.Count));
                continue;
            }
            string caption = host.VideoTitle(i) + (showArtist && i.Artist is { Length: > 0 } a && Wide(i) ? "\n" + a : i.Year is int y ? "\n" + y : "");
            grid.Children.Add(Tile(i, caption, Wide(i), () => Play(i)));
        }
    }

    private static bool Wide(VideoItem i) => i.EffectiveKind is VideoKind.MusicVideo or VideoKind.Live || i.PosterIsFrame;

    /// <summary>A video watched halfway: continue or from the start (asked, or as Settings › Window › Videos says).</summary>
    private void Play(VideoItem item)
    {
        if (!item.InProgress)
        {
            PlayFrom(item, false);
            return;
        }
        switch (host.Config.VideoResumeAsk)
        {
            case "resume": PlayFrom(item, true); break;
            case "start": PlayFrom(item, false); break;
            default:
                DeskMenu.Show(this, look, new List<DeskMenu.Item>
                {
                    new(host.Loc.Format("desktop.video_continue", Clock(item.ResumeMs)), () => PlayFrom(item, true), "play"),
                    new(host.Loc["desktop.video_from_start"], () => PlayFrom(item, false), "back"),
                });
                break;
        }
    }

    private void PlayFrom(VideoItem item, bool resume)
    {
        host.PlayVideoHere(item, resume);
        Watch(item);
    }

    private Border Link(string text, Action run)
    {
        Border b = new()
        {
            Width = 10_000, Padding = new Thickness(6, 4, 6, 10), Cursor = Cursors.Hand, Background = Brushes.Transparent,
            Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.AccentBrush },
        };
        b.MouseLeftButtonUp += (_, _) => run();
        return b;
    }

    /// <summary>A video's poster (a film's upright, a music video's wide), its title under it; a click plays it.</summary>
    private Border Tile(VideoItem item, string caption, bool wide, Action run, bool fanartFirst = false, string? badge = null, string? picture0 = null)
    {
        double zoom = Math.Clamp(host.Config.DesktopZoom, 0.6, 1.8);   // (Ctrl + / Ctrl −)
        double w = (wide ? 240 : 150) * zoom, h = (wide ? 135 : 225) * zoom;
        Grid poster = new() { Width = w, Height = h };
        Border picture = new() { CornerRadius = new CornerRadius(DesktopLook.R(8)), Background = look.HoverBrush };
        poster.Children.Add(picture);
        if (badge != null)
            poster.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 7, 7, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)),
                Child = new TextBlock { Text = badge, FontSize = 11.5, Foreground = Brushes.White, FontFamily = look.Font },
            });
        // an artist's own photo (the one the other modes show) before a video's cover
        string? file = picture0 ?? (fanartFirst ? item.Fanart ?? item.Poster : item.Poster ?? item.Fanart);
        if (!string.IsNullOrEmpty(file))
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    byte[] bytes = System.IO.File.ReadAllBytes(file);
                    BitmapSource image = ImageTools.Decode(bytes, (int)(w * 1.5));
                    Dispatcher.BeginInvoke(new Action(() => picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill }));
                }
                catch
                {
                    // no picture
                }
            });
        }
        StackPanel cell = new() { Width = w };
        cell.Children.Add(poster);
        TextBlock name = new()
        {
            FontSize = 12.5, FontFamily = look.Font, Foreground = look.TextBrush, Margin = new Thickness(1, 6, 1, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 36, TextWrapping = TextWrapping.Wrap,
        };
        // the first line is the name: its romanization goes right after it, smaller and fainter, as the library's lists have
        string head = caption.Split('\n')[0];
        string rest = caption.Length > head.Length ? caption[head.Length..] : "";
        string? roman = Romanizer.NeedsRomanization(head) && host.RomanizationOn(RomanPlace.Artists)
            ? host.Romanizer.TryGet(head)
            : null;
        if (roman is { Length: > 0 } && !string.Equals(roman, head, StringComparison.OrdinalIgnoreCase))
        {
            name.Inlines.Add(new System.Windows.Documents.Run(head));
            name.Inlines.Add(new System.Windows.Documents.Run("  ·  " + roman)
            {
                FontSize = 11, FontWeight = FontWeights.Light, Foreground = look.DimBrush,
            });
            if (rest.Length > 0) name.Inlines.Add(new System.Windows.Documents.Run(rest));
            name.MaxHeight = 52;
        }
        else name.Text = caption;
        cell.Children.Add(name);
        if (item.InProgress && badge == null)
            cell.Children.Add(new Border { Height = 3, Margin = new Thickness(1, 4, 1, 0), Background = look.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = w * 0.4 });
        Border tile = new() { Child = cell, Margin = new Thickness(6, 6, 10, 14), Cursor = Cursors.Hand, Background = Brushes.Transparent };   // (no hover tip: the caption under it already says it)
        // (the mouse over it: it lifts a little — no zoom)
        TranslateTransform lift = new(0, 0);
        poster.RenderTransform = lift;
        tile.MouseEnter += (_, _) => lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-4, Motion.DeskMs(140)));
        tile.MouseLeave += (_, _) => lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Motion.DeskMs(160)));
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return tile;
    }
}
