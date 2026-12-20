using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The position bar drawn as sound waves (Settings › Visualizer › Wave progress bar): the spectrum's bands along the bar, a travelling
/// ripple over them, the part played in the accent color and the rest faint. A flat thin line when nothing plays.
/// </summary>
internal sealed class WaveLayer : FrameworkElement
{
    private float[] shown = Array.Empty<float>();
    private readonly float[] bands = new float[256];
    // per column, worked out once per width: where it reads the spectrum, how much it is lifted, the ripple's angle, how much the ends are held down
    private int[] lo = Array.Empty<int>();
    private double[] mix = Array.Empty<double>(), lift = Array.Empty<double>(), pin = Array.Empty<double>();
    private int mapFor = -1, mapCount = -1;
    private double[] a = Array.Empty<double>();
    private double phase, value;
    private bool idle;
    private Brush played = Brushes.White, rest = Brushes.Gray;
    private Pen? playedPen, restPen;
    public Brush Played { get => played; set { played = value; playedPen = null; InvalidateVisual(); } }
    public Brush Rest { get => rest; set { rest = value; restPen = null; InvalidateVisual(); } }
    private string style = "wave";
    public string Style { get => style; set { if (style == value) return; style = value; mapFor = -1; shown = Array.Empty<float>(); InvalidateVisual(); } }
    public double Value
    {
        get => value;
        set
        {
            if (Math.Abs(this.value - value) * ActualWidth < 0.5) return;
            this.value = value;
            InvalidateVisual();
        }
    }

    private int Step => style == "bars" ? 5 : style == "line" ? 4 : 3;

    /// <summary>One frame: takes the newest bands (null: silence) and draws again (nothing when it is all still).</summary>
    public void Tick(AudioSpectrum? source)
    {
        int n = (int)(ActualWidth / Step);
        if (n < 2) return;
        int count = source?.GetBands(bands) ?? 0;
        if (shown.Length != n)
        {
            shown = new float[n];
            a = new double[n];
            idle = false;
        }
        if (count < 2 && idle) return;   // (silent and already flat: nothing to draw again)
        if (mapFor != n || mapCount != count) BuildMap(n, count);
        phase += 0.14;
        float top = 0;
        for (int i = 0; i < n; i++)
        {
            float target = 0;
            if (count > 1)
            {
                double v = bands[lo[i]] * (1 - mix[i]) + bands[Math.Min(count - 1, lo[i] + 1)] * mix[i];
                v *= lift[i];   // (the highs are quieter: lifted)
                target = (float)Math.Min(1, Math.Sqrt(Math.Max(0, v)) * 1.2);   // (a cheap stand-in for the 0.7 power)
            }
            target = (float)(target * (0.72 + 0.28 * Math.Sin(i * 0.33 - phase)) * pin[i]);
            float now = shown[i];
            now = target > now ? now + (target - now) * 0.6f : now * 0.86f;   // (quick to rise, slower to fall)
            if (now < 0.003f) now = 0;
            shown[i] = now;
            if (now > top) top = now;
        }
        idle = top == 0;
        InvalidateVisual();
    }

    private void BuildMap(int n, int count)
    {
        mapFor = n;
        mapCount = count;
        lo = new int[n];
        mix = new double[n];
        lift = new double[n];
        pin = new double[n];
        for (int i = 0; i < n; i++)
        {
            double p = i / (double)(n - 1);
            double at = p * Math.Max(0, count - 1);
            lo[i] = Math.Clamp((int)at, 0, Math.Max(0, count - 1));
            mix[i] = at - lo[i];
            lift[i] = 1 + 1.6 * p;
            // the line keeps both its ends on the baseline: held down over the first and last tenth
            pin[i] = style == "line" ? Math.Min(1, Math.Min(p, 1 - p) * 10) : 1;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        int n = shown.Length;
        if (w <= 0 || h <= 0 || n < 2) return;
        double step = Step, edge = Math.Clamp(w * value, 0, w);
        Geometry shape;
        if (style == "line")
        {
            // one thin line along the foot of the bar, rising with the sound; both ends stay on the baseline
            double floor = h - 1.5, rise = Math.Max(2, h - 3);
            StreamGeometry path = new();
            using (StreamGeometryContext c = path.Open())
            {
                c.BeginFigure(new Point(0, floor), false, false);
                for (int i = 1; i < n - 1; i++) c.LineTo(new Point(i * step, floor - (shown[i - 1] + 2 * shown[i] + shown[i + 1]) / 4 * rise), true, true);
                c.LineTo(new Point((n - 1) * step, floor), true, true);
            }
            path.Freeze();
            restPen ??= MakePen(rest);
            playedPen ??= MakePen(played);
            dc.PushOpacity(0.3);
            dc.DrawGeometry(null, restPen, path);
            dc.Pop();
            if (edge > 0)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, edge, h)));
                dc.DrawGeometry(null, playedPen, path);
                dc.Pop();
            }
            return;
        }
        double mid = h / 2, max = Math.Max(2, h / 2 - 1.5);
        for (int i = 0; i < n; i++)
        {
            float before = shown[Math.Max(0, i - 1)], after = shown[Math.Min(n - 1, i + 1)];
            double smooth = style == "bars" ? shown[i] : (before + 2 * shown[i] + after) / 4;
            a[i] = Math.Max(1, smooth * max);   // (always a thin line)
        }
        if (style == "bars")
        {
            StreamGeometry bars = new();
            using (StreamGeometryContext c = bars.Open())
                for (int i = 0; i < n; i++)
                {
                    double x = i * step, y = mid - a[i];
                    c.BeginFigure(new Point(x, y), true, true);
                    c.LineTo(new Point(x + 3, y), false, false);
                    c.LineTo(new Point(x + 3, y + a[i] * 2), false, false);
                    c.LineTo(new Point(x, y + a[i] * 2), false, false);
                }
            bars.Freeze();
            shape = bars;
        }
        else
        {
            StreamGeometry g = new();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(0, mid - a[0]), true, true);
                for (int i = 1; i < n; i++) c.LineTo(new Point(i * step, mid - a[i]), true, true);
                for (int i = n - 1; i >= 0; i--) c.LineTo(new Point(i * step, mid + a[i]), true, true);
            }
            g.Freeze();
            shape = g;
        }
        dc.PushOpacity(0.3);
        dc.DrawGeometry(rest, null, shape);
        dc.Pop();
        if (edge > 0)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, edge, h)));
            dc.DrawGeometry(played, null, shape);
            dc.Pop();
        }
    }

    private static Pen MakePen(Brush brush)
    {
        Pen pen = new(brush, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        if (pen.CanFreeze) pen.Freeze();
        return pen;
    }
}

