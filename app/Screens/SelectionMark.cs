using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

public enum SelectionKind { None, Bar, BarFill, Fill, Fade, Dark, DarkFade, Dot, Arrow, Underline, Outline, Pill, Glow, BarFade }

/// <summary>
/// Como o item selecionado de uma lista é marcado. Um único lugar desenha isso para TODAS as listas (menu principal, configurações,
/// menus de contexto, biblioteca e fila), então escolher um estilo muda o aplicativo inteiro.
/// Tudo é feito só com as propriedades da própria linha (fundo, borda, canto, efeito): sem elementos extras e sem custo ao rolar.
/// </summary>
public sealed class SelectionMark
{
    /// <summary>Nomes aceitos no theme.json (campo "highlight") e na configuração do usuário.</summary>
    public static readonly string[] Names =
        { "bar", "both", "barfade", "fill", "fade", "dark", "darkfade", "dot", "arrow", "underline", "outline", "pill", "glow", "none" };

    public static SelectionKind Parse(string? name) => (name ?? "both").Trim().ToLowerInvariant().Replace("_", "").Replace("-", "") switch
    {
        "bar" => SelectionKind.Bar,
        "barfade" => SelectionKind.BarFade,
        "fill" => SelectionKind.Fill,
        "fade" => SelectionKind.Fade,
        "dark" => SelectionKind.Dark,
        "darkfade" => SelectionKind.DarkFade,
        "dot" => SelectionKind.Dot,
        "arrow" => SelectionKind.Arrow,
        "underline" => SelectionKind.Underline,
        "outline" => SelectionKind.Outline,
        "pill" => SelectionKind.Pill,
        "glow" => SelectionKind.Glow,
        "none" => SelectionKind.None,
        _ => SelectionKind.BarFill,   // "both" e qualquer nome desconhecido
    };

    public SelectionKind Kind { get; }

    /// <summary>
    /// The selection's motion, for the whole app (Appearance › Lists › Selection motion): off | pulse (it glows up and down) |
    /// wave (the outline's parts brighten one after another) | sweep (a light goes round the outline, the glow turns around).
    /// The selected items share a few animated brushes, so it costs nothing more with long lists.
    /// </summary>
    public static string Motion { get; set; } = "off";

    public static readonly string[] Motions = { "off", "pulse", "wave", "sweep" };

    /// <summary>The outline of a chosen card (covers, tiles, cards): the accent, moving with the selection's motion.</summary>
    public Brush Frame => Motion is "pulse" or "wave" or "sweep" ? full.MovingAccent(Motion) : full.Accent;

    /// <summary>O estilo usa uma barra lateral na borda da linha.</summary>
    public bool UsesBar => Kind is SelectionKind.Bar or SelectionKind.BarFill or SelectionKind.BarFade;

    private readonly BrushSet full;   // item selecionado com o foco
    private readonly BrushSet soft;   // selecionado, mas o foco está em outra coluna (configurações)

    public SelectionMark(SelectionKind kind, Color accent, double opacity)
    {
        Kind = kind;
        full = new BrushSet(accent, opacity, 1.0);
        soft = new BrushSet(accent, opacity, 0.5);
    }

