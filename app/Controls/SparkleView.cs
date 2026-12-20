using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Controls;

/// <summary>
/// Camada de brilhos cintilantes: pontinhos de luz e estrelas de quatro pontas que acendem e apagam aos poucos e sobem devagar.
/// Não recebe cliques.
/// <para>
/// Light on the computer: each spark is its own small visual, drawn ONCE (a ready-made picture of its glow and star); a frame
/// only moves it and changes its opacity. Nothing is redrawn or re-shaped, sparks that are dark are not touched, the slow
/// styles (bokeh, stars) update 20 times a second and the others 30, and everything stops while the window is minimized,
/// out of sight, or a video covers it (<see cref="Paused"/>).
/// </para>
/// </summary>
public sealed class SparkleView : FrameworkElement
{
    private sealed class Spark
    {
        public double X, Y;        // posição inicial (0..1)
        public double Size;
        public double Phase;       // quando acende
        public double Rate;        // quantas vezes por segundo pisca
        public double Rise;        // quanto sobe por segundo (fração da altura)
        public double Sway;        // balanço lateral
        public bool Star;          // estrela de 4 pontas ou ponto
        public double Tint;        // 0..1: mistura da cor com um tom mais claro (poeira de fada)

        public DrawingVisual? Visual;
        public MatrixTransform? Place;
        public DrawingVisual[] Trail = Array.Empty<DrawingVisual>();
        public MatrixTransform[] TrailPlace = Array.Empty<MatrixTransform>();
        public double ShownOpacity = -1;
        public double ShownX = double.NaN, ShownY = double.NaN, ShownScale = double.NaN;
    }

    private const int TrailDots = 2;   // poeira de fada: grãos do rastro atrás de cada um

    private static readonly Geometry StarShape = BuildStar();

    private readonly List<Spark> sparks = new();
    private readonly VisualCollection visuals;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private string style = "sparkle";
    private Color color = Colors.White;
    private double opacity = 0.8;
    private double speed = 1.0;
    private bool running;
    private bool paused;
    private bool hooked;
    private long lastFrame;
    private Size laidOut;

    // the pictures every spark is drawn with (made again when the color changes)
    private ImageSource? hexagon;
    private ImageSource? glowDot, glowStar, plainDot, plainStar, bokehDisc, dustDot, dustDotLight, dustStar, dustStarLight, trailDot, trailDotLight;

    public SparkleView()
    {
        // the children first: setting IsHitTestVisible already walks them (it crashed at startup when they did not exist yet)
        visuals = new VisualCollection(this);
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => UpdateHook();
        SizeChanged += (_, _) => { laidOut = new Size(ActualWidth, ActualHeight); ForgetShown(); };
    }

    protected override int VisualChildrenCount => visuals?.Count ?? 0;

    protected override Visual GetVisualChild(int index) => visuals[index];

    /// <summary>Stops the frames without turning the sparks off (minimized window, a video in front...).</summary>
    public bool Paused
    {
        get => paused;
        set
        {
            if (paused == value) return;
            paused = value;
            UpdateHook();
        }
    }

    /// <summary>Define quantidade, cor, tamanho (multiplicador), velocidade (multiplicador) e intensidade.</summary>
    /// <summary>How many particles, as a multiple of the theme's count (Settings › Look › How many): 1 to 4.</summary>
    public static double Amount { get; set; } = 1;

