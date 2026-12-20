using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// A picture at full size over the whole window (darkened behind it), as the gallery's: a click, Esc or a right click
/// closes it. Its size in pixels under it.
/// </summary>
public static class DeskPictureView
{
    private static Action? closeShown;

    /// <summary>A picture is shown now.</summary>
    public static bool IsOpen => closeShown != null;

    /// <summary>The picture shown closed (Esc, from the window's keys).</summary>
    public static void CloseShown() => closeShown?.Invoke();

    public static void Show(FrameworkElement from, BitmapSource image, string caption)
    {
        if (Window.GetWindow(from)?.Content is not Grid whole) return;
        Grid layer = new() { Background = new SolidColorBrush(Color.FromArgb(0xD8, 0, 0, 0)), Opacity = 0, Focusable = true, Cursor = Cursors.Hand };
        Grid.SetRowSpan(layer, Math.Max(1, whole.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, whole.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 600);
        DockPanel inside = new() { Margin = new Thickness(40) };
        TextBlock text = new()
        {
            Text = caption + (caption.Length > 0 ? "   ·   " : "") + $"{image.PixelWidth} × {image.PixelHeight}",
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0),
        };
        DockPanel.SetDock(text, Dock.Bottom);
        inside.Children.Add(text);
        // (always shown at one size — a square box as big as the window allows — whatever the picture's own size or shape:
        // a small or a wide cover is scaled to it, never shown tiny)
        double box = Math.Max(200, Math.Min(900, Math.Min(whole.ActualWidth - 80, whole.ActualHeight - 130)));
        inside.Children.Add(new Image
        {
            Source = image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, Width = box, Height = box,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        RenderOptions.SetBitmapScalingMode(inside, BitmapScalingMode.HighQuality);
        layer.Children.Add(inside);
        void Close()
        {
            closeShown = null;
            DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(160));
            away.Completed += (_, _) => whole.Children.Remove(layer);
            layer.BeginAnimation(UIElement.OpacityProperty, away);
        }
        // (closed by a click made on it: the double click that opened it ends with a button release over it, which
        // closed it at once)
        bool pressed = false;
        DateTime opened = DateTime.UtcNow;
        layer.MouseLeftButtonDown += (_, e) => { pressed = (DateTime.UtcNow - opened).TotalMilliseconds > 250; e.Handled = true; };
        layer.MouseRightButtonDown += (_, e) => { pressed = true; e.Handled = true; };
        layer.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (pressed) Close(); };
        layer.MouseRightButtonUp += (_, e) => { e.Handled = true; if (pressed) Close(); };
        layer.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        whole.Children.Add(layer);
        closeShown = Close;
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Motion.DeskMs(180)));
        layer.Focus();
        Keyboard.Focus(layer);
    }
}
