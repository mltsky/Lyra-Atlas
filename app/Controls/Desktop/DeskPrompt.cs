using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>A small box to type a name in, under an element (Enter: done; Esc or a click elsewhere: nothing).</summary>
public static class DeskPrompt
{
    public static void Show(UIElement at, DesktopLook look, string title, string text, Action<string> done, bool above = false, double right = 0, bool wide = false)
    {
        TextBox box = new()
        {
            Text = text, MinWidth = 220, FontSize = 13, FontFamily = look.Font, Padding = new Thickness(8, 5, 8, 5),
            Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = look.HoverBrush, BorderThickness = new Thickness(0),
        };
        if (wide)
        {
            // (a longer text: it wraps in a wider box; Enter still finishes)
            box.Width = 380;
            box.TextWrapping = TextWrapping.Wrap;
            box.MaxHeight = 180;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        StackPanel inside = new() { Margin = new Thickness(12) };
        inside.Children.Add(new TextBlock { Text = title, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 0, 0, 6) });
        inside.Children.Add(box);
        Popup popup = new()
        {
            PlacementTarget = at, Placement = above ? PlacementMode.Top : PlacementMode.Bottom, VerticalOffset = above ? -14 : 0, HorizontalOffset = right, StaysOpen = false, AllowsTransparency = true,
            Child = new Border { Child = inside, Background = look.PanelBrush, CornerRadius = new CornerRadius(DesktopLook.R(10)), BorderBrush = look.DividerBrush, BorderThickness = new Thickness(1) },
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { popup.IsOpen = false; done(box.Text); e.Handled = true; }
            else if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
        };
        popup.Opened += (_, _) => { box.Focus(); Keyboard.Focus(box); box.SelectAll(); };
        popup.IsOpen = true;
    }
}
