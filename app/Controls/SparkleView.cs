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
    }

    private static readonly Geometry StarShape = BuildStar();

    private readonly List<Spark> sparks = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Brush glow = Brushes.Transparent;
    private Brush core = Brushes.White;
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
    public void Configure(int count, Color sparkleColor, double sizeScale, double speedScale, double intensity)
    {
        speed = Math.Clamp(speedScale, 0.1, 4);
        opacity = Math.Clamp(intensity, 0, 1);
        SetColor(sparkleColor);

        Random random = new(7);   // sempre o mesmo desenho de brilhos (não "pula" ao trocar de tema)
        sparks.Clear();
        int total = Math.Clamp(count, 0, 200);
        for (int i = 0; i < total; i++)
        {
            sparks.Add(new Spark
            {
                X = random.NextDouble(),
                Y = random.NextDouble(),
                Size = (1.6 + random.NextDouble() * 4.2) * Math.Clamp(sizeScale, 0.3, 4),
                Phase = random.NextDouble(),
                Rate = 0.10 + random.NextDouble() * 0.30,
                Rise = 0.004 + random.NextDouble() * 0.012,
                Sway = random.NextDouble() * Math.PI * 2,
                Star = random.NextDouble() < 0.45,
            });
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
