using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// Choosing a picture in the desktop window: the ones found, side by side, over everything. The TV mode's own picker
/// lives in the main window, which is hidden in desktop mode — opened there, nothing showed and the click went nowhere.
/// </summary>
public static class DeskPicturePicker
{
    private static Action? closeShown;

    /// <summary>A choice is open now.</summary>
    public static bool IsOpen => closeShown != null;

    public static void CloseShown() => closeShown?.Invoke();

    /// <param name="more">A row under the pictures, for looking somewhere else (null: none).</param>
    public static void Show(FrameworkElement from, DesktopLook look, string title, string cancelWord,
                            IReadOnlyList<(string Label, BitmapSource Image)> items, Action<int> chosen, bool wide = false,
                            (string Text, Action Run)? more = null)
    {
        if (Window.GetWindow(from)?.Content is not Grid whole || items.Count == 0) return;
        CloseShown();
        Grid layer = new() { Background = new SolidColorBrush(Color.FromArgb(0xE0, 0, 0, 0)), Opacity = 0, Focusable = true };
        Grid.SetRowSpan(layer, Math.Max(1, whole.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, whole.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 620);

        DockPanel inside = new() { Margin = new Thickness(40, 30, 40, 30) };
        TextBlock heading = new()
        {
            Text = title, Foreground = look.TextBrush, FontFamily = look.TitleFont, FontSize = 19, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 0, 0, 14), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        DockPanel.SetDock(heading, Dock.Top);
        inside.Children.Add(heading);

        void Close()
        {
            closeShown = null;
            DoubleAnimation away = new(0, Motion.DeskMs(150));
            away.Completed += (_, _) => whole.Children.Remove(layer);
            layer.BeginAnimation(UIElement.OpacityProperty, away);
        }

        StackPanel footer = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 14, 0, 0) };
        Border Button(string text, Action run)
        {
            Border b = new()
            {
                CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 10, 0),
                Background = look.HoverBrush, Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush },
            };
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(); run(); };
            return b;
        }
        if (more is { } other) footer.Children.Add(Button(other.Text, other.Run));
        footer.Children.Add(Button(cancelWord, Close));
        DockPanel.SetDock(footer, Dock.Bottom);
        inside.Children.Add(footer);

        // the pictures themselves: small enough that several rows fit, and the whole lot scrolls
        double box = Math.Max(110, Math.Min(wide ? 190 : 170, (whole.ActualHeight - 230) / 2));
        WrapPanel strip = new();
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            (string label, BitmapSource image) = items[i];
            StackPanel cell = new() { Width = wide ? box * 1.6 : box, Margin = new Thickness(0, 0, 14, 14) };
            Border frame = new()
            {
                Height = box, CornerRadius = new CornerRadius(DesktopLook.R(8)), Cursor = Cursors.Hand,
                BorderBrush = look.DividerBrush, BorderThickness = new Thickness(1), ClipToBounds = true,
                Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
            };
            frame.MouseEnter += (_, _) => frame.BorderBrush = look.AccentBrush;
            frame.MouseLeave += (_, _) => frame.BorderBrush = look.DividerBrush;
            frame.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(); chosen(index); };
            cell.Children.Add(frame);
            cell.Children.Add(new TextBlock
            {
                Text = label + "   " + image.PixelWidth + " × " + image.PixelHeight, FontSize = 11.5, FontFamily = look.Font,
                Foreground = look.SecondaryBrush, Margin = new Thickness(2, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            strip.Children.Add(cell);
        }
        inside.Children.Add(new DeskScrollViewer
        {
            Content = strip, BarBrush = look.AccentBrush, VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
        });
        RenderOptions.SetBitmapScalingMode(inside, BitmapScalingMode.HighQuality);
        layer.Children.Add(inside);

        layer.MouseRightButtonUp += (_, e) => { e.Handled = true; Close(); };
        layer.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        whole.Children.Add(layer);
        closeShown = Close;
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Motion.DeskMs(160)));
        layer.Focus();
        Keyboard.Focus(layer);
    }
}
