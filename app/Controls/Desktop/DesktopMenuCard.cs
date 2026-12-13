using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The TV mode's menus and text boxes, shown in the desktop window (settings from More, tools, add-ons...): a frosted
/// card with the menu's rows — a click runs a row (or changes its value; a right-click goes back a value), ‹ › change
/// values, Esc goes back — or a box to type in. Nothing switches to TV mode for them.
/// </summary>
public sealed class DesktopMenuCard : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 600 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly StackPanel content = new() { Margin = new Thickness(24, 18, 8, 18) };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly StackPanel list = new() { Margin = new Thickness(0, 0, 14, 0) };
    private IReadOnlyList<PopupItem> items = Array.Empty<PopupItem>();
    private readonly List<(PopupItem Item, TextBlock? Value)> shown = new();
    private Action? cancelText;

    /// <summary>It closed (the settings show their new values).</summary>
    public event Action? Closed;

    public DesktopMenuCard(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
        Focusable = true;
        FocusVisualStyle = null;
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == this) Cancel();
        };
        scroll.Content = list;
        cardBody.Children.Add(content);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => scroll.MaxHeight = Math.Max(200, ActualHeight * 0.75);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Cancel();
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>A row's action is running (if it needs a TV screen, the app goes to TV mode for it).</summary>
    public bool Running { get; private set; }

    private void During(Action run)
    {
        Running = true;
        try { run(); }
        finally { Running = false; }
    }

    private void Frame(DesktopLook current, string title)
    {
        look = current;
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);
        content.Children.Clear();
        if (title.Length > 0)
            content.Children.Add(new TextBlock
            {
                Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush,
                Margin = new Thickness(0, 0, 16, 12), TextTrimming = TextTrimming.CharacterEllipsis,
            });
        if (!IsOpen)
        {
            Visibility = Visibility.Visible;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            TranslateTransform rise = new(0, 14);
            card.RenderTransform = rise;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
    }

    // ---------------------------------------------------------------- a menu

    // the menus this one was opened from (a row that opened another menu without a "back" row): Esc goes back to them
    private readonly Stack<(string Title, IReadOnlyList<PopupItem> Items, int Selected)> parents = new();
    private string currentTitle = "";

    public void ShowList(DesktopLook current, string title, IReadOnlyList<PopupItem> newItems, int selected)
    {
        cancelText = null;
        items = newItems;
        currentTitle = title;
        Frame(current, title);
        list.Children.Clear();
        shown.Clear();
        FrameworkElement? first = null;
        for (int i = 0; i < items.Count; i++)
        {
            FrameworkElement row = Row(items[i]);
            list.Children.Add(row);
            if (i == selected) first = row;
        }
        content.Children.Add(scroll);
        scroll.ScrollToTop();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            first?.BringIntoView();
            Focus();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private FrameworkElement Row(PopupItem item)
    {
        bool acts = item.Activate != null || item.Change != null;
        Border box = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(8)), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 0, 2),
            Background = Brushes.Transparent, Cursor = acts ? Cursors.Hand : Cursors.Arrow,
        };
        DockPanel row = new();
        TextBlock? value = null;
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string valueText = Read(item);
        if (item.Change != null)
        {
            right.Children.Add(Arrow("‹", () => { item.Change!(-1); Repaint(); }));
            value = new TextBlock { Text = valueText, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center, MinWidth = 40, TextAlignment = TextAlignment.Center, Margin = new Thickness(6, 0, 6, 0), MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
            right.Children.Add(value);
            right.Children.Add(Arrow("›", () => { item.Change!(1); Repaint(); }));
        }
        else if (valueText.Length > 0 || item.Value != null)
        {
            value = new TextBlock { Text = valueText, FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis };
            right.Children.Add(value);
        }
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock
        {
            Text = item.Label, FontSize = 14, FontFamily = look.Font, VerticalAlignment = VerticalAlignment.Center,
            Foreground = acts ? look.TextBrush : look.DimBrush, FontStyle = item.IsBack ? FontStyles.Italic : FontStyles.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 14, 0),
        });
        box.Child = row;
        if (acts)
        {
            box.MouseEnter += (_, _) => box.Background = look.HoverBrush;
            box.MouseLeave += (_, _) => box.Background = Brushes.Transparent;
            box.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Run(item);
            };
            box.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (item.Change == null) return;
                item.Change(-1);
                Repaint();
            };
        }
        shown.Add((item, value));
        return box;
    }

    private Border Arrow(string text, Action run)
    {
        Border b = new()
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = look.HoverBrush, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = text, FontSize = 15, FontFamily = look.Font, Foreground = look.TextBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) },
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }

    private static string Read(PopupItem item)
    {
        try
        {
            if (item.ValueStars != null) return (item.ValueStars() / 2.0).ToString("0.#") + " ★";
            return item.Value?.Invoke() ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>A row run as the TV menu runs it: closed first (its action may open another menu), unless it keeps it open.</summary>
    private void Run(PopupItem item)
    {
        if (item.Activate != null)
        {
            if (!item.KeepOpen)
            {
                (string Title, IReadOnlyList<PopupItem> Items, int Selected) from = (currentTitle, items, Math.Max(0, items.ToList().IndexOf(item)));
                HideNow();
                During(item.Activate);
                if (!IsOpen)
                {
                    parents.Clear();
                    Closed?.Invoke();   // (unless the row opened another menu here)
                }
                else if (!item.IsBack && cancelText == null && currentTitle != from.Title && !items.Any(i => i.IsBack)) parents.Push(from);
                return;
            }
            During(item.Activate);
        }
        else if (item.Change != null) During(() => item.Change!(1));
        Repaint();
    }

    /// <summary>The values as they are now (after a change).</summary>
    private void Repaint()
    {
        foreach ((PopupItem item, TextBlock? value) in shown)
            if (value != null) value.Text = Read(item);
    }

    // ---------------------------------------------------------------- a box to type in

    public void ShowText(DesktopLook current, string title, string initial, Action<string> accept, Action<string>? changed, Action? cancel)
    {
        Frame(current, title);
        cancelText = cancel;
        TextBox box = new()
        {
            Text = initial, FontSize = 14.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 6, 8, 6), MinWidth = 400,
        };
        if (changed != null) box.TextChanged += (_, _) => changed(box.Text);
        content.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(7)), Background = look.HoverBrush, Child = box, Margin = new Thickness(0, 0, 16, 12) });
        WrapPanel buttons = new();
        void Accept()
        {
            cancelText = null;
            HideNow();
            During(() => accept(box.Text));
            if (!IsOpen) Closed?.Invoke();
        }
        buttons.Children.Add(Button(host.Loc["eq.save"], Accept, main: true));
        buttons.Children.Add(Button(host.Loc["tags.cancel"], Cancel));
        content.Children.Add(buttons);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Accept();
        };
        Dispatcher.BeginInvoke(new Action(() => { box.Focus(); box.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private Border Button(string text, Action run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(14, 5, 14, 6), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }

    // ---------------------------------------------------------------- closing

    /// <summary>Esc or a click outside: a menu goes back (its "back" row) or closes; a text box is cancelled.</summary>
    public void Cancel()
    {
        if (cancelText != null)
        {
            Action run = cancelText;
            cancelText = null;
            HideNow();
            During(run);
            if (!IsOpen) Closed?.Invoke();
            return;
        }
        if (items.FirstOrDefault(i => i.IsBack && i.Activate != null) is { } back)
        {
            Run(back);
            return;
        }
        // (a submenu without a "back" row: the menu it came from)
        if (parents.Count > 0)
        {
            var up = parents.Pop();
            ShowList(look, up.Title, up.Items, up.Selected);
            return;
        }
        Close();
    }

    public void Close()
    {
        parents.Clear();
        if (!IsOpen) return;
        HideNow();
        Closed?.Invoke();
    }

    private void HideNow()
    {
        Visibility = Visibility.Collapsed;
        items = Array.Empty<PopupItem>();
    }
}
