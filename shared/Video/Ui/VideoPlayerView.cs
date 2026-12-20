using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace HtpcVideo.Ui;

/// <summary>
/// The full-screen video player. VLC (inside the app) only decodes: the pictures are drawn by the app (VideoSurface), so no
/// window of VLC ever opens, and the controls over the video (progress bar, control bar, menus, the disc's part list, the
/// subtitle file browser) are normal parts of the app's window for the mouse, the keyboard and the controller.
///
/// Controls: A / Space pause, ←/→ 10 s back/forward, ↑/↓ volume, LB/RB (PageUp/PageDown) previous/next chapter (or part),
/// LT/RT one minute, X / Options the control bar (previous, −10 s, play/pause, +10 s, next, volume, subtitles, audio,
/// chapters, more options, stop), Y keeps the bar on screen, B stop. The mouse can use the bar and the progress bar directly.
/// In a disc's own menu the arrows and A move in the disc menu. A disc's menu is the one exception to the app drawing the
/// picture: VLC draws it into a child window of the app (<see cref="NativeVideoHost"/>, never a window of its own) so its
/// buttons can be clicked, and the app takes the picture back when the movie starts.
/// </summary>
public sealed class VideoPlayerView : Grid
{
    private DateTime activatedAt = DateTime.MinValue;
    private bool hookedActivation;

    private readonly VideoLibrary library;
    private readonly SubtitleService subtitles;

