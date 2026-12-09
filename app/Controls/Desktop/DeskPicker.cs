using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// A long list to pick one name from, under an element: a search box on top (typing narrows the list), the names below
/// in a list that scrolls. A click or Enter picks (Enter: the first name shown, or the one chosen with the arrows);
/// Esc or a click elsewhere: nothing.
/// </summary>
public static class DeskPicker
{
    public static void Show(UIElement at, DesktopLook look, string title, IReadOnlyList<string> names, Action<string> picked)
    {
        TextBox box = new()
        {
            MinWidth = 240, FontSize = 13, FontFamily = look.Font, Padding = new Thickness(8, 5, 8, 5),
            Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = look.HoverBrush, BorderThickness = new Thickness(0),
        };
        StackPanel list = new();
        ScrollViewer scroll = new() { Content = list, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel inside = new() { Margin = new Thickness(12), Width = 260 };
        TextBlock head = new() { Text = title, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(box, Dock.Top);
        inside.Children.Add(head);
        inside.Children.Add(box);
        inside.Children.Add(scroll);
        Popup popup = new()
        {
            PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
            Child = new Border { Child = inside, Background = look.PanelBrush, CornerRadius = new CornerRadius(DesktopLook.R(10)), BorderBrush = look.DividerBrush, BorderThickness = new Thickness(1) },
        };
        List<string> shown = new();
        int chosen = 0;
        void Pick(string name)
        {
            popup.IsOpen = false;
            picked(name);
        }
        void Paint()
        {
            for (int i = 0; i < list.Children.Count; i++)
                if (list.Children[i] is Border b) b.Background = i == chosen ? look.HoverBrush : Brushes.Transparent;
            if (chosen >= 0 && chosen < list.Children.Count && list.Children[chosen] is FrameworkElement f) f.BringIntoView();
        }
        void Fill()
        {
            string q = box.Text.Trim();
            shown = names.Where(n => q.Length == 0 || n.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            list.Children.Clear();
            foreach (string n in shown)
            {
                string name = n;
                Border row = new()
                {
                    Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = name, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis },
                };
                row.MouseEnter += (_, _) => { chosen = list.Children.IndexOf(row); Paint(); };
                row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Pick(name); };
                list.Children.Add(row);
            }
            chosen = 0;
            Paint();
        }
        box.TextChanged += (_, _) => Fill();
        box.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: chosen = Math.Min(shown.Count - 1, chosen + 1); Paint(); e.Handled = true; break;
                case Key.Up: chosen = Math.Max(0, chosen - 1); Paint(); e.Handled = true; break;
                case Key.Enter:
                    if (chosen >= 0 && chosen < shown.Count) Pick(shown[chosen]);
                    e.Handled = true;
                    break;
                case Key.Escape: popup.IsOpen = false; e.Handled = true; break;
            }
        };
        Fill();
        popup.Opened += (_, _) => { box.Focus(); Keyboard.Focus(box); };
        popup.IsOpen = true;
    }
}
