using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HtpcPlayer.Controls;

/// <summary>Estrela que pode estar vazia, pela metade ou cheia (notas de meio ponto do MusicBee).</summary>
public sealed class HalfStar : Grid
{
    private readonly UiIcon back;
    private readonly UiIcon front;
    private int fill = -1;

    public HalfStar(double size)
    {
        back = new UiIcon("star_off", size);
        front = new UiIcon("star", size);
        Children.Add(back);
        Children.Add(front);
        front.SizeChanged += (_, _) => UpdateClip();
    }

    /// <summary>0 = vazia, 1 = metade, 2 = cheia.</summary>
    public void Set(int halves, Color on, Color off)
    {
        halves = Math.Clamp(halves, 0, 2);
        back.Foreground = new SolidColorBrush(off);
        front.Foreground = new SolidColorBrush(on);
        if (fill != halves)
        {
            fill = halves;
            front.Visibility = halves == 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdateClip();
        }
    }

    private void UpdateClip()
    {
        double w = front.ActualWidth, h = front.ActualHeight;
        front.Clip = fill == 1 && w > 0 ? new RectangleGeometry(new Rect(0, 0, w / 2, h)) : null;
    }

    public void Pulse() => front.Pulse();
}