    // overlay (shown above the video)
    private readonly Grid osdRoot = new() { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    private readonly Grid osd = new();
    private readonly Border bottomPanel = new() { VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(64, 60, 64, 46) };
    private readonly TextBlock osdTitle = new() { FontSize = 26, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock osdSub = new() { FontSize = 15, Margin = new Thickness(0, 3, 0, 12), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Grid bar = new() { Height = 22, Cursor = Cursors.Hand, Background = Brushes.Transparent };
    private readonly Border barTrack = new() { Height = 5, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)) };
    private readonly Border barThumb = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly Border barFill = new() { Height = 5, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Canvas chapterMarks = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Height = 5 };
    private readonly TextBlock timeLeft = new() { FontSize = 16 };
    private readonly TextBlock timeRight = new() { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right };
    // the button guide, like the app's: the button's picture and its meaning, side by side
    private readonly StackPanel hintLine = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
    private readonly StackPanel nativeHints = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
    private string hintsShown = "", nativeHintsShown = "";
    private readonly TextBlock clock = new() { FontSize = 22, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 30, 60, 0) };
    private readonly TextBlock center = new() { FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, IsHitTestVisible = false };
    private readonly Border toast = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 40, 0, 0), Padding = new Thickness(20, 10, 20, 11), CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x10, 0x10, 0x14)), Opacity = 0, IsHitTestVisible = false };
    private readonly TextBlock toastText = new() { FontSize = 18, Foreground = Brushes.White };
    private readonly OverlayMenu menu = new() { Side = HorizontalAlignment.Right };
    private readonly Grid browserLayer = new() { Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x0A, 0x0A, 0x0E)), Visibility = Visibility.Collapsed };
    private readonly FolderBrowserView browser = new() { Margin = new Thickness(70, 50, 70, 40) };

    // shown without VLC (when VLC cannot be loaded)
    private readonly TextBlock fatal = new() { FontSize = 22, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };

    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private VideoStyle style = new();
    private readonly VideoSurface surface = new();

    // The disc's own menu: VLC draws into a child window inside the app (only there does it get the mouse, so the disc's
    // buttons can be clicked like on a DVD player), with a strip of the app's buttons under it. When the movie itself
    // starts, the player goes back to drawing in the app, with every control over the picture.
    private readonly NativeVideoHost nativeHost = new();
    private readonly Grid nativeLayer = new() { Background = Brushes.Black, Visibility = Visibility.Collapsed };
    private readonly TextBlock nativeTitle = new() { FontSize = 20, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock nativeHint = new() { FontSize = 15, Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    // behind the disc menu's guide: the video's backdrop, blurred and dark. A rectangle (not an image): it takes the
    // strip's size and never asks for more, so the video above keeps all its room.
    private readonly System.Windows.Shapes.Rectangle nativeBackdrop = new() { Opacity = 0.32, IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 30 } };
    private readonly StackPanel nativeButtons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<TextBlock> nativeLabels = new();
    private readonly List<TextBlock> nativeIcons = new();
    // under a disc's own menu: a dark, see-through card the width of the screen that fades out at the top
    private readonly Border nativeStrip = new() { Padding = new Thickness(56, 30, 56, 22) };
    private const long FeatureMs = 5 * 60 * 1000;   // a title this long is the movie (or concert), not a menu or a trailer
    private bool playerNative;
    private long handoffMs = -1;
    private int handoffAudio = int.MinValue, handoffSpu = int.MinValue;
    private DateTime featureSince = DateTime.MaxValue;
    private bool followedSubItem;

    // Opening a video: the player fades in from black, and the picture fades in once VLC's first steady frames are there
    // (a disc's first frames can flash grey); VLC's own window (disc menus) appears only after a short wait, on black.
    private readonly Border curtain = new() { Background = Brushes.Black, IsHitTestVisible = false, Opacity = 0 };
    private DateTime nativeReadyAt = DateTime.MinValue;
    private int curtainToken;

    private void CurtainDown()
    {
        curtainToken++;
        // a quick fade to black (not a cut): what's under it is covered before anything changes
        curtain.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(curtain.Opacity > 0.5 ? 0 : 140)));
        // the picture lent elsewhere (the mini player, the desktop mode) is out from under the curtain: it fades itself
        if (!ReferenceEquals(surface.Parent, this))
            surface.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
    }

    /// <summary>Shows or hides a part of the player with a fade (no part of the player appears or disappears at once).</summary>
    private void FadeTo(UIElement e, bool show, int ms = 260)
    {
        if (fadeWant.TryGetValue(e, out bool want) && want == show && (show ? e.Visibility == Visibility.Visible : true)) return;
        fadeWant[e] = show;
        if (show)
        {
            bool wasHidden = e.Visibility != Visibility.Visible;
            e.Visibility = Visibility.Visible;
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(wasHidden ? 0 : e.Opacity, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
        else
        {
            if (e.Visibility != Visibility.Visible) return;
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(ms));
            fade.Completed += (_, _) => { if (fadeWant.TryGetValue(e, out bool now) && !now) e.Visibility = Visibility.Collapsed; };
            e.BeginAnimation(OpacityProperty, fade);
        }
    }

    private readonly Dictionary<UIElement, bool> fadeWant = new();

    private async void CurtainUp(int delayMs, int fadeMs = 450)
    {
        int mine = ++curtainToken;
        if (delayMs > 0) await Task.Delay(delayMs);
        if (mine != curtainToken) return;
        curtain.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(fadeMs)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        if (surface.Opacity < 1 || surface.HasAnimatedProperties)
            surface.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(fadeMs)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private void FadeInView()
    {
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    // Disc menu → movie: VLC's picture (the old player) stays on screen, still playing, until the app's new player shows
    // the movie at the same point; then the old one goes. No black gap, no white flash, no jump.
    private MediaPlayer? outgoing;
    private Media? outgoingMedia;
    private bool handoffKeepNative;
    private DateTime handoffSince, handoffReadySince = DateTime.MaxValue;
    private MediaPlayer? player;
    private Media? media;
    private Task lastStop = Task.CompletedTask;

    private VideoItem? item;
    private int partIndex;
    private int titleRequest;
    private bool resume;
    private long pendingSeek = -1;
    private int pendingChapter = -1;      // a chapter to jump to once the title plays (the hand-over from a disc's menu)
    private int handoffChapter = -1;      // the hand-over starts the new player at this chapter (clean: no seek)
    private bool handoffByChapter;        // this hand-over restarts the chapter (the old player is paused, not followed)
    private bool started;
    private bool discMode;
    private bool discMenuMode;
    private bool titlesHandled;
    private bool waitingForTitle;
    private DateTime startedAt;
    private DateTime prefsAt = DateTime.MaxValue;
    /// <summary>How many more times the preferred tracks are tried while the file has not listed its subtitles yet.</summary>
    private int prefsRetries = 8;
    private DateTime lastActivity = DateTime.Now;
    private DateTime toastUntil = DateTime.MinValue;
    private bool osdVisible = true;
    private bool osdPinned;
    private int session;
    private List<(int Index, long Duration, string? Name)> titles = new();
    private double rate = 1;
    private int aspectIndex;
    private static readonly string?[] Aspects = { null, "16:9", "4:3", "21:9", "2.35:1", "1.85:1", "5:4" };
    private int attempt;
    private int lastSpu = -1;
    private string? downloadLanguage;
    private static readonly string[] SubtitleLanguagesList = { "en", "pt-BR", "pt-PT", "es", "fr", "de", "it", "ja", "ko", "zh-CN", "zh-TW", "ru", "ar", "nl", "pl", "tr", "sv" };

    // ---- the control bar
    private sealed class BarButton
    {
        public Border View = new();
        public TextBlock Icon = new();
        public ContentControl IconHost = new() { Focusable = false, IsTabStop = false, HorizontalAlignment = HorizontalAlignment.Center };
        public string Kind = "";
        public string Glyph = "";
        public bool Main;   // the play button: bigger, in a circle
        public TextBlock Label = new();
        public Action Activate = () => { };
        public Action<int>? Adjust;
    }

    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets, Segoe UI Symbol";
    private readonly List<BarButton> buttons = new();
    private readonly StackPanel leftButtons = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel rightButtons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Border volumeTrack = new() { Width = 44, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)) };
    private readonly Border volumeFill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private BarButton playButton = null!, volumeButton = null!, subsButton = null!, audioButton = null!, chaptersButton = null!;
    private int barFocus = -1;
    private bool dragging;
    private readonly Border discPad = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 60, 0), Padding = new Thickness(14), CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x10, 0x14)), Visibility = Visibility.Collapsed };

    private bool InDiscMenu => discMenuMode && player != null && player.Length < 5 * 60 * 1000;
    private readonly Border barHover = new() { Padding = new Thickness(8, 3, 8, 4), CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x10, 0x10, 0x14)), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly TextBlock barHoverText = new() { FontSize = 14, Foreground = Brushes.White };

    public bool IsOpen
    {
        get => isOpen;
        private set
        {
            isOpen = value;
            FrameGrabber.PlayerOpen = value;   // no pictures are taken from videos in the background while one plays
        }
    }

    private bool isOpen;

    /// <summary>Still playing, but out of sight: the app is usable (sound only, or a small floating picture).</summary>
    public bool InBackground { get; private set; }

    /// <summary>Sent to the background or brought back.</summary>
    public event Action? BackgroundChanged;

    public string? CurrentId => item?.Id;
    public string CurrentTitle => item?.DisplayTitle ?? "";
    public bool IsPlaying => player?.IsPlaying == true;

    /// <summary>The picture can go into a small window (not while VLC draws a disc's menu in its own window).</summary>
    public bool CanLendPicture => IsOpen;

    /// <summary>The picture is shown somewhere else (the desktop mode's Videos tab): a disc's menu plays in the app's
    /// picture too (not in VLC's own window, which can't be lent), driven with the arrows (DiscNavigate).</summary>
    public bool AvoidNativeWindow { get; set; }

    /// <summary>Chapters (or parts) to jump between.</summary>
    public bool HasChapters => IsOpen && player != null && item != null && (player.ChapterCount > 1 || item.Parts.Count > 1);

    /// <summary>The next (+1) or previous (-1) chapter, like a disc player (back: this chapter's start first).</summary>
    public void Chapter(int direction) => StepChapter(direction);

    /// <summary>A disc's menu is on screen (the arrows and Enter go to it).</summary>
    public bool InDiscMenuNow => InDiscMenu;

    /// <summary>The disc's menu: 0 = activate, 1 up, 2 down, 3 left, 4 right, 5 the title menu.</summary>
    public void DiscNavigate(uint direction)
    {
        try { player?.Navigate(direction); }
        catch { /* no menu */ }
    }

    public bool KeepsPlayingInBackground => S.KeepPlaying(library.Mode);
    public bool ShowsSmallPicture => S.MiniVideo;

    /// <summary>The shape of the picture (width / height) as it's shown now.</summary>
    public double VideoAspect => surface.ShownAspect;

    /// <summary>The picture's shape changed (the video's own became known, or another was chosen).</summary>
    public event Action? PictureShapeChanged;

    /// <summary>The picture to show is another element now (VLC's own window ↔ the app's drawing): borrow it again.</summary>
    public event Action? PictureChanged;
    private bool pictureWasNative;

    /// <summary>Out of sight, still playing.</summary>
    public void SendToBackground()
    {
        if (!IsOpen || InBackground) return;
        menu.Close();
        SetBarFocus(-1);
        InBackground = true;
        Visibility = Visibility.Collapsed;
        BackgroundChanged?.Invoke();
    }

    /// <summary>Full screen again.</summary>
    public void BringBack()
    {
        if (!IsOpen || !InBackground) return;
        InBackground = false;
        ReturnPicture();
        Visibility = Visibility.Visible;
        FadeInView();
        Wake();
        BackgroundChanged?.Invoke();
    }

    /// <summary>The picture, for the small floating window (null while it cannot move).</summary>
    public FrameworkElement? LendPicture()
    {
        if (!CanLendPicture) return null;
        DetectAspect();   // the shape the small window takes comes from the video itself, not from whatever was last set
        // a disc's menu plays in VLC's own window (only there can it take the mouse): that window is lent then
        FrameworkElement picture = PictureIsNative ? nativeHost : surface;
        Detach(picture);
        return picture;
    }

    /// <summary>The player's own menu (chapters and their names, parts, audio, subtitles, picture, speed...), lent to be
    /// shown elsewhere (the desktop mode's Videos tab). ReturnMenu puts it back.</summary>
    public OverlayMenu LendMenu()
    {
        Detach(menu);
        return menu;
    }

    public void ReturnMenu()
    {
        menu.Compact = false;
        menu.SetBackdrop(null);
        menu.SetStyle(style);   // (the player's own look again)
        if (ReferenceEquals(menu.Parent, osdRoot)) return;
        Detach(menu);
        osdRoot.Children.Add(menu);
    }

    /// <summary>Opens the player's menu (as its Options button does).</summary>
    public void OpenOptions() => OpenMenu();

    public bool MenuOpen => menu.IsOpen;

    /// <summary>A key for the menu (up, down, left, right, accept, back).</summary>
    public bool MenuCommand(VCmd cmd) => menu.Handle(cmd);

    /// <summary>The chapters' starts, as shares of the video's length (for marks on a position bar).</summary>
    public IReadOnlyList<double> ChapterMarks()
    {
        List<double> marks = new();
        try
        {
            if (player == null || player.Length <= 0 || player.ChapterCount < 2) return marks;
            foreach (var c in player.FullChapterDescriptions(-1))
                if (c.TimeOffset > 0) marks.Add((double)c.TimeOffset / player.Length);
        }
        catch
        {
            // (no chapters)
        }
        return marks;
    }

    /// <summary>The picture on screen now (null: none yet, or VLC draws in its own window).</summary>
    public System.Windows.Media.Imaging.BitmapSource? FrameSnapshot()
    {
        try { return playerNative ? null : surface.Snapshot(); }
        catch { return null; }
    }

    /// <summary>The picture is VLC's own window (a disc's menu, clickable), not the app's drawing.</summary>
    public bool PictureIsNative => playerNative || handoffKeepNative;

    /// <summary>The picture back in the player.</summary>
    public void ReturnPicture()
    {
        if (!ReferenceEquals(surface.Parent, this))
        {
            Detach(surface);
            Children.Insert(0, surface);
        }
        if (!ReferenceEquals(nativeHost.Parent, nativeLayer))
        {
            Detach(nativeHost);
            nativeLayer.Children.Insert(0, nativeHost);
        }
    }

    private static void Detach(FrameworkElement e)
    {
        switch (e.Parent)
        {
            case Panel p: p.Children.Remove(e); break;
            case Decorator d: d.Child = null; break;
            case ContentControl c: c.Content = null; break;
        }
    }

    public void PlayPause() => TogglePause();

    public VideoItem? CurrentItem => item;

    /// <summary>A disc (DVD, Blu-ray folder, ISO) is what plays (the taskbar's preview says DVD and shows the menu button).</summary>
    public bool PlayingDisc => item != null && partIndex >= 0 && partIndex < item.Parts.Count && item.Parts[partIndex].IsDisc;

    /// <summary>The chapter playing (0-based; -1: none) and how many the title has.</summary>
    public int ChapterNow => player?.Chapter ?? -1;
    public int ChapterTotal => Math.Max(0, player?.ChapterCount ?? 0);

    /// <summary>The disc's own menu (from the taskbar's button).</summary>
    public void GoToDiscMenu()
    {
        if (item != null && PlayingDisc) StartPart(partIndex, PlayerRequest.DiscMenu, false);
    }
    public long TimeMs => player?.Time ?? 0;
    public int VolumePercent => player?.Volume ?? 0;
    public bool IsMuted => player?.Mute ?? false;

    /// <summary>Volume from outside the player (0–150, the same range as its own buttons).</summary>
    public void SetVolumePercent(int value)
    {
        if (player == null) return;
        player.Volume = Math.Clamp(value, 0, 150);
        player.Mute = false;
    }

    public void SetMuted(bool muted)
    {
        if (player != null) player.Mute = muted;
    }
    public long LengthMs => Math.Max(0, player?.Length ?? 0);

    public void SeekTo(long ms)
    {
        if (player == null) return;
        player.Time = Math.Clamp(ms, 0, Math.Max(0, player.Length - 1000));
    }

    /// <summary>The player closed (Back, the end of the last part, or an error).</summary>
    public event Action? Closed;

    /// <summary>Asks the app for a line of text (title, the text to start with, what to do with it): renaming a chapter.</summary>
    public event Action<string, string, Action<string>>? TextAsked;


    /// <summary>Name of the button or key for a command, for the hint line ("A", "Enter"...). Null hides that hint.</summary>
    public Func<VCmd, string?> ButtonName { get; set; } = cmd => cmd switch
    {
        VCmd.Accept => "Enter", VCmd.Back => "Esc", VCmd.Options => "O", VCmd.Left => "←/→", VCmd.Prev => "PgUp/PgDn", VCmd.Info => "I", _ => null,
    };

    public VideoPlayerView(VideoLibrary library, SubtitleService subtitles)
    {
        this.library = library;
        this.subtitles = subtitles;
        Background = Brushes.Black;
        Visibility = Visibility.Collapsed;

        surface.ShapeChanged += () => PictureShapeChanged?.Invoke();

        // ---- overlay
        Grid barGrid = new();
        barGrid.Children.Add(barTrack);
        barGrid.Children.Add(barFill);
        barGrid.Children.Add(chapterMarks);
        barGrid.Children.Add(barThumb);
        barFill.SizeChanged += (_, _) => barThumb.Margin = new Thickness(Math.Max(0, barFill.ActualWidth - barThumb.Width / 2), 0, 0, 0);
        bar.Children.Add(barGrid);
        barHover.Child = barHoverText;
        Canvas hoverCanvas = new() { IsHitTestVisible = false, ClipToBounds = false };
        hoverCanvas.Children.Add(barHover);
        bar.Children.Add(hoverCanvas);
        // the progress bar: click to jump, drag to look for a point (the time under the mouse is shown above the bar)
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (player == null || player.Length <= 0 || bar.ActualWidth <= 0) return;
            dragging = true;
            bar.CaptureMouse();
            ShowBarPoint(e.GetPosition(bar).X);
            e.Handled = true;
            Wake();
        };
        bar.MouseMove += (_, e) =>
        {
            Wake();
            ShowBarPoint(e.GetPosition(bar).X);
        };
        bar.MouseLeave += (_, _) => { if (!dragging) barHover.Visibility = Visibility.Collapsed; };
        bar.MouseLeftButtonUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            bar.ReleaseMouseCapture();
            barHover.Visibility = Visibility.Collapsed;
            if (player != null && player.Length > 0 && bar.ActualWidth > 0)
            {
                double f = Math.Clamp(e.GetPosition(bar).X / bar.ActualWidth, 0, 1);
                player.Time = (long)(player.Length * f);
            }
            e.Handled = true;
        };

        Grid times = new() { Margin = new Thickness(0, 6, 0, 0) };
        times.Children.Add(timeLeft);
        times.Children.Add(timeRight);

        BuildControlBar();
        Grid controls = new() { Margin = new Thickness(-14, 10, -14, 0) };
        controls.Children.Add(leftButtons);
        controls.Children.Add(rightButtons);

        StackPanel bottom = new();
        bottom.Children.Add(osdTitle);
        bottom.Children.Add(osdSub);
        bottom.Children.Add(bar);
        bottom.Children.Add(times);
        bottom.Children.Add(controls);
        // the guide always fits: a long one gets smaller instead of running off the sides
        bottom.Children.Add(new Viewbox { Child = hintLine, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        bottomPanel.Child = bottom;
        bottomPanel.Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xE0, 0, 0, 0), 90);

        osd.Children.Add(new Border
        {
            Height = 140, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Background = new LinearGradientBrush(Color.FromArgb(0xA0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90),
        });
        osd.Children.Add(clock);
        osd.Children.Add(bottomPanel);

        toast.Child = toastText;
        browserLayer.Children.Add(browser);
        browser.Finished += () => browserLayer.Visibility = Visibility.Collapsed;

        BuildDiscPad();
        osd.Children.Add(discPad);
        osdRoot.Children.Add(osd);
        osdRoot.Children.Add(center);
        osdRoot.Children.Add(toast);
        osdRoot.Children.Add(menu);
        osdRoot.Children.Add(browserLayer);
        osdRoot.MouseMove += (_, _) => Wake();
        osdRoot.MouseLeftButtonUp += (_, e) =>
        {
            if (menu.IsOpen || browserLayer.IsVisible || e.Handled) return;
            // (the click that brings the window to the front only does that: it pauses once the window has the focus)
            if (DateTime.UtcNow - activatedAt < TimeSpan.FromMilliseconds(500)) return;
            if (e.OriginalSource == osdRoot) TogglePause();
        };
        osdRoot.Loaded += (_, _) =>
        {
            if (Window.GetWindow(osdRoot) is Window w && !hookedActivation)
            {
                hookedActivation = true;
                w.Activated += (_, _) => activatedAt = DateTime.UtcNow;
            }
        };
        osdRoot.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (menu.IsOpen) menu.Handle(VCmd.Back);
            else OpenMenu();
        };
        osdRoot.MouseWheel += (_, e) =>
        {
            if (InDiscMenu) player?.Navigate(e.Delta > 0 ? 1u : 2u);   // in a disc menu the wheel moves up and down
            else ChangeVolume(e.Delta > 0 ? 5 : -5);
            Wake();
        };
        menu.Closed += OnMenuClosed;
        menu.Opened += UpdateNative;
        BuildNativeLayer();

        // the video (drawn by the app itself, see VideoSurface; or by VLC in the disc's menu), then the controls over it
        Children.Add(surface);
        Children.Add(nativeLayer);
        Children.Add(curtain);
        Children.Add(osdRoot);
        Background = Brushes.Black;
        surface.FirstPicture += () =>
        {
            if (!handoffKeepNative) CurtainUp(discMode ? 350 : 120);   // past the first frames, then fade in
        };
        Children.Add(fatal);
        tick.Tick += (_, _) => OnTick();
    }

    public void SetStyle(VideoStyle s)
    {
        style = s;
        TextElement.SetFontFamily(osdRoot, s.Font);
        foreach (TextBlock t in new[] { osdTitle, timeLeft, timeRight, clock, center }) t.Foreground = s.Text;
        osdSub.Foreground = s.Secondary;
        osdTitle.FontFamily = s.TitleFont;
        barFill.Background = s.AccentBrush;
        foreach (BarButton b in buttons)
        {
            b.Icon.Foreground = s.Text;
            b.Label.Foreground = s.Secondary;
            b.Label.FontFamily = s.Font;
            string kind = b.Kind;
            b.Kind = "";
            SetIcon(b, kind, b.Glyph);
        }
        // the progress and volume bars: the app's (white track, accent fill and handle, round or square ends)
        double r = s.RoundBars ? 3 : 0;
        barTrack.Height = barFill.Height = 6;
        barTrack.CornerRadius = barFill.CornerRadius = new CornerRadius(r);
        barTrack.Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        barThumb.Background = s.AccentBrush;
        barThumb.Width = s.RoundBars ? 16 : 6;
        barThumb.Height = s.RoundBars ? 16 : 22;
        barThumb.CornerRadius = new CornerRadius(s.RoundBars ? 8 : 0);
        volumeTrack.CornerRadius = volumeFill.CornerRadius = new CornerRadius(s.RoundBars ? 2 : 0);
        volumeTrack.Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        volumeFill.Background = s.AccentBrush;
        nativeTitle.FontFamily = s.TitleFont;
        // full width, see-through and dark, fading out at the top (like the app's own guide over its backgrounds)
        byte card = (byte)Math.Round(Math.Clamp(s.CardOpacity, 0.3, 1) * 0xD8);
        nativeStrip.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
            new GradientStop(Color.FromArgb((byte)(card * 0.55), 0, 0, 0), 0.32),
            new GradientStop(Color.FromArgb(card, 0, 0, 0), 1),
        }, new Point(0, 0), new Point(0, 1));
        nativeStrip.BorderThickness = new Thickness(0);
        nativeHintsShown = hintsShown = "";   // the guide again, in the new style
        nativeTitle.Foreground = s.Text;
        nativeHint.Foreground = s.Dim;
        foreach (TextBlock t in nativeLabels) { t.FontFamily = s.Font; t.Foreground = s.Text; }
        foreach (TextBlock t in nativeIcons) t.Foreground = s.Text;
        foreach (Border b in nativeButtons.Children.OfType<Border>()) { b.CornerRadius = new CornerRadius(s.RowRadius); b.BorderBrush = new SolidColorBrush(s.PanelStroke); }
        HighlightBar();
        menu.SetStyle(s);
        browser.SetStyle(s);
    }

    private VideoSettings S => library.Settings;

    // ================================================================ opening and closing

    /// <summary>Plays an entry. part = which part; title = DVD title, or a <see cref="PlayerRequest"/> value; resume = start where it stopped.</summary>
    public async void Open(VideoItem video, int part, int title, bool resumeIt)
    {
        // a restart to show subtitles keeps the software decoding and the files loaded by hand; a new video starts afresh
        if (!restartingForSubs)
        {
            forceSoftware = false;
            loadedSubFiles.Clear();
            spuAfterRestart = int.MinValue;
        }
        restartingForSubs = false;
        int mine = ++session;
        if (IsOpen) StopSession(save: true);
        ReturnPicture();
        bool wasBackground = InBackground;
        InBackground = false;
        IsOpen = true;
        if (wasBackground) BackgroundChanged?.Invoke();
        CurtainDown();
        if (Visibility != Visibility.Visible || Opacity < 1) FadeInView();
        item = video;
        pickingFrame = false;
        surface.LockShape = video.Parts.Count > 0 && video.Parts.All(p => p.Source == SourceKind.File);   // discs: as before
        // the shape chosen last time for this video (a DVD that says 4:3 but is 16:9 stays right once chosen)
        aspectIndex = RememberedShape(video.Id);
        surface.SetAspect(ParseAspect(Aspects[aspectIndex]));
        nativeBackdrop.Fill = ImageLoader.Load(video.Fanart ?? video.Poster, 960) is ImageSource backdrop
            ? new ImageBrush(backdrop) { Stretch = Stretch.UniformToFill } : null;   // behind the disc menu's guide
        Visibility = Visibility.Visible;
        fatal.Visibility = Visibility.Collapsed;
        lastActivity = DateTime.Now;

        await lastStop;   // the previous video must be fully stopped first
        if (mine != session) return;

        if (!VideoEngine.EnsureLoaded(S) || VideoEngine.Lib == null)
        {
            fatal.Text = VideoText.T("vid.no_vlc", "The video engine (VLC) could not be started.") + "\n\n" + VideoEngine.LoadError + "\n\n" + VideoText.T("vid.back_to_close", "Press Back to close.");
            fatal.Visibility = Visibility.Visible;
            return;
        }

        try
        {
            handoffMs = -1;
            handoffChapter = pendingChapter = -1;
            chapterJumping = false;
            chapterToken++;   // (a jump still waiting belongs to the old player)
            handoffAudio = handoffSpu = int.MinValue;
            CreatePlayer(false);
            tick.Start();
            StartPart(part, title, resumeIt);
        }
        catch (Exception ex)
        {
            fatal.Text = VideoText.T("vid.cant_play", "This video could not be played.") + "\n\n" + ex.Message;
            fatal.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// A VLC player: drawing in the app (native = false), or into the child window of the disc menu (native = true),
    /// where VLC gets the mouse so the disc's buttons can be clicked.
    /// </summary>
    private void CreatePlayer(bool native)
    {
        MediaPlayer p = new(VideoEngine.Lib!)
        {
            EnableHardwareDecoding = S.HardwareDecoding,
            EnableKeyInput = false,
            EnableMouseInput = native,
        };
        // events of a player that was replaced (disc menu → movie) are ignored
        void On(Action action) => Ui(() =>
        {
            if (player == p) action();
        });
        p.Playing += (_, _) => On(OnPlaying);
        p.EndReached += (_, _) => On(OnEnded);
        p.EncounteredError += (_, _) => On(OnError);
        p.TitleChanged += (_, _) => On(() =>
        {
            prefsAt = DateTime.Now.AddSeconds(1.2);
            featureSince = DateTime.MaxValue;
            UpdateLabels();
            BuildChapterMarks();
        });
        p.LengthChanged += (_, _) => On(() =>
        {
            BuildChapterMarks();
            DetectAspect();
        });
        p.ESAdded += (_, _) => On(DetectAspect);
        p.MediaChanged += (_, _) => On(() =>
        {
            // another video in the same player: its own shape again, instead of the last one's
            surface.ForgetShape();
            DetectAspect();
        });
        // a disc's new title (the menu 4:3, the film 16:9...): its own shape again once its picture size is known
        p.Vout += (_, _) => On(DetectAspect);
        p.Playing += (_, _) => On(WatchForShape);

        if (native)
        {
            p.Hwnd = nativeHost.Window;
            // (VLC fits its own window to the video; the window is nudged once the shape is known: see Nudge)
        }
        else
        {
            surface.Clear();
            surface.SetAspect(ParseAspect(Aspects[aspectIndex]));
            surface.Attach(p);
        }
        p.Volume = Math.Clamp(S.Volume, 0, 200);
        player = p;
        playerNative = native;
        featureSince = DateTime.MaxValue;
        ApplyLayout();
    }

    /// <summary>Stops the current player in the background (the next one waits for it: see lastStop).</summary>
    private void ReleasePlayer()
    {
        MediaPlayer? p = player;
        Media? m = media;
        bool drew = !playerNative;
        if (p != null)
        {
            try { S.Volume = p.Volume; library.SaveSettings(); } catch { /* ignore */ }
        }
        player = null;
        media = null;
        surface.Clear();
        // Stopping VLC can take a moment (a disc spinning down): never on the interface thread.
        VideoSurface pictures = surface;
        Task previous = lastStop;
        lastStop = Task.Run(async () =>
        {
            try { await previous; } catch { /* ignore */ }
            try { p?.Stop(); } catch { /* ignore */ }
            try { m?.Dispose(); } catch { /* ignore */ }
            try { p?.Dispose(); } catch { /* ignore */ }
            if (drew) pictures.ReleaseMemory();   // VLC is gone: nothing writes the picture memory any more
        });
    }

    /// <summary>Replaces the player by one of the other kind (disc menu ↔ movie), then goes on.</summary>
    private async void SwitchPlayer(bool native, Action then)
    {
        int mine = session;
        VideoEngine.Mark(native ? "trocando para a janela do VLC (menu do disco)" : "trocando para o desenho do app");
        ReleasePlayer();
        SetCenter(VideoText.T("vid.reading_disc", "Reading the disc…"));
        await lastStop;
        if (mine != session || !IsOpen || VideoEngine.Lib == null) return;
        try
        {
            CreatePlayer(native);
            then();
        }
        catch (Exception ex)
        {
            fatal.Text = VideoText.T("vid.cant_play", "This video could not be played.") + "\n\n" + ex.Message;
            fatal.Visibility = Visibility.Visible;
        }
    }

    private void StartPart(int part, int title, bool resumeIt, int tryNumber = 0)
    {
        if (player == null || item == null) return;
        attempt = tryNumber;
        if (tryNumber == 0)
        {
            VideoEngine.ClearLog();
            VideoEngine.StartCapture();
        }
        part = Math.Clamp(part, 0, item.Parts.Count - 1);
        partIndex = part;
        titleRequest = title;
        resume = resumeIt && part == item.ResumePart;
        VideoPart p = item.Parts[part];
        discMode = p.IsDisc;
        discMenuMode = discMode && (title == PlayerRequest.DiscMenu || (title == PlayerRequest.Default && !resumeIt && S.DiscStart == "menu"));
        // the disc's menu plays in VLC's own picture (clickable buttons), the rest in the app's
        bool native = discMenuMode && nativeHost.Window != IntPtr.Zero && !AvoidNativeWindow;
        if (discMenuMode && !native) VideoEngine.Mark("sem janela para o menu do disco: usando o painel de setas");
        if (native != playerNative)
        {
            started = false;
            SwitchPlayer(native, () => StartPart(part, title, resumeIt, tryNumber));
            return;
        }
        started = false;
        titlesHandled = false;
        waitingForTitle = false;
        pendingSeek = -1;
        titles = new List<(int, long, string?)>();
        rate = 1;

        followedSubItem = false;
        if (!handoffKeepNative && tryNumber == 0)
        {
            CurtainDown();
            if (!playerNative) { surface.Clear(); surface.SetAspect(ParseAspect(Aspects[aspectIndex])); }   // so its first picture (of this part) lifts the curtain again
        }
        Media? old = media;
        media = VideoEngine.CreateMedia(p, discMenuMode, attempt);
        AttachSidecarSubtitles(media, p);   // before it plays: VLC opens them with the video (the surest way)
        // Subtitles and hardware decoding do not go together when the app draws the picture: VLC draws the subtitles into
        // the decoded picture, and a picture decoded by the graphics card cannot be drawn on, so they silently vanish.
        // When subtitles are expected (a file next to the video, a preferred language, a disc, or turned on by hand), the
        // video is decoded by the processor instead.
        bool wantSubs = forceSoftware || sidecarChosen != null || loadedSubFiles.Count > 0 || discMode
            || (S.SubtitleLanguage.Trim().Length > 0 && !S.SubtitleLanguage.Trim().Equals("off", StringComparison.OrdinalIgnoreCase));
        hwActive = S.HardwareDecoding && !(wantSubs && !playerNative);
        player.EnableHardwareDecoding = hwActive;
        if (!hwActive) media.AddOption(":avcodec-hw=none");
        // the preferred languages go to VLC too, so it picks the track as the file opens (the app checking a moment later
        // is only a second chance): the subtitles show from the first line instead of after a second or two
        string subLangs = string.Join(",", S.SubtitleLanguage.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.Equals("off", StringComparison.OrdinalIgnoreCase)));
        if (subLangs.Length > 0 && sidecarChosen == null) media.AddOption(":sub-language=" + subLangs);
        string audioLangs = string.Join(",", S.AudioLanguage.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (audioLangs.Length > 0) media.AddOption(":audio-language=" + audioLangs);
        VideoEngine.Mark("decodificação: " + (hwActive ? "placa de vídeo" : S.HardwareDecoding ? "processador (por causa das legendas)" : "processador"));
        player.Play(media);
        old?.Dispose();
        startedAt = DateTime.Now;
        SetCenter(discMode ? VideoText.T("vid.reading_disc", "Reading the disc…") : VideoText.T("vid.opening", "Opening…"));
        UpdateLabels();
        Wake();
    }

    /// <summary>Stops and goes back (keeps where it stopped).</summary>
    public void Close()
    {
        if (!IsOpen) return;
        session++;
        StopSession(save: true);
        ReturnPicture();
        InBackground = false;
        IsOpen = false;
        Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    private void StopSession(bool save)
    {
        tick.Stop();
        menu.Close();
        browserLayer.Visibility = Visibility.Collapsed;
        MediaPlayer? p = player;
        if (save && p != null && item != null && library.Find(item.Id) != null && started)
        {
            try
            {
                long time = p.Time, length = p.Length;
                bool inMenu = playerNative && length < FeatureMs;   // still in the disc's menu: nothing to come back to
                if (!inMenu && (time > 0 || length > 0)) library.SetResume(item, partIndex, discMode ? p.Title : -1, time, length);
            }
            catch
            {
                // the player is already gone
            }
        }
        ReleasePlayer();
        ReleaseOutgoing();
        handoffKeepNative = false;
        SetBarFocus(-1);
        playerNative = false;
        ApplyLayout();
    }

    private void Ui(Action action)
    {
        int mine = session;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (mine == session && IsOpen) action();
        }));
    }

    // ================================================================ VLC events

    private void OnPlaying()
    {
        if (player == null || item == null) return;
        if (started)
        {
            if (!waitingForTitle) SetCenter(null);
            return;
        }
        started = true;
        nativeReadyAt = DateTime.Now.AddMilliseconds(playerNative ? 650 : 0);   // VLC's window: on black until its picture settles
        if (playerNative) CurtainUp(0, 1);
        VideoEngine.Mark($"tocando ({(playerNative ? "janela do VLC, menu clicável" : "desenhado pelo app")}), títulos {player.TitleCount}, título {player.Title}, duração {player.Length / 1000} s");
        if (pickOnStart)
        {
            pickOnStart = false;
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(1500);   // a picture first
                StartPickingFrame();
            }));
        }
        SetCenter(null);
        prefsAt = DateTime.Now.AddSeconds(0.5);
        AddDownloadedSubtitles();

        if (discMode && !discMenuMode) return;   // the titles are looked at in OnTick, when the disc has listed them
        if (discMenuMode)
        {
            Toast(VideoText.T("vid.menu_mode", "Disc menu: arrows and A choose. Options opens the player menu."));
            return;
        }
        if (resume && item.ResumeMs > 0) pendingSeek = item.ResumeMs;
    }

    private void OnEnded()
    {
        if (item == null) return;
        // VLC's VIDEO_TS.IFO / folder reader does not play: it answers with the address VLC itself uses for the disc
        // (dvd:///...), as a sub-item. Play that.
        if (discMode && player != null && media != null && !followedSubItem)
        {
            try
            {
                using MediaList subs = media.SubItems;
                if (subs.Count > 0 && subs[0] is Media sub)
                {
                    followedSubItem = true;
                    VideoEngine.Mark("o VLC indicou o endereço do disco: " + sub.Mrl);
                    started = false;
                    startedAt = DateTime.Now;
                    if (!discMenuMode)
                    {
                        sub.AddOption(":no-dvdnav-menu");
                        sub.AddOption(":no-bluray-menu");
                    }
                    media = sub;   // (the first one stays alive: the sub-item belongs to it)
                    player.Play(sub);
                    return;
                }
            }
            catch (Exception ex)
            {
                VideoEngine.Mark("sub-item: " + ex.Message);
            }
        }
        // A disc that "ends" right away was not really read (opened the wrong way): try the next way, or say so,
        // instead of closing (and never let that loop).
        if (!discMode && DateTime.Now - startedAt < TimeSpan.FromSeconds(4))
        {
            // a file that "ends" as soon as it opens could not be read: say so (and keep VLC's reasons) instead of closing
            VideoEngine.Mark("o arquivo terminou logo ao abrir: " + string.Join(" | ", VideoEngine.RecentLog.Split(Environment.NewLine).TakeLast(6)));
            started = false;
            OnError();
            return;
        }
        if (discMode && DateTime.Now - startedAt < TimeSpan.FromSeconds(5))
        {
            VideoEngine.Mark("o disco terminou logo ao abrir: não foi lido");
            started = false;
            OnError();
            return;
        }
        if (partIndex + 1 < item.Parts.Count)
        {
            Toast(item.Parts[partIndex + 1].Label);
            StartPart(partIndex + 1, PlayerRequest.Default, false);
            return;
        }
        if (library.Find(item.Id) != null) library.MarkWatched(item, true);
        started = false;   // nothing to save
        Close();
    }

    private void OnError()
    {
        // a DVD that VLC's DVD reader could not open: try the next way (Blu-ray reader, then as a plain file)
        if (item != null && !started && attempt + 1 < VideoEngine.AttemptCount(item.Parts[partIndex]))
        {
            StartPart(partIndex, titleRequest, resume, attempt + 1);
            return;
        }
        string message = VideoText.T("vid.cant_play", "This video could not be played.");
        if (discMode && !VideoEngine.HasDvdReader)
            message += "\n" + VideoText.T("vid.no_dvd_reader", "VLC's DVD reader (libdvdnav_plugin.dll) is missing from this build. Rebuild with the VideoLAN.LibVLC.Windows.GPL package, or install VLC (64-bit) from videolan.org: the app then borrows its DVD reader.");
        else if (discMode)
            message += "\n" + VideoText.T("vid.cant_play_disc", "Encrypted discs need libdvdcss (included with VLC). Blu-ray discs with AACS also need a KEYDB.cfg file.");
        // what VLC said (also saved to vlc-log.txt next to the library, to send when asking for help)
        string log = VideoEngine.RecentLog;
        VideoEngine.Mark("erro: " + string.Join(" | ", log.Split(Environment.NewLine).Where(l => l.StartsWith("Error")).TakeLast(4)));
        try { File.WriteAllText(Path.Combine(VideoLibrary.DataDir, "vlc-log.txt"), (item?.Parts[partIndex].Path ?? "") + Environment.NewLine + string.Join(Environment.NewLine, VideoEngine.Locations(item!.Parts[partIndex]))
            + Environment.NewLine + log + Environment.NewLine + Environment.NewLine + "==== everything VLC said while opening ====" + Environment.NewLine + VideoEngine.CapturedLog); } catch { /* ignore */ }
        string lastLines = string.Join("\n", log.Split(Environment.NewLine).Where(l => l.StartsWith("Error")).TakeLast(3));
        SetCenter(message + (lastLines.Length > 0 ? "\n\n" + lastLines : "") + "\n\n" + VideoText.T("vid.back_to_close", "Press Back to close."));
        osdPinned = true;
    }

    // ================================================================ the timer: progress, the disc's titles, delayed seeks

    private void OnTick()
    {
        if (player == null || item == null) return;
        try
        {
            // a disc that does not start within 12 s: the next way of opening it
            if (!started && DateTime.Now - startedAt > TimeSpan.FromSeconds(12) && attempt + 1 < VideoEngine.AttemptCount(item.Parts[partIndex]))
            {
                StartPart(partIndex, titleRequest, resume, attempt + 1);
                return;
            }
            if (playerNative)
            {
                NativeTick();
                if (player == null || !playerNative) return;
            }
            HandOffTick();
            // the picture moved between VLC's own window (a disc's menu) and the app's drawing (the movie, after the
            // hand-over): whoever shows it elsewhere (the mini player, the desktop mode) takes the new one; they kept
            // the old, which showed a still frame or black
            bool nativeNow = PictureIsNative;
            if (nativeNow != pictureWasNative)
            {
                pictureWasNative = nativeNow;
                PictureChanged?.Invoke();
            }
            // no picture came (a sound-only file, or VLC drew nothing): do not keep the curtain down
            if (started && !playerNative && !handoffKeepNative && curtain.Opacity >= 1 && DateTime.Now - startedAt > TimeSpan.FromSeconds(6)) CurtainUp(0);
            if (discMode && !discMenuMode && started && !titlesHandled)
            {
                bool listed = player.TitleCount > 0;
                if (listed || DateTime.Now - startedAt > TimeSpan.FromSeconds(8))
                {
                    titlesHandled = true;
                    if (listed) HandleTitles();
                    else if (handoffChapter >= 0)
                    {
                        pendingChapter = handoffChapter;
                        handoffChapter = -1;
                    }
                    else if (handoffMs >= 0)
                    {
                        pendingSeek = handoffMs;
                        handoffMs = -1;
                    }
                    else if (resume && item.ResumeMs > 0) pendingSeek = item.ResumeMs;
                }
            }

            if (pendingChapter >= 0 && player.IsPlaying && player.Time >= 0)
            {
                // a chapter jump lands where the chapter starts (a whole picture): no grey, broken frames as a seek gives
                // (behind the curtain: the title's first seconds, before the jump, aren't seen, then the chapter fades in)
                CurtainDown();
                if (player.ChapterCount > pendingChapter) player.Chapter = pendingChapter;
                pendingChapter = -1;
                if (handoffByChapter) player.Mute = false;   // the old player is paused: the sound starts with the chapter
                CurtainUp(400, 350);
            }
            if (pendingSeek >= 0 && player.IsPlaying && player.Length > 0 && player.Time >= 0)
            {
                if (pendingSeek < player.Length - 5000) player.Time = pendingSeek;
                pendingSeek = -1;
            }

            if (DateTime.Now >= prefsAt)
            {
                prefsAt = DateTime.MaxValue;
                ApplyPreferredTracks();
            }

            long time = player.Time, length = player.Length;
            if (!dragging) barFill.Width = length > 0 && bar.ActualWidth > 0 ? Math.Clamp((double)time / length, 0, 1) * bar.ActualWidth : 0;
            timeLeft.Text = VideoEngine.FormatTime(time);
            timeRight.Text = length > 0 ? VideoEngine.FormatTime(length) + "   (-" + VideoEngine.FormatTime(length - time) + ")" : "";
            clock.Text = DateTime.Now.ToString("t", CultureInfo.CurrentCulture);
            UpdateLabels();
            UpdateBar();
            discPad.Visibility = InDiscMenu ? Visibility.Visible : Visibility.Collapsed;
        }
        catch
        {
            // the player was closed between two ticks
        }

        if (barFocus >= 0 && DateTime.Now - lastActivity > TimeSpan.FromSeconds(10)) SetBarFocus(-1);
        bool keep = osdPinned || barFocus >= 0 || menu.IsOpen || browserLayer.IsVisible || player is { IsPlaying: false } || waitingForTitle;
        bool show = keep || DateTime.Now - lastActivity < TimeSpan.FromSeconds(4);
        if (show != osdVisible)
        {
            osdVisible = show;
            osd.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 120 : 400)));
            osdRoot.Cursor = show ? null : Cursors.None;
        }
        if (toast.Opacity > 0 && DateTime.Now > toastUntil)
            toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
    }

    // ================================================================ DVD / Blu-ray titles (the "parts" of a disc)

    private async void HandleTitles()
    {
        if (player == null || item == null) return;
        MediaPlayer p = player;
        int mine = session;
        // This LibVLCSharp version has no title list with lengths: a title's length is the sum of its chapters.
        // Reading them asks the disc, which can be slow: not on the interface thread.
        List<(int Index, long Duration, string? Name)> list = await Task.Run(() =>
        {
            List<(int, long, string?)> found = new();
            int count = 0;
            try { count = p.TitleCount; } catch { /* closed */ }
            for (int i = 0; i < count && i < 99; i++)
            {
                long duration = 0;
                try
                {
                    var chapters = p.FullChapterDescriptions(i);
                    foreach (var c in chapters) duration += c.Duration;
                }
                catch
                {
                    // a title VLC cannot describe
                }
                found.Add((i, duration, null));
            }
            return found;
        });
        if (mine != session || player != p) return;

        bool lengthsKnown = list.Any(t => t.Duration > 0);
        titles = lengthsKnown
            ? list.Where(t => t.Duration >= S.MinTitleSeconds * 1000L).ToList()
            : list.Where(t => t.Index > 0 || list.Count == 1).ToList();   // no lengths: every title but the first (usually the menu)
        if (titles.Count == 0) titles = list.Where(t => t.Duration > 0).ToList();
        if (titles.Count == 0) titles = list;
        if (titles.Count == 0) return;

        long resumeMs = handoffMs >= 0 ? handoffMs : resume ? item.ResumeMs : 0;
        handoffMs = -1;
        if (titleRequest >= 0)
        {
            SelectTitle(titleRequest, resumeMs);
            return;
        }
        bool ask = titleRequest == PlayerRequest.AskTitle || (titleRequest == PlayerRequest.Default && S.DiscStart == "ask" && titles.Count > 1);
        if (ask)
        {
            player.SetPause(true);
            waitingForTitle = true;
            ShowTitles();
            return;
        }
        SelectTitle(MainTitle(), 0);
    }

    private int MainTitle() => titles.Count == 0 ? 0 : titles.OrderByDescending(t => t.Duration).First().Index;

    private void SelectTitle(int index, long seekMs)
    {
        if (player == null) return;
        waitingForTitle = false;
        if (player.Title != index) player.Title = index;
        player.SetPause(false);
        pendingSeek = seekMs > 0 ? seekMs : -1;
        if (handoffChapter >= 0)
        {
            pendingChapter = handoffChapter;
            handoffChapter = -1;
            pendingSeek = -1;
        }
        SetCenter(null);
        prefsAt = DateTime.Now.AddSeconds(1.2);
        UpdateLabels();
    }

    private void ShowTitles()
    {
        if (player == null) return;
        int main = MainTitle();
        int current = player.Title;
        List<MenuEntry> rows = titles.Select((t, n) =>
        {
            int chapters = 0;
            try { chapters = player.ChapterCountForTitle(t.Index); } catch { /* ignore */ }
            string name = !string.IsNullOrWhiteSpace(t.Name) ? t.Name! : VideoText.F("vid.title_n", "Title {0}", t.Index + 1);
            if (t.Index == main && t.Duration > 0) name += "  ·  " + VideoText.T("vid.main_movie", "main movie");
            string detail = (t.Duration > 0 ? VideoEngine.FormatTime(t.Duration) : "") + (chapters > 1 ? (t.Duration > 0 ? "  ·  " : "") + VideoText.F("vid.n_chapters", "{0} chapters", chapters) : "");
            return MenuEntry.Act(name, () => SelectTitle(t.Index, 0), detail, selected: !waitingForTitle && t.Index == current);
        }).ToList();
        rows.Add(MenuEntry.Act(VideoText.T("vid.goto_disc_menu", "Go to the disc's own menu"), () => StartPart(partIndex, PlayerRequest.DiscMenu, false)));
        menu.Show(item?.Parts.Count > 1 ? item.Parts[partIndex].Label + " · " + VideoText.T("vid.choose_title_short", "Choose a part") : VideoText.T("vid.choose_title_short", "Choose a part"), rows, Math.Max(0, titles.FindIndex(t => t.Index == (waitingForTitle ? main : current))));
    }

    private void OnMenuClosed()
    {
        UpdateNative();
        if (waitingForTitle) SelectTitle(MainTitle(), 0);   // backed out of the list: the main movie
        Wake();
    }

    // ================================================================ tracks

    private void ApplyPreferredTracks()
    {
        if (player == null) return;
        if (S.AudioLanguage.Length > 0)
        {
            int id = FindTrack(player.AudioTrackDescription.Select(t => (t.Id, (string?)t.Name)), S.AudioLanguage);
            if (id >= 0 && id != player.AudioTrack) player.SetAudioTrack(id);
        }
        List<(int Id, string? Name)> subs = SubtitleTracks();
        if (subs.Count == 0 && prefsRetries > 0 && handoffAudio == int.MinValue && handoffSpu == int.MinValue)
        {
            // the file's subtitles are not listed yet (big .mkv files with many fonts): try again a moment later
            prefsRetries--;
            prefsAt = DateTime.Now.AddSeconds(0.5);
            return;
        }
        prefsRetries = 8;
        if (spuAfterRestart != int.MinValue)
        {
            if (spuAfterRestart >= 0 && subs.Any(t => t.Id == spuAfterRestart)) player.SetSpu(spuAfterRestart);
            spuAfterRestart = int.MinValue;
        }
        else if (externalSubChosen)
        {
            // the file next to the video was asked for: if VLC left the subtitles off, the last track is that file
            if (player.Spu < 0 && subs.Count > 0) player.SetSpu(subs[^1].Id);
        }
        else if (S.SubtitleLanguage.Length > 0 && !S.SubtitleLanguage.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            // "pt, en": the first language that has a track
            int id = -1;
            foreach (string language in S.SubtitleLanguage.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                id = FindTrack(subs, language);
                if (id >= 0) break;
            }
            // a single subtitle track with no language in its name (many .mkv files): that one
            if (id < 0 && subs.Count == 1 && player.Spu < 0) id = subs[0].Id;
            if (id >= 0 && id != player.Spu) player.SetSpu(id);
        }
        Dispatcher.BeginInvoke(new Action(LogSubtitleTracks), DispatcherPriority.Background);
        // coming from the disc's menu: the audio and subtitles chosen there
        if (handoffAudio != int.MinValue)
        {
            if (handoffAudio >= 0) player.SetAudioTrack(handoffAudio);
            handoffAudio = int.MinValue;
        }
        if (handoffSpu != int.MinValue)
        {
            player.SetSpu(handoffSpu);
            handoffSpu = int.MinValue;
        }
    }

    /// <summary>A track whose name mentions the language ("pt", "Portuguese", "Português").</summary>
    private static int FindTrack(IEnumerable<(int Id, string? Name)> tracks, string language)
    {
        List<string> names = new() { language.ToLowerInvariant() };
        try
        {
            CultureInfo c = CultureInfo.GetCultureInfo(language);
            names.Add(c.EnglishName.Split(' ')[0].ToLowerInvariant());
            names.Add(c.NativeName.Split(' ')[0].ToLowerInvariant());
            names.Add(c.ThreeLetterISOLanguageName.ToLowerInvariant());
        }
        catch
        {
            // not a known culture
        }
        foreach ((int Id, string? Name) t in tracks)
        {
            if (t.Id < 0 || string.IsNullOrEmpty(t.Name)) continue;
            string n = t.Name.ToLowerInvariant();
            foreach (string w in names)
                if (w.Length >= 2 && (n.Contains("[" + w) || n.Contains(w + "]") || n.Contains(" " + w) || n.StartsWith(w) || n.Contains("(" + w)))
                    return t.Id;
        }
        return -1;
    }

    private bool externalSubChosen;   // a subtitle file next to the video was turned on (the language preference does not replace it)

    /// <summary>
    /// Subtitle files next to the video, found by the app (VLC's own search misses names that differ from the video's, and
    /// the usual Subs / Subtitles folders): "Movie.srt", "Movie.en.srt", "Movie.2010.1080p.pt-BR.srt"..., everything in
    /// Subs\Movie\, or every subtitle in the folder when the video is alone there. The one in the preferred language
    /// (or the first) is turned on.
    /// </summary>
    /// <summary>
    /// The subtitle files next to the video go into the video itself before it plays: the chosen one (the preferred language,
    /// or the first) as VLC's <c>sub-file</c> (it is turned on), the others as extra tracks to choose from.
    /// </summary>
    private void AttachSidecarSubtitles(Media m, VideoPart part)
    {
        externalSubChosen = false;
        sidecarChosen = null;
        if (part.IsDisc) return;
        if (loadedSubFiles.Count > 0)
        {
            // files loaded by hand before a restart: the last one is on
            foreach (string f in loadedSubFiles.Take(loadedSubFiles.Count - 1)) m.AddSlave(MediaSlaveType.Subtitle, 0, VlcUri(f));
            m.AddOption(":sub-file=" + loadedSubFiles[^1]);
            externalSubChosen = true;
            sidecarChosen = loadedSubFiles[^1];
            return;
        }
        try
        {
            List<string> found = FindSidecarSubtitles(part.Path);
            if (found.Count == 0) return;
            string preferred = S.SubtitleLanguage.Length > 0 ? S.SubtitleLanguage : S.SubtitleLanguages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
            string chosen = found.FirstOrDefault(f => LanguageInName(f, preferred)) ?? found[0];
            m.AddOption(":sub-file=" + chosen);
            foreach (string f in found.Where(f => f != chosen))
                m.AddSlave(MediaSlaveType.Subtitle, 0, VlcUri(f));
            externalSubChosen = true;
            sidecarChosen = chosen;
            VideoEngine.Mark($"legendas ao lado do vídeo: {found.Count} (ligada: {Path.GetFileName(chosen)})");
        }
        catch (Exception ex)
        {
            VideoEngine.Mark("legendas ao lado do vídeo: " + ex.Message);
        }
    }

    private string? sidecarChosen;
    private bool hwActive;                 // the graphics card decodes this video (subtitles would not show)
    private bool forceSoftware;            // subtitles were turned on: decoded by the processor until another video opens
    private bool restartingForSubs;
    private int spuAfterRestart = int.MinValue;
    private readonly List<string> loadedSubFiles = new();

    /// <summary>
    /// Subtitles turned on while the graphics card decodes: the video reopens where it is, decoded by the processor, with
    /// that subtitle track on (see the note in StartPart).
    /// </summary>
    private bool RestartForSubtitles(int spuId)
    {
        if (!hwActive || player == null || item == null) return false;
        forceSoftware = true;
        restartingForSubs = true;
        spuAfterRestart = spuId;
        Toast(VideoText.T("vid.sub_restart", "Showing subtitles…"));
        RestartHere();
        return true;
    }

    /// <summary>A file path as VLC writes it (file:///D:/Filmes/%E5%B9%BB...): UTF-8, everything but letters and digits escaped.</summary>
    internal static string VlcUri(string path)
    {
        StringBuilder b = new("file:///");
        foreach (byte c in Encoding.UTF8.GetBytes(Path.GetFullPath(path).Replace('\\', '/')))
        {
            bool plain = c is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9'
                || c == '/' || c == ':' || c == '-' || c == '.' || c == '_' || c == '~';
            if (plain) b.Append((char)c);
            else b.Append('%').Append(c.ToString("X2"));
        }
        return b.ToString();
    }

    /// <summary>
    /// The subtitle tracks, each name followed by the track's language code as the file gives it ("Track 1 [eng]"): VLC
    /// names tracks in the system's language ("Inglês"), so the codes are what a preference like "en" matches reliably.
    /// </summary>
    private List<(int Id, string? Name)> SubtitleTracks()
    {
        if (player == null) return new();
        Dictionary<int, string> languages = new();
        try
        {
            if (player.Media is Media playing)
                foreach (MediaTrack t in playing.Tracks)
                    if (t.TrackType == TrackType.Text && !string.IsNullOrWhiteSpace(t.Language)) languages[t.Id] = t.Language!;
        }
        catch
        {
            // no track list: the names alone
        }
        return player.SpuDescription.Where(t => t.Id >= 0)
            .Select(t => (t.Id, (string?)(languages.TryGetValue(t.Id, out string? code) ? t.Name + " [" + code + "]" : t.Name))).ToList();
    }

    /// <summary>Writes the subtitle tracks and the one on (for the trace: why a subtitle does not show).</summary>
    private void LogSubtitleTracks()
    {
        if (player == null) return;
        try
        {
            var tracks = SubtitleTracks().Select(t => $"{t.Id}:{t.Name}").ToList();
            VideoEngine.Mark($"legendas: {tracks.Count} faixa(s) [{string.Join(" | ", tracks)}], ligada {player.Spu}, preferida \"{S.SubtitleLanguage}\"");
        }
        catch
        {
            // only a trace
        }
    }

    internal static List<string> FindSidecarSubtitles(string videoPath)
    {
        List<string> result = new();
        string? dir = Path.GetDirectoryName(videoPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return result;
        string stem = Path.GetFileNameWithoutExtension(videoPath);
        string key = SubKey(stem);
        bool alone = Directory.EnumerateFiles(dir).Count(f => VideoLibrary.VideoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())) <= 1;

        bool IsSub(string f)
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext == ".txt") return false;   // too often not a subtitle
            if (ext == ".sub" && File.Exists(Path.ChangeExtension(f, ".idx"))) return false;   // the .idx brings it
            return VideoLibrary.SubtitleExtensions.Contains(ext);
        }

        void Look(string folder, bool takeAll)
        {
            if (!Directory.Exists(folder)) return;
            foreach (string f in Directory.EnumerateFiles(folder).Where(IsSub).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = SubKey(Path.GetFileNameWithoutExtension(f));
                if ((takeAll || (key.Length > 0 && (name.StartsWith(key, StringComparison.Ordinal) || name.Contains(key, StringComparison.Ordinal))))
                    && !result.Contains(f, StringComparer.OrdinalIgnoreCase))
                    result.Add(f);
            }
        }

        Look(dir, alone);
        foreach (string sub in new[] { "Subs", "Subtitles", "Sub", "Legendas" })
        {
            string folder = Path.Combine(dir, sub);
            Look(Path.Combine(folder, stem), true);   // Subs\Movie\2_English.srt (as release groups do)
            Look(folder, alone);
        }
        return result;
    }

    /// <summary>Letters and digits only, lower case: "Movie.Name (2010)" and "movie_name_2010" compare the same.</summary>
    private static string SubKey(string name) => new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>The file name says the language: "Movie.en.srt", "Movie.pt-BR.srt", "2_English.srt", "Movie.por.srt"...</summary>
    private static bool LanguageInName(string file, string language)
    {
        if (language.Length == 0) return false;
        string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        string[] parts = name.Split('.', '_', '-', ' ', '[', ']', '(', ')');
        List<string> words = new() { language.ToLowerInvariant() };
        try
        {
            System.Globalization.CultureInfo c = new(language);
            words.Add(c.TwoLetterISOLanguageName.ToLowerInvariant());
            words.Add(c.ThreeLetterISOLanguageName.ToLowerInvariant());
            words.Add(c.EnglishName.Split(' ')[0].ToLowerInvariant());
            words.Add(c.NativeName.Split(' ')[0].ToLowerInvariant());
        }
        catch { /* not a known language */ }
        if (language.Contains('-')) words.Add(language.Split('-')[0].ToLowerInvariant());
        return words.Any(w => w.Length >= 2 && (parts.Contains(w) || name.EndsWith("." + w) || (language.Contains('-') && name.Contains(language.ToLowerInvariant()))));
    }

    private void AddDownloadedSubtitles()
    {
        if (player == null || item == null) return;
        string dir = Path.Combine(VideoLibrary.SubtitleDir, item.Id);
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.EnumerateFiles(dir))
                player.AddSlave(MediaSlaveType.Subtitle, VlcUri(f), false);
        }
        catch
        {
            // ignore
        }
    }

    private void LoadSubtitle(string file)
    {
        if (player == null) return;
        loadedSubFiles.Remove(file);
        loadedSubFiles.Add(file);
        if (hwActive && RestartForSubtitles(-1)) return;   // reopens with the file on
        bool ok = player.AddSlave(MediaSlaveType.Subtitle, VlcUri(file), true);
        Toast(ok ? VideoText.F("vid.sub_loaded", "Subtitles: {0}", Path.GetFileName(file)) : VideoText.T("vid.sub_failed", "Could not load the subtitles"));
    }

    // ================================================================ the player menu

    private void OpenMenu()
    {
        if (player == null || item == null) return;
        List<MenuEntry> rows = new()
        {
            MenuEntry.Act(player.IsPlaying ? VideoText.T("vid.pause", "Pause") : VideoText.T("vid.resume", "Play"), TogglePause),
            MenuEntry.Act(VideoText.T("vid.to_background", "Keep playing in the background"), SendToBackground,
                S.MiniVideo ? VideoText.T("vid.bg_small", "Small floating picture") : VideoText.T("vid.bg_sound", "Sound only")),
            MenuEntry.Act(item.Favorite ? VideoText.T("vid.fav_remove", "Remove from favorites") : VideoText.T("vid.fav_add", "Add to favorites"), () =>
            {
                item.Favorite = !item.Favorite;
                library.Save();
                library.RaiseChanged();
                Toast(item.Favorite ? VideoText.T("vid.fav_added", "♥ Added to favorites") : VideoText.T("vid.fav_removed", "Removed from favorites"));
            }),
        };
        rows.Add(MenuEntry.Act(VideoText.T("vid.frame_pick", "Choose a frame for the cover…"), () => StartPickingFrame(false),
            VideoText.T("vid.frame_pick_sub", "Pauses: move through the video and pick the picture")));
        rows.Add(MenuEntry.Act(VideoText.T("vid.frame_cover", "Use this frame as the cover"), () => UseFrame(wide: false)));
        rows.Add(MenuEntry.Act(VideoText.T("vid.frame_backdrop", "Use this frame as the backdrop"), () => UseFrame(wide: true)));
        if (discMode && titles.Count > 0) rows.Add(MenuEntry.Act(VideoText.T("vid.choose_title_short", "Choose a part"), ShowTitles, VideoText.F("vid.n_titles", "{0} titles on the disc", titles.Count)));
        if (item.Parts.Count > 1) rows.Add(MenuEntry.Act(VideoText.T("vid.parts", "Parts"), ShowParts, item.Parts[partIndex].Label));
        if (player.ChapterCount > 1) rows.Add(MenuEntry.Act(VideoText.T("vid.chapters", "Chapters"), ShowChapters, VideoText.F("vid.chapter_of", "Chapter {0} of {1}", player.Chapter + 1, player.ChapterCount)));
        rows.Add(MenuEntry.Act(VideoText.T("vid.subtitles", "Subtitles"), ShowSubtitles, CurrentTrackName(player.SpuDescription.Select(t => (t.Id, (string?)t.Name)), player.Spu)));
        rows.Add(MenuEntry.Act(VideoText.T("vid.audio", "Audio"), ShowAudio, CurrentTrackName(player.AudioTrackDescription.Select(t => (t.Id, (string?)t.Name)), player.AudioTrack)));
        if (discMode)
        {
            rows.Add(MenuEntry.Act(VideoText.T("vid.goto_disc_menu", "Go to the disc's own menu"), () => StartPart(partIndex, PlayerRequest.DiscMenu, false)));
            rows.Add(new MenuEntry
            {
                Label = VideoText.T("vid.menu_keys", "Arrows control the disc menu"),
                Value = () => discMenuMode ? VideoText.T("vid.on", "On") : VideoText.T("vid.off", "Off"),
                Change = _ => discMenuMode = !discMenuMode,
            });
        }
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.speed", "Speed"),
            Value = () => rate.ToString("0.##") + "×",
            Change = d =>
            {
                double[] speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2 };
                int i = Array.IndexOf(speeds, rate);
                if (i < 0) i = 2;
                rate = speeds[Math.Clamp(i + d, 0, speeds.Length - 1)];
                player?.SetRate((float)rate);
            },
        });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.aspect", "Picture shape"),
            Value = () => Aspects[aspectIndex] ?? VideoText.T("vid.aspect_auto", "Automatic"),
            Change = d =>
            {
                aspectIndex = (aspectIndex + d + Aspects.Length) % Aspects.Length;
                surface.SetAspect(ParseAspect(Aspects[aspectIndex]));
                RememberShape(aspectIndex);
            },
        });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.crop", "Crop (fill the screen)"),
            Value = () => surface.Fill ? VideoText.T("vid.on", "On") : VideoText.T("vid.off", "Off"),
            Change = _ => surface.Fill = !surface.Fill,
            Activate = () => surface.Fill = !surface.Fill,
            KeepOpen = true,
        });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.volume_row", "Volume"),
            Value = () => player == null ? "" : player.Mute ? VideoText.T("vid.muted", "Muted") : player.Volume + "%",
            Change = d => ChangeVolume(d * 5),
            Activate = () => { if (player != null) player.Mute = !player.Mute; },
            KeepOpen = true,
        });
        rows.Add(MenuEntry.Act(VideoText.T("vid.stop", "Stop and go back"), Close));
        menu.Show(item.DisplayTitle, rows);
        Wake();
    }

    private static string? CurrentTrackName(IEnumerable<(int Id, string? Name)> list, int id) =>
        list.Where(t => t.Id == id).Select(t => t.Name).FirstOrDefault();

    private void ShowParts()
    {
        if (item == null) return;
        menu.Show(VideoText.T("vid.parts", "Parts"), item.Parts.Select((p, i) => MenuEntry.Act(p.Label, () => StartPart(i, p.IsDisc ? PlayerRequest.AskTitle : PlayerRequest.Default, false),
            VideoLibrary.KindLabel(p.Source), i == partIndex)).ToList(), partIndex);
    }

    /// <summary>Where a chapter's own name is kept: the part, the disc's title and the chapter.</summary>
    private string ChapterKey(int chapter)
    {
        int title = -1;
        try { if (player != null && discMode) title = player.Title; } catch { /* no titles */ }
        return partIndex + ":" + title + ":" + chapter;
    }

    /// <summary>A chapter's name: the one given by hand in the library, else the file's own, else "Chapter n".</summary>
    private string ChapterName(int chapter, string? fromFile) =>
        item?.ChapterNames != null && item.ChapterNames.TryGetValue(ChapterKey(chapter), out string? own) && !string.IsNullOrWhiteSpace(own) ? own
        : !string.IsNullOrWhiteSpace(fromFile) ? fromFile!
        : VideoText.F("vid.chapter_n", "Chapter {0}", chapter + 1);

    /// <summary>The chapters (their names as shown, renamed ones included) and the one playing (the desktop mode's chapter menu).</summary>
    public (IReadOnlyList<(string Name, string Time, bool Renamed)> List, int Current) ChapterList()
    {
        if (player == null || item == null) return (Array.Empty<(string, string, bool)>(), -1);
        var chapters = player.FullChapterDescriptions(-1);
        int count = Math.Max(chapters.Length, player.ChapterCount);
        List<(string, string, bool)> list = new();
        for (int i = 0; i < count; i++)
        {
            string? fromFile = i < chapters.Length ? chapters[i].Name : null;
            list.Add((ChapterName(i, fromFile), i < chapters.Length ? VideoEngine.FormatTime(chapters[i].TimeOffset) : "", item.ChapterNames?.ContainsKey(ChapterKey(i)) == true));
        }
        return (list, player.Chapter);
    }

    private int chapterTarget = -1;
    private bool chapterJumping, chapterMuteWas;
    private int chapterToken;

    /// <summary>
    /// A chapter chosen. On a disc, the jump is hidden: the picture fades to black, the sound is held, and the picture
    /// comes back once the new chapter has started (a disc's jump showed broken, grey frames and the sound stuttered).
    /// Quick presses one after another make one jump, to the last chapter asked for.
    /// </summary>
    public async void GoToChapter(int chapter)
    {
        if (player == null || chapter < 0) return;
        if (!discMode)
        {
            player.Chapter = chapter;
            return;
        }
        chapterTarget = chapter;
        int mine = ++chapterToken;
        // (the sound as it was before the first of quick presses, not the hold of the one before)
        if (!chapterJumping) chapterMuteWas = player.Mute;
        chapterJumping = true;
        CurtainDown();
        player.Mute = true;
        await Task.Delay(180);
        if (mine != chapterToken || player == null) return;
        try
        {
            if (player.ChapterCount > chapterTarget) player.Chapter = chapterTarget;
        }
        catch (Exception)
        {
            // (the disc refused the jump: it plays on where it was)
        }
        await Task.Delay(350);
        if (mine != chapterToken || player == null) return;
        player.Mute = chapterMuteWas;
        chapterJumping = false;
        CurtainUp(0, 300);
    }

    /// <summary>A chapter's own name (kept in the library only; empty: its own name back).</summary>
    public void RenameChapter(int chapter, string name)
    {
        if (item == null) return;
        item.ChapterNames ??= new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(name)) item.ChapterNames.Remove(ChapterKey(chapter));
        else item.ChapterNames[ChapterKey(chapter)] = name.Trim();
        if (item.ChapterNames.Count == 0) item.ChapterNames = null;
        library.Save();
    }

    private void ShowChapters()
    {
        if (player == null) return;
        var chapters = player.FullChapterDescriptions(-1);
        int current = player.Chapter;
        List<MenuEntry> rows = chapters.Select((c, i) => MenuEntry.Act(
            ChapterName(i, c.Name),
            () => GoToChapter(i),
            VideoEngine.FormatTime(c.TimeOffset) + "  ·  " + VideoEngine.FormatTime(c.Duration), i == current)).ToList();
        if (rows.Count == 0)
            rows = Enumerable.Range(0, player.ChapterCount).Select(i => MenuEntry.Act(ChapterName(i, null), () => GoToChapter(i), null, i == current)).ToList();
        if (item != null && TextAsked != null && rows.Count > 0)
            rows.Add(MenuEntry.Group(VideoText.T("vid.chapter_rename", "Rename the chapters…"), RenameChapters,
                VideoText.T("vid.chapter_rename_sub", "Only in the library: the file is not changed")));
        menu.Show(VideoText.T("vid.chapters", "Chapters"), rows, Math.Max(0, current));
    }

    /// <summary>
    /// The chapters' names, changed by hand (a concert DVD's "Chapter 7" becomes the song). Kept in the library only:
    /// the file or the disc is never touched. An empty name gives the chapter its own name back.
    /// </summary>
    private void RenameChapters()
    {
        if (player == null || item == null) return;
        var chapters = player.FullChapterDescriptions(-1);
        int count = Math.Max(chapters.Length, player.ChapterCount);
        int current = Math.Max(0, player.Chapter);
        List<MenuEntry> rows = Enumerable.Range(0, count).Select(i =>
        {
            string? fromFile = i < chapters.Length ? chapters[i].Name : null;
            string name = ChapterName(i, fromFile);
            bool renamed = item.ChapterNames?.ContainsKey(ChapterKey(i)) == true;
            return MenuEntry.Act(name, () => TextAsked?.Invoke(VideoText.F("vid.chapter_rename_one", "Name of chapter {0}", i + 1), renamed ? name : "", text =>
            {
                VideoItem? it = item;
                if (it == null) return;
                it.ChapterNames ??= new Dictionary<string, string>();
                if (string.IsNullOrWhiteSpace(text)) it.ChapterNames.Remove(ChapterKey(i));
                else it.ChapterNames[ChapterKey(i)] = text.Trim();
                if (it.ChapterNames.Count == 0) it.ChapterNames = null;
                library.Save();
                RenameChapters();
            }), renamed ? VideoText.T("vid.chapter_renamed", "Renamed (empty: its own name back)") : (i < chapters.Length ? VideoEngine.FormatTime(chapters[i].TimeOffset) : null), i == current);
        }).ToList();
        rows.Add(new MenuEntry { Label = "‹  " + VideoText.T("vid.h_back", "Back"), Activate = ShowChapters, IsBack = true });
        menu.Show(VideoText.T("vid.chapter_rename", "Rename the chapters…").TrimEnd('…'), rows, current);
    }

    private void ShowAudio()
    {
        if (player == null) return;
        int current = player.AudioTrack;
        List<MenuEntry> rows = player.AudioTrackDescription.Where(t => t.Id >= 0).Select(t => MenuEntry.Act(t.Name ?? ("#" + t.Id), () =>
        {
            player?.SetAudioTrack(t.Id);
            Toast(VideoText.T("vid.audio", "Audio") + ": " + t.Name);
        }, null, t.Id == current)).ToList();
        if (rows.Count == 0) rows.Add(new MenuEntry { Label = VideoText.T("vid.no_audio", "No audio tracks") });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.volume_row", "Volume"),
            Value = () => player == null ? "" : player.Mute ? VideoText.T("vid.muted", "Muted") : player.Volume + "%",
            Change = d => ChangeVolume(d * 5),
            Activate = () => { if (player != null) player.Mute = !player.Mute; },
            KeepOpen = true,
        });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.audio_delay", "Audio timing"),
            Value = () => ((player?.AudioDelay ?? 0) / 1000.0).ToString("+0;-0;0") + " ms",
            Change = d => player?.SetAudioDelay((player?.AudioDelay ?? 0) + d * 50_000),
            Activate = () => player?.SetAudioDelay(0),
            KeepOpen = true,
        });
        menu.Show(VideoText.T("vid.audio", "Audio"), rows, Math.Max(0, rows.FindIndex(r => r.Selected)));
    }

    /// <summary>Subtitles: on/off, the tracks of the video, files, downloads, timing, size and look.</summary>
    private void ShowSubtitles()
    {
        if (player == null || item == null) return;
        int current = player.Spu;
        List<MenuEntry> rows = new()
        {
            new MenuEntry
            {
                Label = VideoText.T("vid.sub_show", "Show subtitles"),
                Value = () => player != null && player.Spu >= 0 ? VideoText.T("vid.on", "On") : VideoText.T("vid.off", "Off"),
                Activate = ToggleSubtitles,
                Change = _ => ToggleSubtitles(),
                KeepOpen = true,
            },
        };
        rows.AddRange(player.SpuDescription.Where(t => t.Id >= 0).Select(t => MenuEntry.Act(t.Name ?? ("#" + t.Id), () =>
        {
            if (RestartForSubtitles(t.Id)) return;
            player?.SetSpu(t.Id);
            lastSpu = t.Id;
            Toast(VideoText.T("vid.subtitles", "Subtitles") + ": " + t.Name);
        }, null, t.Id == current)));
        if (rows.Count == 1) rows.Add(new MenuEntry { Label = VideoText.T("vid.no_subs", "This video has no subtitles of its own"), Detail = VideoText.T("vid.no_subs_sub", "Load a file or download some below") });

        rows.Add(MenuEntry.Act(VideoText.T("vid.sub_file", "Load a subtitle file…"), ShowSubtitleFiles));
        if (subtitles.CanSearch) rows.Add(MenuEntry.Act(VideoText.T("vid.sub_download", "Download subtitles (OpenSubtitles)…"), ShowSubtitleDownload, S.SubtitleLanguages));
        else rows.Add(new MenuEntry { Label = VideoText.T("vid.sub_download", "Download subtitles (OpenSubtitles)…"), Detail = VideoText.T("vid.sub_need_key", "Add an OpenSubtitles API key in Video settings") });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.sub_delay", "Subtitle timing"),
            Detail = VideoText.T("vid.sub_delay_sub", "← earlier · later →  ·  A resets"),
            Value = () => ((player?.SpuDelay ?? 0) / 1_000_000.0).ToString("+0.0;-0.0;0.0") + " s",
            Change = d => player?.SetSpuDelay((player?.SpuDelay ?? 0) + d * 100_000),
            Activate = () => player?.SetSpuDelay(0),
            KeepOpen = true,
        });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.s_sub_size", "Subtitle size"),
            Value = () => S.SubtitleScale + "%",
            Change = d => { S.SubtitleScale = Math.Clamp(S.SubtitleScale + d * 10, 50, 250); library.SaveSettings(); },
        });
        rows.Add(new MenuEntry
        {
            Label = VideoText.T("vid.sub_look", "Subtitle look"),
            Value = () => S.SubtitleLook switch
            {
                "box" => VideoText.T("vid.sub_look_box", "On a dark box"),
                "yellow" => VideoText.T("vid.sub_look_yellow", "Yellow"),
                _ => VideoText.T("vid.sub_look_outline", "White with outline"),
            },
            Change = d =>
            {
                string[] looks = { "outline", "box", "yellow" };
                S.SubtitleLook = looks[(Array.IndexOf(looks, S.SubtitleLook) + d + looks.Length) % looks.Length];
                library.SaveSettings();
            },
        });
        rows.Add(MenuEntry.Act(VideoText.T("vid.sub_apply", "Apply size and look now"), RestartHere, VideoText.T("vid.sub_apply_sub", "Reopens the video at this point")));
        menu.Show(VideoText.T("vid.subtitles", "Subtitles"), rows, Math.Max(0, rows.FindIndex(r => r.Selected)));
    }

    private void ToggleSubtitles()
    {
        if (player == null) return;
        if (player.Spu >= 0)
        {
            lastSpu = player.Spu;
            player.SetSpu(-1);
            Toast(VideoText.T("vid.subtitles", "Subtitles") + ": " + VideoText.T("vid.off", "Off"));
            return;
        }
        int[] ids = player.SpuDescription.Where(t => t.Id >= 0).Select(t => t.Id).ToArray();
        if (ids.Length == 0)
        {
            Toast(VideoText.T("vid.no_subs", "This video has no subtitles of its own"));
            return;
        }
        int id = ids.Contains(lastSpu) ? lastSpu : ids[0];
        if (RestartForSubtitles(id)) return;
        player.SetSpu(id);
        Toast(VideoText.T("vid.subtitles", "Subtitles") + ": " + (CurrentTrackName(player.SpuDescription.Select(t => (t.Id, (string?)t.Name)), id) ?? ""));
    }

    /// <summary>Reopens the video where it is now (new subtitle size or look need VLC to start again).</summary>
    private void RestartHere()
    {
        if (player == null || item == null) return;
        VideoItem it = item;
        int part = partIndex;
        int title = discMode ? player.Title : PlayerRequest.Default;
        long time = player.Time;
        it.ResumeMs = time;
        it.ResumePart = part;
        it.ResumeTitle = title;
        Open(it, part, title, true);
    }

    private void ShowSubtitleDownload()
    {
        downloadLanguage ??= S.SubtitleLanguages.Split(',', ';', ' ').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "en";
        List<string> languages = S.SubtitleLanguages.Split(',', ';', ' ').Select(l => l.Trim()).Where(l => l.Length > 0)
            .Concat(SubtitleLanguagesList).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        menu.Show(VideoText.T("vid.sub_download", "Download subtitles"), new List<MenuEntry>
        {
            new()
            {
                Label = VideoText.T("vid.sub_language", "Language"),
                Value = () => LanguageName(downloadLanguage!),
                Change = d =>
                {
                    int i = languages.FindIndex(l => l.Equals(downloadLanguage, StringComparison.OrdinalIgnoreCase));
                    downloadLanguage = languages[((i < 0 ? 0 : i) + d + languages.Count) % languages.Count];
                },
                KeepOpen = true,
            },
            MenuEntry.Act(VideoText.T("vid.sub_search", "Search"), () => SearchSubtitles(downloadLanguage!), VideoText.T("vid.sub_search_sub", "Results that match this exact file are marked ✓")),
            MenuEntry.Act(VideoText.T("vid.sub_search_all", "Search in all my languages"), () => SearchSubtitles(S.SubtitleLanguages), S.SubtitleLanguages),
        });
    }

    private static string LanguageName(string code)
    {
        try { return System.Globalization.CultureInfo.GetCultureInfo(code).NativeName + "  (" + code + ")"; }
        catch { return code; }
    }

    private void ShowSubtitleFiles()
    {
        if (item == null) return;
        List<string> files = SubtitleService.LocalFiles(item, item.Parts[partIndex]);
        List<MenuEntry> rows = files.Select(f => MenuEntry.Act(Path.GetFileName(f), () => LoadSubtitle(f), Path.GetDirectoryName(f))).ToList();
        rows.Add(MenuEntry.Act(VideoText.T("vid.browse", "Browse…"), () =>
        {
            menu.Close();
            browserLayer.Visibility = Visibility.Visible;
            string start = item.Parts[partIndex].Source == SourceKind.File ? Path.GetDirectoryName(item.Parts[partIndex].Path) ?? item.Folder : item.Folder;
            browser.Start(VideoText.T("vid.sub_file", "Load a subtitle file"), true, VideoLibrary.SubtitleExtensions, LoadSubtitle, start);
        }));
        menu.Show(VideoText.T("vid.sub_file", "Load a subtitle file"), rows);
    }

    private async void SearchSubtitles(string languages)
    {
        if (item == null) return;
        VideoItem current = item;
        VideoPart part = item.Parts[partIndex];
        int mine = session;
        menu.Show(VideoText.T("vid.sub_download", "Download subtitles"), new List<MenuEntry> { new() { Label = VideoText.T("vid.searching", "Searching…") } });
        try
        {
            List<SubtitleResult> found = await subtitles.SearchAsync(current, part, languages);
            if (mine != session || !menu.IsOpen) return;
            if (found.Count == 0)
            {
                menu.Replace(new List<MenuEntry> { new() { Label = VideoText.T("vid.nothing_found_subs", "No subtitles found") } });
                return;
            }
            menu.Replace(found.Select(r => MenuEntry.Act(r.Label, async () =>
            {
                Toast(VideoText.T("vid.downloading", "Downloading…"));
                try
                {
                    string file = await subtitles.DownloadAsync(current, r);
                    if (mine == session) LoadSubtitle(file);
                }
                catch (Exception ex)
                {
                    Toast(VideoText.T("vid.sub_failed", "Could not load the subtitles") + ": " + ex.Message);
                }
            })).ToList());
        }
        catch (Exception ex)
        {
            if (mine == session && menu.IsOpen) menu.Replace(new List<MenuEntry> { new() { Label = ex.Message } });
        }
    }

    /// <summary>The time under the mouse on the progress bar (and, while dragging, the bar follows the mouse).</summary>
    private void ShowBarPoint(double x)
    {
        if (player == null || bar.ActualWidth <= 0) return;
        long length = player.Length;
        if (length <= 0) return;
        double f = Math.Clamp(x / bar.ActualWidth, 0, 1);
        barHoverText.Text = VideoEngine.FormatTime((long)(length * f));
        barHover.Visibility = Visibility.Visible;
        Canvas.SetLeft(barHover, Math.Clamp(x - 30, 0, Math.Max(0, bar.ActualWidth - 70)));
        Canvas.SetTop(barHover, -30);
        if (dragging) barFill.Width = f * bar.ActualWidth;
    }

    /// <summary>
    /// Buttons for the disc's own menu when VLC's picture cannot be used (it is drawn by the app, so VLC gets no mouse): arrows, OK, the disc's
    /// "title menu", the list of the disc's parts. The controller's and keyboard's arrows and A do the same.
    /// </summary>
    private void BuildDiscPad()
    {
        Grid g = new();
        for (int i = 0; i < 3; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        }
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void PadKey(string glyph, int row, int col, uint navigate, string? label = null)
        {
            Border b = new()
            {
                Margin = new Thickness(3), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = label ?? glyph, FontFamily = label == null ? new FontFamily(IconFont) : style.Font, FontSize = label == null ? 22 : 16,
                    Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255));
            b.MouseLeave += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                player?.Navigate(navigate);
                Wake();
            };
            Grid.SetRow(b, row);
            Grid.SetColumn(b, col);
            g.Children.Add(b);
        }
        PadKey("\uE70E", 0, 1, 1);          // up
        PadKey("\uE76B", 1, 0, 3);          // left
        PadKey("", 1, 1, 0, "OK");
        PadKey("\uE76C", 1, 2, 4);          // right
        PadKey("\uE70D", 2, 1, 2);          // down

        Border Wide(string text, Action action, int row)
        {
            Border b = new()
            {
                Margin = new Thickness(3, 8, 3, 0), Padding = new Thickness(10, 7, 10, 8), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
                Child = new TextBlock { Text = text, FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
            };
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                action();
                Wake();
            };
            Grid.SetRow(b, row);
            Grid.SetColumnSpan(b, 3);
            g.Children.Add(b);
            return b;
        }
        Wide(VideoText.T("vid.pad_parts", "List of the disc's parts"), () =>
        {
            if (titles.Count > 0) ShowTitles();
            else StartPart(partIndex, PlayerRequest.AskTitle, false);
        }, 3);
        Wide(VideoText.T("vid.pad_menu", "Disc's title menu"), () => player?.Navigate(5), 4);
        discPad.Child = g;
    }

    // ================================================================ the disc's own menu, in VLC's picture

    private void BuildNativeLayer()
    {
        nativeLayer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        nativeLayer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        nativeLayer.Children.Add(nativeHost);

        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
        texts.Children.Add(nativeTitle);
        texts.Children.Add(nativeHint);
        texts.Children.Add(nativeHints);
        g.Children.Add(texts);
        Grid.SetColumn(nativeButtons, 1);
        g.Children.Add(nativeButtons);
        nativeStrip.Child = g;
        // behind the card: the video's backdrop, blurred and dark (the card fades into it at the top)
        Grid.SetRow(nativeBackdrop, 1);
        nativeLayer.Children.Add(nativeBackdrop);
        Grid.SetRow(nativeStrip, 1);
        nativeLayer.Children.Add(nativeStrip);

        // the strip's buttons look like the control bar's: no box, the app's text, a light glow and a little growth under the mouse
        void StripButton(string glyph, string label, Action action)
        {
            StackPanel content = new() { Orientation = Orientation.Horizontal };
            TextBlock icon = new() { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = 18, Foreground = style.Text, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(icon);
            TextBlock text = new() { Text = label, FontSize = 15, Foreground = style.Text, Margin = new Thickness(8, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center };
            nativeLabels.Add(text);
            nativeIcons.Add(icon);
            content.Children.Add(text);
            Border b = new()
            {
                Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(14, 8, 16, 9), CornerRadius = new CornerRadius(style.RowRadius), Cursor = Cursors.Hand,
                Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(style.PanelStroke), Child = content,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
            };
            b.MouseEnter += (_, _) =>
            {
                b.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
                b.BorderBrush = style.AccentBrush;
                icon.Foreground = style.AccentBrush;
                Grow(b, 1.05);
            };
            b.MouseLeave += (_, _) =>
            {
                b.Background = Brushes.Transparent;
                b.BorderBrush = new SolidColorBrush(style.PanelStroke);
                icon.Foreground = style.Text;
                Grow(b, 1.0);
            };
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                action();
                UpdateNative();
            };
            nativeButtons.Children.Add(b);
        }
        StripButton("\uE700", VideoText.T("vid.pad_menu", "Disc's title menu"), () => player?.Navigate(5));
        StripButton("\uE8FD", VideoText.T("vid.pad_parts", "List of the disc's parts"), () => StartPart(partIndex, PlayerRequest.AskTitle, false));
        StripButton("\uE713", VideoText.T("vid.b_more", "More"), OpenMenu);
        StripButton("\uE71A", VideoText.T("vid.stop", "Stop"), Close);
    }

    /// <summary>Which picture is on screen: the app's (with its controls over it) or VLC's (the disc menu, with the strip under it).</summary>
    private void ApplyLayout()
    {
        bool vlcPicture = playerNative || handoffKeepNative;
        surface.Visibility = playerNative ? Visibility.Collapsed : Visibility.Visible;
        // the disc menu's strip and the player's own controls cross-fade into each other
        FadeTo(nativeLayer, vlcPicture, 320);
        FadeTo(osd, !vlcPicture, 320);
        // over VLC's picture the overlay must let the mouse through to the strip (its menus still take it)
        osdRoot.Background = vlcPicture ? null : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        UpdateNative();
    }

    /// <summary>
    /// A window inside the app always covers what the app draws there, so VLC's picture steps aside while one of the app's
    /// menus, the file browser or a message is on screen (the disc keeps playing).
    /// </summary>
    private void UpdateNative()
    {
        bool show = (handoffKeepNative || (playerNative && started && DateTime.Now >= nativeReadyAt && center.Visibility != Visibility.Visible))
            && !menu.IsOpen && browserLayer.Visibility != Visibility.Visible;
        Visibility v = show ? Visibility.Visible : Visibility.Hidden;
        if (nativeHost.Visibility != v) nativeHost.Visibility = v;
    }

    private void NativeTick()
    {
        if (player == null) return;
        // (the window it is in: the player's, or the desktop mode's when it lent its picture there)
        if ((Window.GetWindow(nativeHost) ?? Window.GetWindow(this)) is Window w) nativeHost.ReturnKeyboard(new System.Windows.Interop.WindowInteropHelper(w).Handle);
        nativeTitle.Text = osdTitle.Text;
        nativeHint.Text = DateTime.Now < toastUntil ? toastText.Text : VideoText.T("vid.disc_mode_pointer", "Disc menu: click the buttons, or use the arrows and OK");
        FillHints(nativeHints, new List<(VCmd, string)>
        {
            (VCmd.Accept, VideoText.T("vid.h_choose", "Choose")),
            (VCmd.Left, VideoText.T("vid.h_move", "Move")),
            (VCmd.Options, VideoText.T("vid.h_menu", "Menu")),
            (VCmd.Back, S.KeepPlaying(library.Mode) ? VideoText.T("vid.h_back", "Back") : VideoText.T("vid.h_stop", "Stop")),
        }, ref nativeHintsShown);
        UpdateNative();
        if (!started || item == null) return;

        // The movie itself started from the disc's menu (a long title): the app draws it again, with every control over it,
        // from the same point, with the audio and subtitles chosen in the disc's menu. Blu-ray menus keep VLC's picture
        // (their titles are numbered differently without the menu).
        if (item.Parts[partIndex].Source == SourceKind.BluRayFolder) return;
        // only from VLC's DVD reader (it lists the disc's titles): a disc read as a plain file has no real length
        bool feature = player.TitleCount > 0 && player.Length >= FeatureMs && player.Length < 12L * 3600 * 1000 && player.Time > 0 && (player.Title > 0 || player.TitleCount == 1);
        if (!feature)
        {
            featureSince = DateTime.MaxValue;
            return;
        }
        if (featureSince == DateTime.MaxValue)
        {
            featureSince = DateTime.Now;
            return;
        }
        if (DateTime.Now - featureSince < TimeSpan.FromSeconds(1.5)) return;
        featureSince = DateTime.MaxValue;
        VideoEngine.Mark($"filme começou no título {player.Title} ({player.Length / 1000} s): o app assume a imagem");
        // Picked from the disc's menu (a chapter, a song, "play"): the new player starts at that chapter — a clean start,
        // no seek (a seek in a DVD shows broken grey frames and drops the sound for a moment) — and the old one pauses
        // now, so the sound does not play, stop and come back. Further into a chapter: follow the old one's time.
        handoffChapter = -1;
        handoffByChapter = false;
        try
        {
            int chapter = player.Chapter;
            var chapters = player.FullChapterDescriptions(-1);
            if (chapter >= 0 && chapter < chapters.Length && player.Time - chapters[chapter].TimeOffset < 10_000)
            {
                handoffChapter = chapter;
                handoffByChapter = true;
            }
            else if (chapter >= 0 && chapters.Length == 0 && player.Time < 10_000)
            {
                handoffChapter = 0;
                handoffByChapter = true;
            }
        }
        catch { /* no chapters: by time */ }
        handoffMs = handoffByChapter ? -1 : player.Time + 1500;   // where the old player will be when the new one is ready (checked again then)
        handoffAudio = player.AudioTrack;
        handoffSpu = player.Spu;
        int title = player.Title;
        if (handoffByChapter)
        {
            try { player.SetPause(true); } catch { /* ignore */ }
        }
        HandOff(title);
    }

    private void HandOff(int title)
    {
        ReleaseOutgoing();
        outgoing = player;
        outgoingMedia = media;
        player = null;   // its events are ignored from now on
        media = null;
        handoffKeepNative = true;
        handoffSince = DateTime.Now;
        handoffReadySince = DateTime.MaxValue;
        try
        {
            CreatePlayer(false);
            if (player != null) player.Mute = true;   // silent until it takes over (the old one still plays the sound)
            StartPart(partIndex, title, false);
        }
        catch (Exception ex)
        {
            VideoEngine.Mark("troca: " + ex.Message);
            FinishHandOff();
        }
    }

    /// <summary>The app's player shows the movie: the old one (VLC's picture) goes.</summary>
    private void FinishHandOff()
    {
        if (!handoffKeepNative) return;
        handoffKeepNative = false;
        try
        {
            if (outgoing != null && player != null)
            {
                // following the old one's time: only a big difference is corrected (each seek shows broken frames for a moment)
                long now = outgoing.Time;
                if (!handoffByChapter && now > 0 && Math.Abs(player.Time - now) > 4000) player.Time = now;
                player.Mute = false;
            }
            handoffByChapter = false;
        }
        catch { /* ignore */ }
        ReleaseOutgoing();
        ApplyLayout();
        VideoEngine.Mark("o app assumiu a imagem");
    }

    private void ReleaseOutgoing()
    {
        MediaPlayer? p = outgoing;
        Media? m = outgoingMedia;
        outgoing = null;
        outgoingMedia = null;
        if (p == null) return;
        Task previous = lastStop;
        lastStop = Task.Run(async () =>
        {
            try { await previous; } catch { /* ignore */ }
            try { p.Stop(); } catch { /* ignore */ }
            try { m?.Dispose(); } catch { /* ignore */ }
            try { p.Dispose(); } catch { /* ignore */ }
        });
    }

    /// <summary>During a hand-over: is the new player showing the movie at the right point?</summary>
    private void HandOffTick()
    {
        if (!handoffKeepNative || player == null) return;
        bool ready = started && titlesHandled && pendingSeek < 0 && pendingChapter < 0 && handoffChapter < 0 && player.Time > 0;
        if (!ready) handoffReadySince = DateTime.MaxValue;
        else if (handoffReadySince == DateTime.MaxValue) handoffReadySince = DateTime.Now;
        // restarting a chapter: the picture switches as soon as the new one plays (the old one is paused, its picture still)
        TimeSpan settle = TimeSpan.FromMilliseconds(handoffByChapter ? 250 : 600);
        if ((ready && DateTime.Now - handoffReadySince > settle) || DateTime.Now - handoffSince > TimeSpan.FromSeconds(12))
            FinishHandOff();
    }

    private static double? ParseAspect(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        string[] p = text.Split(':');
        return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
            && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double b) && b > 0 ? a / b : null;
    }

    /// <summary>The video's real shape (DVDs store 16:9 pictures in 720×480 pixels, with wide pixels).</summary>
    private System.Windows.Threading.DispatcherTimer? shapeWatch;

    /// <summary>
    /// A disc says its real shape (16:9 for an anamorphic 720×576) only once it is running, and not always at the first
    /// event: it is asked again for a few seconds, until the video itself has answered.
    /// </summary>
    private void WatchForShape()
    {
        sarSeen = false;
        DetectAspect();
        Nudge();
        shapeWatch ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        int tries = 0;
        shapeWatch.Stop();
        shapeWatch.Tick -= ShapeTick;
        void ShapeTick(object? sender, EventArgs e)
        {
            double before = surface.ShownAspect;
            DetectAspect();
            // (the picture's shape changed since the last look: the room is laid out again with it)
            if (Math.Abs(surface.ShownAspect - before) > 0.005) Nudge();
            // a disc says its pixel shape (SAR) late, and a few looks after it still say the same: done (or a minute)
            bool disc = !surface.LockShape;   // a disc changes shape with its titles (menu 4:3, film 16:9): watched all along
            if (++tries < (disc ? 3600 : 60) && (disc || !(sarSeen && tries > 4))) return;
            shapeWatch!.Stop();
            shapeWatch.Tick -= ShapeTick;
        }
        shapeWatch.Tick += ShapeTick;
        shapeWatch.Start();
    }

    private bool sarSeen;

    private static string ShapesFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HtpcShared", "picture-shapes.txt");

    private int RememberedShape(string id)
    {
        try
        {
            if (id.Length == 0 || !File.Exists(ShapesFile)) return 0;
            foreach (string line in File.ReadLines(ShapesFile))
            {
                int tab = line.LastIndexOf('\t');
                if (tab > 0 && line[..tab] == id && int.TryParse(line[(tab + 1)..], out int i) && i >= 0 && i < Aspects.Length) return i;
            }
        }
        catch { /* not remembered */ }
        return 0;
    }

    private void RememberShape(int index)
    {
        try
        {
            string id = item?.Id ?? "";
            if (id.Length == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(ShapesFile)!);
            List<string> lines = File.Exists(ShapesFile) ? File.ReadAllLines(ShapesFile).Where(l => !l.StartsWith(id + "\t", StringComparison.Ordinal)).ToList() : new();
            if (index > 0) lines.Add(id + "\t" + index);
            File.WriteAllLines(ShapesFile, lines);
        }
        catch { /* not saved */ }
    }
    private readonly Dictionary<string, string> notes = new();

    /// <summary>One line in the trace when what the player says about the shape changes (not on every look).</summary>
    private void Note(string kind, string what)
    {
        if (notes.TryGetValue(kind, out string? last) && last == what) return;
        notes[kind] = what;
        VideoEngine.Mark("forma: " + what);
    }

    /// <summary>
    /// What a change of mode did by accident, done on purpose: the picture's room changes by a pixel and back, so VLC's own
    /// window (or the bitmap's frame) is laid out again with the shape the video has now.
    /// </summary>
    private void Nudge()
    {
        try
        {
            surface.InvalidateMeasure();
            nativeHost.InvalidateMeasure();
            Thickness was = nativeHost.Margin;
            nativeHost.Margin = new Thickness(was.Left, was.Top, was.Right + 1, was.Bottom);
            Dispatcher.BeginInvoke(new Action(() => nativeHost.Margin = was), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch { /* the picture is not there */ }
    }

    private void DetectAspect()
    {
        try
        {
            // the picture's real size from the player itself (a disc mid-play has it when the tracks do not)
            if (player is { IsPlaying: true })
            {
                uint px = 0, py = 0;
                if (player.Size(0, ref px, ref py) && px > 0 && py > 0) surface.SetVideoSize(px, py);
                Note("tamanho", $"tamanho do player {px}x{py}");
            }
            Media? m = player?.Media ?? media;
            if (m == null) return;
            foreach (var t in m.Tracks)
            {
                if (t.TrackType != TrackType.Video) continue;
                var v = t.Data.Video;
                if (v.Width == 0 || v.Height == 0) continue;
                bool hasSar = v.SarNum > 0 && v.SarDen > 0;
                double sar = hasSar ? (double)v.SarNum / v.SarDen : 1;
                if (hasSar) sarSeen = true;
                Note("trilha", $"trilha {v.Width}x{v.Height} sar {v.SarNum}/{v.SarDen}");
                surface.SetSourceAspect(v.Width * sar / v.Height, known: true);
                return;
            }
        }
        catch
        {
            // no track information yet
        }
    }

    // ================================================================ the control bar

    /// <summary>
    /// A button of the control bar, drawn like the app's Now Playing buttons: the icon pack's icon (or a glyph when the pack
    /// has none), no box, a light glow and a little growth under the mouse, the play button in a circle with a thin ring.
    /// A label (small, dim) only where it says something: volume, subtitles, audio, chapter.
    /// </summary>
    private BarButton AddButton(StackPanel panel, string glyph, string label, Action activate, Action<int>? adjust = null, string kind = "", bool main = false, bool showLabel = false)
    {
        BarButton b = new() { Activate = activate, Adjust = adjust, Kind = kind, Glyph = glyph, Main = main };
        b.Icon.FontFamily = new FontFamily(IconFont);
        b.Icon.HorizontalAlignment = HorizontalAlignment.Center;
        b.Icon.VerticalAlignment = VerticalAlignment.Center;
        b.IconHost.Content = b.Icon;
        b.Label.Text = label;
        b.Label.FontSize = 12;
        b.Label.Margin = new Thickness(0, 3, 0, 0);
        b.Label.HorizontalAlignment = HorizontalAlignment.Center;
        b.Label.MaxWidth = 130;
        b.Label.TextTrimming = TextTrimming.CharacterEllipsis;
        b.Label.Visibility = showLabel ? Visibility.Visible : Visibility.Collapsed;
        SetIcon(b, kind, glyph);

        double side = main ? 64 : 50;
        Border circle = new()
        {
            Width = side, Height = side, CornerRadius = new CornerRadius(main ? side / 2 : 10),
            BorderThickness = new Thickness(2), BorderBrush = main ? new SolidColorBrush(Color.FromArgb(0x59, 255, 255, 255)) : Brushes.Transparent,
            Background = Brushes.Transparent, Child = b.IconHost, HorizontalAlignment = HorizontalAlignment.Center,
        };
        StackPanel stack = new() { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(circle);
        stack.Children.Add(b.Label);
        b.View.Child = stack;
        b.View.Tag = circle;
        b.View.Padding = new Thickness(4, 2, 4, 2);
        b.View.Margin = new Thickness(2, 0, 2, 0);
        b.View.Background = Brushes.Transparent;
        b.View.Cursor = Cursors.Hand;
        b.View.RenderTransformOrigin = new Point(0.5, 0.5);
        b.View.RenderTransform = new ScaleTransform(1, 1);
        b.View.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            b.Activate();
            Wake();
            UpdateBar();
        };
        b.View.MouseEnter += (_, _) =>
        {
            circle.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
            Grow(b.View, 1.08);
        };
        b.View.MouseLeave += (_, _) =>
        {
            Grow(b.View, 1.0);
            HighlightBar();
        };
        if (adjust != null)
            b.View.MouseWheel += (_, e) =>
            {
                e.Handled = true;
                adjust(e.Delta > 0 ? 1 : -1);
                UpdateBar();
            };
        panel.Children.Add(b.View);
        buttons.Add(b);
        return b;
    }

    /// <summary>The icon pack's icon for this kind, or the glyph.</summary>
    private void SetIcon(BarButton b, string kind, string glyph)
    {
        double size = b.Main ? 32 : 24;
        // the same icon is already up: nothing to do (UpdateBar runs often)
        if (kind.Length > 0 && b.Kind == kind && !ReferenceEquals(b.IconHost.Content, b.Icon)) return;
        if (kind.Length > 0 && style.Icon?.Invoke(kind, size) is FrameworkElement icon)
        {
            b.IconHost.Content = icon;
        }
        else
        {
            b.Icon.Text = glyph;
            b.Icon.FontSize = size;
            b.IconHost.Content = b.Icon;
        }
        b.Kind = kind;
        b.Glyph = glyph;
    }

    private static void Grow(UIElement e, double to)
    {
        if (e.RenderTransform is not ScaleTransform scale || scale.IsFrozen) return;
        DoubleAnimation a = new(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    private void BuildControlBar()
    {
        // like the app's Now Playing: previous · play (in its circle) · next, with the jumps of 10 s around play
        AddButton(leftButtons, "\uE892", VideoText.T("vid.b_prev", "Previous"), () => StepChapter(-1), kind: "prev");
        AddButton(leftButtons, "\uEB9E", "−10 s", () => Seek(-10_000));
        playButton = AddButton(leftButtons, "\uE769", VideoText.T("vid.pause", "Pause"), TogglePause, kind: "pause", main: true);
        AddButton(leftButtons, "\uEB9D", "+10 s", () => Seek(10_000));
        AddButton(leftButtons, "\uE893", VideoText.T("vid.b_next", "Next"), () => StepChapter(1), kind: "next");

        volumeButton = AddButton(rightButtons, "\uE767", "100%", () =>
        {
            if (player == null) return;
            player.Mute = !player.Mute;
            Toast(player.Mute ? VideoText.T("vid.muted", "Muted") : VideoText.F("vid.volume", "Volume {0}%", player.Volume));
        }, d => ChangeVolume(d * 5), kind: "volume", showLabel: true);
        // the volume button: its level under the icon, like the app's volume bar
        StackPanel volumeStack = (StackPanel)volumeButton.View.Child;
        volumeTrack.Child = volumeFill;
        volumeTrack.Margin = new Thickness(0, 2, 0, 0);
        volumeTrack.HorizontalAlignment = HorizontalAlignment.Center;
        volumeStack.Children.Insert(1, volumeTrack);

        subsButton = AddButton(rightButtons, "\uE7F0", VideoText.T("vid.subtitles", "Subtitles"), ShowSubtitles, showLabel: true);
        audioButton = AddButton(rightButtons, "\uE8D6", VideoText.T("vid.audio", "Audio"), ShowAudio, showLabel: true);
        chaptersButton = AddButton(rightButtons, "\uE8FD", VideoText.T("vid.chapters", "Chapters"), ShowChaptersOrParts, showLabel: true);
        AddButton(rightButtons, "\uE713", VideoText.T("vid.b_more", "More"), OpenMenu);
        AddButton(rightButtons, "\uE71A", VideoText.T("vid.b_stop", "Stop"), Close);
    }

    /// <summary>The list button: chapters, the parts of a set, or the titles of a disc.</summary>
    private void ShowChaptersOrParts()
    {
        if (player == null || item == null) return;
        if (discMode && titles.Count > 1 && player.ChapterCount <= 1) ShowTitles();
        else if (player.ChapterCount > 1) ShowChapters();
        else if (item.Parts.Count > 1) ShowParts();
        else if (discMode && titles.Count > 0) ShowTitles();
        else Toast(VideoText.T("vid.no_chapters", "This video has no chapters"));
    }

    private void UpdateBar()
    {
        if (player == null || item == null) return;
        try
        {
            bool playing = player.IsPlaying;
            SetIcon(playButton, playing ? "pause" : "play", playing ? "\uE769" : "\uE768");
            playButton.Label.Text = playing ? VideoText.T("vid.pause", "Pause") : VideoText.T("vid.resume", "Play");
            int volume = player.Volume;
            bool silent = player.Mute || volume == 0;
            SetIcon(volumeButton, silent ? "volume_off" : "volume", silent ? "\uE74F" : "\uE767");
            volumeButton.Label.Text = player.Mute ? VideoText.T("vid.muted", "Muted") : volume + "%";
            volumeFill.Width = Math.Clamp(volume / 150.0, 0, 1) * volumeTrack.Width;
            volumeFill.Opacity = player.Mute ? 0.35 : 1;
            string? sub = player.Spu >= 0 ? CurrentTrackName(player.SpuDescription.Select(t => (t.Id, (string?)t.Name)), player.Spu) : null;
            subsButton.Label.Text = sub ?? VideoText.T("vid.off", "Off");
            subsButton.Icon.Opacity = player.Spu >= 0 ? 1 : 0.55;
            string? audio = CurrentTrackName(player.AudioTrackDescription.Select(t => (t.Id, (string?)t.Name)), player.AudioTrack);
            audioButton.Label.Text = audio ?? VideoText.T("vid.audio", "Audio");
            int chapters = player.ChapterCount;
            chaptersButton.Label.Text = chapters > 1 ? VideoText.F("vid.b_chapter", "Chapter {0}/{1}", Math.Max(1, player.Chapter + 1), chapters)
                : item.Parts.Count > 1 ? item.Parts[partIndex].Label
                : discMode && titles.Count > 0 ? VideoText.F("vid.title_n", "Title {0}", player.Title + 1)
                : VideoText.T("vid.chapters", "Chapters");
        }
        catch
        {
            // closing
        }
    }

    private void SetBarFocus(int index)
    {
        barFocus = index;
        if (index >= 0) Wake();
        HighlightBar();
        UpdateLabels();
    }

    private void MoveBar(int d)
    {
        if (buttons.Count == 0) return;
        barFocus = ((barFocus < 0 ? 0 : barFocus) + d + buttons.Count) % buttons.Count;
        HighlightBar();
        UpdateLabels();
    }

    private void HighlightBar()
    {
        for (int i = 0; i < buttons.Count; i++)
        {
            bool on = i == barFocus;
            BarButton b = buttons[i];
            if (b.View.Tag is Border circle)
            {
                circle.Background = on ? new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)) : Brushes.Transparent;
                circle.BorderBrush = on ? style.AccentBrush : b.Main ? new SolidColorBrush(Color.FromArgb(0x59, 255, 255, 255)) : Brushes.Transparent;
            }
            b.Label.Foreground = on ? style.Text : style.Secondary;
            if (b.IconHost.Content is Control c) c.Foreground = on ? style.AccentBrush : style.Text;
            else b.Icon.Foreground = on ? style.AccentBrush : style.Text;
        }
    }

    // ================================================================ commands

    public bool Handle(VCmd cmd)
    {
        bool done = HandleCore(cmd);
        UpdateNative();
        return done;
    }

    private bool HandleCore(VCmd cmd)
    {
        if (!IsOpen) return false;
        Wake();
        if (browserLayer.Visibility == Visibility.Visible)
        {
            browser.Handle(cmd);
            return true;
        }
        if (menu.IsOpen) return menu.Handle(cmd);

        if (player == null)
        {
            if (cmd is VCmd.Back or VCmd.Stop or VCmd.Accept) Close();
            return true;
        }

        if (pickingFrame && HandlePickFrame(cmd)) return true;

        // the control bar: ←/→ move, A presses, ↑/↓ change the volume (on the volume button), B or X leave it
        if (barFocus >= 0)
        {
            switch (cmd)
            {
                case VCmd.Left: MoveBar(-1); return true;
                case VCmd.Right: MoveBar(1); return true;
                case VCmd.Accept:
                    buttons[barFocus].Activate();
                    UpdateBar();
                    return true;
                case VCmd.Up:
                case VCmd.Down:
                    if (buttons[barFocus].Adjust is Action<int> adjust) adjust(cmd == VCmd.Up ? 1 : -1);
                    else if (cmd == VCmd.Up) SetBarFocus(-1);
                    UpdateBar();
                    return true;
                case VCmd.Back:
                case VCmd.Options:
                    SetBarFocus(-1);
                    return true;
            }
        }

        // the disc's own menu: arrows and A go to the disc
        if (InDiscMenu || playerNative)
        {
            switch (cmd)
            {
                case VCmd.Accept: player.Navigate(0); return true;
                case VCmd.Up: player.Navigate(1); return true;
                case VCmd.Down: player.Navigate(2); return true;
                case VCmd.Left: player.Navigate(3); return true;
                case VCmd.Right: player.Navigate(4); return true;
            }
        }

        switch (cmd)
        {
            case VCmd.Accept:
            case VCmd.PlayPause:
                TogglePause();
                break;
            case VCmd.Left: Seek(-10_000); break;
            case VCmd.Right: Seek(10_000); break;
            case VCmd.SeekBack: Seek(-60_000); break;
            case VCmd.SeekForward: Seek(60_000); break;
            case VCmd.Up:
            case VCmd.VolumeUp:
                ChangeVolume(5);
                break;
            case VCmd.Down:
            case VCmd.VolumeDown:
                ChangeVolume(-5);
                break;
            case VCmd.Mute:
                player.Mute = !player.Mute;
                Toast(player.Mute ? VideoText.T("vid.muted", "Muted") : VideoText.F("vid.volume", "Volume {0}%", player.Volume));
                break;
            case VCmd.Prev: StepChapter(-1); break;
            case VCmd.Next: StepChapter(1); break;
            case VCmd.PageUp: Seek(-60_000); break;
            case VCmd.PageDown: Seek(60_000); break;
            case VCmd.Options:
                if (playerNative) OpenMenu();   // no control bar over VLC's own picture: the player menu
                else SetBarFocus(buttons.IndexOf(playButton));
                break;
            case VCmd.Info:
                osdPinned = !osdPinned;
                break;
            case VCmd.Back:
                // Back keeps it playing in the background (option); Stop always ends it
                if (S.KeepPlaying(library.Mode)) SendToBackground();   // Media Center: its home screen and mini mode show it
                else Close();
                break;
            case VCmd.Stop:
                Close();
                break;
        }
        return true;
    }

    private void TogglePause()
    {
        if (player == null) return;
        if (waitingForTitle)
        {
            ShowTitles();
            return;
        }
        if (player.IsPlaying)
        {
            player.SetPause(true);
            SetCenter("❚❚");
        }
        else
        {
            if (player.State is VLCState.Ended or VLCState.Stopped && media != null) player.Play(media);
            else player.SetPause(false);
            SetCenter(null);
        }
    }

    private void Seek(long deltaMs)
    {
        if (player == null || !player.IsSeekable) return;
        long length = player.Length;
        long target = Math.Max(0, player.Time + deltaMs);
        if (length > 0) target = Math.Min(target, length - 1000);
        player.Time = target;
        Toast((deltaMs > 0 ? "» " : "« ") + VideoEngine.FormatTime(target));
    }

    private void StepChapter(int d)
    {
        if (player == null || item == null) return;
        if (player.ChapterCount > 1 && discMode)
        {
            // a disc: through GoToChapter (the jump hidden; quick presses counted from the chapter already asked for)
            int from = chapterJumping && chapterTarget >= 0 ? chapterTarget : player.Chapter;
            int to = from + Math.Sign(d);
            if (to >= player.ChapterCount && partIndex + 1 < item.Parts.Count) { StartPart(partIndex + 1, PlayerRequest.Default, false); return; }
            to = Math.Clamp(to, 0, player.ChapterCount - 1);
            if (to != from) GoToChapter(to);
            Toast(VideoText.F("vid.chapter_of", "Chapter {0} of {1}", to + 1, player.ChapterCount));
            return;
        }
        if (player.ChapterCount > 1)
        {
            if (d > 0)
            {
                if (player.Chapter + 1 < player.ChapterCount) player.NextChapter();
                else if (partIndex + 1 < item.Parts.Count) StartPart(partIndex + 1, PlayerRequest.Default, false);
            }
            else
            {
                // like a disc player: back goes to the start of this chapter first
                var chapters = player.FullChapterDescriptions(-1);
                int c = player.Chapter;
                if (c >= 0 && c < chapters.Length && player.Time - chapters[c].TimeOffset > 4000) player.Time = chapters[c].TimeOffset;
                else player.PreviousChapter();
            }
            Toast(VideoText.F("vid.chapter_of", "Chapter {0} of {1}", Math.Max(1, player.Chapter + 1), player.ChapterCount));
            return;
        }
        if (d > 0 && partIndex + 1 < item.Parts.Count) StartPart(partIndex + 1, PlayerRequest.Default, false);
        else if (d < 0 && partIndex > 0) StartPart(partIndex - 1, PlayerRequest.Default, false);
        else Seek(d * 300_000);
    }

    private void ChangeVolume(int delta)
    {
        if (player == null) return;
        int v = Math.Clamp(player.Volume + delta, 0, 150);
        player.Volume = v;
        player.Mute = false;
        Toast(VideoText.F("vid.volume", "Volume {0}%", v));
    }

    // ================================================================ overlay helpers

    private void Wake()
    {
        lastActivity = DateTime.Now;
        if (!osdVisible)
        {
            osdVisible = true;
            osd.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
            osdRoot.Cursor = null;
        }
    }

    // ---- choosing a frame: the video pauses; ← → move 1 s, ↑ ↓ 10 s, RB / Page Down one frame on, A takes it as the cover,
    //      the options button as the backdrop, B stops choosing (the video stays paused)
    private bool pickingFrame, pickOnStart;
    private bool pickWide;   // chosen from "Choose a backdrop": A takes the backdrop (the options button the cover)

    /// <summary>The next video that opens starts in "choose a frame" (from the library's Choose a cover / backdrop).</summary>
    public void PickFrameOnStart(bool wide = false)
    {
        pickOnStart = true;
        pickWide = wide;
    }

    public void StartPickingFrame() => StartPickingFrame(pickWide);

    public void StartPickingFrame(bool wide)
    {
        if (player == null) return;
        pickWide = wide;
        pickingFrame = true;
        if (player.IsPlaying) player.SetPause(true);
        PickHint();
    }

    private void PickHint() => Toast(pickWide
        ? VideoText.T("vid.frame_pick_hint_wide", "Choosing a frame: ◀ ▶ 1 s · ▲ ▼ 10 s · RB next frame · A backdrop · ☰ cover · B done")
        : VideoText.T("vid.frame_pick_hint", "Choosing a frame: ◀ ▶ 1 s · ▲ ▼ 10 s · RB next frame · A cover · ☰ backdrop · B done"), 600);

    private bool HandlePickFrame(VCmd cmd)
    {
        if (player == null) return false;
        switch (cmd)
        {
            case VCmd.Left: SeekPaused(-1000); break;
            case VCmd.Right: SeekPaused(1000); break;
            case VCmd.Up: SeekPaused(10_000); break;
            case VCmd.Down: SeekPaused(-10_000); break;
            case VCmd.Next: player.NextFrame(); break;
            case VCmd.Prev: SeekPaused(-200); break;
            case VCmd.Accept:
                UseFrame(wide: pickWide);
                return true;
            case VCmd.Options:
                UseFrame(wide: !pickWide);
                return true;
            case VCmd.Back:
            case VCmd.Stop:
                pickingFrame = false;
                Toast(VideoText.T("vid.frame_pick_done", "Done choosing (still paused)"));
                return true;
            case VCmd.PlayPause:
                return false;   // play/pause still works
            default:
                return true;
        }
        PickHint();
        return true;
    }

    private void SeekPaused(long deltaMs)
    {
        if (player == null) return;
        long length = player.Length;
        long to = Math.Max(0, player.Time + deltaMs);
        if (length > 0) to = Math.Min(to, length - 500);
        player.Time = to;
        if (player.IsPlaying) player.SetPause(true);
        UpdateBar();
    }

    /// <summary>The picture on screen becomes the video's cover or backdrop.</summary>
    private async void UseFrame(bool wide)
    {
        if (item == null) return;
        BitmapSource? shot = playerNative ? null : surface.Snapshot();
        string file = System.IO.Path.Combine(VideoLibrary.ArtDir, item.Id + (wide ? "-fanart-frame-" : "-poster-frame-") + DateTime.Now.Ticks + ".jpg");
        bool saved = shot != null && FrameGrabber.Save(shot, file);
        if (!saved && player != null)
        {
            // the disc's own menu (VLC's window): VLC writes the picture itself
            try
            {
                System.IO.Directory.CreateDirectory(VideoLibrary.ArtDir);
                string png = System.IO.Path.ChangeExtension(file, ".png");
                if (player.TakeSnapshot(0, png, 0, 0))
                {
                    for (int i = 0; i < 30 && !System.IO.File.Exists(png); i++) await Task.Delay(100);
                    if (System.IO.File.Exists(png)) { file = png; saved = true; }
                }
            }
            catch { /* no picture */ }
        }
        if (!saved)
        {
            Toast(VideoText.T("vid.frame_failed", "The video could not be read for a picture"));
            return;
        }
        if (wide)
        {
            ImageLoader.Forget(item.Fanart);
            item.Fanart = file;
        }
        else
        {
            ImageLoader.Forget(item.Poster);
            item.Poster = file;
            item.PosterIsFrame = false;   // chosen by hand
        }
        item.Scraped = true;
        library.Save();
        library.RaiseChanged();
        Toast(VideoText.T("vid.cover_set", "Picture changed"));
    }

    public void Toast(string text) => Toast(text, 1.6);

    private void Toast(string text, double seconds)
    {
        toastText.Text = text;
        toastUntil = DateTime.Now.AddSeconds(seconds);
        toast.BeginAnimation(OpacityProperty, null);
        toast.Opacity = 1;
    }

    private void SetCenter(string? text)
    {
        center.Text = text ?? "";
        center.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        if (text == null) osdPinned = false;
    }

    private void UpdateLabels()
    {
        if (item == null) return;
        osdTitle.Text = item.DisplayTitle;
        List<string> parts = new();
        if (item.Parts.Count > 1) parts.Add(item.Parts[partIndex].Label);
        try
        {
            if (player != null && discMode && player.TitleCount > 0 && !waitingForTitle) parts.Add(VideoText.F("vid.title_n", "Title {0}", player.Title + 1));
            if (player != null && player.ChapterCount > 1) parts.Add(VideoText.F("vid.chapter_of", "Chapter {0} of {1}", Math.Max(1, player.Chapter + 1), player.ChapterCount));
            if (player != null && Math.Abs(rate - 1) > 0.01) parts.Add(rate.ToString("0.##") + "×");
        }
        catch
        {
            // closing
        }
        osdSub.Text = string.Join("   ·   ", parts);

        List<(VCmd Cmd, string Label)> hints = new();
        void H(VCmd c, string label) => hints.Add((c, label));
        if (discMenuMode && player != null && player.Length < 5 * 60 * 1000)
        {
            H(VCmd.Accept, VideoText.T("vid.h_choose", "Choose"));
            H(VCmd.Options, VideoText.T("vid.h_menu", "Menu"));
        }
        else if (barFocus >= 0)
        {
            H(VCmd.Accept, VideoText.T("vid.h_choose", "Choose"));
            H(VCmd.Left, VideoText.T("vid.h_move", "Move"));
            if (barFocus < buttons.Count && buttons[barFocus].Adjust != null) H(VCmd.Up, VideoText.T("vid.volume_row", "Volume"));
            H(VCmd.Options, VideoText.T("vid.h_leave_bar", "Hide controls"));
        }
        else
        {
            H(VCmd.Accept, VideoText.T("vid.h_pause", "Pause"));
            H(VCmd.Left, VideoText.T("vid.h_seek", "Seek"));
            H(VCmd.Prev, VideoText.T("vid.h_chapter", "Chapter"));
            H(VCmd.Options, VideoText.T("vid.h_controls", "Controls"));
        }
        H(VCmd.Back, S.KeepPlaying(library.Mode) ? VideoText.T("vid.h_back", "Back") : VideoText.T("vid.h_stop", "Stop"));
        FillHints(hintLine, hints, ref hintsShown);
    }

    /// <summary>
    /// The button guide, drawn like the app's: each button's picture (controller or keyboard, whichever was used last)
    /// and what it does, in the theme's dim text. Rebuilt only when something changed.
    /// </summary>
    private void FillHints(StackPanel bar, List<(VCmd Cmd, string Label)> hints, ref string shown)
    {
        string key = (style.Glyph == null ? "t" : "g") + string.Join("|", hints.Select(h => h.Cmd + ":" + h.Label + ":" + ButtonName(h.Cmd)));
        bar.Visibility = style.ShowHints ? Visibility.Visible : Visibility.Collapsed;
        bar.HorizontalAlignment = style.HintAlign switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        if (bar.Parent is Viewbox fit) fit.HorizontalAlignment = bar.HorizontalAlignment;
        bar.Margin = new Thickness(bar.Margin.Left, bar.Margin.Top, bar.Margin.Right, 4);   // room under the button pictures
        if (key == shown) return;
        shown = key;
        bar.Children.Clear();
        foreach ((VCmd cmd, string label) in hints)
        {
            FrameworkElement? glyph = style.Glyph?.Invoke(cmd, 26);
            if (glyph == null)
            {
                string? name = cmd == VCmd.Up ? "↑ ↓" : ButtonName(cmd);
                if (name == null) continue;
                glyph = new Border
                {
                    Height = 26, MinWidth = 26, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 0, 8, 0),
                    BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)),
                    Background = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)),
                    Child = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
                };
            }
            glyph.VerticalAlignment = VerticalAlignment.Center;
            StackPanel one = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 26, 0) };
            one.Children.Add(glyph);
            one.Children.Add(new TextBlock { Text = label, FontSize = 15, FontFamily = style.Font, Foreground = style.Dim, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(one);
        }
    }

    private void BuildChapterMarks()
    {
        chapterMarks.Children.Clear();
        if (player == null) return;
        try
        {
            long length = player.Length;
            if (length <= 0) return;
            var chapters = player.FullChapterDescriptions(-1);
            if (chapters.Length < 2 || chapters.Length > 200) return;
            double width = Math.Max(1, bar.ActualWidth);
            foreach (var c in chapters.Skip(1))
            {
                Border mark = new() { Width = 2, Height = 5, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)) };
                Canvas.SetLeft(mark, width * c.TimeOffset / length);
                chapterMarks.Children.Add(mark);
            }
        }
        catch
        {
            // no chapters
        }
    }
}
