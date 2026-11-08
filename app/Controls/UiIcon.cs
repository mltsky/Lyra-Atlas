using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Theming;

namespace HtpcPlayer.Controls;

/// <summary>
/// Ícone que se desenha a partir do pacote de ícones ativo. A cor vem de Foreground.
/// (O nome não é "Icon" para não confundir com Window.Icon dentro das janelas.)
/// </summary>
public sealed class UiIcon : ContentControl
{
    /// <summary>Resolvedor global, trocado quando o tema ou o pacote de ícones muda.</summary>
    public static IconResolver? Resolver { get; set; }

    public string Kind { get; private set; }

    /// <summary>Última cor pedida; evita reiniciar a animação de cor a cada atualização da tela.</summary>
    public Color? TargetColor { get; set; }
    public double Size { get; }

    public UiIcon(string kind, double size)
    {
        Kind = kind;
        Size = size;
        Focusable = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new ScaleTransform(1, 1);
        Refresh();
    }

    /// <summary>Troca o desenho com um fade rápido (ex.: play ↔ pause).</summary>
    public void SetKind(string kind)
    {
        if (Kind == kind) return;
        Kind = kind;
        Refresh();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(170)));
    }

    public void Refresh()
    {
        Content = Resolver?.Create(Kind, Size, this);
    }

    /// <summary>"Pulo" de atenção: usado quando o favorito ou a nota mudam.</summary>
    public void Pulse()
    {
        if (RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, 1);
            RenderTransform = scale;
        }

        DoubleAnimation pop = new(1.4, 1.0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 },
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}
