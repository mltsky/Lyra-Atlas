using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop library's letter bar: # A B C … Z (and • for names in other scripts) down the side; the letters that have
/// something are bright, a click jumps to the first one. Beside the albums, or beside the artists' panel (Settings › Library).
/// </summary>
public sealed class LetterBar : Border
{
    public static readonly string[] All = new[] { "#" }.Concat(Enumerable.Range('A', 26).Select(c => ((char)c).ToString())).Append("•").ToArray();

    private readonly UniformGrid grid = new() { Columns = 1 };
    private DesktopLook look;
    private HashSet<string> present = new();

    public event Action<string>? Chosen;

    public LetterBar(DesktopLook look)
    {
        this.look = look;
        Width = 22;
        Margin = new Thickness(0, 8, 4, 8);
        Child = grid;
        Background = Brushes.Transparent;
        Build();
    }

    /// <summary>The letter a name files under: its first letter (accents dropped; "The " skipped), # for digits and signs,
    /// • for other scripts.</summary>
    /// <summary>A name in Latin letters (the romanization, when known): names in other scripts (kanji, hanja, kana,
    /// hangul...) go under the letter they're read with, not all together under "•".</summary>
    public static Func<string, string?>? Romanize { get; set; }

    public static string LetterFor(string name)
    {
        string letter = PlainLetter(name);
        if (letter == "•" && Romanize?.Invoke(name) is { Length: > 0 } roman)
        {
            string read = PlainLetter(roman);
            if (read != "•") return read;
        }
        return letter;
    }

    private static string PlainLetter(string name)
    {
        string s = name.Trim();
        if (s.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && s.Length > 4) s = s[4..];
        foreach (char ch in s)
        {
            if (char.IsWhiteSpace(ch) || ch is '"' or '\'' or '(' or '[' or '.' or '¡' or '¿') continue;
            if (char.IsDigit(ch) || !char.IsLetter(ch)) return "#";
            string plain = new string(ch.ToString().Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToUpperInvariant();
            return plain.Length == 1 && plain[0] is >= 'A' and <= 'Z' ? plain : "•";
        }
        return "#";
    }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        Build();
    }

    public void SetPresent(IEnumerable<string> letters)
    {
        present = letters.ToHashSet();
        Build();
    }

    private void Build()
    {
        grid.Children.Clear();
        foreach (string letter in All)
        {
            if (letter == "•" && !present.Contains("•")) continue;
            bool has = present.Contains(letter);
            TextBlock t = new()
            {
                Text = letter, FontSize = 10.5, FontFamily = look.Font, FontWeight = has ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = has ? look.SecondaryBrush : look.DimBrush, Opacity = has ? 1 : 0.45,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            Border cell = new() { Background = Brushes.Transparent, Child = t, CornerRadius = new CornerRadius(4), Cursor = has ? Cursors.Hand : null };
            if (has)
            {
                string chosen = letter;
                cell.MouseEnter += (_, _) => { cell.Background = look.HoverBrush; t.Foreground = look.AccentBrush; };
                cell.MouseLeave += (_, _) => { cell.Background = Brushes.Transparent; t.Foreground = look.SecondaryBrush; };
                cell.MouseLeftButtonUp += (_, e) => { Chosen?.Invoke(chosen); e.Handled = true; };
            }
            grid.Children.Add(cell);
        }
    }
}
