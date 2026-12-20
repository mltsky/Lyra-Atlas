using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HtpcPlayer.Controls;

/// <summary>
/// A strip that is dragged sideways with the mouse (the period buttons, a work's releases): press anywhere on it and
/// pull. A click that does not move stays a click, so the buttons inside still work, and the wheel scrolls it too.
/// </summary>
public static class DragScroll
{
    public static void Attach(ScrollViewer view)
    {
        bool down = false, moved = false;
        Point from = new();
        double at = 0;
        view.PreviewMouseLeftButtonDown += (_, e) =>
        {
            down = true;
            moved = false;
            from = e.GetPosition(view);
            at = view.HorizontalOffset;
        };
        view.PreviewMouseMove += (_, e) =>
        {
            if (!down || e.LeftButton != MouseButtonState.Pressed) return;
            double by = e.GetPosition(view).X - from.X;
            if (!moved && Math.Abs(by) < 6) return;   // (a small wobble is still a click on the button under it)
            moved = true;
            view.CaptureMouse();
            view.ScrollToHorizontalOffset(at - by);
        };
        view.PreviewMouseLeftButtonUp += (_, e) =>
        {
            down = false;
            if (!moved) return;
            view.ReleaseMouseCapture();
            e.Handled = true;   // (it was a drag, not a click on a button)
        };
        view.PreviewMouseWheel += (_, e) =>
        {
            if (view.ScrollableWidth <= 0) return;
            view.ScrollToHorizontalOffset(view.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
    }
}