    public void Configure(int count, Color sparkleColor, double sizeScale, double speedScale, double intensity, string sparkleStyle = "sparkle")
    {
        count = (int)Math.Round(count * Math.Clamp(Amount, 0.25, 4));
        style = sparkleStyle?.ToLowerInvariant() switch { "bokeh" => "bokeh", "hexagons" or "hexagon" => "hexagons", "stars" => "stars", "dust" => "dust", _ => "sparkle" };
        speed = Math.Clamp(speedScale, 0.1, 4);
        opacity = Math.Clamp(intensity, 0, 1);
        color = sparkleColor;

        Random random = new(7);   // sempre o mesmo desenho de brilhos (não "pula" ao trocar de tema)
        sparks.Clear();
        // (the octagons come more of them, each fainter)
        // "a lot" raises the ceilings too (the bokeh discs and hexagons are the slow, cheap ones)
        int most = style == "stars" ? 400 : style is "bokeh" or "hexagons" ? 320 : 200;
        int total = Math.Clamp(style == "hexagons" ? (int)(count * 1.8) : count, 0, (int)(most * Math.Clamp(Amount, 1, 4)));
        double scale = Math.Clamp(sizeScale, 0.3, 4);
        for (int i = 0; i < total; i++)
        {
            Spark spark = new()
            {
                X = random.NextDouble(),
                Y = random.NextDouble(),
                Size = (1.6 + random.NextDouble() * 4.2) * scale,
                Phase = random.NextDouble(),
                Rate = 0.10 + random.NextDouble() * 0.30,
                Rise = 0.004 + random.NextDouble() * 0.012,
                Sway = random.NextDouble() * Math.PI * 2,
                Star = random.NextDouble() < 0.45,
                Tint = random.NextDouble(),
            };
            switch (style)
            {
                case "bokeh":     // discos grandes e macios, bem lentos, de tamanhos (profundidades) variados
                    spark.Size = (10 + Math.Pow(random.NextDouble(), 1.6) * 40) * scale;
                    spark.Rate = 0.03 + random.NextDouble() * 0.07;
                    spark.Rise = 0.002 + random.NextDouble() * 0.006;
                    break;
                case "hexagons":  // soft octagons (a lens' bokeh, its blades), slow, each fading in and out in turn
                    spark.Size = (14 + Math.Pow(random.NextDouble(), 1.5) * 52) * scale;
                    spark.Rate = 0.04 + random.NextDouble() * 0.08;
                    spark.Rise = 0.001 + random.NextDouble() * 0.004;
                    spark.Sway = random.NextDouble() * Math.PI * 2;
                    break;
                case "stars":     // estrelinhas minúsculas e nítidas que só cintilam
                    spark.Size = (0.6 + random.NextDouble() * 1.1) * scale;
                    spark.Rate = 0.15 + random.NextDouble() * 0.55;
                    spark.Rise = 0.0004 + random.NextDouble() * 0.0012;
                    spark.Star = random.NextDouble() < 0.18;
                    break;
                case "dust":      // poeira de fada: grãos pequenos que flutuam e balançam, com um rastro curto
                    spark.Size = (1.0 + random.NextDouble() * 2.2) * scale;
                    spark.Rate = 0.12 + random.NextDouble() * 0.35;
                    spark.Rise = 0.012 + random.NextDouble() * 0.022;
                    spark.Star = random.NextDouble() < 0.22;
                    break;
            }
            sparks.Add(spark);
        }
        BuildSprites();
        BuildVisuals();
    }

    public void SetColor(Color sparkleColor)
    {
        if (sparkleColor == color && glowDot != null) return;
        color = sparkleColor;
        BuildSprites();
        foreach (Spark s in sparks) DrawSpark(s);
    }

    public void Start()
    {
        if (running || sparks.Count == 0) return;
        running = true;
        ForgetShown();
        UpdateHook();
    }

    public void Stop()
    {
        if (!running) return;
        running = false;
        UpdateHook();
        foreach (Spark s in sparks) Hide(s);
    }

    private void UpdateHook()
    {
        bool want = running && !paused && IsVisible && sparks.Count > 0;
        if (want == hooked) return;
        hooked = want;
        if (want)
        {
            lastFrame = 0;
            CompositionTarget.Rendering += OnFrame;
        }
        else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        long now = clock.ElapsedMilliseconds;
        int interval = style is "bokeh" or "stars" ? 50 : 33;   // the slow styles look the same at 20 frames a second
        if (now - lastFrame < interval) return;
        lastFrame = now;
        double width = laidOut.Width, height = laidOut.Height;
        if (width <= 0 || height <= 0) return;

        double t = clock.Elapsed.TotalSeconds * speed;
        foreach (Spark s in sparks)
        {
            switch (style)
            {
                case "bokeh": FrameBokeh(s, width, height, t); break;
                case "hexagons": FrameHexagon(s, width, height, t); break;
                case "stars": FrameStars(s, width, height, t); break;
                case "dust": FrameDust(s, width, height, t); break;
                default: FrameSparkle(s, width, height, t); break;
            }
        }
    }