/// <summary>
/// A thin bar to drag (the song's position, the volume): a line that thickens under the mouse and shows its knob; a click
/// or a drag sets it. Changed(value, final): final when the button is let go.
/// </summary>
public sealed class ThinSlider : Grid
{
    private readonly Border track = new() { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border fill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border knob = new() { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, IsHitTestVisible = false };
    private double value;
    private readonly Canvas marks = new() { IsHitTestVisible = false };
    private IReadOnlyList<double> markAt = Array.Empty<double>();
    private bool bold;
    private readonly WaveLayer waveLayer = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private System.Windows.Threading.DispatcherTimer? waveTimer;
    private AudioSpectrum? waveSource;
    private bool waving;

    /// <summary>Turns the waves on or off (Settings › Visualizer): the bar then moves with the sound. level: 0 low, 1 medium, 2 high.</summary>
    public void SetWave(bool on, AudioSpectrum? source, string style, int level)
    {
        waveSource = source;
        waving = on && source != null;
        waveLayer.Style = style is "bars" or "line" ? style : "wave";
        UpdateWave(level);
    }

    private int waveLevel;

    private void UpdateWave(int level)
    {
        waveLevel = level;
        bool show = waving && !bold;
        waveLayer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        track.Visibility = fill.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Height = show ? (waveLayer.Style == "line" ? new[] { 8.0, 12.0, 16.0 } : new[] { 20.0, 26.0, 32.0 })[Math.Clamp(level, 0, 2)] : 18;
        if (show)
        {
            waveTimer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            waveTimer.Tick -= WaveTick;
            waveTimer.Tick += WaveTick;
            if (IsVisible) waveTimer.Start();
        }
        else waveTimer?.Stop();
        Place();
    }

    private void WaveTick(object? sender, EventArgs e) => waveLayer.Tick(waveSource);

    /// <summary>Bolder (a video's position): a thicker line, its knob always shown, the part played glowing a little.</summary>
    public bool Bold
    {
        get => bold;
        set
        {
            if (bold == value) return;
            bold = value;
            UpdateWave(waveLevel);
            fill.Effect = value ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 8, Opacity = 0.7, Color = (fill.Background as SolidColorBrush)?.Color ?? Colors.White } : null;
            Thick(IsMouseOver || Dragging);
        }
    }

    /// <summary>Small marks on the line: where the chapters start (shares of the length).</summary>
    public void SetMarks(IReadOnlyList<double> at)
    {
        if (at.Count == markAt.Count && at.SequenceEqual(markAt)) return;
        markAt = at.ToList();
        PlaceMarks();
    }

