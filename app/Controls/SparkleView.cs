using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace HtpcPlayer.Controls;

/// <summary>
/// Camada de brilhos cintilantes: pontinhos de luz e estrelas de quatro pontas que acendem e apagam aos poucos e sobem devagar.
/// Não recebe cliques. Desenha ~30 quadros por segundo só enquanto está ligada.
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
    }

    private static readonly Geometry StarShape = BuildStar();

    private readonly List<Spark> sparks = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Brush glow = Brushes.Transparent;
    private Brush core = Brushes.White;
    private Brush disc = Brushes.Transparent;   // bokeh: disco suave com a borda mais viva
    private Brush light = Brushes.White;        // poeira de fada: tom mais claro
    private string style = "sparkle";
    private Color color = Colors.White;
    private double opacity = 0.8;
    private double speed = 1.0;
    private bool running;
    private long lastFrame;

    public SparkleView()
    {
        IsHitTestVisible = false;
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Define quantidade, cor, tamanho (multiplicador), velocidade (multiplicador) e intensidade.</summary>
    public void Configure(int count, Color sparkleColor, double sizeScale, double speedScale, double intensity, string sparkleStyle = "sparkle")
    {
        style = sparkleStyle?.ToLowerInvariant() switch { "bokeh" => "bokeh", "stars" => "stars", "dust" => "dust", _ => "sparkle" };
        speed = Math.Clamp(speedScale, 0.1, 4);
        opacity = Math.Clamp(intensity, 0, 1);
        SetColor(sparkleColor);

        Random random = new(7);   // sempre o mesmo desenho de brilhos (não "pula" ao trocar de tema)
        sparks.Clear();
        int total = Math.Clamp(count, 0, style == "stars" ? 400 : 200);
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
        InvalidateVisual();
    }

    public void SetColor(Color sparkleColor)
    {
        color = sparkleColor;
        RadialGradientBrush halo = new(Color.FromArgb(0xB0, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B));
        halo.Freeze();
        glow = halo;
        SolidColorBrush center = new(color);
        center.Freeze();
        core = center;

        Color pale = Color.FromRgb((byte)(color.R + (255 - color.R) * 0.6), (byte)(color.G + (255 - color.G) * 0.6), (byte)(color.B + (255 - color.B) * 0.6));
        SolidColorBrush paleBrush = new(pale);
        paleBrush.Freeze();
        light = paleBrush;

        RadialGradientBrush bokeh = new();
        bokeh.GradientStops.Add(new GradientStop(Color.FromArgb(0x38, color.R, color.G, color.B), 0.0));
        bokeh.GradientStops.Add(new GradientStop(Color.FromArgb(0x48, color.R, color.G, color.B), 0.72));
        bokeh.GradientStops.Add(new GradientStop(Color.FromArgb(0xA0, pale.R, pale.G, pale.B), 0.93));
        bokeh.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1.0));
        bokeh.Freeze();
        disc = bokeh;
    }

    public void Start()
    {
        if (running || sparks.Count == 0) return;
        running = true;
        CompositionTarget.Rendering += OnFrame;
    }

    public void Stop()
    {
        if (!running) return;
        running = false;
        CompositionTarget.Rendering -= OnFrame;
        InvalidateVisual();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        long now = clock.ElapsedMilliseconds;
        if (now - lastFrame < 33) return;   // ~30 quadros por segundo bastam para um brilho suave
        lastFrame = now;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (!running || width <= 0 || height <= 0) return;

        double t = clock.Elapsed.TotalSeconds * speed;
        if (style == "bokeh") { RenderBokeh(dc, width, height, t); return; }
        if (style == "stars") { RenderStars(dc, width, height, t); return; }
        if (style == "dust") { RenderDust(dc, width, height, t); return; }
        foreach (Spark s in sparks)
        {
            double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
            double intensity = Math.Pow(wave, 4);   // clarões curtos e nítidos, longe de um pisca constante
            if (intensity < 0.03) continue;

            double y = (s.Y - t * s.Rise) % 1.0;
            if (y < 0) y += 1;
            double x = (s.X + Math.Sin(t * 0.25 + s.Sway) * 0.012) % 1.0;
            if (x < 0) x += 1;

            Point center = new(x * width, y * height);
            double size = s.Size * (0.6 + 0.6 * intensity);

            dc.PushOpacity(intensity * opacity);
            dc.DrawEllipse(glow, null, center, size * 2.6, size * 2.6);
            if (s.Star)
            {
                double scale = size * 1.7;
                dc.PushTransform(new MatrixTransform(new Matrix(scale, 0, 0, scale, center.X, center.Y)));
                dc.DrawGeometry(core, null, StarShape);
                dc.Pop();
            }
            else
            {
                dc.DrawEllipse(core, null, center, size * 0.45, size * 0.45);
            }
            dc.Pop();
        }
    }

    private static double Wrap(double v)
    {
        v %= 1.0;
        return v < 0 ? v + 1 : v;
    }

    /// <summary>Bokeh: discos grandes e translúcidos que respiram devagar e derivam, como luzes fora de foco.</summary>
    private void RenderBokeh(DrawingContext dc, double width, double height, double t)
    {
        foreach (Spark s in sparks)
        {
            double breathe = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
            double alpha = (0.25 + 0.75 * breathe) * opacity * (0.45 + 0.55 * Math.Min(1, 14 / s.Size));   // os maiores ficam mais discretos
            double x = Wrap(s.X + Math.Sin(t * 0.07 + s.Sway) * 0.03) * width;
            double y = Wrap(s.Y - t * s.Rise) * height;
            double r = s.Size * (0.92 + 0.08 * breathe);
            dc.PushOpacity(alpha);
            dc.DrawEllipse(disc, null, new Point(x, y), r, r);
            dc.Pop();
        }
    }

    /// <summary>Estrelinhas: pontos minúsculos e nítidos (algumas com quatro pontas) que cintilam no lugar.</summary>
    private void RenderStars(DrawingContext dc, double width, double height, double t)
    {
        foreach (Spark s in sparks)
        {
            double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
            double a = 0.15 + 0.85 * Math.Pow(wave, 2);
            double x = Wrap(s.X + Math.Sin(t * 0.05 + s.Sway) * 0.004) * width;
            double y = Wrap(s.Y - t * s.Rise) * height;
            dc.PushOpacity(a * opacity);
            if (s.Star)
            {
                double scale = s.Size * 2.6;
                dc.PushTransform(new MatrixTransform(new Matrix(scale, 0, 0, scale, x, y)));
                dc.DrawGeometry(core, null, StarShape);
                dc.Pop();
            }
            else
            {
                dc.DrawEllipse(core, null, new Point(x, y), s.Size * 0.5, s.Size * 0.5);
            }
            dc.Pop();
        }
    }

    /// <summary>Poeira de fada: grãos luminosos que sobem em ondas suaves deixando um rastro curto que se apaga.</summary>
    private void RenderDust(DrawingContext dc, double width, double height, double t)
    {
        foreach (Spark s in sparks)
        {
            double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * s.Rate + s.Phase));
            double a = 0.25 + 0.75 * Math.Pow(wave, 2);
            Brush body = s.Tint > 0.55 ? light : core;
            for (int k = 3; k >= 0; k--)
            {
                double tt = t - k * 0.28;
                double x = Wrap(s.X + Math.Sin(tt * 0.6 + s.Sway) * 0.02) * width;
                double y = Wrap(s.Y - tt * s.Rise) * height;
                double fade = k == 0 ? 1.0 : 0.38 / k;
                double size = s.Size * (k == 0 ? 1.0 : 0.85 - k * 0.15);
                dc.PushOpacity(a * opacity * fade);
                if (k == 0)
                {
                    dc.DrawEllipse(glow, null, new Point(x, y), size * 3.2, size * 3.2);
                    if (s.Star)
                    {
                        double scale = size * 2.2;
                        dc.PushTransform(new MatrixTransform(new Matrix(scale, 0, 0, scale, x, y)));
                        dc.DrawGeometry(body, null, StarShape);
                        dc.Pop();
                    }
                    else dc.DrawEllipse(body, null, new Point(x, y), size * 0.6, size * 0.6);
                }
                else dc.DrawEllipse(body, null, new Point(x, y), Math.Max(0.4, size * 0.5), Math.Max(0.4, size * 0.5));
                dc.Pop();
            }
        }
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