    // ================================================================ each style, one frame

    private void FrameSparkle(Spark s, double width, double height, double t)
    {
        double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
        double intensity = wave * wave * wave * wave;   // clarões curtos e nítidos, longe de um pisca constante
        if (intensity < 0.03)
        {
            Show(s, 0, 0, 0, 1);
            return;
        }
        double x = Wrap(s.X + Math.Sin(t * 0.25 + s.Sway) * 0.012) * width;
        double y = Wrap(s.Y - t * s.Rise) * height;
        Show(s, intensity * opacity, x, y, 0.6 + 0.6 * intensity);
    }

    private void FrameBokeh(Spark s, double width, double height, double t)
    {
        double breathe = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
        double alpha = (0.25 + 0.75 * breathe) * opacity * (0.45 + 0.55 * Math.Min(1, 14 / s.Size));   // os maiores ficam mais discretos
        double x = Wrap(s.X + Math.Sin(t * 0.07 + s.Sway) * 0.03) * width;
        double y = Wrap(s.Y - t * s.Rise) * height;
        Show(s, alpha, x, y, 0.92 + 0.08 * breathe);
    }

    private void FrameHexagon(Spark s, double width, double height, double t)
    {
        // each one comes and goes in turn (from nothing to full), drifting very slowly
        double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
        double alpha = wave * wave * opacity * 0.55 * (0.5 + 0.5 * Math.Min(1, 30 / s.Size));
        double x = Wrap(s.X + Math.Sin(t * 0.05 + s.Sway) * 0.025) * width;
        double y = Wrap(s.Y - t * s.Rise) * height;
        Show(s, alpha, x, y, 0.94 + 0.06 * wave);
    }

    private void FrameStars(Spark s, double width, double height, double t)
    {
        double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
        double a = 0.15 + 0.85 * wave * wave;
        double x = Wrap(s.X + Math.Sin(t * 0.05 + s.Sway) * 0.004) * width;
        double y = Wrap(s.Y - t * s.Rise) * height;
        Show(s, a * opacity, x, y, 1);
    }

    private void FrameDust(Spark s, double width, double height, double t)
    {
        double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
        double a = (0.25 + 0.75 * wave * wave) * opacity;
        for (int k = 0; k <= s.Trail.Length; k++)
        {
            double tt = t - k * 0.3;
            double x = Wrap(s.X + Math.Sin(tt * 0.6 + s.Sway) * 0.02) * width;
            double y = Wrap(s.Y - tt * s.Rise) * height;
            if (k == 0) Show(s, a, x, y, 1);
            else
            {
                double fade = 0.38 / k;
                double size = 0.85 - k * 0.15;
                // a trail dot that would jump across the screen (the grain wrapped round) is hidden for that frame
                bool wrapped = Math.Abs(y - s.ShownY) > height * 0.5 || Math.Abs(x - s.ShownX) > width * 0.5;
                s.Trail[k - 1].Opacity = wrapped ? 0 : a * fade;
                s.TrailPlace[k - 1].Matrix = new Matrix(size, 0, 0, size, x, y);
            }
        }
    }

    /// <summary>Moves a spark (only when something visible changed: a still or dark spark costs nothing).</summary>
    private static void Show(Spark s, double alpha, double x, double y, double scale)
    {
        if (s.Visual == null || s.Place == null) return;
        if (alpha < 0.01) alpha = 0;
        if (alpha == 0 && s.ShownOpacity == 0) return;
        if (Math.Abs(alpha - s.ShownOpacity) > 0.004)
        {
            s.Visual.Opacity = alpha;
            s.ShownOpacity = alpha;
        }
        if (alpha == 0) return;
        if (Math.Abs(x - s.ShownX) < 0.05 && Math.Abs(y - s.ShownY) < 0.05 && Math.Abs(scale - s.ShownScale) < 0.003) return;
        s.ShownX = x;
        s.ShownY = y;
        s.ShownScale = scale;
        s.Place.Matrix = new Matrix(scale, 0, 0, scale, x, y);
    }