    /// <summary>
    /// Aplica (ou tira) a marca de seleção em uma linha.
    /// </summary>
    /// <param name="bar">Elemento de barra lateral da própria linha, se ela tiver um (senão a barra vira a borda da linha).</param>
    /// <param name="focused">false = selecionado, mas sem o foco (marca mais suave).</param>
    /// <param name="side">Orientação do texto: o degradê some para o lado oposto e o marcador (bolinha/seta) fica do lado do texto.</param>
    /// <param name="lead">Espaço livre (px) na ponta da linha, onde a bolinha/seta é desenhada.</param>
    /// <param name="barByCaller">A barra é animada por quem chama (menu principal): aqui ela não é desenhada na borda.</param>
    public void Apply(Border row, Border? bar, bool selected, bool focused = true, HorizontalAlignment side = HorizontalAlignment.Left,
        double lead = 12, double radius = 4, bool barByCaller = false, double barWidth = 4)
    {
        BrushSet set = focused ? full : soft;
        bool right = side == HorizontalAlignment.Right;
        bool center = side == HorizontalAlignment.Center;

        Brush fill = Brushes.Transparent;
        Brush? borderBrush = null;
        Thickness thickness = new(0);
        double corner = radius;
        Effect? effect = null;

        if (bar != null) bar.Background = selected && UsesBar ? set.Accent : Brushes.Transparent;

        switch (Kind)
        {
            case SelectionKind.Bar:
            case SelectionKind.BarFill:
            case SelectionKind.BarFade:
                if (bar == null && !barByCaller)
                {
                    thickness = right ? new Thickness(0, 0, barWidth, 0) : new Thickness(barWidth, 0, 0, 0);
                    borderBrush = selected ? set.Accent : null;
                }
                if (Kind == SelectionKind.BarFill && selected) fill = set.Fill;
                // the bar, and the color fading out from it
                if (Kind == SelectionKind.BarFade && selected) fill = center ? set.FadeCenter : right ? set.FadeToLeft : set.FadeToRight;
                break;

            case SelectionKind.Fill:
                if (selected) fill = set.Fill;
                break;

            case SelectionKind.Fade:
                if (selected) fill = center ? set.FadeCenter : right ? set.FadeToLeft : set.FadeToRight;
                break;

            case SelectionKind.Dark:
                if (selected) fill = set.Dark;
                break;

            case SelectionKind.DarkFade:
                if (selected) fill = center ? set.DarkCenter : right ? set.DarkToLeft : set.DarkToRight;
                break;

            case SelectionKind.Dot:
                if (selected) fill = set.Marker(arrow: false, right, lead);
                break;

            case SelectionKind.Arrow:
                if (selected) fill = set.Marker(arrow: true, right, lead);
                break;

            case SelectionKind.Underline:
                thickness = new Thickness(0, 0, 0, 2);   // reservado sempre: a linha não "pula" ao selecionar
                borderBrush = selected ? set.Accent : null;
                break;

            case SelectionKind.Outline:
                thickness = new Thickness(1.5);
                borderBrush = selected ? set.Accent : null;
                break;

            case SelectionKind.Pill:
                if (selected) { fill = center ? set.PillCenter : right ? set.PillToLeft : set.PillToRight; corner = 999; }
                break;

            case SelectionKind.Glow:
                effect = selected ? set.Glow : null;
                break;
        }

        string motion = Motion;
        if (selected && motion is "pulse" or "wave" or "sweep")
        {
            if (borderBrush == set.Accent) borderBrush = set.MovingAccent(motion);
            if (bar != null && UsesBar) bar.Background = set.MovingAccent(motion);
            if (fill != Brushes.Transparent) fill = set.MovingFill(fill, motion);
            if (effect == set.Glow) effect = set.MovingGlow(motion);
        }

        row.Background = fill;
        row.BorderThickness = thickness;
        row.BorderBrush = borderBrush ?? Brushes.Transparent;
        row.CornerRadius = new CornerRadius(corner);
        row.Effect = effect;
    }

    /// <summary>Pincéis de um estado (com foco ou suave), todos congelados e criados uma vez por tema.</summary>
    private sealed class BrushSet
    {
        public Brush Accent { get; }
        public Brush Fill { get; }
        public Brush FadeToRight { get; }
        public Brush FadeToLeft { get; }
        public Brush FadeCenter { get; }
        public Brush PillToRight { get; }
        public Brush PillToLeft { get; }
        public Brush PillCenter { get; }
        public Brush Dark { get; }
        public Brush DarkToRight { get; }
        public Brush DarkToLeft { get; }
        public Brush DarkCenter { get; }
        public Effect Glow { get; }

        private readonly SolidColorBrush accentSolid;
        private readonly Dictionary<(bool Arrow, bool Right, int Lead), Brush> markers = new();

