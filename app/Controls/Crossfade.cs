using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls;

/// <summary>Imagem que faz transição suave (fade) ao trocar a fonte.</summary>
public sealed class CrossfadeImage : Grid
{
    private readonly Image first = new();
    private readonly Image second = new() { Opacity = 0 };
    private bool showingFirst = true;

    public TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(600);

    public Stretch Stretch
    {
        get => first.Stretch;
        set { first.Stretch = value; second.Stretch = value; }
    }

    public CrossfadeImage()
    {
        Children.Add(first);
        Children.Add(second);
    }

    public ImageSource? Source
    {
        get => showingFirst ? first.Source : second.Source;
        set
        {
            Image incoming = showingFirst ? second : first;
            Image outgoing = showingFirst ? first : second;

            incoming.Source = value;
            incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(value == null ? 0 : 1, Duration));
            outgoing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Duration));
            showingFirst = !showingFirst;
        }
    }
}

/// <summary>Camada de cor/gradiente com transição suave, usada no modo de fundo "colors".</summary>
public sealed class CrossfadeBrush : Grid
{
    private readonly Border first = new();
    private readonly Border second = new() { Opacity = 0 };
    private bool showingFirst = true;

    public TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(700);

    public CrossfadeBrush()
    {
        Children.Add(first);
        Children.Add(second);
    }

    public void SetBrush(Brush? brush)
    {
        Border incoming = showingFirst ? second : first;
        Border outgoing = showingFirst ? first : second;

        incoming.Background = brush;
        incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(brush == null ? 0 : 1, Duration));
        outgoing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Duration));
        showingFirst = !showingFirst;
    }
}
