using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// A janela flutuante do mini player: sem borda, cantos arredondados, sombra, que aparece por cima de tudo como um menu de atalho
/// (como o painel do PS5). Não aparece na barra de tarefas. Atrás do <see cref="MiniPanel"/> fica o fundo (capa desfocada, cores ou artista).
/// </summary>
public sealed class MiniWindow : Window
{
    /// <summary>Espaço transparente em volta do cartão (onde fica a sombra). As coordenadas que o usuário digita são as do CARTÃO visível.</summary>
    public new const double Margin = 16;

    // Music Player: a tall card (like the PS5's panel) · Media Center: a 16:9 card, the shape of what it shows
    public static double CardWidth => HtpcPlayer.Core.AppMode.Movies ? 640 : 408;
    public static double CardHeight => HtpcPlayer.Core.AppMode.Movies ? 360 : 708;

    private readonly Border outer = new();
    private readonly Grid inner = new();
    private readonly Grid frame = new();          // the card's content and, over its edges, the handles that resize it
    private readonly Grid handles = new() { Visibility = Visibility.Collapsed };
    // the theme's particles (sparkles, bokeh, stars, dust), as in the main window: behind the panel or over it, never in the way
    private readonly SparkleView sparkleBack = new() { Visibility = Visibility.Collapsed };
    private readonly SparkleView sparkleFront = new() { Visibility = Visibility.Collapsed };
    private SparkleView? sparkleShown;

    /// <summary>The particles on or off (with what the main window uses: count, color, size, speed, opacity, style, layer).</summary>
    public void SetSparkles(bool on, int count, Color color, double size, double speed, double opacity, string style, bool back)
    {
        sparkleBack.Stop();
        sparkleFront.Stop();
        sparkleBack.Visibility = Visibility.Collapsed;
        sparkleFront.Visibility = Visibility.Collapsed;
        sparkleShown = null;
        if (!on) return;
        SparkleView view = back ? sparkleBack : sparkleFront;
        // the card is much smaller than the screen: fewer of them, so it looks the same
        view.Configure(Math.Max(6, (int)Math.Round(count * 0.45)), color, size * 0.8, speed, opacity, style);
        view.Visibility = Visibility.Visible;
        // (the card's own pause, not one left on this view from before: a view paused while the card was hidden, then
        // turned off and on again, never came back)
        sparkleBack.Paused = sparkleFront.Paused = false;
        view.Paused = sparklesPaused;
        view.Start();
        sparkleShown = view;
    }

    private bool sparklesPaused;

    /// <summary>They rest while the card is hidden.</summary>
    public bool SparklesPaused
    {
        set
        {
            sparklesPaused = value;
            if (sparkleShown != null) sparkleShown.Paused = value;
        }
    }
    private bool showBorder;

    /// <summary>
    /// A handle of the card's edges was dragged: the new scale and the point that stays where it is (0 to 1 across and down
    /// the card: the opposite edge or corner). The card keeps its shape (its aspect ratio).
    /// </summary>
    public event Action<double, double, double>? ResizeDragged;

    /// <summary>The thin light line around the card (off: no line, only the shadow).</summary>
    public bool ShowBorder
    {
        get => showBorder;
        set
        {
            showBorder = value;
            outer.BorderThickness = new Thickness(value ? 1 : 0);
        }
    }

