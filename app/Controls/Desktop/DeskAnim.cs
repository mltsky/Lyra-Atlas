using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's small transitions, shared: something coming in (a tab's page, a list, a drill-down) fades in while
/// it slides the last few pixels from the side it comes from. Nothing snaps into place.
/// </summary>
public static class DeskAnim
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>In from <paramref name="dx"/>, <paramref name="dy"/> pixels away, fading in.</summary>
    public static void SlideIn(UIElement e, double dx, double dy = 0, int ms = 240)
    {
        if (e.Visibility != Visibility.Visible) return;
        TranslateTransform move = e.RenderTransform as TranslateTransform ?? new TranslateTransform();
        e.RenderTransform = move;
        TimeSpan time = TimeSpan.FromMilliseconds(ms);
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms * 0.8)) { EasingFunction = Ease });
        move.BeginAnimation(TranslateTransform.XProperty, dx == 0 ? null : new DoubleAnimation(dx, 0, time) { EasingFunction = Ease });
        move.BeginAnimation(TranslateTransform.YProperty, dy == 0 ? null : new DoubleAnimation(dy, 0, time) { EasingFunction = Ease });
    }

    /// <summary>A plain fade in (for what shouldn't move: a picture, a background).</summary>
    public static void FadeIn(UIElement e, int ms = 220) =>
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });

    private static readonly Dictionary<object, EventHandler> tweens = new();

    /// <summary>A grid column opening or closing smoothly (a side panel): its width eased from one value to the other,
    /// frame by frame. A newer tween on the same column replaces this one (its <paramref name="done"/> isn't called).</summary>
    public static void Column(ColumnDefinition column, double from, double to, int ms, Action? done = null)
    {
        Stop(column);
        Stopwatch clock = Stopwatch.StartNew();
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / ms);
            double k = 1 - Math.Pow(1 - t, 3);
            column.Width = new GridLength(Math.Max(0, from + (to - from) * k));
            if (t < 1) return;
            Stop(column);
            done?.Invoke();
        };
        tweens[column] = tick;
        CompositionTarget.Rendering += tick;
    }

    /// <summary>An element's width eased (a panel in an Auto column), the same way.</summary>
    public static void Width(FrameworkElement element, double from, double to, int ms, Action? done = null)
    {
        Stop(element);
        Stopwatch clock = Stopwatch.StartNew();
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / ms);
            double k = 1 - Math.Pow(1 - t, 3);
            element.Width = Math.Max(0, from + (to - from) * k);
            if (t < 1) return;
            Stop(element);
            done?.Invoke();
        };
        tweens[element] = tick;
        CompositionTarget.Rendering += tick;
    }

    /// <summary>A column's or element's tween stopped where it is.</summary>
    public static void Stop(object target)
    {
        if (!tweens.Remove(target, out EventHandler? old)) return;
        CompositionTarget.Rendering -= old;
    }

    public static bool Running(object target) => tweens.ContainsKey(target);

    /// <summary>A fade out (then, usually, the element collapsed by the caller).</summary>
    public static void FadeOut(UIElement e, int ms = 180) =>
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(e.Opacity, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });
}
