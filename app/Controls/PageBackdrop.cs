using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using Shapes = System.Windows.Shapes;

namespace HtpcPlayer.Controls;

/// <summary>
/// Fundo de uma página: uma imagem (já desfocada), um pincel (cores) ou nada, com troca suave entre elas.
/// Fica atrás do conteúdo e escurece o que mostra para o texto continuar legível.
/// </summary>
public sealed class PageBackdrop : Grid
{
    private readonly Border layerA = new();
    private readonly Border layerB = new();
    private readonly Shapes.Rectangle dim = new();
    private bool aOnTop;

    public PageBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        layerA.Opacity = 0;
        layerB.Opacity = 0;
        dim.Fill = Brushes.Black;
        dim.Opacity = 0.35;
        Children.Add(layerA);
        Children.Add(layerB);
        Children.Add(dim);

        // A camada de escurecimento SEMPRE por cima das imagens. (Antes as imagens usavam Z-index 1 e o escurecimento 0, então a
        // foto era desenhada por cima dele e o escurecimento não aparecia.)
        Panel.SetZIndex(layerA, 0);
        Panel.SetZIndex(layerB, 0);
        Panel.SetZIndex(dim, 100);
    }

    /// <summary>Quanto escurecer por cima (0–1).</summary>
    public double Dim
    {
        get => dim.Opacity;
        set
        {
            dim.BeginAnimation(OpacityProperty, null);   // uma animação anterior (do Clear) seguraria o valor e ignoraria este
            dim.Opacity = Math.Clamp(value, 0, 1);
        }
    }

    public void ShowImage(ImageSource image)
    {
        ImageBrush brush = new(image) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        Show(brush);
    }

    public void ShowBrush(Brush brush)
    {
        if (brush.CanFreeze) brush.Freeze();
        Show(brush);
    }

    private void Show(Brush brush)
    {
        Border incoming = aOnTop ? layerB : layerA;
        Border outgoing = aOnTop ? layerA : layerB;
        aOnTop = !aOnTop;

        incoming.Background = brush;
        Panel.SetZIndex(incoming, 2);   // acima da anterior, mas sempre abaixo do escurecimento (100)
        Panel.SetZIndex(outgoing, 1);
        incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)));

        // a anterior só some depois que a nova cobriu
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(100)) { BeginTime = TimeSpan.FromMilliseconds(720) };
        outgoing.BeginAnimation(OpacityProperty, fade);
    }

    public void Clear()
    {
        BeginAnimation(OpacityProperty, null);
        foreach (Border layer in new[] { layerA, layerB })
        {
            layer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
        }

        // Sem imagem, o escurecimento também some (senão a página ficava coberta por um véu preto depois de sair de uma página com fundo)
        dim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
    }

    /// <summary>
    /// Desfoca uma imagem fora da thread de UI (reduz antes: o desfoque não precisa de resolução) e devolve também o brilho dela,
    /// para o escurecimento acompanhar o do resto do aplicativo (imagem clara escurece mais).
    /// </summary>
    public static Task<(BitmapSource Image, double Luminance)> BlurAsync(BitmapSource source, double strength)
    {
        return Task.Run(() =>
        {
            double luminance = ImageTools.Analyze(source).Luminance;
            BlurSource small = ImageTools.ToBlurSource(source, 480);
            return (ImageTools.Blur(small, strength), luminance);
        });
    }

    /// <summary>Degradê com as cores dominantes da capa (escurecidas).</summary>
    public static Brush GradientFrom(Color[] palette)
    {
        Color a = ImageTools.Darken(palette[0], 0.5);
        Color b = ImageTools.Darken(palette.Length > 1 ? palette[1] : palette[0], 0.35);
        Color c = ImageTools.Darken(palette.Length > 2 ? palette[2] : palette[0], 0.45);
        LinearGradientBrush brush = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop(a, 0));
        brush.GradientStops.Add(new GradientStop(b, 0.55));
        brush.GradientStops.Add(new GradientStop(c, 1));
        return brush;
    }
}
