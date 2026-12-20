using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// A list that only makes what is on screen (subclasses place their rows or cells for an offset), scrolled smoothly by the
/// mouse wheel, with a thin scroll bar at the right that appears under the mouse and can be dragged.
/// </summary>
public abstract class DeskScroller : Grid
{
    protected readonly Canvas Content = new() { ClipToBounds = false };
    /// <summary>The scroll bar's distance from the right edge.</summary>
    public double BarRight { get; set; } = 3;

    private readonly Border bar = new() { Width = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 3, 0), Opacity = 0 };
    private double offset, target;
    private bool animating;
    private bool barDragging;
    private double barGrab;

    // the top and bottom fade out (the top only once scrolled, the bottom only while there is more below)
    private readonly GradientStop fadeTop = new(Colors.Black, 0), fadeTopEnd = new(Colors.Black, 0.05),
        fadeBottomStart = new(Colors.Black, 0.95), fadeBottom = new(Colors.Black, 1);

    /// <summary>How tall the fades at the top and bottom are (pixels).</summary>
    public double FadeLength { get; set; } = 30;

    protected DeskScroller()
    {
        ClipToBounds = true;
        LinearGradientBrush mask = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(fadeTop);
        mask.GradientStops.Add(fadeTopEnd);
        mask.GradientStops.Add(fadeBottomStart);
        mask.GradientStops.Add(fadeBottom);
        OpacityMask = mask;
        Background = Brushes.Transparent;
        Children.Add(Content);
        Children.Add(bar);
        SizeChanged += (_, _) => { ClampTarget(); Layout(); };
        // (data that arrived while the list was hidden — a playlist open, the list refreshed under it — found no room to
        // place rows: they're placed once it's shown again, even at the same size)
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
                Dispatcher.BeginInvoke(new Action(() => { ClampTarget(); Layout(); }), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        PreviewMouseWheel += (_, e) =>
        {
            ScrollBy(-e.Delta * 1.1);
            e.Handled = true;
        };
        MouseEnter += (_, _) => ShowBar(true);
        MouseLeave += (_, _) => { if (!barDragging) ShowBar(false); };
        bar.MouseLeftButtonDown += (_, e) =>
        {
            barDragging = true;
            barGrab = e.GetPosition(bar).Y;
            bar.CaptureMouse();
            e.Handled = true;
        };
        bar.MouseMove += (_, e) =>
        {
            if (!barDragging) return;
            double track = ActualHeight - bar.Height;
            if (track <= 0) return;
            double y = e.GetPosition(this).Y - barGrab;
            ScrollTo(y / track * MaxOffset, animate: false);
        };
        bar.MouseLeftButtonUp += (_, _) =>
        {
            barDragging = false;
            bar.ReleaseMouseCapture();
            if (!IsMouseOver) ShowBar(false);
        };
    }

    /// <summary>How tall everything is.</summary>
    protected abstract double ExtentHeight { get; }

    /// <summary>Place what is visible between offset and offset + the view's height.</summary>
    protected abstract void Realize(double offset, double viewHeight);

    public double Offset => offset;
    protected double MaxOffset => Math.Max(0, ExtentHeight - ActualHeight);

    public void SetBarBrush(Brush brush) => bar.Background = brush;

    public void ScrollBy(double delta) => ScrollTo(target + delta, animate: true);

    public void ScrollTo(double value, bool animate)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return;
        target = Math.Clamp(value, 0, MaxOffset);
        if (!animate)
        {
            offset = target;
            Layout();
            return;
        }
        if (animating) return;
        animating = true;
        CompositionTarget.Rendering += Step;
    }

    /// <summary>Scrolls just enough for top..bottom to be in view (smoothly).</summary>
    public void Reveal(double top, double bottom, double margin = 16)
    {
        double view = ActualHeight;
        if (top - margin < target) ScrollTo(top - margin, true);
        else if (bottom + margin > target + view) ScrollTo(Math.Min(top - margin, bottom + margin - view), true);
    }

    private void Step(object? sender, EventArgs e)
    {
        double diff = target - offset;
        // (stops too when the window isn't shown: no frame is spent on a list nobody sees)
        if (Math.Abs(diff) < 0.5 || double.IsNaN(diff) || !IsVisible)
        {
            offset = target;
            animating = false;
            CompositionTarget.Rendering -= Step;
        }
        else offset += diff * 0.22;
        Layout();
    }

    protected void ClampTarget()
    {
        target = Math.Clamp(target, 0, MaxOffset);
        offset = Math.Clamp(offset, 0, MaxOffset);
    }

    /// <summary>Places the visible part again (after the data or the sizes changed).</summary>
    public void Layout()
    {
        if (ActualHeight <= 0 || ActualWidth <= 0) return;
        Realize(offset, ActualHeight);
        double extent = ExtentHeight;
        double f = Math.Min(0.25, FadeLength / Math.Max(1, ActualHeight));
        fadeTopEnd.Offset = f;
        fadeBottomStart.Offset = 1 - f;
        // (no length: no fade at all, only the clip)
        fadeTop.Color = FadeLength > 0 && offset > 1 ? Colors.Transparent : Colors.Black;
        fadeBottom.Color = FadeLength > 0 && offset < extent - ActualHeight - 1 ? Colors.Transparent : Colors.Black;
        if (extent <= ActualHeight + 1)
        {
            bar.Visibility = Visibility.Collapsed;
            return;
        }
        bar.Visibility = Visibility.Visible;
        double h = Math.Max(36, ActualHeight * ActualHeight / extent);
        bar.Height = h;
        double track = ActualHeight - h;
        bar.Margin = new Thickness(0, MaxOffset > 0 ? offset / MaxOffset * track : 0, BarRight, 0);
    }

    private void ShowBar(bool on) => bar.Opacity = on ? 0.55 : 0;
}

