using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer.Controls;

/// <summary>
/// How the app's choice buttons look: the library's categories and periods, and the buttons of the review of new music.
/// They are drawn with the same marks as the lists' selection (SelectionMark): by default exactly the selection highlight
/// chosen in the settings, or another of its styles, in the category's color (or another color). No pill shapes or
/// cards of their own. The one chosen shows the mark; the controller's cursor is the normal selection highlight.
/// </summary>
public static class PillLook
{
    /// <summary>highlight (the lists' selection style), one of the selection styles, or text (only the text colored).</summary>
    public static readonly string[] Styles = { "highlight", "both", "barfade", "bar", "fill", "fade", "dark", "darkfade", "underline", "outline", "dot", "arrow", "pill", "glow", "text" };

    /// <summary>category (each category's own color), text, accent (cover/theme color), or a fixed color.</summary>
    public static readonly string[] Colors = { "category", "accent", "text", "#FFD54F", "#FF6B8B", "#4FC3F7", "#81C784", "#FFB74D", "#B388FF" };

    private static readonly Dictionary<(SelectionKind, Color, double), SelectionMark> Marks = new();

    public static Color ColorOf(string? choice, Color category, ScreenTheme style) => choice switch
    {
        null or "" or "category" => category,
        "text" => style.Text,
        "accent" => style.Accent,
        _ => ThemeService.ParseColor(choice, category),
    };

    private static SelectionMark MarkFor(SelectionKind kind, Color color, double opacity)
    {
        if (Marks.TryGetValue((kind, color, opacity), out SelectionMark? mark)) return mark;
        if (Marks.Count > 64) Marks.Clear();
        return Marks[(kind, color, opacity)] = new SelectionMark(kind, color, opacity);
    }

    /// <param name="on">The chosen one (the category shown, the period chosen, the review's main button).</param>
    /// <param name="focused">The controller's cursor is on it.</param>
    /// <param name="restFill">The background of the others (none: transparent).</param>
    public static void Apply(Border button, TextBlock text, bool on, bool focused, Color color, string? look, ScreenTheme style, Color? restFill = null)
    {
        string kind = Styles.Contains(look ?? "") ? look! : "highlight";
        double radius = style.Def.RowRadius;
        text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        text.Foreground = on ? style.TextBrush : style.SecondaryBrush;

        if (focused)
        {
            // the cursor: the selection highlight, like every list
            style.Mark.Apply(button, null, true, lead: 12, radius: radius);
            text.Foreground = style.TextBrush;
            return;
        }
        if (on && kind == "text")
        {
            style.Mark.Apply(button, null, false, radius: radius);
            text.Foreground = CellHelper.Brush(color);
            return;
        }
        if (on)
        {
            SelectionKind mark = kind == "highlight" ? style.Mark.Kind : SelectionMark.Parse(kind);
            MarkFor(mark, color, style.Def.HighlightOpacity).Apply(button, null, true, lead: 12, radius: radius);
            return;
        }
        style.Mark.Apply(button, null, false, radius: radius);
        if (restFill is Color fill) button.Background = CellHelper.Brush(fill);
    }
}
