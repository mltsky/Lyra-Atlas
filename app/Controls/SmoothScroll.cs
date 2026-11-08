using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls;

/// <summary>
/// Rolagem suave de um ScrollViewer: cada pedido anima do ponto atual até o destino, e pedidos seguidos (tecla segurada, roda)
/// se acumulam no mesmo destino em vez de brigar entre si.
/// </summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
        "Offset", typeof(double), typeof(SmoothScroll),
        new PropertyMetadata(0.0, (d, e) =>
        {
            if (d is ScrollViewer viewer) viewer.ScrollToVerticalOffset((double)e.NewValue);
        }));

    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(double), typeof(SmoothScroll), new PropertyMetadata(double.NaN));

    public static void By(ScrollViewer viewer, double delta, int milliseconds = 280)
    {
        double basis = (double)viewer.GetValue(TargetProperty);
        if (double.IsNaN(basis)) basis = viewer.VerticalOffset;

        double target = Math.Clamp(basis + delta, 0, Math.Max(0, viewer.ScrollableHeight));
        viewer.SetValue(TargetProperty, target);

        viewer.BeginAnimation(OffsetProperty, new DoubleAnimation(viewer.VerticalOffset, target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Rola suavemente até uma posição absoluta.</summary>
    public static void To(ScrollViewer viewer, double offset, int milliseconds = 260)
    {
        if (double.IsNaN(offset) || double.IsInfinity(offset)) return;
        double target = Math.Clamp(offset, 0, Math.Max(0, viewer.ScrollableHeight));
        viewer.SetValue(TargetProperty, target);
        viewer.BeginAnimation(OffsetProperty, new DoubleAnimation(viewer.VerticalOffset, target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Rola até deixar o elemento no meio da área visível (se já estiver bem visível, não mexe).</summary>
    public static void Reveal(ScrollViewer viewer, FrameworkElement element, FrameworkElement content)
    {
        viewer.UpdateLayout();
        double top;
        try { top = element.TransformToAncestor(content).Transform(new Point(0, 0)).Y; }
        catch { return; }   // ainda sem layout

        if (double.IsNaN(top) || double.IsInfinity(top)) return;
        double height = element.ActualHeight, view = viewer.ViewportHeight;
        if (view <= 0) return;   // ainda sem tamanho (página escondida)
        double current = viewer.VerticalOffset;
        double margin = 40;
        if (top - margin >= current && top + height + margin <= current + view) return;
        To(viewer, top - (view - height) / 2);
    }

    /// <summary>Volta ao topo sem animar (novo conteúdo).</summary>
    public static void Reset(ScrollViewer viewer)
    {
        viewer.BeginAnimation(OffsetProperty, null);
        viewer.SetValue(TargetProperty, double.NaN);
        viewer.ScrollToVerticalOffset(0);
    }
}
