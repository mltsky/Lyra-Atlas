using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <summary>
/// Desfoque SÓ dentro do cartão de um menu ou do teclado: tira uma foto do que está atrás (antes de o cartão aparecer),
/// desfoca na CPU uma vez e usa o pedaço correspondente ao cartão como fundo dele.
/// </summary>
public static class CardBlur
{
    /// <summary>Foto desfocada de <paramref name="root"/> (em escala reduzida). Null se não deu.</summary>
    public static BitmapSource? Capture(FrameworkElement? root)
    {
        try
        {
            if (root == null) return null;
            double w = root.ActualWidth, h = root.ActualHeight;
            if (w < 8 || h < 8) return null;

            const double k = 0.4;
            int pw = Math.Max(8, (int)(w * k)), ph = Math.Max(8, (int)(h * k));
            RenderTargetBitmap target = new(pw, ph, 96 * k, 96 * k, PixelFormats.Pbgra32);
            target.Render(root);
            target.Freeze();
            return ImageTools.Blur(ImageTools.ToBlurSource(target), 34);
        }
        catch (Exception ex)
        {
            CrashLog.Write("desfoque do cartão", ex);
            return null;
        }
    }

    /// <summary>Pinta <paramref name="target"/> (dentro do cartão) com o pedaço da foto que fica atrás do cartão.</summary>
    public static void Apply(System.Windows.Controls.Border target, BitmapSource? snapshot, FrameworkElement? root, FrameworkElement card)
    {
        if (snapshot == null || root == null || card.ActualWidth < 4 || card.ActualHeight < 4 || root.ActualWidth < 4)
        {
            target.Background = null;
            return;
        }

        try
        {
            Rect bounds = card.TransformToAncestor(root).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
            double w = root.ActualWidth, h = root.ActualHeight;
            Rect view = new(Math.Clamp(bounds.X / w, 0, 1), Math.Clamp(bounds.Y / h, 0, 1),
                            Math.Clamp(bounds.Width / w, 0.001, 1), Math.Clamp(bounds.Height / h, 0.001, 1));
            ImageBrush brush = new(snapshot)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = view,
            };
            brush.Freeze();
            target.Background = brush;
        }
        catch
        {
            target.Background = null;
        }
    }
}
