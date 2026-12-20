using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// A floating card with a heading and whatever its builder puts in it: the artist panel and the listening stats use it.
/// Dragged by its heading (left where it was put), closed by Escape, the button or a click outside.
/// </summary>
public sealed class DesktopInfoPanel : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private readonly string spotKey;
    private DesktopLook look;
    private readonly Border card;
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(26, 20, 6, 20) };
    private readonly StackPanel body = new() { Margin = new Thickness(0, 0, 18, 0) };
    private DeskFloat? floating;

    public DesktopInfoPanel(IDesktopHost host, DesktopLook look, Visual scene, string spotKey, double width)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        this.spotKey = spotKey;
        card = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = width };
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this) Close(); };
        scroll.Content = body;
        cardBody.Children.Add(scroll);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => { card.MaxHeight = Math.Max(380, ActualHeight * 0.9); card.MaxWidth = Math.Max(520, ActualWidth * 0.96); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;
    public IDesktopHost Host => host;
    public DesktopLook Look => look;

    /// <summary>Shows the card with the heading and what build puts in the body (it can fill things in later, as answers arrive).</summary>
    public void Open(DesktopLook current, string title, Action<StackPanel> build)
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

        body.Children.Clear();
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 8) };
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: host.Loc["desktop.close"]);
        close.Click += Close;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        body.Children.Add(head);
        floating ??= DeskFloat.Make(this, card, host.Config, spotKey);
        floating.DragBy(head);
        build(body);

        bool wasOpen = IsOpen;
        if (!wasOpen)
        {
            Visibility = Visibility.Visible;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            TranslateTransform rise = new(0, 18);
            card.RenderTransform = rise;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        }
        else card.BeginAnimation(OpacityProperty, new DoubleAnimation(card.Opacity, 1, Motion.DeskMs(120)));
        Focus();
    }

    public void Close()
    {
        if (!IsOpen) return;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) => { if (card.Opacity < 0.05) Visibility = Visibility.Collapsed; };
        card.BeginAnimation(OpacityProperty, away);
    }

    // ---- what the builders put in it

    public TextBlock Heading(string text) => new()
    {
        Text = look.Tab(text), FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 16, 0, 8),
    };

    public TextBlock Text(string text, double size, Brush brush, Thickness margin) => new()
    {
        Text = text, FontSize = size, FontFamily = look.Font, Foreground = brush, TextWrapping = TextWrapping.Wrap, Margin = margin,
    };

    public Border Button(string text, Action run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 2, 8, 2), Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock { Text = text, FontSize = 12.5, FontFamily = look.Font, Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }

    /// <summary>A line with a name at the left and a value at the right (a count, a time).</summary>
    public DockPanel Line(string name, string value, double nameWidth = 0)
    {
        DockPanel row = new() { Margin = new Thickness(0, 3, 0, 3) };
        TextBlock right = new() { Text = value, FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock { Text = name, FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }
}