/// <summary>A small menu that opens at the mouse: rows of text (and an icon), a line between groups, on frosted glass.</summary>
public static class DeskMenu
{
    /// <summary>A row. Side: a panel that opens at the menu's side while the mouse is on the row (its own boxes and buttons;
    /// given a way to close the menu).</summary>
    public sealed record Item(string Text, Action? Run, string? Icon = null, bool Separator = false, Action? Right = null, Func<Action, FrameworkElement>? Side = null)
    {
        public static Item Line => new("", null, null, true);
    }

    /// <summary>At the mouse; or (above) over the owner, its left edge moved by dx, its bottom raised by dy. A row with
    /// a Right action does it on a right click. A long menu scrolls.</summary>
    private static Popup? open;

    /// <summary>A menu is open right now (its own window: a click in it is not a click away from anything).</summary>
    public static bool AnyOpen => open is { IsOpen: true };

    /// <summary>Esc: the menu open closes (and nothing else happens). False: none was open.</summary>
    public static bool CloseOpen()
    {
        if (open is not { IsOpen: true } p) return false;
        p.IsOpen = false;
        return true;
    }

    public static void Show(UIElement owner, DesktopLook look, IReadOnlyList<Item> items, bool above = false, double dx = 0, double dy = 0)
    {
        // where the mouse is now: the menu opens there and stays there. (Windows' own "at the mouse" placement flips the
        // menu above and to the left when it would run off the screen — near the foot of a long album panel every menu
        // landed far from the row that was clicked.)
        Point at = Mouse.GetPosition(owner);
        Popup popup = new()
        {
            PlacementTarget = owner,
            Placement = above ? PlacementMode.Top : PlacementMode.Custom,
            HorizontalOffset = above ? dx : 0,
            VerticalOffset = above ? -dy : 0,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };
        if (!above)
            popup.CustomPopupPlacementCallback = (size, _, _) =>
            {
                double x = at.X, y = at.Y;
                // slid back onto the window when it doesn't fit, never flipped to the other side
                if (Window.GetWindow(owner) is { } win)
                {
                    Point corner = new(0, 0);
                    try { corner = owner.TranslatePoint(new Point(0, 0), win); } catch { /* not laid out */ }
                    x = Math.Min(x, Math.Max(6 - corner.X, win.ActualWidth - size.Width - 6 - corner.X));
                    y = Math.Min(y, Math.Max(6 - corner.Y, win.ActualHeight - size.Height - 6 - corner.Y));
                }
                return new[] { new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.None) };
            };
        // (a click anywhere in the window closes it, even over a video, which keeps the mouse to itself)
        if (Window.GetWindow(owner) is Window w)
        {
            MouseButtonEventHandler away = (_, e) =>
            {
                if (popup.IsOpen && popup.Child is UIElement c && !c.IsMouseOver) popup.IsOpen = false;
            };
            EventHandler gone = (_, _) => popup.IsOpen = false;
            w.PreviewMouseDown += away;
            w.Deactivated += gone;
            popup.Closed += (_, _) => { w.PreviewMouseDown -= away; w.Deactivated -= gone; };
        }
        StackPanel list = new() { Margin = new Thickness(5) };
        // A row's side panel lives in a window of its own, beside the row — inside the menu it made the menu taller and
        // wider as it came and went, Windows moved the menu to keep it on the screen, the mouse was then off the row, and
        // it went back and forth. It shows while the mouse is on the row or in the panel.
        Item? sideOf = null;
        Popup? sidePopup = null;
        Border? sideRow = null;
        DispatcherTimer? sideWatch = null;
        void HideSide()
        {
            sideOf = null;
            sideRow = null;
            sideWatch?.Stop();
            sideWatch = null;
            if (sidePopup != null) sidePopup.IsOpen = false;
            sidePopup = null;
        }
        void ShowSide(Item item, Border row)
        {
            if (ReferenceEquals(sideOf, item) && sidePopup is { IsOpen: true }) return;
            HideSide();
            sideOf = item;
            sideRow = row;
            Border inner = new() { Padding = new Thickness(12), Child = item.Side!(() => popup.IsOpen = false) };
            Grid sideBody = new();
            double sideRadius = DesktopLook.R(8);
            Border sideCard = new()
            {
                BorderBrush = look.DividerBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(sideRadius),
                Margin = new Thickness(0, 10, 10, 10), MinWidth = 220,
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35, Color = Colors.Black },
                Child = sideBody,
            };
            if (Window.GetWindow(owner) is DesktopWindow sideWindow) sideBody.Children.Add(new DeskGlass(sideWindow.Scene, sideCard, look, sideRadius, 22));
            else sideCard.Background = DesktopLook.Frozen(look.Light ? Colors.White : Color.FromRgb(0x22, 0x23, 0x28));
            sideBody.Children.Add(inner);
            // (a click in the panel, a window of its own, must not close the menu it belongs to: it stays open while the mouse is over the panel)
            sideCard.MouseEnter += (_, _) => popup.StaysOpen = true;
            sideCard.MouseLeave += (_, _) => popup.StaysOpen = false;
            // beside the menu, level with the row: to its right, or to its left when there isn't room on the right
            sidePopup = new Popup
            {
                PlacementTarget = row, Placement = PlacementMode.Custom, StaysOpen = true, AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade, Child = sideCard,
            };
            sidePopup.CustomPopupPlacementCallback = (size, target, _) =>
            {
                // clear of the menu's own edge (the row sits 6 inside it), with a gap, so the two never overlap
                double atRight = target.Width + 16;         // just past the menu's right edge
                double atLeft = -size.Width - 6;            // or just before its left edge
                double x = atRight;
                if (Window.GetWindow(owner) is { } win)
                {
                    Point corner = new(0, 0);
                    try { corner = row.TranslatePoint(new Point(0, 0), win); } catch { /* not laid out */ }
                    // the right unless it would run off the window there, and then only if the left has room
                    if (corner.X + atRight + size.Width > win.ActualWidth - 6 && corner.X + atLeft > 6) x = atLeft;
                }
                return new[] { new CustomPopupPlacement(new Point(x, -12), PopupPrimaryAxis.None) };
            };
            sidePopup.IsOpen = true;
            // it closes once the mouse is neither on the row nor in the panel (a gap between them is forgiven)
            // (after a pause: the mouse crossing the gap, or resting a moment beside the panel, doesn't close it)
            DateTime outside = DateTime.MaxValue;
            sideWatch = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(120) };
            sideWatch.Tick += (_, _) =>
            {
                if (sidePopup is not { IsOpen: true }) return;
                if (sideRow is { IsMouseOver: true } || sideCard.IsMouseOver || sideCard.IsMouseCaptureWithin || Mouse.LeftButton == MouseButtonState.Pressed) { outside = DateTime.MaxValue; return; }
                if (outside == DateTime.MaxValue) outside = DateTime.UtcNow;
                if (DateTime.UtcNow - outside > TimeSpan.FromMilliseconds(900)) HideSide();
            };
            sideWatch.Start();
        }
        popup.Closed += (_, _) => { popup.StaysOpen = false; HideSide(); };
        // the rows the arrows go through (Enter does the one chosen)
        List<(Border Row, Item Item)> rows = new();
        int keyed = -1;
        void ChooseRow(int index)
        {
            if (keyed >= 0 && keyed < rows.Count) rows[keyed].Row.Background = Brushes.Transparent;
            keyed = index;
            if (keyed < 0 || keyed >= rows.Count) return;
            rows[keyed].Row.Background = look.HoverBrush;
            rows[keyed].Row.BringIntoView();
            if (rows[keyed].Item.Side != null) ShowSide(rows[keyed].Item, rows[keyed].Row);
            else if (sideOf != null) HideSide();
        }
        foreach (Item item in items)
        {
            if (item.Separator)
            {
                list.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4), Background = look.DividerBrush });
                continue;
            }
            Border row = new() { CornerRadius = new CornerRadius(DesktopLook.R(5)), Padding = new Thickness(10, 7, 18, 7), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            // [icon] text ............ [what's after a tab in it, at the right edge: "…", "›"]
            DockPanel line = new() { LastChildFill = true };
            FrameworkElement icon = item.Icon != null ? DesktopIcons.Make(item.Icon, 15, look.SecondaryBrush) : new Border { Width = 15 };
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            line.Children.Add(icon);
            string[] parts = item.Text.Split('\t', 2);
            string after = parts.Length > 1 ? parts[1] : item.Side != null ? "›" : "";
            if (after.Length > 0)
            {
                TextBlock end = new() { Text = after, Foreground = look.SecondaryBrush, FontFamily = look.Font, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
                DockPanel.SetDock(end, Dock.Right);
                line.Children.Add(end);
            }
            line.Children.Add(new TextBlock { Text = parts[0], Foreground = look.TextBrush, FontFamily = look.Font, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            row.Child = line;
            row.MouseEnter += (_, _) =>
            {
                if (item.Side != null) ShowSide(item, row);
                else if (sideOf != null) HideSide();
            };
            if (item.Run != null || item.Side != null) rows.Add((row, item));
            row.MouseEnter += (_, _) =>
            {
                if (keyed >= 0 && keyed < rows.Count && !ReferenceEquals(rows[keyed].Row, row)) rows[keyed].Row.Background = Brushes.Transparent;
                keyed = rows.FindIndex(r => ReferenceEquals(r.Row, row));
                row.Background = look.HoverBrush;
            };
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) =>
            {
                popup.IsOpen = false;
                item.Run?.Invoke();
            };
            if (item.Right != null)
                row.MouseRightButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    popup.IsOpen = false;
                    item.Right();
                };
            list.Children.Add(row);
        }
        // the card: frosted glass (what is behind it in the window, blurred and darkened, only within the card)
        double radius = DesktopLook.R(8);
        Grid body = new();
        Border outer = new()
        {
            BorderBrush = look.DividerBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            MinWidth = 180,
            Margin = new Thickness(10),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35, Color = Colors.Black },
            Child = body,
        };
        if (Window.GetWindow(owner) is DesktopWindow window)
            body.Children.Add(new DeskGlass(window.Scene, outer, look, radius, 22));
        else
            outer.Background = DesktopLook.Frozen(look.Light ? Colors.White : Color.FromRgb(0x22, 0x23, 0x28));
        body.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(520, (Application.Current.MainWindow?.ActualHeight ?? 800) - 90), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        popup.Child = outer;
        open = popup;
        popup.Closed += (_, _) => { if (ReferenceEquals(open, popup)) open = null; };
        // ↑ ↓ choose a row, Enter does it, Esc closes. The card itself takes the keys: a see-through popup is a window of
        // its own, so while it is open the main window gets no key presses at all.
        void Move(KeyEventArgs e)
        {
            if (!popup.IsOpen) return;
            if (e.Key == Key.Escape)
            {
                popup.IsOpen = false;
                e.Handled = true;
                return;
            }
            if (rows.Count == 0) return;
            if (e.Key is Key.Down or Key.Right) { ChooseRow(keyed < 0 ? 0 : (keyed + 1) % rows.Count); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Left) { ChooseRow(keyed <= 0 ? rows.Count - 1 : keyed - 1); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Space && keyed >= 0 && keyed < rows.Count)
            {
                e.Handled = true;
                Item chosen = rows[keyed].Item;
                if (chosen.Run == null) return;
                popup.IsOpen = false;
                chosen.Run();
            }
        }
        outer.Focusable = true;
        outer.KeyDown += (_, e) => Move(e);
        popup.Opened += (_, _) =>
        {
            outer.Focus();
            Keyboard.Focus(outer);
        };
        // (and from the window too, for when the card hasn't taken the focus)
        if (Window.GetWindow(owner) is { } arrows)
        {
            KeyEventHandler move = (_, e) => Move(e);
            arrows.PreviewKeyDown += move;
            popup.Closed += (_, _) => arrows.PreviewKeyDown -= move;
        }
        popup.IsOpen = true;
    }
}