        public BrushSet(Color accent, double opacity, double factor)
        {
            byte Alpha(double a) => (byte)Math.Round(Math.Clamp(a * factor, 0, 1) * 255);
            Color Tint(double a) => Color.FromArgb(Alpha(a), accent.R, accent.G, accent.B);
            Color Black(double a) => Color.FromArgb(Alpha(a), 0, 0, 0);

            double fillAlpha = Math.Clamp(opacity, 0.10, 0.60);          // preenchimento sólido
            double fadeAlpha = Math.Clamp(opacity * 1.9, 0.22, 0.80);    // o degradê começa mais forte e termina em zero

            accentSolid = new SolidColorBrush(Tint(1.0));
            accentSolid.Freeze();
            Accent = accentSolid;
            Fill = Solid(Tint(fillAlpha));

            FadeToRight = Horizontal(Tint(fadeAlpha), Tint(0));
            FadeToLeft = Horizontal(Tint(0), Tint(fadeAlpha));
            FadeCenter = Middle(Tint(0), Tint(fadeAlpha));

            // pílula suave: começa leve na ponta do texto e esmaece, sem borda dura
            double pillAlpha = Math.Clamp(opacity * 1.1, 0.12, 0.38);
            PillToRight = Horizontal(Tint(pillAlpha), Tint(pillAlpha * 0.12));
            PillToLeft = Horizontal(Tint(pillAlpha * 0.12), Tint(pillAlpha));
            PillCenter = Middle(Tint(pillAlpha * 0.12), Tint(pillAlpha));

            Dark = Solid(Black(0.55));
            DarkToRight = Horizontal(Black(0.72), Black(0));
            DarkToLeft = Horizontal(Black(0), Black(0.72));
            DarkCenter = Middle(Black(0), Black(0.72));

            DropShadowEffect glow = new() { Color = accent, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.9 * factor };
            glow.Freeze();
            Glow = glow;
        }

        // ---- the moving versions (made once, on the UI thread, and shared by every selected item)
        private readonly Dictionary<string, Brush> movingAccent = new();
        private readonly Dictionary<(Brush, string), Brush> movingFill = new();
        private readonly Dictionary<string, Effect> movingGlow = new();

        private static DoubleAnimation Breathe(double from, double to, double seconds, double begin = 0) => new(from, to, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(begin),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };

