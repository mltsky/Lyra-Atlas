using System.Windows.Media;

namespace HtpcPlayer.Core;

/// <summary>Conversões de cor (HSL) e a versão "pastel" de uma cor: um pouco menos saturada e mais clara.</summary>
public static class ColorTools
{
    /// <summary>
    /// Deixa a cor mais suave: a saturação cai cerca de 28% e a luminosidade sobe para o território dos tons claros
    /// (nunca abaixo de ~0,66 nem acima de ~0,88). Boa para destaques sobre fundos escuros, a partir da cor dominante da capa.
    /// </summary>
    public static Color Pastel(Color color, double saturationFactor = 0.72, double lighten = 0.38)
    {
        (double h, double s, double l) = ToHsl(color);
        s = Math.Clamp(s * saturationFactor, 0, 1);
        double floor = Math.Max(l, 0.45);
        l = Math.Clamp(floor + (1 - floor) * lighten, 0, 0.88);
        return FromHsl(h, s, l);
    }

    public static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, h = 0, s = 0;
        double d = max - min;

        if (d > 1e-9)
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }
        return (h, s, l);
    }

    public static Color FromHsl(double h, double s, double l)
    {
        double r, g, b;
        if (s <= 1e-9)
        {
            r = g = b = l;
        }
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r = Hue(p, q, h + 1.0 / 3);
            g = Hue(p, q, h);
            b = Hue(p, q, h - 1.0 / 3);
        }
        return Color.FromRgb((byte)Math.Round(Math.Clamp(r, 0, 1) * 255), (byte)Math.Round(Math.Clamp(g, 0, 1) * 255), (byte)Math.Round(Math.Clamp(b, 0, 1) * 255));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }
}
