using System.Windows;
using System.Windows.Media;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls;

/// <summary>
/// Desenha o espectro (barras, espelhado, linha, pontos ou blocos) em várias paletas. Lê as bandas do AudioSpectrum a
/// cada quadro de renderização, enquanto estiver visível, e suaviza a subida e a descida das barras.
/// </summary>
public sealed class SpectrumView : FrameworkElement
{
    private readonly AudioSpectrum source;
    private float[] raw = new float[256];
    private float[] shown = new float[256];
    private float[] peaks = new float[256];
    private int count = 48;
    private bool hooked;

    public string Shape { get; set; } = "bars";           // bars | mirror | line | dots | blocks | circle
    /// <summary>The bands run out from the middle of the width to both sides (each one drawn twice).</summary>
    public bool Mirrored { get; set; }
    /// <summary>The bars grow from a middle line, up and down, instead of standing on the floor.</summary>
    public bool Centred { get; set; }
    public string ColorMode { get; set; } = "accent";     // accent | gradient | white | rainbow
    public Color Accent { get; set; } = Colors.DodgerBlue;
    public Color Secondary { get; set; } = Colors.White;
    public double BarOpacity { get; set; } = 0.55;
    /// <summary>How tall the bars get for the same sound (1: as it is).</summary>
    public double Gain { get; set; } = 1;
    /// <summary>How slowly the bars come down (0.7: at once, 0.97: slowly).</summary>
    public double Fall { get; set; } = 0.88;
    /// <summary>A small mark at each bar's recent top (bars and mirror), coming down slowly.</summary>
    public bool ShowPeaks { get; set; }

    public SpectrumView(AudioSpectrum source)
    {
        this.source = source;
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Hook();
        Loaded += (_, _) => Hook();
        Unloaded += (_, _) => Unhook();
    }

    private void Hook()
    {
        if (IsVisible && !hooked)
        {
            CompositionTarget.Rendering += OnRendering;
            hooked = true;
        }
        else if (!IsVisible && hooked)
        {
            Unhook();
        }
    }

    private void Unhook()
    {
        if (!hooked) return;
        CompositionTarget.Rendering -= OnRendering;
        hooked = false;
    }

    private long lastFrame;

    /// <summary>The most frames a second it's drawn (the desktop window: 30).</summary>
    public int MaxFps { get; set; } = 60;
    private bool wasQuiet;

    private void OnRendering(object? sender, EventArgs e)
    {
        // (in the desktop window, 30 frames a second at most: drawn more often, the frosted glass over it — which blurs
        // what's behind — was redrawn every time too, and the window got slow)
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now - lastFrame < System.Diagnostics.Stopwatch.Frequency / (MaxFps + 1)) return;
        lastFrame = now;
        count = source.GetBands(raw);

