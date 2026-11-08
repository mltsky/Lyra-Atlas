using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Core;
using Shapes = System.Windows.Shapes;

namespace HtpcPlayer.Controls;

/// <summary>
/// Desenha os "guias de botão": botões de Xbox ou PlayStation para o controle, e teclas para o teclado.
///
/// Centralização: o texto vira um contorno (geometria) e é centralizado pelo retângulo REAL da tinta, não pelas
/// métricas da fonte (que deixavam letras e símbolos deslocados). Os símbolos do PlayStation são desenhados como vetores.
/// Molduras finas (1 px). Monochrome = true tira todas as cores (tudo branco, só contorno).
/// </summary>
public static class ButtonGlyph
{
    /// <summary>Guias sem cor (opção nas configurações).</summary>
    public static bool Monochrome { get; set; }

    private const double FrameThickness = 1.0;

    private static readonly FontFamily UiFont = new("Segoe UI, Segoe UI Symbol");
    private static readonly Brush White = Freeze(new SolidColorBrush(Colors.White));
    private static readonly Brush Line = Freeze(new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)));
    private static readonly Brush Soft = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)));

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Brush Hex(string hex) => Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)));

    // ================================================================ entrada pública

    /// <summary>name = nome do botão ("A", "LB", "DPadUp", "RSDown"...) ou "DPad" para o grupo inteiro.</summary>
    public static FrameworkElement ForPad(string name, string style, double size)
    {
        bool ps = style.Equals("playstation", StringComparison.OrdinalIgnoreCase);

        switch (name)
        {
            case "A":
            case "B":
            case "X":
            case "Y":
                return Face(name, ps, size);

            case "LB": return Pill(Ink(ps ? "L1" : "LB", size * 0.44), size);
            case "RB": return Pill(Ink(ps ? "R1" : "RB", size * 0.44), size);
            case "LT": return Pill(Ink(ps ? "L2" : "LT", size * 0.44), size);
            case "RT": return Pill(Ink(ps ? "R2" : "RT", size * 0.44), size);

            case "Start": return Pill(ps ? Ink("Start", size * 0.36) : Vector("M5,7 H19 M5,12 H19 M5,17 H19", size * 0.52, 2.0), size);
            case "Back": return Pill(ps ? Ink("SHARE", size * 0.32) : Vector("M9,6 H18 V15 H9 Z M6,9 V18 H15", size * 0.52, 1.8), size);

            case "LS": return Round(Ink(ps ? "L3" : "LS", size * 0.4), size);
            case "RS": return Round(Ink(ps ? "R3" : "RS", size * 0.4), size);

            case "DPad": return DPad(null, size);
            case "DPadUp": return DPad("Up", size);
            case "DPadDown": return DPad("Down", size);
            case "DPadLeft": return DPad("Left", size);
            case "DPadRight": return DPad("Right", size);

            case "LSUp": return Pill(Ink("L↑", size * 0.44), size);
            case "LSDown": return Pill(Ink("L↓", size * 0.44), size);
            case "LSLeft": return Pill(Ink("L←", size * 0.44), size);
            case "LSRight": return Pill(Ink("L→", size * 0.44), size);
            case "RSUp": return Pill(Ink("R↑", size * 0.44), size);
            case "RSDown": return Pill(Ink("R↓", size * 0.44), size);
            case "RSLeft": return Pill(Ink("R←", size * 0.44), size);
            case "RSRight": return Pill(Ink("R→", size * 0.44), size);

            default: return Pill(Ink(name, size * 0.4), size);
        }
    }

    public static FrameworkElement ForKey(string binding, double size)
    {
        return new Border
        {
            Height = size,
            MinWidth = size,
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(FrameThickness),
            BorderBrush = Line,
            Background = Soft,
            Padding = new Thickness(8, 0, 8, 0),
            Child = Ink(InputMap.KeyLabel(binding), size * 0.46),
        };
    }

    // ================================================================ texto centralizado pela tinta

    /// <summary>Texto como contorno, com a origem no canto da tinta: assim "Center" centraliza o que se VÊ.</summary>
    private static FrameworkElement Ink(string text, double emSize, Brush? fill = null, bool bold = true)
    {
        fill ??= White;

        FormattedText formatted = new(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(UiFont, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            emSize, fill, 1.0);

        Rect bounds = formatted.BuildGeometry(new Point(0, 0)).Bounds;
        if (bounds.IsEmpty || double.IsInfinity(bounds.Width)) return new Border();

        Geometry geometry = formatted.BuildGeometry(new Point(-bounds.X, -bounds.Y));
        geometry.Freeze();

        return new Shapes.Path
        {
            Data = geometry,
            Fill = fill,
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>Desenho vetorial numa caixa 24x24, escalado para "pixels" de lado e centralizado.</summary>
    private static FrameworkElement Vector(string pathData, double pixels, double strokeWidth, Brush? stroke = null)
    {
        Canvas canvas = new() { Width = 24, Height = 24 };
        canvas.Children.Add(new Shapes.Path
        {
            Data = Geometry.Parse(pathData),
            Stroke = stroke ?? White,
            StrokeThickness = strokeWidth,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        });

        return new Viewbox
        {
            Width = pixels,
            Height = pixels,
            Child = canvas,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    // ================================================================ molduras

    private static Border Pill(FrameworkElement content, double size) => new()
    {
        Height = size,
        MinWidth = size * 1.3,
        CornerRadius = new CornerRadius(size * 0.32),
        BorderThickness = new Thickness(FrameThickness),
        BorderBrush = Line,
        Background = Soft,
        Padding = new Thickness(8, 0, 8, 0),
        Child = content,
    };

    private static Border Round(FrameworkElement content, double size) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 2),
        BorderThickness = new Thickness(FrameThickness),
        BorderBrush = Line,
        Background = Soft,
        Child = content,
    };

    // ================================================================ botões de face (A B X Y)

    private static FrameworkElement Face(string name, bool ps, double size)
    {
        Brush? fill;
        Brush? stroke;
        FrameworkElement symbol;

        if (ps)
        {
            // PlayStation: símbolo colorido sobre fundo escuro (ou tudo branco, sem cor, no modo monocromático)
            Brush color = Monochrome
                ? White
                : name switch { "A" => Hex("#6FA8FF"), "B" => Hex("#FF6B6B"), "X" => Hex("#F59CC0"), _ => Hex("#7ED6A7") };
            symbol = PsSymbol(name, color, size - 2 * FrameThickness);
            fill = Monochrome ? Soft : Hex("#2A2E3B");
            stroke = Monochrome ? Line : Hex("#8890A4");
        }
        else
        {
            // Xbox: letra branca sobre a cor do botão (ou só contorno, no modo monocromático)
            symbol = Ink(name, size * 0.52);
            fill = Monochrome
                ? Soft
                : name switch { "A" => Hex("#2E9E3E"), "B" => Hex("#D8262C"), "X" => Hex("#1F6FD0"), _ => Hex("#E8A90E") };
            stroke = Monochrome ? Line : null;
        }

        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = fill,
            BorderBrush = stroke,
            BorderThickness = new Thickness(stroke == null ? 0 : FrameThickness),
            Child = symbol,
        };
    }

    /// <summary>✕ ○ □ △ desenhados à mão (traço), centralizados na caixa 24x24.</summary>
    private static FrameworkElement PsSymbol(string name, Brush color, double inner)
    {
        // Tudo é desenhado em PIXELS, em volta do centro exato da área interna da moldura. Antes os símbolos
        // passavam por um Viewbox 24x24 e por arredondamento de layout, e ficavam um pouco acima e à esquerda.
        double c = inner / 2;
        double r = inner * 0.205;                             // meia-largura do símbolo (menor que antes)
        double thickness = Math.Max(1.3, inner * 0.085);
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        Geometry geometry;
        switch (name)
        {
            case "A": // ✕
                geometry = Geometry.Parse($"M{F(c - r)},{F(c - r)} L{F(c + r)},{F(c + r)} M{F(c + r)},{F(c - r)} L{F(c - r)},{F(c + r)}");
                break;

            case "B": // ○
                geometry = new EllipseGeometry(new Point(c, c), r * 1.12, r * 1.12);
                break;

            case "X": // □
            {
                double s = r * 0.95;
                geometry = new RectangleGeometry(new Rect(c - s, c - s, 2 * s, 2 * s), 1.2, 1.2);
                break;
            }

            default: // △ (centralizado pelo retângulo que o contém)
            {
                double cy = c;
                double h = r * 1.85, w = r * 2.1;
                geometry = Geometry.Parse($"M{F(c)},{F(cy - h / 2)} L{F(c + w / 2)},{F(cy + h / 2)} L{F(c - w / 2)},{F(cy + h / 2)} Z");
                break;
            }
        }

        Canvas canvas = new()
        {
            Width = inner,
            Height = inner,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            UseLayoutRounding = false,
            SnapsToDevicePixels = false,
        };
        canvas.Children.Add(new Shapes.Path
        {
            Data = geometry,
            Stroke = color,
            StrokeThickness = thickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        });
        return canvas;
    }

    // ================================================================ direcional

    /// <summary>Cruz do direcional; o braço apertado aparece preenchido (direction = null mostra só o contorno).</summary>
    private static FrameworkElement DPad(string? direction, double size)
    {
        Canvas canvas = new() { Width = 24, Height = 24 };

        canvas.Children.Add(new Shapes.Path
        {
            Data = Geometry.Parse("M8.5,2.5 H15.5 V8.5 H21.5 V15.5 H15.5 V21.5 H8.5 V15.5 H2.5 V8.5 H8.5 Z"),
            Stroke = Line,
            StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round,
        });

        string? arm = direction switch
        {
            "Up" => "M8.5,2.5 H15.5 V8.5 H8.5 Z",
            "Down" => "M8.5,15.5 H15.5 V21.5 H8.5 Z",
            "Left" => "M2.5,8.5 H8.5 V15.5 H2.5 Z",
            "Right" => "M15.5,8.5 H21.5 V15.5 H15.5 Z",
            _ => null,
        };

        if (arm != null)
            canvas.Children.Add(new Shapes.Path { Data = Geometry.Parse(arm), Fill = White });

        return new Viewbox
        {
            Width = size * 0.95,
            Height = size * 0.95,
            Child = canvas,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