    private static void Hide(Spark s)
    {
        if (s.Visual != null) s.Visual.Opacity = 0;
        foreach (DrawingVisual v in s.Trail) v.Opacity = 0;
        s.ShownOpacity = 0;
    }

    private void ForgetShown()
    {
        foreach (Spark s in sparks)
        {
            s.ShownOpacity = -1;
            s.ShownX = s.ShownY = s.ShownScale = double.NaN;
        }
    }

    private static double Wrap(double v)
    {
        v %= 1.0;
        return v < 0 ? v + 1 : v;
    }

    // ================================================================ the visuals (made once)

    private void BuildVisuals()
    {
        visuals.Clear();
        foreach (Spark s in sparks)
        {
            if (style == "dust")
            {
                s.Trail = new DrawingVisual[TrailDots];
                s.TrailPlace = new MatrixTransform[TrailDots];
                for (int k = 0; k < TrailDots; k++)
                {
                    s.TrailPlace[k] = new MatrixTransform();
                    s.Trail[k] = new DrawingVisual { Transform = s.TrailPlace[k], Opacity = 0 };
                    visuals.Add(s.Trail[k]);
                }
            }
            else
            {
                s.Trail = Array.Empty<DrawingVisual>();
                s.TrailPlace = Array.Empty<MatrixTransform>();
            }
            s.Place = new MatrixTransform();
            s.Visual = new DrawingVisual { Transform = s.Place, Opacity = 0 };
            visuals.Add(s.Visual);
            DrawSpark(s);
        }
        ForgetShown();
    }

    /// <summary>Draws a spark's picture around (0, 0); its place and size come from its transform.</summary>
    private void DrawSpark(Spark s)
    {
        if (s.Visual == null) return;
        using (DrawingContext dc = s.Visual.RenderOpen())
        {
            switch (style)
            {
                case "bokeh":
                    Draw(dc, bokehDisc, s.Size);
                    break;
                case "hexagons":
                    Draw(dc, hexagon, s.Size);
                    break;
                case "stars":
                    if (s.Star) Draw(dc, plainStar, s.Size * 2.6);
                    else Draw(dc, plainDot, s.Size * 0.5);
                    break;
                case "dust":
                    bool light = s.Tint > 0.55;
                    // the glow (radius 3.2 sizes) holds the grain or the star
                    Draw(dc, s.Star ? (light ? dustStarLight : dustStar) : (light ? dustDotLight : dustDot), s.Size * 3.2);
                    break;
                default:
                    Draw(dc, s.Star ? glowStar : glowDot, s.Size * 2.6);
                    break;
            }
        }
        for (int k = 0; k < s.Trail.Length; k++)
        {
            using DrawingContext dc = s.Trail[k].RenderOpen();
            Draw(dc, s.Tint > 0.55 ? trailDotLight : trailDot, Math.Max(0.4, s.Size * 0.5));
        }
    }

    private static void Draw(DrawingContext dc, ImageSource? sprite, double radius)
    {
        if (sprite == null) return;
        dc.DrawImage(sprite, new Rect(-radius, -radius, radius * 2, radius * 2));
    }

    // ================================================================ the pictures (made once per color)