        // Sobe rápido, desce devagar (e o "pico" desce ainda mais devagar)
        for (int i = 0; i < count; i++)
        {
            float target = (float)Math.Min(1, raw[i] * Gain);
            float fall = (float)Math.Clamp(Fall, 0.5, 0.99);
            shown[i] = target > shown[i] ? shown[i] + (target - shown[i]) * 0.6f : shown[i] * fall;
            peaks[i] = shown[i] > peaks[i] ? shown[i] : Math.Max(0, peaks[i] - 0.012f);
        }
        // (silence: drawn once, then left alone until there's sound)
        bool quiet = true;
        for (int i = 0; i < count && quiet; i++) if (shown[i] > 0.004f || peaks[i] > 0.004f) quiet = false;
        if (quiet && wasQuiet) return;
        wasQuiet = quiet;
        InvalidateVisual();
    }

    // the bars' brushes, made once for their colors (not a new brush for every bar, every frame)
    private Brush?[] brushCache = Array.Empty<Brush?>();
    private string brushKey = "";

    private Brush BrushFor(int i, int n, double top)
    {
        string key = ColorMode + "|" + n + "|" + Accent + "|" + Secondary + "|" + BarOpacity;
        if (key != brushKey || brushCache.Length != n)
        {
            brushKey = key;
            brushCache = new Brush?[n];
        }
        return brushCache[i] ??= MakeBrush(i, n);
    }

    private Brush MakeBrush(int i, int n)
    {
        Color c = ColorMode switch
        {
            "white" => Colors.White,
            "rainbow" => FromHsv(i * 300.0 / Math.Max(1, n - 1), 0.75, 1),
            "gradient" => Blend(Accent, Secondary, n <= 1 ? 0 : (double)i / (n - 1)),
            _ => Accent,
        };
        c.A = (byte)(255 * Math.Clamp(BarOpacity, 0, 1));
        SolidColorBrush b = new(c);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 4 || h <= 4 || count <= 0) return;

        int n = count;
        // mirrored: each band is drawn on both sides of the middle, so every band has half the width
        double slot = Mirrored ? w / (2.0 * n) : w / n;
        double bar = Math.Max(1.5, slot * (Shape == "dots" ? 0.8 : 0.68));
        // the left edge of band i — two of them when it is mirrored
        double[] Xs(int i)
        {
            double inset = (slot - bar) / 2;
            if (!Mirrored) return new[] { i * slot + inset };
            return new[] { w / 2 + i * slot + inset, w / 2 - (i + 1) * slot + inset };
        }

        // standing bars kept in the middle are the mirrored shape
        switch (Shape == "bars" && Centred ? "mirror" : Shape)
        {
            case "line":
                DrawLine(dc, w, h, n);
                return;

            case "thinline":
                DrawThinLine(dc, w, h, n);
                return;

            case "circle":
                DrawCircle(dc, w, h, n);
                return;

            case "mirror":
                for (int i = 0; i < n; i++)
                {
                    double bh = Math.Max(2, shown[i] * h * 0.5);
                    foreach (double x in Xs(i))
                    {
                        dc.DrawRoundedRectangle(BrushFor(i, n, shown[i]), null, new Rect(x, h / 2 - bh, bar, bh * 2), bar / 2, bar / 2);
                        if (ShowPeaks && peaks[i] > shown[i] + 0.01f)
                        {
                            double ph = peaks[i] * h * 0.5;
                            dc.DrawRectangle(BrushFor(i, n, peaks[i]), null, new Rect(x, h / 2 - ph - 2, bar, 2));
                            dc.DrawRectangle(BrushFor(i, n, peaks[i]), null, new Rect(x, h / 2 + ph, bar, 2));
                        }
                    }
                }
                return;

            case "dots":
            case "blocks":
                {
                    double cell = Shape == "dots" ? bar : bar;
                    double step = Shape == "dots" ? cell * 1.35 : Math.Max(5, h / 18);
                    for (int i = 0; i < n; i++)
                    {
                        int rows = (int)(shown[i] * (h / step));
                        Brush brush = BrushFor(i, n, shown[i]);
                        foreach (double x in Xs(i))
                            for (int r = 0; r < rows; r++)
                            {
                                // in the middle: half the rows above the line, half below
                                double y = Centred ? h / 2 - (r + 1) * step / 2 : h - (r + 1) * step;
                                if (Shape == "dots") dc.DrawEllipse(brush, null, new Point(x + bar / 2, y + cell / 2), cell / 2, cell / 2);
                                else dc.DrawRectangle(brush, null, new Rect(x, y + 1, bar, step - 2));
                                if (!Centred) continue;
                                double low = h / 2 + r * step / 2;
                                if (Shape == "dots") dc.DrawEllipse(brush, null, new Point(x + bar / 2, low + cell / 2), cell / 2, cell / 2);
                                else dc.DrawRectangle(brush, null, new Rect(x, low + 1, bar, step - 2));
                            }
                    }
                    return;
                }

            default: // bars
                for (int i = 0; i < n; i++)
                {
                    double bh = Math.Max(2, shown[i] * h);
                    foreach (double x in Xs(i))
                    {
                        dc.DrawRoundedRectangle(BrushFor(i, n, shown[i]), null, new Rect(x, h - bh, bar, bh), bar / 2, bar / 2);
                        if (ShowPeaks && peaks[i] > shown[i] + 0.01f)
                            dc.DrawRectangle(BrushFor(i, n, peaks[i]), null, new Rect(x, h - peaks[i] * h - 3, bar, 2.5));
                    }
                }
                return;
        }
    }

    private void DrawCircle(DrawingContext dc, double w, double h, int n)
    {
        double size = Math.Min(w, h);
        double r0 = size * 0.22;
        double maxLen = size * 0.5 - r0 - 2;
        if (maxLen < 4) return;
        Point c = new(w / 2, h / 2);
        // metade das bandas de cada lado, espelhado: graves no topo, agudos embaixo
        double barW = Math.Max(1.5, Math.PI * r0 * 2 / (n * 2) * 0.62);
        for (int i = 0; i < n; i++)
        {
            double len = Math.Max(2, shown[i] * maxLen);
            double angle = (i + 0.5) / n * 180.0;
            Brush brush = BrushFor(i, n, shown[i]);
            for (int side = 0; side < 2; side++)
            {
                double a = side == 0 ? angle : -angle;
                dc.PushTransform(new RotateTransform(a, c.X, c.Y));
                dc.DrawRoundedRectangle(brush, null, new Rect(c.X - barW / 2, c.Y - r0 - len, barW, len), barW / 2, barW / 2);
                dc.Pop();
            }
        }
    }

    /// <summary>Linha fina e suave, aberta: sem preenchimento e sem base, só o traço acompanhando o som.</summary>
    private void DrawThinLine(DrawingContext dc, double w, double h, int n)
    {
        if (n < 2) return;
        Point[] pts = new Point[n];
        for (int i = 0; i < n; i++)
            pts[i] = new Point((i + 0.5) * w / n, h - 1 - Math.Max(0, shown[i]) * (h - 2));

        StreamGeometry line = new();
        using (StreamGeometryContext ctx = line.Open())
        {
            ctx.BeginFigure(pts[0], false, false);
            for (int i = 0; i < n - 1; i++)
            {
                // Catmull-Rom convertida em Bézier: curva suave passando por todos os pontos
                Point p0 = pts[Math.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Math.Min(n - 1, i + 2)];
                Point c1 = new(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
                Point c2 = new(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
                ctx.BezierTo(c1, c2, p2, true, true);
            }
        }
        line.Freeze();

        Pen pen = new(BrushFor(n / 2, n, 1), 1.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }

    private void DrawLine(DrawingContext dc, double w, double h, int n)
    {
        StreamGeometry area = new();
        using (StreamGeometryContext ctx = area.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < n; i++)
            {
                double x = (i + 0.5) * w / n;
                ctx.LineTo(new Point(x, h - Math.Max(1, shown[i] * h)), true, true);
            }
            ctx.LineTo(new Point(w, h), true, true);
        }
        area.Freeze();

        Color a = Accent;
        LinearGradientBrush fill = new(Color.FromArgb((byte)(200 * BarOpacity), a.R, a.G, a.B), Color.FromArgb(0, a.R, a.G, a.B), 90);
        fill.Freeze();
        Pen pen = new(BrushFor(n / 2, n, 1), 2.5) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(fill, pen, area);
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color FromHsv(double hue, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
