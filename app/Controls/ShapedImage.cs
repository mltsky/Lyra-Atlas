using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Screens;
using Shapes = System.Windows.Shapes;

namespace HtpcPlayer.Controls;

public static class ShapeFactory
{
    public static ShapeKind Parse(string? text) => (text ?? "").ToLowerInvariant() switch
    {
        "squircle" => ShapeKind.Squircle,
        "rounded" => ShapeKind.Rounded,
        "square" => ShapeKind.Square,
        _ => ShapeKind.Circle,
    };

    /// <summary>Contorno do formato dentro de um quadrado de "size" pixels.</summary>
    public static Geometry Create(ShapeKind kind, double size)
    {
        double r = size / 2;
        Geometry geometry;
        switch (kind)
        {
            case ShapeKind.Circle:
                geometry = new EllipseGeometry(new Point(r, r), r, r);
                break;

            case ShapeKind.Rounded:
                geometry = new RectangleGeometry(new Rect(0, 0, size, size), size * 0.2, size * 0.2);
                break;

            case ShapeKind.Square:
                geometry = new RectangleGeometry(new Rect(0, 0, size, size));
                break;

            default:
                geometry = Squircle(size);
                break;
        }

        if (geometry.CanFreeze) geometry.Freeze();
        return geometry;
    }

    /// <summary>Superelipse |x|^n + |y|^n = 1 (n = 4,5): o "squircle" dos ícones de apps, entre o círculo e o quadrado.</summary>
    private static Geometry Squircle(double size)
    {
        const int steps = 144;
        const double n = 4.5;
        double r = size / 2;

        StreamGeometry geometry = new();
        using (StreamGeometryContext ctx = geometry.Open())
        {
            for (int i = 0; i < steps; i++)
            {
                double t = 2 * Math.PI * i / steps;
                double c = Math.Cos(t), s = Math.Sin(t);
                Point p = new(
                    r + r * Math.Sign(c) * Math.Pow(Math.Abs(c), 2.0 / n),
                    r + r * Math.Sign(s) * Math.Pow(Math.Abs(s), 2.0 / n));

                if (i == 0) ctx.BeginFigure(p, true, true);
                else ctx.LineTo(p, true, false);
            }
        }
        return geometry;
    }
}

/// <summary>Imagem quadrada recortada em círculo, squircle ou quadrado arredondado, com um fio de contorno.</summary>
public sealed class ShapedImage : Grid
{
    private readonly Image image = new() { Stretch = Stretch.UniformToFill };
    private readonly Shapes.Path ring = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)),
        StrokeThickness = 1.2,
        IsHitTestVisible = false,
    };
    private readonly double size;

    public ShapedImage(double size, ShapeKind kind)
    {
        this.size = size;
        Width = size;
        Height = size;
        Children.Add(image);
        Children.Add(ring);
        SetShape(kind);
    }

    public ImageSource? Source
    {
        get => image.Source;
        set => image.Source = value;
    }

    public void SetShape(ShapeKind kind)
    {
        Geometry geometry = ShapeFactory.Create(kind, size);
        image.Clip = geometry;
        ring.Data = geometry;
    }
}
