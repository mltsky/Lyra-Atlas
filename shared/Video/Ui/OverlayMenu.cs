using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcVideo.Ui;

/// <summary>
/// A simple list menu for controller, keyboard and mouse: ↑↓ move, A chooses, ←/→ change a value, B goes back a level.
/// Used inside the video player (where the app's own popups cannot be drawn over the video) and by Media Center.
/// </summary>
public sealed class OverlayMenu : Grid
{
    private sealed class Level
    {
        public string Title = "";
        public IReadOnlyList<MenuEntry> Items = Array.Empty<MenuEntry>();
        public int Selected;
    }

    private readonly Stack<Level> stack = new();
    private readonly StackPanel content;
    private readonly Grid layers = new();
    private FrameworkElement? backdrop;

    /// <summary>Something drawn behind the card in place of its tint (the desktop mode's frosted glass); null: the tint.</summary>
    public void SetBackdrop(FrameworkElement? glass)
    {
        if (backdrop != null) layers.Children.Remove(backdrop);
        backdrop = glass;
        if (glass != null) layers.Children.Insert(0, glass);
        tint.Visibility = glass == null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The card itself (for a backdrop that needs its place).</summary>
    public FrameworkElement Card => panel;
    // the same card as the app's menus: measured for a 1280×720 screen and scaled to the window (like the rest of the app)
    private readonly Border panel = new() { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), MinWidth = 520, MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border tint = new();
    private readonly TextBlock heading = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border headingRule = new() { Height = 1, Margin = new Thickness(0, 0, 0, 10) };
    private readonly StackPanel rows = new();
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 480 };
    private readonly ScaleTransform zoom = new(1, 1);
    private readonly ScaleTransform pop = new(1, 1);
    private readonly List<Border> rowViews = new();
    private VideoStyle style = new();

    public bool IsOpen => stack.Count > 0;

    public event Action? Closed;

    /// <summary>The menu came on screen (it was closed).</summary>
    public event Action? Opened;

    private bool compact;