    private void PlaceMarks()
    {
        marks.Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0) return;
        foreach (double m in markAt)
        {
            Border tick = new() { Width = 2, Height = bold ? 12 : 9, CornerRadius = new CornerRadius(1), Background = knob.Background ?? Brushes.White, Opacity = 0.75 };
            Canvas.SetLeft(tick, Math.Round(w * m - 1));
            Canvas.SetTop(tick, Math.Round((h - tick.Height) / 2));
            marks.Children.Add(tick);
        }
    }

    public event Action<double, bool>? Changed;
    public bool Dragging { get; private set; }

    public double Value
    {
        get => value;
        set
        {
            this.value = Math.Clamp(double.IsNaN(value) ? 0 : value, 0, 1);
            Place();
        }
    }

    public ThinSlider()
    {
        Height = 18;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        Children.Add(track);
        Children.Add(fill);
        Children.Add(waveLayer);
        Children.Add(marks);
        Children.Add(knob);
        IsVisibleChanged += (_, _) => { if (waving && !bold && IsVisible) waveTimer?.Start(); else waveTimer?.Stop(); };
        SizeChanged += (_, _) => { Place(); PlaceMarks(); };
        MouseEnter += (_, _) => Thick(true);
        MouseLeave += (_, _) => { if (!Dragging) Thick(false); };
        MouseLeftButtonDown += (_, e) =>
        {
            Dragging = true;
            CaptureMouse();
            Follow(e.GetPosition(this).X, false);
            e.Handled = true;
        };
        MouseMove += (_, e) => { if (Dragging) Follow(e.GetPosition(this).X, false); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!Dragging) return;
            Dragging = false;
            ReleaseMouseCapture();
            Follow(e.GetPosition(this).X, true);
            if (!IsMouseOver) Thick(false);
            e.Handled = true;
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
    }

    public void SetLook(Brush trackBrush, Brush fillBrush, Brush knobBrush)
    {
        track.Background = trackBrush;
        fill.Background = fillBrush;
        knob.Background = knobBrush;
        waveLayer.Played = fillBrush;
        waveLayer.Rest = knobBrush;
    }

    private void Thick(bool on)
    {
        double h = bold ? (on ? 8 : 6) : on ? 6 : 4;
        track.Height = fill.Height = h;
        track.CornerRadius = fill.CornerRadius = new CornerRadius(h / 2);
        knob.Opacity = on || bold ? 1 : 0;
        knob.Width = knob.Height = bold ? 14 : 12;
        knob.CornerRadius = new CornerRadius(knob.Width / 2);
    }

    private void Follow(double x, bool final)
    {
        value = Math.Clamp(ActualWidth > 0 ? x / ActualWidth : 0, 0, 1);
        Place();
        Changed?.Invoke(value, final);
    }

    private void Place()
    {
        double w = Math.Max(0, ActualWidth);
        fill.Width = w * value;
        waveLayer.Value = value;
        double k = knob.Width;
        knob.Margin = new Thickness(Math.Clamp(w * value - k / 2, 0, Math.Max(0, w - k)), 0, 0, 0);
    }
}

/// <summary>
/// The playback bar at the foot of the desktop window, low and in the cover's colors: the cover (as tall as the bar), the
/// buttons beside it (previous, play/pause, next, stop, then shuffle and repeat), the song above its position bar in the
/// middle, love and the volume at the right (a button: its bar slides out under the mouse).
/// </summary>
public sealed class PlaybackBar : Grid
{
    private readonly IDesktopHost host;
    private DesktopLook look;

    private UIElement? spectrum;

    /// <summary>
    /// The visualizer inside the strip (Settings › Visualizer › In the controls): behind the buttons and the slider, but
    /// over the strip's own colour — as a sibling it would be hidden by it. Null takes it away again.
    /// </summary>
    public void SetSpectrum(UIElement? view)
    {
        if (spectrum != null && Children.Contains(spectrum)) Children.Remove(spectrum);
        spectrum = view;
        if (view == null) return;
        SetColumn(view, 0);
        SetRow(view, 0);
        SetColumnSpan(view, Math.Max(1, ColumnDefinitions.Count));
        SetRowSpan(view, Math.Max(1, RowDefinitions.Count));
        Children.Insert(0, view);
    }

    private const double BarHeight = 64;
    private readonly Border cover = new() { Width = BarHeight, Height = BarHeight, Cursor = Cursors.Hand };

