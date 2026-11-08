using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// Põe um nome num TextBlock e, se a romanização estiver ligada para aquele lugar, acrescenta ao lado a forma romanizada
/// MENOR e mais apagada, separada por um ponto ou por parênteses (opção do usuário).
/// </summary>
public static class NameText
{
    private static readonly Dictionary<Color, Brush> Brushes_ = new();

    /// <param name="scale">Tamanho da romanização em relação ao texto.</param>
    /// <param name="upper">Mostra a romanização em maiúsculas (para campos que o tema escreve em maiúsculas).</param>
    /// <param name="source">O nome original para procurar a romanização (quando o texto mostrado foi alterado, ex.: maiúsculas).</param>
    public static void Set(TextBlock block, string text, RomanPlace place, IScreenHost host, double scale = 0.72, bool upper = false, string? source = null)
    {
        string? roman = Lookup(source ?? text, place, host);
        if (roman == null)
        {
            if (block.Inlines.Count != 1 || block.Text != text) block.Text = text;   // volta ao texto simples
            return;
        }

        block.Inlines.Clear();
        block.Inlines.Add(new Run(text));
        block.Inlines.Add(Extra(roman, block.FontSize, host, scale, upper));
    }

    /// <summary>Vários nomes na mesma linha (ex.: artista · álbum), cada um com a sua romanização.</summary>
    public static void SetParts(TextBlock block, IReadOnlyList<string> parts, string separator, RomanPlace place, IScreenHost host, double scale = 0.72)
    {
        List<string?> romans = parts.Select(p => Lookup(p, place, host)).ToList();
        if (romans.All(r => r == null))
        {
            string joined = string.Join(separator, parts);
            if (block.Inlines.Count != 1 || block.Text != joined) block.Text = joined;
            return;
        }

        block.Inlines.Clear();
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) block.Inlines.Add(new Run(separator));
            block.Inlines.Add(new Run(parts[i]));
            if (romans[i] is string roman) block.Inlines.Add(Extra(roman, block.FontSize, host, scale, upper: false));
        }
    }

    private static string? Lookup(string text, RomanPlace place, IScreenHost host)
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) || !host.RomanizationOn(place) ? null : host.Romanizer.TryGet(text);
        }
        catch
        {
            return null;
        }
    }

    private static Run Extra(string roman, double fontSize, IScreenHost host, double scale, bool upper)
    {
        string shown = upper ? roman.ToUpperInvariant() : roman;
        bool parentheses = host.Config.RomanizeStyle == "paren";
        return new Run(parentheses ? " (" + shown + ")" : "  ·  " + shown)
        {
            FontSize = Math.Max(9, fontSize * scale),
            FontWeight = FontWeights.Light,
            FontStyle = FontStyles.Normal,
            Foreground = Faded(host.Style.Secondary),
        };
    }

    /// <summary>A cor secundária com menos opacidade (em cache: um pincel por cor).</summary>
    private static Brush Faded(Color color)
    {
        if (Brushes_.TryGetValue(color, out Brush? cached)) return cached;
        SolidColorBrush brush = new(Color.FromArgb((byte)(color.A * 0.62), color.R, color.G, color.B));
        brush.Freeze();
        Brushes_[color] = brush;
        return brush;
    }
}