    /// <summary>Small, like a desktop app's menu (the desktop mode's Videos tab): no dimmed backdrop, not scaled to the
    /// window, smaller text, at the bottom right (over the controls).</summary>
    public bool Compact
    {
        get => compact;
        set
        {
            if (compact == value) return;
            compact = value;
            Background = value ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0));
            panel.MinWidth = value ? 300 : 520;
            panel.MaxWidth = value ? 460 : 780;
            panel.HorizontalAlignment = value ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            panel.VerticalAlignment = value ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            panel.Margin = value ? new Thickness(0, 0, 22, 96) : new Thickness(0);
            content.Margin = value ? new Thickness(10, 10, 10, 10) : new Thickness(30, 24, 30, 26);
            heading.FontSize = value ? 12.5 : 16;
            heading.Margin = value ? new Thickness(8, 2, 0, 4) : new Thickness(4, 0, 0, 6);
            headingRule.Margin = value ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 0, 10);
            scroll.MaxHeight = value ? 460 : 480;
            if (value) zoom.ScaleX = zoom.ScaleY = 1;
            if (IsOpen) Render();
        }
    }

    private double Fs => compact ? 0.66 : 1;

    /// <summary>Right = a side panel (in the player); Center = in the middle of the screen.</summary>
    public HorizontalAlignment Side { get; set; } = HorizontalAlignment.Center;

    /// <summary>A compact menu's place: its margin from the bottom right (set after Compact).</summary>
    public void PlaceCompact(Thickness margin) => panel.Margin = margin;

    public OverlayMenu()
    {
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0));   // the app's dimmed backdrop behind menus
        content = new StackPanel { Margin = new Thickness(30, 24, 30, 26) };
        content.Children.Add(heading);
        content.Children.Add(headingRule);
        scroll.Content = rows;
        content.Children.Add(scroll);
        layers.Children.Add(tint);
        layers.Children.Add(content);
        panel.Child = layers;
        panel.LayoutTransform = zoom;
        panel.RenderTransformOrigin = new Point(0.5, 0.5);
        panel.RenderTransform = pop;
        Children.Add(panel);
        SizeChanged += (_, _) =>
        {
            double k = compact ? 1 : Math.Max(0.5, ActualHeight / 720.0);
            zoom.ScaleX = zoom.ScaleY = k;
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == this) Back();   // a click outside the panel closes
        };
    }

    public void SetStyle(VideoStyle s)
    {
        style = s;
        Color fill = s.Panel;
        tint.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(s.CardOpacity, 0.2, 1) * 255), fill.R, fill.G, fill.B));
        panel.Background = Brushes.Transparent;
        panel.BorderBrush = new SolidColorBrush(s.PanelStroke);
        panel.CornerRadius = new CornerRadius(s.PanelRadius);
        tint.CornerRadius = new CornerRadius(Math.Max(0, s.PanelRadius - 1));
        heading.FontFamily = s.Font;
        heading.Foreground = s.AccentBrush;
        headingRule.Background = s.Text is SolidColorBrush t ? new SolidColorBrush(Color.FromArgb(0x55, t.Color.R, t.Color.G, t.Color.B)) : s.Dim;
        if (IsOpen) Render();
    }

    /// <summary>Opens the menu, or (when it is already open) opens a sub-level that B returns from.</summary>
    public void Show(string title, IReadOnlyList<MenuEntry> items, int selected = 0)
    {
        bool wasOpen = IsOpen;
        stack.Push(new Level { Title = title, Items = items, Selected = Math.Clamp(selected, 0, Math.Max(0, items.Count - 1)) });
        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        Render();
        if (!wasOpen)
        {
            // the entrance: a fade (every change of view in the player is a fade)
            closing++;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            Opened?.Invoke();
        }
    }

    /// <summary>Replaces the rows of the current level (a value changed, a list finished loading).</summary>
    public void Replace(IReadOnlyList<MenuEntry> items, string? title = null)
    {
        if (!IsOpen) return;
        Level level = stack.Peek();
        level.Items = items;
        if (title != null) level.Title = title;
        level.Selected = Math.Clamp(level.Selected, 0, Math.Max(0, items.Count - 1));
        Render();
    }

    public void Close()
    {
        if (!IsOpen) return;
        stack.Clear();
        IsHitTestVisible = false;   // (fading out: clicks go through)
        Closed?.Invoke();
        // fades out, then goes away (unless it was opened again meanwhile)
        int mine = ++closing;
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { if (mine == closing && !IsOpen) Visibility = Visibility.Collapsed; };
        BeginAnimation(OpacityProperty, fade);
    }

    private int closing;

    private void Back()
    {
        if (stack.Count <= 1)
        {
            Close();
            return;
        }
        stack.Pop();
        Render();
    }

    private readonly List<(TextBlock Label, TextBlock? Value, TextBlock? Detail, TextBlock Check)> rowTexts = new();

    private void Render()
    {
        Level level = stack.Peek();
        heading.Text = style.HeaderUppercase ? level.Title.ToUpperInvariant() : level.Title;
        heading.Visibility = headingRule.Visibility = level.Title.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        rows.Children.Clear();
        rowViews.Clear();
        rowTexts.Clear();
        for (int i = 0; i < level.Items.Count; i++)
        {
            MenuEntry e = level.Items[i];
            Grid g = new();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock check = new() { Text = e.Selected ? "✓" : "", FontSize = 18 * Fs, FontFamily = style.Font, Foreground = style.AccentBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, e.Selected ? 10 : 0, 0) };
            g.Children.Add(check);
            StackPanel texts = new() { VerticalAlignment = VerticalAlignment.Center };
            TextBlock label = new() { Text = e.Label, FontSize = 20 * Fs, FontFamily = style.Font, TextTrimming = TextTrimming.CharacterEllipsis };
            texts.Children.Add(label);
            TextBlock? detail = null;
            if (!string.IsNullOrEmpty(e.Detail))
            {
                detail = new TextBlock { Text = e.Detail, FontSize = 14 * Fs + (compact ? 1.5 : 0), FontFamily = style.Font, Foreground = style.Secondary, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
                texts.Children.Add(detail);
            }
            Grid.SetColumn(texts, 1);
            g.Children.Add(texts);
            TextBlock? valueText = null;
            if (e.Value != null)
            {
                string value = "";
                try { value = e.Value(); } catch { /* ignore */ }
                valueText = new TextBlock { Text = value, FontSize = 20 * Fs, FontFamily = style.Font, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(compact ? 20 : 36, 0, 0, 0) };
                Grid.SetColumn(valueText, 2);
                g.Children.Add(valueText);
            }
            Border row = new()
            {
                Child = g,
                Padding = compact ? new Thickness(10, 5, 10, 5) : new Thickness(16, 9, 16, 9),
                Margin = new Thickness(0, 0, 0, compact ? 1 : 2),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Cursor = Cursors.Hand,
            };
            int index = i;
            row.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                level.Selected = index;
                Highlight();
                Activate();
            };
            row.MouseMove += (_, _) =>
            {
                if (level.Selected == index) return;
                level.Selected = index;
                Highlight();
            };
            rowViews.Add(row);
            rowTexts.Add((label, valueText, detail, check));
            rows.Children.Add(row);
        }
        if (level.Items.Count == 0)
            rows.Children.Add(new TextBlock { Text = VideoText.T("vid.empty", "Nothing here"), FontSize = 20 * Fs, FontFamily = style.Font, Foreground = style.Secondary, Margin = new Thickness(16, 6, 16, 6) });
        Highlight();
    }

    /// <summary>The chosen row: the app's highlight; the text brighter and the value in the accent color, like its menus.</summary>
    private void Highlight()
    {
        if (!IsOpen) return;
        Level level = stack.Peek();
        for (int i = 0; i < rowViews.Count; i++)
        {
            bool on = i == level.Selected;
            (TextBlock label, TextBlock? value, _, _) = rowTexts[i];
            label.Foreground = on ? style.Text : style.Secondary;
            if (value != null) value.Foreground = on ? style.AccentBrush : style.Secondary;
            if (style.Mark != null) style.Mark(rowViews[i], on);
            else
            {
                rowViews[i].Background = on ? style.Highlight : Brushes.Transparent;
                rowViews[i].BorderBrush = on ? style.AccentBrush : Brushes.Transparent;
                rowViews[i].CornerRadius = new CornerRadius(style.RowRadius);
            }
        }
        if (level.Selected < rowViews.Count) rowViews[level.Selected].BringIntoView();
    }

    private void Activate()
    {
        if (!IsOpen) return;
        Level level = stack.Peek();
        if (level.Selected >= level.Items.Count) return;
        MenuEntry e = level.Items[level.Selected];
        if (e.Activate == null)
        {
            if (e.Change != null) Change(1);
            return;
        }
        int depth = stack.Count;
        try { e.Activate(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        if (!IsOpen) return;
        if (stack.Count > depth) return;            // opened a sub-level
        if (e.KeepOpen) Render();
        else Close();
    }

    private void Change(int delta)
    {
        Level level = stack.Peek();
        if (level.Selected >= level.Items.Count) return;
        MenuEntry e = level.Items[level.Selected];
        if (e.Change == null) return;
        try { e.Change(delta); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        if (IsOpen) Render();
    }

    /// <summary>True when the command was used (always, while open: the menu is modal).</summary>
    public bool Handle(VCmd cmd)
    {
        if (!IsOpen) return false;
        Level level = stack.Peek();
        int count = level.Items.Count;
        switch (cmd)
        {
            case VCmd.Up:
                if (count > 0) level.Selected = (level.Selected - 1 + count) % count;
                Highlight();
                break;
            case VCmd.Down:
                if (count > 0) level.Selected = (level.Selected + 1) % count;
                Highlight();
                break;
            case VCmd.PageUp:
                level.Selected = Math.Max(0, level.Selected - 8);
                Highlight();
                break;
            case VCmd.PageDown:
                level.Selected = Math.Min(Math.Max(0, count - 1), level.Selected + 8);
                Highlight();
                break;
            case VCmd.Left: Change(-1); break;
            case VCmd.Right: Change(1); break;
            case VCmd.Accept: Activate(); break;
            case VCmd.Back:
            case VCmd.Options:
                Back();
                break;
        }
        return true;
    }
}