        /// <summary>The accent of outlines, underlines and bars, moving.</summary>
        public Brush MovingAccent(string motion)
        {
            if (movingAccent.TryGetValue(motion, out Brush? known)) return known;
            Color c = accentSolid.Color;
            Color Dim(double a) => Color.FromArgb((byte)Math.Round(c.A * a), c.R, c.G, c.B);
            Brush brush;
            switch (motion)
            {
                case "wave":
                    {
                        // three parts of the outline, each brightening and dimming a little after the one before
                        LinearGradientBrush wave = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                        for (int i = 0; i < 3; i++)
                        {
                            GradientStop stop = new(c, i / 2.0);
                            wave.GradientStops.Add(stop);
                            stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c, Dim(0.25), Core.Motion.TvSec(0.9))
                            {
                                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(-0.6 * i),
                                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                            });
                        }
                        brush = wave;
                        break;
                    }
                case "sweep":
                    {
                        // a bright part that turns around the outline
                        LinearGradientBrush sweep = new() { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
                        sweep.GradientStops.Add(new GradientStop(Dim(0.30), 0));
                        sweep.GradientStops.Add(new GradientStop(c, 0.5));
                        sweep.GradientStops.Add(new GradientStop(Dim(0.30), 1));
                        RotateTransform turn = new(0, 0.5, 0.5);
                        sweep.RelativeTransform = turn;
                        turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, Core.Motion.TvSec(2.6)) { RepeatBehavior = RepeatBehavior.Forever });
                        brush = sweep;
                        break;
                    }
                default:
                    {
                        SolidColorBrush pulse = new(c);
                        pulse.BeginAnimation(Brush.OpacityProperty, Breathe(1, 0.4, 1.1));
                        brush = pulse;
                        break;
                    }
            }
            return movingAccent[motion] = brush;
        }

        /// <summary>A fill (solid, fading, pill) breathing: stronger and softer.</summary>
        public Brush MovingFill(Brush fill, string motion)
        {
            if (movingFill.TryGetValue((fill, motion), out Brush? known)) return known;
            Brush moving = fill.CloneCurrentValue();
            moving.BeginAnimation(Brush.OpacityProperty, motion == "pulse" ? Breathe(1, 0.55, 1.1) : Breathe(1, 0.75, 1.6));
            return movingFill[(fill, motion)] = moving;
        }

        /// <summary>The glow: growing and shrinking (pulse, wave), or turning around the item (sweep).</summary>
        public Effect MovingGlow(string motion)
        {
            if (movingGlow.TryGetValue(motion, out Effect? known)) return known;
            DropShadowEffect glow = ((DropShadowEffect)Glow).CloneCurrentValue();
            if (motion == "sweep")
            {
                glow.ShadowDepth = 4;
                glow.BeginAnimation(DropShadowEffect.DirectionProperty, new DoubleAnimation(0, 360, Core.Motion.TvSec(2.6)) { RepeatBehavior = RepeatBehavior.Forever });
            }
            else
            {
                glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, Breathe(10, 28, motion == "wave" ? 1.6 : 1.1));
                glow.BeginAnimation(DropShadowEffect.OpacityProperty, Breathe(glow.Opacity, glow.Opacity * 0.45, motion == "wave" ? 1.6 : 1.1));
            }
            return movingGlow[motion] = glow;
        }

        /// <summary>Bolinha ou seta do lado do texto: um desenho de tamanho natural alinhado na ponta da linha.</summary>
        public Brush Marker(bool arrow, bool right, double lead)
        {
            int size = (int)Math.Round(Math.Clamp(lead, 8, 40));
            if (markers.TryGetValue((arrow, right, size), out Brush? cached)) return cached;

            DrawingGroup group = new();
            // O retângulo transparente define a área do desenho (o tamanho "natural" do marcador)
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))));

            double mid = size / 2.0;
            if (!arrow)
            {
                double r = Math.Clamp(size * 0.26, 2.6, 6);
                group.Children.Add(new GeometryDrawing(accentSolid, null, new EllipseGeometry(new Point(mid, mid), r, r)));
            }
            else
            {
                double s = Math.Clamp(size * 0.2, 3, 6);   // meia altura do chevron
                double x = mid - s / 2;
                StreamGeometry geometry = new();
                using (StreamGeometryContext c = geometry.Open())
                {
                    if (right)
                    {
                        c.BeginFigure(new Point(x + s, mid - s), false, false);
                        c.LineTo(new Point(x, mid), true, true);
                        c.LineTo(new Point(x + s, mid + s), true, true);
                    }
                    else
                    {
                        c.BeginFigure(new Point(x, mid - s), false, false);
                        c.LineTo(new Point(x + s, mid), true, true);
                        c.LineTo(new Point(x, mid + s), true, true);
                    }
                }
                geometry.Freeze();
                Pen pen = new(accentSolid, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                pen.Freeze();
                group.Children.Add(new GeometryDrawing(null, pen, geometry));
            }
            group.Freeze();

            DrawingBrush brush = new(group)
            {
                Stretch = Stretch.None,   // tamanho natural, sem esticar com a linha
                AlignmentX = right ? AlignmentX.Right : AlignmentX.Left,
                AlignmentY = AlignmentY.Center,
                TileMode = TileMode.None,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, size, size),
            };
            brush.Freeze();
            markers[(arrow, right, size)] = brush;
            return brush;
        }

        private static Brush Solid(Color color)
        {
            SolidColorBrush brush = new(color);
            brush.Freeze();
            return brush;
        }

        private static Brush Horizontal(Color start, Color end)
        {
            LinearGradientBrush brush = new(start, end, 0);   // 0° = da esquerda para a direita
            brush.Freeze();
            return brush;
        }

        private static Brush Middle(Color edge, Color middle)
        {
            LinearGradientBrush brush = new() { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            brush.GradientStops.Add(new GradientStop(edge, 0));
            brush.GradientStops.Add(new GradientStop(middle, 0.5));
            brush.GradientStops.Add(new GradientStop(edge, 1));
            brush.Freeze();
            return brush;
        }
    }
}
