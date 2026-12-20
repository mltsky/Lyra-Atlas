using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls;

/// <summary>
/// An album's booklet, over everything: one page at a time on a dark backdrop, fitting the screen (or the width, to read it
/// closely, scrolled), its number, and a strip of all the pages to jump to one. The pages are its booklet folder's pictures
/// and its PDFs' pages (Core/Booklets); the page shown and its neighbours are drawn ahead.
/// Mouse and keyboard (desktop mode): ← → / Page Up/Down / the wheel, Home and End, a click on either half, a double click
/// or Z for the width, T for the strip, Esc to close. Controller and remote (TV mode): HandleAction (left/right, up/down
/// for the width, Accept for the strip, Back).
/// </summary>
public sealed class BookletView : Grid
{
    private readonly Image page = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer pageScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    private readonly TextBlock title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock counter = new() { FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
    private readonly TextBlock status = new() { FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel strip = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 8, 16, 10) };
    private readonly ScrollViewer stripScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed, Focusable = false };
    private readonly Border top = new() { Padding = new Thickness(20, 12, 12, 12), VerticalAlignment = VerticalAlignment.Top };

    private List<BookletPage> pages = new();
    private readonly Dictionary<int, BitmapSource> drawn = new();
    private int index;
    private bool fitWidth;
    private int opening;
    private Brush accent = Brushes.White;

    public event Action? Closed;

    public bool IsOpen => Visibility == Visibility.Visible;

    public BookletView()
    {
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x08, 0x08, 0x0A));
        Focusable = true;
        FocusVisualStyle = null;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // the top: the album, the page's number, the buttons
        DockPanel bar = new();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        buttons.Children.Add(TopButton("⇔", "booklet.width", () => SetFitWidth(!fitWidth)));
        buttons.Children.Add(TopButton("▦", "booklet.pages", ToggleStrip));
        buttons.Children.Add(TopButton("✕", "booklet.close", Close));
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        DockPanel.SetDock(counter, Dock.Right);
        bar.Children.Add(counter);
        bar.Children.Add(title);
        top.Child = bar;
        Children.Add(top);

        // the page (fitting the screen, or the width and scrolled)
        Grid middle = new() { ClipToBounds = true };
        pageScroll.Content = page;
        middle.Children.Add(pageScroll);
        middle.Children.Add(status);
        Grid.SetRow(middle, 1);
        Children.Add(middle);
        middle.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { SetFitWidth(!fitWidth); e.Handled = true; return; }
            double x = e.GetPosition(middle).X;
            if (x < middle.ActualWidth * 0.35) Go(index - 1);
            else if (x > middle.ActualWidth * 0.65) Go(index + 1);
            e.Handled = true;
        };
        middle.PreviewMouseWheel += (_, e) =>
        {
            if (fitWidth && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                // reading closely: the wheel scrolls; at the page's end, the next page
                double before = pageScroll.VerticalOffset;
                pageScroll.ScrollToVerticalOffset(before - e.Delta);
                if (Math.Abs(pageScroll.VerticalOffset - before) < 0.5) Go(index + (e.Delta < 0 ? 1 : -1), fromEnd: e.Delta > 0);
            }
            else Go(index + (e.Delta < 0 ? 1 : -1));
            e.Handled = true;
        };

        // the pages' strip
        stripScroll.Content = strip;
        stripScroll.Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0));
        stripScroll.PreviewMouseWheel += (_, e) =>
        {
            stripScroll.ScrollToHorizontalOffset(stripScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        Grid.SetRow(stripScroll, 2);
        Children.Add(stripScroll);

        PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Left or Key.PageUp or Key.Back: Go(index - 1); break;
                case Key.Right or Key.PageDown or Key.Space: Go(index + 1); break;
                case Key.Home: Go(0); break;
                case Key.End: Go(pages.Count - 1); break;
                case Key.Z: SetFitWidth(!fitWidth); break;
                case Key.T: ToggleStrip(); break;
                case Key.Up when fitWidth: pageScroll.ScrollToVerticalOffset(pageScroll.VerticalOffset - 120); break;
                case Key.Down when fitWidth: pageScroll.ScrollToVerticalOffset(pageScroll.VerticalOffset + 120); break;
                case Key.Escape: Close(); break;
                default: return;
            }
            e.Handled = true;
        };
        SizeChanged += (_, _) => FitPage();
    }

    private Func<string, string> text = k => k;

    /// <summary>Opens a booklet: its files (pictures, PDFs), the album's name, the texts and the accent.</summary>
    public async void Open(string albumName, IReadOnlyList<string> files, Func<string, string> loc, Brush accentBrush)
    {
        text = loc;
        accent = accentBrush;
        int ticket = ++opening;
        title.Text = albumName;
        pages = new();
        drawn.Clear();
        strip.Children.Clear();
        stripDrawn = false;
        index = 0;
        page.Source = null;
        status.Text = loc("booklet.opening");
        counter.Text = "";
        foreach (Border b in ((Panel)((DockPanel)top.Child).Children[0]).Children.OfType<Border>())
            if (b.ToolTip is string key && key.StartsWith("booklet.", StringComparison.Ordinal)) b.ToolTip = loc(key);
        Visibility = Visibility.Visible;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        Focus();
        Keyboard.Focus(this);
        List<BookletPage> found = await Booklets.PagesAsync(files);
        if (ticket != opening) return;
        pages = found;
        if (pages.Count == 0)
        {
            status.Text = loc("booklet.empty");
            return;
        }
        status.Text = "";
        BuildStrip();
        await Show(0);
    }

    public void Close()
    {
        if (!IsOpen) return;
        opening++;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(160));
        away.Completed += (_, _) =>
        {
            Visibility = Visibility.Collapsed;
            page.Source = null;
            drawn.Clear();
            strip.Children.Clear();
        };
        BeginAnimation(OpacityProperty, away);
        Closed?.Invoke();
    }

    /// <summary>A controller's or remote's action (TV mode): true when the booklet used it.</summary>
    public bool HandleAction(InputAction action)
    {
        if (!IsOpen) return false;
        switch (action)
        {
            case InputAction.Left or InputAction.PrevTrack: Go(index - 1); return true;
            case InputAction.Right or InputAction.NextTrack: Go(index + 1); return true;
            case InputAction.Up:
                if (fitWidth) pageScroll.ScrollToVerticalOffset(pageScroll.VerticalOffset - 160);
                else SetFitWidth(true);
                return true;
            case InputAction.Down:
                if (fitWidth && pageScroll.VerticalOffset < pageScroll.ScrollableHeight - 1) pageScroll.ScrollToVerticalOffset(pageScroll.VerticalOffset + 160);
                else if (fitWidth) SetFitWidth(false);
                return true;
            case InputAction.Accept: ToggleStrip(); return true;
            case InputAction.Back: Close(); return true;
        }
        return true;   // (the rest waits while the booklet is open)
    }

    // ================================================================ pages

    private async void Go(int to, bool fromEnd = false)
    {
        if (pages.Count == 0) return;
        to = Math.Clamp(to, 0, pages.Count - 1);
        if (to == index && page.Source != null) return;
        await Show(to, fromEnd);
    }

    private async Task Show(int to, bool fromEnd = false)
    {
        index = to;
        counter.Text = $"{index + 1} / {pages.Count}";
        MarkStrip();
        BitmapSource? image = await Draw(index);
        if (index != to) return;
        page.Source = image;
        status.Text = image == null ? text("booklet.unreadable") : "";
        FitPage();
        pageScroll.ScrollToVerticalOffset(fromEnd ? double.MaxValue : 0);
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(180)));
        // the neighbours ahead (and only a few pages kept)
        _ = Draw(index + 1);
        _ = Draw(index - 1);
        foreach (int far in drawn.Keys.Where(k => Math.Abs(k - index) > 3).ToList()) drawn.Remove(far);
    }

    private async Task<BitmapSource?> Draw(int at)
    {
        if (at < 0 || at >= pages.Count) return null;
        if (drawn.TryGetValue(at, out BitmapSource? known)) return known;
        double dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        int width = (int)Math.Min(2600, Math.Max(800, ActualWidth * dpi));
        BitmapSource? image = await Booklets.RenderAsync(pages[at], width);
        if (image != null) drawn[at] = image;
        return image;
    }

    private void SetFitWidth(bool on)
    {
        fitWidth = on;
        pageScroll.VerticalScrollBarVisibility = on ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        FitPage();
        pageScroll.ScrollToVerticalOffset(0);
    }

    private void FitPage()
    {
        if (fitWidth)
        {
            page.Width = Math.Max(100, pageScroll.ActualWidth - 40);
            page.MaxWidth = double.PositiveInfinity;
            page.Height = double.NaN;
            page.Stretch = Stretch.Uniform;
            page.VerticalAlignment = VerticalAlignment.Top;
        }
        else
        {
            page.Width = double.NaN;
            page.Height = Math.Max(100, pageScroll.ActualHeight - 24);
            page.MaxWidth = Math.Max(100, pageScroll.ActualWidth - 40);
            page.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    // ================================================================ the strip

    private void ToggleStrip()
    {
        stripScroll.Visibility = stripScroll.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (stripScroll.Visibility == Visibility.Visible) DrawStrip();
    }

    private void BuildStrip()
    {
        strip.Children.Clear();
        for (int i = 0; i < pages.Count; i++)
        {
            int at = i;
            Border thumb = new()
            {
                Width = 74, Height = 96, Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                Child = new TextBlock { Text = (i + 1).ToString(), Foreground = Brushes.White, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) },
            };
            thumb.MouseLeftButtonUp += (_, e) => { e.Handled = true; Go(at); };
            strip.Children.Add(thumb);
        }
        MarkStrip();
    }

    private bool stripDrawn;

    /// <summary>The strip's small pictures, drawn when it's first shown (one after another).</summary>
    private async void DrawStrip()
    {
        if (stripDrawn) return;
        stripDrawn = true;
        int ticket = opening;
        for (int i = 0; i < pages.Count && i < strip.Children.Count; i++)
        {
            if (ticket != opening) return;
            BitmapSource? small = await Booklets.RenderAsync(pages[i], 160);
            if (small != null && strip.Children[i] is Border b) b.Background = new ImageBrush(small) { Stretch = Stretch.Uniform };
        }
    }

    private void MarkStrip()
    {
        for (int i = 0; i < strip.Children.Count; i++)
            if (strip.Children[i] is Border b) b.BorderBrush = i == index ? accent : Brushes.Transparent;
        if (index < strip.Children.Count && strip.Children[index] is FrameworkElement on && stripScroll.Visibility == Visibility.Visible)
            on.BringIntoView();
    }

    private static Border TopButton(string glyph, string tooltipKey, Action run)
    {
        Border b = new()
        {
            Width = 38, Height = 34, CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = tooltipKey,
            Child = new TextBlock { Text = glyph, FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);   // (the top of the window is the title bar: without this its clicks drag the window)
        return b;
    }
}