    /// <summary>The card's edges and corners can be dragged to resize it (the same shape, bigger or smaller).</summary>
    public bool ResizeEdges
    {
        get => handles.Visibility == Visibility.Visible;
        set => handles.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    public double CurrentScale => scale;
    private readonly TranslateTransform lift = new(0, 14);

    public MiniPanel Panel { get; }

    /// <summary>The video's shape while the mini player is the small floating video (null: the normal card).</summary>
    private double? videoAspect;
    private double scale = 1;

    /// <summary>The longest side of the floating video's window.</summary>
    public static double VideoSide => HtpcPlayer.Core.AppMode.Movies ? 640 : 480;

    /// <summary>The card's size now: the normal card, or the video's own shape (video only, no header).</summary>
    public double CardW => videoAspect is double a ? (a >= 1 ? VideoSide : Math.Round(VideoSide * a)) : CardWidth;
    public double CardH => videoAspect is double a ? (a >= 1 ? Math.Round(VideoSide / a) : VideoSide) : CardHeight;

    public bool VideoMode => videoAspect != null;

    /// <summary>
    /// The small floating video: the window takes the video's shape and shows only the picture (no header, no margin, no
    /// backdrop); null goes back to the normal card. The caller places the window again (its size changed).
    /// </summary>
    public void SetVideoShape(double? aspect)
    {
        double? next = aspect is double a ? Math.Clamp(a, 0.5, 2.8) : null;
        bool changes = (next != null) != (videoAspect != null);
        if (!changes || !IsVisible)
        {
            ApplyVideoShape(next);
            return;
        }
        // the normal interface ⇄ the video: a quick fade out, the new shape, then it fades and grows in
        int mine = ++shapeVersion;
        videoAspect = next;   // (known at once: what asks VideoMode meanwhile gets the new one; the layout follows)
        System.Windows.Media.Animation.DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (mine != shapeVersion) return;
            ApplyVideoShape(next);
            // (the new shape fades in: no zoom)
            outer.RenderTransform = Transform.Identity;
            System.Windows.Media.Animation.CubicEase ease = new() { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            outer.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
        };
        outer.BeginAnimation(OpacityProperty, away);
    }

    private int shapeVersion;

    private void ApplyVideoShape(double? next)
    {
        videoAspect = next;
        bool on = videoAspect != null;
        Panel.SetVideoLayout(on);
        Panel.Margin = new Thickness(on ? 0 : 18);
        Panel.SetOverlayBleed(on ? 0 : 18);
        Panel.Backdrop.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on) outer.Background = Brushes.Black;
        else Panel.ReapplyStyle();
        SetScale(scale);
    }

    public MiniWindow(IScreenHost host)
    {
        Title = HtpcPlayer.Core.AppMode.Name + " — mini";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FocusVisualStyle = null;
        Width = CardWidth + Margin * 2;
        Height = CardHeight + Margin * 2;

        Panel = new MiniPanel(host);
        Panel.Margin = new Thickness(18);

        // O fundo ocupa o cartão inteiro (com os cantos arredondados); o painel fica por cima, com margem
        inner.Children.Add(Panel.Backdrop);
        inner.Children.Add(sparkleBack);
        inner.Children.Add(Panel);
        inner.Children.Add(sparkleFront);
        inner.SizeChanged += (_, _) => CellHelper.RoundClip(inner, 21);

        outer.Margin = new Thickness(Margin);
        outer.CornerRadius = new CornerRadius(22);
        outer.BorderThickness = new Thickness(0);
        BuildHandles();
        outer.Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black };
        outer.RenderTransform = lift;
        frame.Children.Add(inner);
        frame.Children.Add(handles);
        outer.Child = frame;
        Content = outer;

