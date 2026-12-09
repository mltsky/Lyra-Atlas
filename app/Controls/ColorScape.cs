using System.Windows;
using System.Windows.Media;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls;

/// <summary>
/// The "Album colors" background: instead of one straight gradient, a few large soft glows of the cover's colors over a
/// deep base — placed differently for each album (from its colors), never detailed: no shapes, only light.
/// How the colors are picked from the cover (Settings › Appearance › Album colors), as the desktop mode picks them:
/// its palette, its main color in shades, vivid (brighter, more saturated) or deep (darker, richer).
/// </summary>
public static class ColorScape
{
    /// <summary>The current way of picking ("palette", "main", "vivid", "deep") and the look ("glow", "gradient").</summary>
    public static string Pick { get; set; } = "palette";
    public static string Style { get; set; } = "glow";

    public static Color[] Picked(Color[] palette)
    {
        Color first = palette.Length > 0 ? palette[0] : Color.FromRgb(0x30, 0x30, 0x38);
        Color[] p = { first, palette.Length > 1 ? palette[1] : first, palette.Length > 2 ? palette[2] : first };
        Color Map(Color c, Func<double, double, double, (double, double, double)> f)
        {
            var (h, s, l) = ColorTools.ToHsl(c);
            var (h2, s2, l2) = f(h, s, l);
            return ColorTools.FromHsl((h2 % 360 + 360) % 360, Math.Clamp(s2, 0, 1), Math.Clamp(l2, 0, 1));
        }
        return Pick switch
        {
            // the main color alone, in three shades of it (a little turned for the third)
            "main" => new[] { first, Map(first, (h, s, l) => (h + 12, s, l * 0.7)), Map(first, (h, s, l) => (h - 14, s * 0.9, Math.Min(0.8, l * 1.2 + 0.05))) },
            "vivid" => p.Select(c => Map(c, (h, s, l) => (h, Math.Max(s, 0.55) * 1.2, Math.Clamp(l, 0.35, 0.6)))).ToArray(),
            "deep" => p.Select(c => Map(c, (h, s, l) => (h, Math.Max(s, 0.45) * 1.1, Math.Clamp(l * 0.6, 0.08, 0.3)))).ToArray(),
            _ => p,
        };
    }

    /// <summary>The background for these cover colors (darkened by <paramref name="darken"/>, 0 to 1).</summary>
    public static Brush Make(Color[] palette, double darken)
    {
        Color[] c = Picked(palette);
        if (Style == "gradient")
        {
            LinearGradientBrush straight = new(new GradientStopCollection
            {
                new GradientStop(ImageTools.Darken(c[0], darken), 0.0),
                new GradientStop(ImageTools.Darken(c[1], darken * 0.9), 0.55),
                new GradientStop(ImageTools.Darken(c[2], darken * 0.7), 1.0),
            }, new Point(0, 0), new Point(1, 1));
            straight.Freeze();
            return straight;
        }

        // (where the glows go: from the colors themselves, so the same album always looks the same, and two albums differ)
        int seed = c.Aggregate(17, (acc, x) => acc * 31 + x.R * 7 + x.G * 13 + x.B * 3);
        Random rng = new(seed);
        double R(double a, double b) => a + rng.NextDouble() * (b - a);

        DrawingGroup group = new();
        Rect all = new(0, 0, 1, 1);
        // the base: the deepest of the colors, darkened well
        Color baseColor = ImageTools.Darken(c.OrderBy(Lum).First(), Math.Min(0.92, darken + 0.25));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(baseColor), null, new RectangleGeometry(all)));
        // a slow wash across it, corner to corner
        LinearGradientBrush wash = new(Color.FromArgb(0x90, Dk(c[1], darken).R, Dk(c[1], darken).G, Dk(c[1], darken).B), Colors.Transparent, R(20, 160));
        group.Children.Add(new GeometryDrawing(wash, null, new RectangleGeometry(all)));
        // four glows: two big, two smaller, each a cover color fading to nothing
        (int Color, double Size, double Strength)[] glows = { (0, R(0.75, 1.0), 0.9), (1, R(0.6, 0.85), 0.75), (2, R(0.45, 0.65), 0.7), (0, R(0.3, 0.45), 0.5) };
        foreach ((int index, double size, double strength) in glows)
        {
            Color glow = Dk(c[index], darken * 0.85);
            RadialGradientBrush light = new()
            {
                Center = new Point(R(-0.1, 1.1), R(-0.1, 1.1)),
                RadiusX = size, RadiusY = size * R(0.7, 1.2),
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
            };
            light.GradientOrigin = light.Center;
            light.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * strength), glow.R, glow.G, glow.B), 0));
            light.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(110 * strength), glow.R, glow.G, glow.B), 0.45));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0, glow.R, glow.G, glow.B), 1));
            group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(all)));
        }
        // a soft darker edge at the foot (text sits there)
        LinearGradientBrush foot = new(Colors.Transparent, Color.FromArgb(0x70, 0, 0, 0), 90);
        group.Children.Add(new GeometryDrawing(foot, null, new RectangleGeometry(all)));

        DrawingBrush brush = new(group) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all };
        brush.Freeze();
        return brush;

        static double Lum(Color x) => 0.2126 * x.R + 0.7152 * x.G + 0.0722 * x.B;
        static Color Dk(Color x, double d) => ImageTools.Darken(x, d);
    }
}
