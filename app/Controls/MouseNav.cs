using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HtpcPlayer.Controls;

/// <summary>
/// Apoio ao mouse: saber se o ponteiro REALMENTE se mexeu (rolar a lista com a roda move o conteúdo sob o ponteiro e não deve
/// mudar a seleção) e descobrir em que item da interface o ponteiro está.
/// </summary>
public static class MouseNav
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    /// <summary>Passar o mouse por cima seleciona o item (opção nas configurações).</summary>
    public static bool HoverSelect { get; set; } = true;

    private static int lastX = int.MinValue, lastY = int.MinValue;
    private static int lastStamp = -1;
    private static bool lastResult;

    /// <summary>
    /// Verdadeiro só quando o ponteiro mudou de lugar na tela desde a última checagem. Vários elementos podem perguntar para o
    /// mesmo evento: a resposta fica guardada pelo carimbo de tempo dele.
    /// </summary>
    public static bool Moved(MouseEventArgs e)
    {
        if (e.Timestamp == lastStamp) return lastResult;
        lastStamp = e.Timestamp;

        if (!GetCursorPos(out NativePoint p))
        {
            lastResult = true;
            return true;
        }
        // in long: the first position (int.MinValue) made Math.Abs overflow
        lastResult = Math.Abs((long)p.X - lastX) + Math.Abs((long)p.Y - lastY) >= 1;
        lastX = p.X;
        lastY = p.Y;
        return lastResult;
    }

    /// <summary>Verdadeiro se o ponteiro se mexeu e a seleção por passar o mouse está ligada.</summary>
    public static bool Hover(MouseEventArgs e) => HoverSelect && Moved(e);

    private static DependencyObject? ParentOf(DependencyObject d)
    {
        if (d is Visual or System.Windows.Media.Media3D.Visual3D) return VisualTreeHelper.GetParent(d) ?? (d as FrameworkElement)?.Parent;
        return LogicalTreeHelper.GetParent(d);   // Run, Span... (elementos de texto que não são visuais)
    }

    /// <summary>Sobe a árvore a partir de <paramref name="source"/> procurando um ancestral (ou o próprio) do tipo T.</summary>
    public static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        for (DependencyObject? d = source; d != null; d = ParentOf(d))
            if (d is T found) return found;
        return null;
    }

    /// <summary>O elemento (ou um ancestral dele) é <paramref name="container"/>?</summary>
    public static bool IsWithin(DependencyObject? source, DependencyObject container)
    {
        for (DependencyObject? d = source; d != null; d = ParentOf(d))
            if (ReferenceEquals(d, container)) return true;
        return false;
    }

    /// <summary>O ponteiro está sobre uma célula de uma <see cref="VirtualGrid"/>? Devolve a grade e o índice do item.</summary>
    public static bool FindGridItem(DependencyObject? source, out VirtualGrid? grid, out int index)
    {
        grid = null;
        index = -1;
        for (DependencyObject? d = source; d != null; d = ParentOf(d))
        {
            if (d is FrameworkElement { Tag: int i } element && ParentOf(element) is Canvas canvas && ParentOf(canvas) is VirtualGrid owner)
            {
                grid = owner;
                index = i;
                return true;
            }
        }
        return false;
    }

    /// <summary>O ponteiro está sobre uma linha de uma lista de elementos conhecidos? Devolve o índice dela.</summary>
    public static int IndexOfHost(DependencyObject? source, IReadOnlyList<FrameworkElement> hosts)
    {
        for (DependencyObject? d = source; d != null; d = ParentOf(d))
        {
            if (d is FrameworkElement element)
            {
                int i = IndexOf(hosts, element);
                if (i >= 0) return i;
            }
        }
        return -1;
    }

    private static int IndexOf(IReadOnlyList<FrameworkElement> hosts, FrameworkElement element)
    {
        for (int i = 0; i < hosts.Count; i++)
            if (ReferenceEquals(hosts[i], element)) return i;
        return -1;
    }
}