        Panel.StyleChanged += style =>
        {
            if (VideoMode) { outer.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)); return; }
            Color fill = style.PanelFill;
            outer.Background = new SolidColorBrush(Color.FromArgb(0xF2, fill.R, fill.G, fill.B));
            outer.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        };
    }

    // ---- resizing by the edges (Settings › Mini player: Resize by the edges)

    private Point dragStart;
    private double dragScale, dragW, dragH;
    private int dragX, dragY;   // which edges: -1 left/top, 1 right/bottom, 0 not that way

    private void BuildHandles()
    {
        const double edge = 7, corner = 18;
        void Add(HorizontalAlignment h, VerticalAlignment v, double w, double ht, Cursor cursor, int x, int y)
        {
            Border handle = new()
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),   // (invisible, but it takes the mouse)
                HorizontalAlignment = h, VerticalAlignment = v, Cursor = cursor,
                Width = double.IsNaN(w) ? double.NaN : w, Height = double.IsNaN(ht) ? double.NaN : ht,
                Margin = new Thickness(x == 0 ? corner : 0, y == 0 ? corner : 0, x == 0 ? corner : 0, y == 0 ? corner : 0),
            };
            handle.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                dragStart = ScreenPoint(e);
                dragScale = scale;
                dragW = CardW * scale;
                dragH = CardH * scale;
                dragX = x;
                dragY = y;
                handle.CaptureMouse();
            };
            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured) return;
                Point now = ScreenPoint(e);
                double dx = (now.X - dragStart.X) * dragX, dy = (now.Y - dragStart.Y) * dragY;
                // the same shape: the edge pulled the most decides (a corner), or the one edge pulled
                double byW = dragX != 0 ? (dragW + dx) / dragW : double.NaN;
                double byH = dragY != 0 ? (dragH + dy) / dragH : double.NaN;
                double factor = double.IsNaN(byW) ? byH : double.IsNaN(byH) ? byW : Math.Max(byW, byH);
                if (double.IsNaN(factor) || factor <= 0) return;
                double fx = dragX < 0 ? 1 : dragX > 0 ? 0 : 0.5;
                double fy = dragY < 0 ? 1 : dragY > 0 ? 0 : 0.5;
                ResizeDragged?.Invoke(Math.Clamp(dragScale * factor, 0.4, 3), fx, fy);
            };
            handle.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                handle.ReleaseMouseCapture();
            };
            handles.Children.Add(handle);
        }
        double n = double.NaN;
        Add(HorizontalAlignment.Left, VerticalAlignment.Stretch, edge, n, Cursors.SizeWE, -1, 0);
        Add(HorizontalAlignment.Right, VerticalAlignment.Stretch, edge, n, Cursors.SizeWE, 1, 0);
        Add(HorizontalAlignment.Stretch, VerticalAlignment.Top, n, edge, Cursors.SizeNS, 0, -1);
        Add(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, n, edge, Cursors.SizeNS, 0, 1);
        Add(HorizontalAlignment.Left, VerticalAlignment.Top, corner, corner, Cursors.SizeNWSE, -1, -1);
        Add(HorizontalAlignment.Right, VerticalAlignment.Bottom, corner, corner, Cursors.SizeNWSE, 1, 1);
        Add(HorizontalAlignment.Right, VerticalAlignment.Top, corner, corner, Cursors.SizeNESW, 1, -1);
        Add(HorizontalAlignment.Left, VerticalAlignment.Bottom, corner, corner, Cursors.SizeNESW, -1, 1);
    }

    /// <summary>Where the mouse is on the screen, in the same units as the window's position (not the screen's pixels).</summary>
    private Point ScreenPoint(MouseEventArgs e)
    {
        Point device = PointToScreen(e.GetPosition(this));
        return PresentationSource.FromVisual(this)?.CompositionTarget is { } target ? target.TransformFromDevice.Transform(device) : device;
    }

    /// <summary>Muda o tamanho de tudo (cartão e conteúdo) e o da janela.</summary>
    public void SetScale(double scale)
    {
        scale = Math.Clamp(scale, 0.4, 3);
        this.scale = scale;
        outer.LayoutTransform = Math.Abs(scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(scale, scale);
        outer.Width = CardW;
        outer.Height = CardH;
        Width = Math.Round(CardW * scale) + Margin * 2;
        Height = Math.Round(CardH * scale) + Margin * 2;
    }

    /// <summary>Aparece com um fade e uma subida suave (a janela já foi posicionada).</summary>
    public void PopIn()
    {
        int ms = Panel.Ms(260);
        BeginAnimation(OpacityProperty, null);
        lift.BeginAnimation(TranslateTransform.YProperty, null);

        if (ms <= 0)
        {
            Opacity = 1;
            lift.Y = 0;
            return;
        }

        Opacity = 0;
        lift.Y = 18;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)));
        lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(ms * 1.2))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Some com um fade e uma leve descida; chama <paramref name="done"/> no fim (aí a janela é escondida).</summary>
    public void PopOut(Action done)
    {
        int ms = Panel.Ms(180);
        if (ms <= 0)
        {
            done();
            return;
        }

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(ms));
        fade.Completed += (_, _) => done();
        BeginAnimation(OpacityProperty, fade);
        lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 14, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        });
    }
}