    private void BuildSprites()
    {
        Color c = color;
        Color pale = Color.FromRgb((byte)(c.R + (255 - c.R) * 0.6), (byte)(c.G + (255 - c.G) * 0.6), (byte)(c.B + (255 - c.B) * 0.6));
        Brush Solid(Color k) { SolidColorBrush b = new(k); b.Freeze(); return b; }
        Brush Halo()
        {
            RadialGradientBrush b = new(Color.FromArgb(0xB0, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }
        Brush core = Solid(c), light = Solid(pale);

        // sparkle: the glow is 2.6 sizes wide; the dot 0.45, the star 1.7 (all relative to the glow's radius below)
        glowDot = Sprite(64, (dc, r) =>
        {
            dc.DrawEllipse(Halo(), null, new Point(r, r), r, r);
            dc.DrawEllipse(core, null, new Point(r, r), r * 0.45 / 2.6, r * 0.45 / 2.6);
        });
        glowStar = Sprite(64, (dc, r) =>
        {
            dc.DrawEllipse(Halo(), null, new Point(r, r), r, r);
            DrawStar(dc, core, r, r * 1.7 / 2.6);
        });
        plainDot = Sprite(16, (dc, r) => dc.DrawEllipse(core, null, new Point(r, r), r, r));
        plainStar = Sprite(32, (dc, r) => DrawStar(dc, core, r, r));

        RadialGradientBrush disc = new();
        disc.GradientStops.Add(new GradientStop(Color.FromArgb(0x38, c.R, c.G, c.B), 0.0));
        disc.GradientStops.Add(new GradientStop(Color.FromArgb(0x48, c.R, c.G, c.B), 0.72));
        disc.GradientStops.Add(new GradientStop(Color.FromArgb(0xA0, pale.R, pale.G, pale.B), 0.93));
        disc.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, c.R, c.G, c.B), 1.0));
        disc.Freeze();
        bokehDisc = Sprite(128, (dc, r) => dc.DrawEllipse(disc, null, new Point(r, r), r, r));
        // the hexagon: a lens' six blades, soft inside, a brighter rim
        hexagon = Sprite(128, (dc, r) =>
        {
            StreamGeometry g = new();
            using (StreamGeometryContext k = g.Open())
            {
                for (int i = 0; i < 8; i++)   // (octagons: the "hexagons" style draws 8 sides)
                {
                    double a = Math.PI / 8 + i * Math.PI / 4;
                    Point p = new(r + Math.Cos(a) * r * 0.96, r + Math.Sin(a) * r * 0.96);
                    if (i == 0) k.BeginFigure(p, true, true);
                    else k.LineTo(p, true, true);
                }
            }
            g.Freeze();
            RadialGradientBrush fill = new();
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, c.R, c.G, c.B), 0.0));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x48, c.R, c.G, c.B), 0.8));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, pale.R, pale.G, pale.B), 1.0));
            fill.Freeze();
            Pen rim = new(new SolidColorBrush(Color.FromArgb(0x50, pale.R, pale.G, pale.B)), r * 0.03);
            rim.Freeze();
            dc.DrawGeometry(fill, rim, g);
        });

        // fairy dust: glow 3.2 sizes; grain 0.6, star 2.2
        ImageSource Dust(Brush body, bool star) => Sprite(64, (dc, r) =>
        {
            dc.DrawEllipse(Halo(), null, new Point(r, r), r, r);
            if (star) DrawStar(dc, body, r, r * 2.2 / 3.2);
            else dc.DrawEllipse(body, null, new Point(r, r), r * 0.6 / 3.2, r * 0.6 / 3.2);
        });
        dustDot = Dust(core, false);
        dustDotLight = Dust(light, false);
        dustStar = Dust(core, true);
        dustStarLight = Dust(light, true);
        trailDot = Sprite(12, (dc, r) => dc.DrawEllipse(core, null, new Point(r, r), r, r));
        trailDotLight = Sprite(12, (dc, r) => dc.DrawEllipse(light, null, new Point(r, r), r, r));
    }

    private static ImageSource Sprite(int pixels, Action<DrawingContext, double> draw)
    {
        DrawingVisual v = new();
        using (DrawingContext dc = v.RenderOpen()) draw(dc, pixels / 2.0);
        RenderTargetBitmap bitmap = new(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(v);
        bitmap.Freeze();
        return bitmap;
    }

    private static void DrawStar(DrawingContext dc, Brush brush, double center, double radius)
    {
        dc.PushTransform(new MatrixTransform(new Matrix(radius, 0, 0, radius, center, center)));
        dc.DrawGeometry(brush, null, StarShape);
        dc.Pop();
    }

    /// <summary>Estrela de 4 pontas de raio 1 (pontas finas e miolo pequeno).</summary>
    private static Geometry BuildStar()
    {
        StreamGeometry geometry = new();
        using (StreamGeometryContext c = geometry.Open())
        {
            const double inner = 0.16;
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4 - Math.PI / 2;
                double radius = i % 2 == 0 ? 1.0 : inner;
                Point p = new(Math.Cos(angle) * radius, Math.Sin(angle) * radius);
                if (i == 0) c.BeginFigure(p, true, true);
                else c.LineTo(p, true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