    /// <summary>The picture whole: the frame takes the picture's shape (a DVD cover or poster taller, a video frame wider),
    /// within reason, instead of a square that cuts it.</summary>
    private void ShowCover(BitmapSource image)
    {
        double ratio = image.PixelHeight > 0 ? (double)image.PixelWidth / image.PixelHeight : 1;
        cover.Width = Math.Round(BarHeight * Math.Clamp(ratio, 0.62, 1.8));
        cover.Background = new ImageBrush(image) { Stretch = Stretch.Uniform };
    }
    private readonly TextBlock song = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Run songTitle = new() { FontWeight = FontWeights.SemiBold };
    private readonly Run songArtist = new();
    // the line sung, at the right of the song's line (Settings › Now playing)
    private readonly TextBlock chapterName = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, Visibility = Visibility.Collapsed, Margin = new Thickness(20, 0, 50, 0), MaxWidth = 380 };
    private int chapterTick;
    private readonly TextBlock sung = new() { FontSize = 12.5, FontStyle = FontStyles.Italic, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, Visibility = Visibility.Collapsed, Margin = new Thickness(20, 0, 50, 0) };
    private int sungIndex = -2;

    private readonly DeskButton shuffle, prev, play, next, stop, repeat, eq, heart, volumeButton;
    // a video playing: −10 s / +10 s and full screen (and prev/next are its chapters)
    private readonly DeskButton backTen, forwardTen, videoFull, videoOptions, videoChapters;

    /// <summary>The video's options button (its chapters, audio, subtitles... the player's own menu).</summary>
    public event Action? VideoOptions;

    /// <summary>The video options button (menus for the video open over it, beside the chapters).</summary>
    public FrameworkElement VideoOptionsButton => videoOptions;
    private bool? shownVideoMode;
    private bool? shownChapters;

    /// <summary>The full screen button (a video playing): the window shows it full screen.</summary>
    public event Action? VideoFullScreen;
    private bool? shownEq;

    /// <summary>The equalizer's button: its card opens.</summary>
    public event Action? EqClicked;
    private readonly ThinSlider seek = new();
    private readonly ThinSlider volume = new() { Width = 100 };
    private readonly Border volumeRoom = new() { Width = 0, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Threading.DispatcherTimer volumeClose = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly TextBlock elapsed = new() { FontSize = 11, Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock total = new() { FontSize = 11, Width = 40, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

    // the bar's colors: the cover's, blending into the next song's
    private readonly GradientStop colorFrom = new(Colors.Transparent, 0), colorTo = new(Colors.Transparent, 1);
    private readonly LinearGradientBrush colors;

    private TrackInfo? shownTrack;
    private bool shownTrackForce;
    private HtpcVideo.VideoItem? shownVideo;
    private bool videoNeedsFrame;
    private int marksTick;   // a video shown instead of the song (it plays in the Videos tab)
    private bool? shownPlaying, shownFavorite, shownShuffle, shownMute;
    private string? shownRepeat;
    private double pendingSeekUntil;

    /// <summary>A click on the song (its cover, title or artist): the library opens its album.</summary>
    public event Action<TrackInfo>? OpenSong;
    /// <summary>The video playing asked for (its cover or title clicked).</summary>
    public event Action? OpenVideo;

    public PlaybackBar(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        Height = BarHeight;
        colors = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        colors.GradientStops.Add(colorFrom);
        colors.GradientStops.Add(colorTo);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // ---- the cover: the bar's whole height, square corners
        // (a video playing: its picture, in the Videos tab — not the song that played before it)
        cover.MouseLeftButtonUp += (_, _) =>
        {
            if (host.PlayingVideo != null) OpenVideo?.Invoke();
            else if (host.CurrentTrack is TrackInfo t) OpenSong?.Invoke(t);
        };
        Children.Add(cover);

        // ---- the buttons, beside the cover
        prev = new DeskButton("prev", 18, look.TextBrush, tooltip: host.Loc["desktop.prev"]);
        play = new DeskButton("play", 24, look.TextBrush, padding: 5);
        next = new DeskButton("next", 18, look.TextBrush, tooltip: host.Loc["desktop.next"]);
        stop = new DeskButton("stop", 15, look.TextBrush, tooltip: host.Loc["desktop.stop"]);
        shuffle = new DeskButton("shuffle", 16, look.SecondaryBrush, tooltip: host.Loc["desktop.shuffle"]);
        repeat = new DeskButton("repeat", 16, look.SecondaryBrush, tooltip: host.Loc["desktop.repeat"]);
        eq = new DeskButton("eq", 16, look.SecondaryBrush, tooltip: host.Loc["eq.title"]);
        eq.Click += () => EqClicked?.Invoke();
        // a video playing (the Videos tab): the buttons drive it; closed, the bar is the song's again
        prev.Click += () => { if (host.PlayingVideo != null) host.VideoChapter(-1); else host.PlayerAction(InputAction.PrevTrack); };
        play.Click += () => { if (host.PlayingVideo != null) host.VideoPlayPause(); else host.TogglePlayPause(); };
        next.Click += () => { if (host.PlayingVideo != null) host.VideoChapter(1); else host.PlayerAction(InputAction.NextTrack); };
        backTen = new DeskButton("back10", 18, look.TextBrush, tooltip: "−10 s") { Visibility = Visibility.Collapsed };
        forwardTen = new DeskButton("fwd10", 18, look.TextBrush, tooltip: "+10 s") { Visibility = Visibility.Collapsed };
        videoFull = new DeskButton("fullscreen", 16, look.SecondaryBrush, tooltip: host.Loc["desktop.video_full"]) { Visibility = Visibility.Collapsed };
        backTen.Click += () => host.VideoSeek(Math.Max(0, host.VideoTimeMs - 10_000));
        forwardTen.Click += () => host.VideoSeek(host.VideoTimeMs + 10_000);
        videoFull.Click += () => VideoFullScreen?.Invoke();
        videoOptions = new DeskButton("settings", 16, look.SecondaryBrush, tooltip: host.Loc["desktop.video_options"]) { Visibility = Visibility.Collapsed };
        videoOptions.Click += () => VideoOptions?.Invoke();
        videoChapters = new DeskButton("book", 16, look.SecondaryBrush, tooltip: host.Loc["desktop.chapters"]) { Visibility = Visibility.Collapsed };
        videoChapters.Click += () => ChapterMenu(videoChapters);
        stop.Click += () => { if (host.PlayingVideo != null) host.VideoStop(); else host.Send(new { cmd = "stop" }); };
        shuffle.Click += () => host.PlayerAction(InputAction.ToggleShuffle);
        repeat.Click += () => host.PlayerAction(InputAction.CycleRepeat);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        foreach (DeskButton b in new[] { prev, backTen, play, forwardTen, next, stop })
        {
            b.Margin = new Thickness(2, 0, 2, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            buttons.Children.Add(b);
        }
        buttons.Children.Add(new Border { Width = 1, Height = 22, Margin = new Thickness(8, 0, 8, 0), Background = look.DividerBrush, Tag = "line" });
        foreach (DeskButton b in new[] { shuffle, repeat, eq, videoChapters, videoOptions, videoFull })
        {
            b.Margin = new Thickness(2, 0, 2, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            buttons.Children.Add(b);
        }
        SetColumn(buttons, 1);
        Children.Add(buttons);

        // ---- the song (title · artist) above the position bar
        song.Inlines.Add(songTitle);
        song.Inlines.Add(songArtist);
        song.MouseLeftButtonUp += (_, _) =>
        {
            if (host.PlayingVideo != null) OpenVideo?.Invoke();
            else if (host.CurrentTrack is TrackInfo t) OpenSong?.Invoke(t);
        };
        DockPanel position = new();
        DockPanel.SetDock(elapsed, Dock.Left);
        DockPanel.SetDock(total, Dock.Right);
        position.Children.Add(elapsed);
        position.Children.Add(total);
        position.Children.Add(seek);
        seek.Changed += (v, final) =>
        {
            if (host.PlayingVideo != null)
            {
                double vms = v * host.VideoLengthMs;
                elapsed.Text = Time(vms);
                if (final) host.VideoSeek((long)vms);
                return;
            }
            double ms = v * host.DurationMs;
            elapsed.Text = Time(ms);
            if (!final) return;
            host.SeekTo(ms);
            pendingSeekUntil = Environment.TickCount64 + 1200;   // the PC's answer comes a moment later: the bar doesn't jump back
        };
        Grid middle = new() { Margin = new Thickness(14, 0, 18, 0), MaxWidth = 900 };
        middle.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        middle.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        song.Margin = new Thickness(50, 0, 50, 0);
        // the song at the left and the line sung at the right, sharing the line
        Grid top = new();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sung.MaxWidth = 440;
        top.Children.Add(song);
        SetColumn(sung, 1);
        top.Children.Add(sung);
        SetColumn(chapterName, 1);
        top.Children.Add(chapterName);
        middle.Children.Add(top);
        SetRow(position, 1);
        position.VerticalAlignment = VerticalAlignment.Top;
        middle.Children.Add(position);
        SetColumn(middle, 2);
        Children.Add(middle);

        // ---- love, and the volume: a button whose bar slides out under the mouse (a click mutes; the wheel changes it)
        heart = new DeskButton("heart_off", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.love"]);
        heart.Click += () => host.PlayerAction(InputAction.ToggleFavorite);
        volumeButton = new DeskButton("volume", 17, look.SecondaryBrush, tooltip: host.Loc["desktop.mute"]);
        volumeButton.Click += () => host.ToggleMute();
        volume.Changed += (v, _) => host.SetVolume(Math.Round(v, 2));
        volume.Margin = new Thickness(4, 0, 6, 0);
        volumeRoom.Child = volume;
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), Background = Brushes.Transparent };
        right.Children.Add(heart);
        right.Children.Add(volumeButton);
        right.Children.Add(volumeRoom);
        volumeButton.MouseEnter += (_, _) => SlideVolume(true);
        volumeRoom.MouseEnter += (_, _) => SlideVolume(true);
        volumeButton.MouseLeave += (_, _) => volumeClose.Start();
        volumeRoom.MouseLeave += (_, _) => { if (!volume.Dragging) volumeClose.Start(); };
        volumeClose.Tick += (_, _) =>
        {
            volumeClose.Stop();
            if (!volumeButton.IsMouseOver && !volumeRoom.IsMouseOver && !volume.Dragging) SlideVolume(false);
        };
        right.PreviewMouseWheel += (_, e) =>
        {
            if (!volumeButton.IsMouseOver && !volumeRoom.IsMouseOver) return;
            host.SetVolume(Math.Clamp((host.VideoVolume ?? host.Player.Volume) + (e.Delta > 0 ? 0.05 : -0.05), 0, 1));
            e.Handled = true;
        };
        SetColumn(right, 3);
        Children.Add(right);

        Restyle(look);
    }

    private bool volumeOpen;

    private void SlideVolume(bool open)
    {
        volumeClose.Stop();
        if (host.Config.DesktopVolumeShown) open = true;   // (Settings: the volume bar always out)
        if (open == volumeOpen) return;
        volumeOpen = open;
        volumeRoom.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(open ? 110 : 0, Motion.DeskMs(open ? 200 : 260))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
        });
    }

    private AudioSpectrum? waveSource;

    /// <summary>The position bar as waves (Settings › Visualizer): the spectrum is taken while it is on, and let go after.</summary>
    private void ApplyWave()
    {
        AppConfig c = host.Config;
        if (c.DesktopWaveBar)
        {
            waveSource ??= host.DesktopSpectrum();
            if (waveSource == null) c.DesktopWaveBar = false;   // (the sound could not be listened to)
        }
        if (!c.DesktopWaveBar && waveSource != null)
        {
            waveSource = null;
            if (c.DesktopSpectrum is not ("bottom" or "full" or "controls")) host.ReleaseDesktopSpectrum();   // (the visualizer may still read it)
        }
        seek.SetWave(c.DesktopWaveBar, waveSource, c.DesktopWaveStyle, c.DesktopWaveHeight switch { "low" => 0, "high" => 2, _ => 1 });
    }

    public void Restyle(DesktopLook newLook)
    {
        // (in the cover's deep colors in the light look too: its text is the dark look's, light)
        // (bright pastel colors: the light look's text over them, whatever the window's look)
        look = host.Config.DesktopBarColors && host.Config.DesktopBarLight ? DesktopLook.LightOf(host)
            : host.Config.DesktopBarColors && DesktopLook.DeepIn(host, newLook) ? DesktopLook.Dark(host) : newLook;
        Background = host.Config.DesktopBarColors ? colors : look.PanelBrush;
        song.Foreground = look.TextBrush;
        songArtist.Foreground = look.SecondaryBrush;
        songTitle.FontFamily = look.TitleFont;
        song.FontFamily = elapsed.FontFamily = total.FontFamily = look.Font;
        elapsed.Foreground = total.Foreground = look.DimBrush;
        sung.Foreground = look.AccentBrush;
        sung.FontFamily = look.Font;
        sungIndex = -2;
        { cover.Background = look.HoverBrush; cover.Width = BarHeight; }
        foreach (DeskButton b in new[] { prev, next, play, stop, backTen, forwardTen }) b.SetLook(look.TextBrush, look.HoverBrush);
        videoFull.SetLook(look.SecondaryBrush, look.HoverBrush);
        videoOptions.SetLook(look.SecondaryBrush, look.HoverBrush);
        videoChapters.SetLook(look.SecondaryBrush, look.HoverBrush);
        shownVideoMode = shownChapters = null;
        seek.SetLook(look.DividerBrush, look.AccentBrush, look.TextBrush);
        ApplyWave();
        volume.SetLook(look.DividerBrush, look.SecondaryBrush, look.TextBrush);
        volumeButton.SetLook(look.SecondaryBrush, look.HoverBrush);
        if (host.Config.DesktopVolumeShown) SlideVolume(true);
        else if (!volumeButton.IsMouseOver && !volumeRoom.IsMouseOver) SlideVolume(false);
        heart.SetLook(look.SecondaryBrush, look.HoverBrush);
        foreach (UIElement e in ((Panel)prev.Parent).Children)
            if (e is Border { Tag: "line" } line) line.Background = look.DividerBrush;
        shownPlaying = shownFavorite = shownShuffle = shownMute = shownEq = null;
        shownRepeat = null;
        shownTrack = null;
        Update();
    }

    /// <summary>The cover's colors (the bar follows them in every look, toned to it: deep, or light).</summary>
    /// <summary>Theater mode (a video playing, Settings › Window › Videos): the bar is plain black.</summary>
    public bool Theater { get; set; }

    public void SetColors(Color a, Color b)
    {
        Color Tone(Color c, double l)
        {
            var (h, s, _) = ColorTools.ToHsl(c);
            // (brighter: lighter and more saturated, still rich; Settings › Look)
            double maxS = host.Config.DesktopBarBright ? 0.85 : look.Light ? 0.5 : 0.42;
            double sat = host.Config.DesktopBarBright && s > 0.12 ? Math.Max(s, 0.55) : s;
            return ColorTools.FromHsl(h, Math.Min(sat, maxS), l);
        }
        // bold and opaque: the cover's colors deep (or light, for the light look without deep colors)
        // (as Eole's foot: the cover's main color, deep, a little darker to the right)
        bool bright = host.Config.DesktopBarBright;
        Color from = look.Light ? Tone(a, host.Config.DesktopBarLight && bright ? 0.74 : 0.84) : Tone(a, bright ? 0.32 : 0.17),
            to = look.Light ? Tone(a, host.Config.DesktopBarLight && bright ? 0.82 : 0.90) : Tone(a, bright ? 0.22 : 0.10);
        if (Theater && !look.Light) from = to = Color.FromRgb(0x0A, 0x0A, 0x0C);   // (theater mode: black, no colors)
        bool first = colorFrom.Color.A == 0;
        TimeSpan time = TimeSpan.FromMilliseconds(first ? 1 : 1100);
        colorFrom.BeginAnimation(GradientStop.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(from, time));
        colorTo.BeginAnimation(GradientStop.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(to, time));
    }

    /// <summary>The volume bar and its button: a video playing shows its own volume (VLC's, 0–100 here) and mute;
    /// otherwise the music's.</summary>
    private void RefreshVolume(PlayerState s)
    {
        bool muted = s.Mute;
        double level = s.Volume;
        if (host.VideoVolume is double videoLevel)
        {
            muted = host.VideoMuted;
            level = videoLevel;
        }
        if (shownMute != muted)
        {
            shownMute = muted;
            volumeButton.SetKind(muted ? "mute" : "volume", look.SecondaryBrush);
        }
        if (!volume.Dragging) volume.Value = muted ? 0 : level;
    }

    /// <summary>A disc's chapter (its name, or "Chapter 3"), at the right of the title's line, over the seek bar's end
    /// (Settings › Control panel). Read a few times a second, not every tick.</summary>
    private void ShowChapterName()
    {
        if (!host.Config.DesktopChapterName || !host.VideoHasChapters)
        {
            chapterName.Visibility = Visibility.Collapsed;
            return;
        }
        if (++chapterTick % 4 != 0 && chapterName.Visibility == Visibility.Visible) return;
        var (list, current) = host.VideoChapters();
        if (current < 0 || current >= list.Count)
        {
            chapterName.Visibility = Visibility.Collapsed;
            return;
        }
        chapterName.Text = list[current].Name;
        chapterName.Foreground = look.SecondaryBrush;
        chapterName.Visibility = Visibility.Visible;
    }

    /// <summary>The song, the buttons and the position (10 times a second).</summary>
    public void Update()
    {
        PlayerState s = host.Player;
        if (host.PlayingVideo is HtpcVideo.VideoItem video)
        {
            ShowVideo(video);
            RefreshVolume(s);
            ShowChapterName();
            return;
        }
        if (chapterName.Visibility == Visibility.Visible) chapterName.Visibility = Visibility.Collapsed;
        if (shownVideo != null)
        {
            // the video closed: the song again (as it was)
            shownVideo = null;
            shownTrack = null;
            shownTrackForce = true;
            shownPlaying = null;
            { cover.Background = look.HoverBrush; cover.Width = BarHeight; }
        }
        ApplyButtonsMode(false);
        if (seek.Bold)
        {
            seek.Bold = false;
            seek.SetMarks(Array.Empty<double>());
        }
        TrackInfo? t = host.CurrentTrack;
        if (!ReferenceEquals(t, shownTrack) || shownTrackForce)
        {
            bool songChanged = t?.Url != shownTrack?.Url || shownTrackForce;
            shownTrackForce = false;
            shownTrack = t;
            songTitle.Text = t == null ? host.Loc["np.nothing"] : (string.IsNullOrWhiteSpace(t.Title) ? System.IO.Path.GetFileNameWithoutExtension(t.Url) : t.Title);
            songArtist.Text = string.IsNullOrWhiteSpace(t?.Artist) ? "" : "  ·  " + t!.Artist;
            if (songChanged)
            {
                if (t != null)
                {
                    string url = t.Url;
                    // (a cover that isn't square shows whole)
                    host.Covers.Request(url, bmp =>
                    {
                        if (bmp == null || host.CurrentTrack?.Url != url || shownVideo != null) return;   // (a video came meanwhile: its picture stays)
                        ShowCover(bmp);
                    });
                }
                else { cover.Background = look.HoverBrush; cover.Width = BarHeight; }
            }
        }

        bool playing = host.IsPlaying;
        if (shownPlaying != playing)
        {
            shownPlaying = playing;
            play.SetKind(playing ? "pause" : "play", look.TextBrush);
            play.ToolTip = host.Loc[playing ? "desktop.pause" : "desktop.play"];
        }
        bool fav = t?.Favorite == true;
        if (shownFavorite != fav)
        {
            shownFavorite = fav;
            heart.SetKind(fav ? "heart" : "heart_off", fav ? look.AccentBrush : look.SecondaryBrush);
        }
        if (shownShuffle != s.Shuffle)
        {
            shownShuffle = s.Shuffle;
            shuffle.SetLook(s.Shuffle ? look.AccentBrush : look.SecondaryBrush, look.HoverBrush);
        }
        if (shownRepeat != s.Repeat)
        {
            shownRepeat = s.Repeat;
            bool on = s.Repeat is "all" or "one";
            repeat.SetLook(on ? look.AccentBrush : look.SecondaryBrush, look.HoverBrush);
            repeat.SetKind(s.Repeat == "one" ? "repeat_one" : "repeat", on ? look.AccentBrush : look.SecondaryBrush);
        }
        if (shownEq != host.Config.EqEnabled)
        {
            shownEq = host.Config.EqEnabled;
            eq.SetLook(host.Config.EqEnabled ? look.AccentBrush : look.SecondaryBrush, look.HoverBrush);
        }
        RefreshVolume(s);

        double duration = host.DurationMs, now = host.PositionMs;
        ShowSung(now);
        total.Text = duration > 0 ? Time(duration) : "";
        if (!seek.Dragging && Environment.TickCount64 > pendingSeekUntil)
        {
            seek.Value = duration > 0 ? now / duration : 0;
            elapsed.Text = t == null ? "" : Time(now);
        }
    }

    /// <summary>A video playing: its title, its artist or show, its poster, its position; the buttons drive it.</summary>
    /// <summary>The video's chapters: a click jumps to one; "Rename the chapters…" lists them to rename (in the library only).</summary>
    private void ChapterMenu(UIElement at)
    {
        var (list, current) = host.VideoChapters();
        if (list.Count == 0) return;
        // a chapter's new name: typed in a box just above the chapters' button (where its menu was)
        void Rename(int n)
        {
            DeskPrompt.Show(at, look, host.Loc.Format("desktop.chapter_name", n + 1), list[n].Renamed ? list[n].Name : "", name =>
            {
                host.VideoRenameChapter(n, name);
                ChapterMenu(at);
            }, above: true, right: -110);
        }
        List<DeskMenu.Item> items = new();
        for (int i = 0; i < list.Count; i++)
        {
            int n = i;
            string text = list[i].Name + (list[i].Time.Length > 0 ? "   " + list[i].Time : "") + (i == current ? "  ✓" : "");
            // a click goes there; a right click renames it
            items.Add(new DeskMenu.Item(text, () => host.VideoGoToChapter(n), Right: () => Rename(n)));
        }
        items.Add(DeskMenu.Item.Line);
        items.Add(new DeskMenu.Item(host.Loc["desktop.chapter_rename_hint"], null, "lyrics"));
        // over the control panel, a little above it (not at the mouse, where it covered the buttons)
        DeskMenu.Show(at, look, items, above: true, dx: -20, dy: 18);
    }

    /// <summary>The buttons for a video (−10 s, +10 s, its chapters, full screen) or for the music (prev, next, shuffle, repeat, eq).</summary>
    private void ApplyButtonsMode(bool video)
    {
        bool chapters = video && host.VideoHasChapters;
        if (shownVideoMode == video && shownChapters == chapters) return;
        shownVideoMode = video;
        shownChapters = chapters;
        Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        backTen.Visibility = forwardTen.Visibility = videoFull.Visibility = videoOptions.Visibility = Show(video);
        videoChapters.Visibility = Show(chapters);
        prev.Visibility = next.Visibility = Show(!video || chapters);
        prev.ToolTip = host.Loc[video ? "desktop.chapter_prev" : "desktop.prev"];
        next.ToolTip = host.Loc[video ? "desktop.chapter_next" : "desktop.next"];
        shuffle.Visibility = repeat.Visibility = eq.Visibility = Show(!video);
    }

    private void ShowVideo(HtpcVideo.VideoItem v)
    {
        ApplyButtonsMode(true);
        if (!ReferenceEquals(v, shownVideo))
        {
            shownVideo = v;
            songTitle.Text = host.VideoTitle(v);
            string who = v.Artist ?? v.Show ?? (v.Year is int y ? y.ToString() : "");
            songArtist.Text = who.Length > 0 ? "  ·  " + who : "";
            sung.Visibility = Visibility.Collapsed;
            sungIndex = -2;
            { cover.Background = look.HoverBrush; cover.Width = BarHeight; }
            string? file = v.Poster ?? v.Fanart;
            videoNeedsFrame = string.IsNullOrEmpty(file) || !System.IO.File.Exists(file);
            if (!videoNeedsFrame)
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        BitmapSource image = ImageTools.DecodeAny(System.IO.File.ReadAllBytes(file!), 320);
                        // a DVD's whole sleeve scanned (back, spine and front side by side): its front, the right half
                        if (v.EffectiveKind is HtpcVideo.VideoKind.Disc or HtpcVideo.VideoKind.MusicDvd && image.PixelWidth > image.PixelHeight * 1.25)
                        {
                            int half = image.PixelWidth / 2;
                            CroppedBitmap front = new(image, new System.Windows.Int32Rect(image.PixelWidth - half, 0, half, image.PixelHeight));
                            front.Freeze();
                            image = front;
                        }
                        if (image.CanFreeze && !image.IsFrozen) image.Freeze();
                        Dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(shownVideo, v)) ShowCover(image); }));
                    }
                    catch (Exception ex)
                    {
                        // the poster can't be read: a frame of the video instead
                        CrashLog.Mark("bar: video poster unreadable (" + file + "): " + ex.Message);
                        Dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(shownVideo, v)) videoNeedsFrame = true; }));
                    }
                });
        }
        // no poster: a frame of the video itself, once it has one
        if (videoNeedsFrame && host.VideoFrame() is BitmapSource frame)
        {
            videoNeedsFrame = false;
            ShowCover(frame);
        }
        bool playing = host.VideoIsPlaying;
        if (shownPlaying != playing)
        {
            shownPlaying = playing;
            play.SetKind(playing ? "pause" : "play", look.TextBrush);
            play.ToolTip = host.Loc[playing ? "desktop.pause" : "desktop.play"];
        }
        double length = host.VideoLengthMs, now = host.VideoTimeMs;
        seek.Bold = true;
        if (++marksTick % 10 == 1) seek.SetMarks(host.VideoChapterMarks());   // (once a second)
        total.Text = length > 0 ? Time(length) : "";
        if (!seek.Dragging)
        {
            seek.Value = length > 0 ? now / length : 0;
            elapsed.Text = Time(now);
        }
    }

    /// <summary>The line being sung (synced lyrics), when asked; it fades in as it changes.</summary>
    private void ShowSung(double positionMs)
    {
        HtpcPlayer.Lyrics.LyricsDoc? doc = host.CurrentLyrics;
        int index = host.Config.DesktopBarLyrics && doc is { IsSynced: true, Lines.Count: > 0 } ? doc.IndexAt(positionMs) : -1;
        if (index == sungIndex) return;
        sungIndex = index;
        string text = index >= 0 && index < doc!.Lines.Count ? doc.Lines[index].Text.Trim() : "";
        if (text.Length == 0)
        {
            sung.Visibility = Visibility.Collapsed;
            return;
        }
        sung.Text = text;
        sung.Visibility = Visibility.Visible;
        sung.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.DeskMs(260)));
    }

    private static string Time(double ms)
    {
        if (ms <= 0 || double.IsNaN(ms)) return "0:00";
        TimeSpan t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
