using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls;

/// <summary>
/// What the app is doing with your files, while it does it: a small card at the bottom of the window with what's moving
/// (the file and where to), a progress bar, and — once it's over — what happened (how many moved, which failed and why).
/// It stays until closed when something failed; otherwise it goes by itself a few seconds after.
/// </summary>
public sealed class ActivityCard : Border
{
    private readonly TextBlock title = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock line = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock where = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border track = new() { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border fill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly StackPanel problems = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly System.Windows.Threading.DispatcherTimer away = new() { Interval = TimeSpan.FromSeconds(7) };
    private double share;

    public ActivityCard()
    {
        Width = 340;
        Padding = new Thickness(14, 11, 12, 12);
        CornerRadius = new CornerRadius(12);
        Background = new SolidColorBrush(Color.FromArgb(0xEC, 0x16, 0x17, 0x1C));
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        BorderThickness = new Thickness(1);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 18, 96);
        Visibility = Visibility.Collapsed;
        Panel.SetZIndex(this, 950);

        Grid head = new();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(title);
        TextBlock close = new() { Text = "✕", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255)), Cursor = Cursors.Hand, Margin = new Thickness(10, 0, 0, 0) };
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; Hide(); };
        Grid.SetColumn(close, 1);
        head.Children.Add(close);

        Grid bar = new();
        bar.Children.Add(track);
        fill.Margin = track.Margin;
        bar.Children.Add(fill);

        StackPanel inside = new();
        inside.Children.Add(head);
        inside.Children.Add(line);
        inside.Children.Add(where);
        inside.Children.Add(bar);
        inside.Children.Add(problems);
        Child = inside;
        SizeChanged += (_, _) => fill.Width = Math.Max(0, track.ActualWidth * share);
        away.Tick += (_, _) => { away.Stop(); Hide(); };
    }

    /// <summary>Its color (the accent: the progress bar).</summary>
    public void SetAccent(Color accent) => fill.Background = new SolidColorBrush(accent);

    /// <summary>Something started: its name and how many files.</summary>
    public void Start(string what, string detail)
    {
        away.Stop();
        away.Interval = TimeSpan.FromSeconds(7);
        title.Text = what;
        line.Text = detail;
        where.Text = "";
        where.Visibility = Visibility.Collapsed;
        problems.Children.Clear();
        SetShare(0, animate: false);
        track.Visibility = Visibility.Visible;
        Show();
    }

    /// <summary>One more file: which, and where it goes.</summary>
    public void Progress(int done, int total, string file, string to, string counter)
    {
        if (Visibility != Visibility.Visible) Show();
        line.Text = file.Length > 0 ? file : counter;
        where.Text = to.Length > 0 ? "→ " + to : "";
        where.Visibility = to.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        title.ToolTip = counter;
        SetShare(total > 0 ? (double)done / total : 0, animate: true);
    }

    /// <summary>It's over: what happened; the failures (file and why) under it, and then it stays until closed.</summary>
    public void Done(string summary, IReadOnlyList<(string File, string Why)> failed)
    {
        if (Visibility != Visibility.Visible) Show();
        SetShare(1, animate: true);
        title.Text = summary;
        line.Text = "";
        where.Visibility = Visibility.Collapsed;
        problems.Children.Clear();
        foreach ((string file, string why) in failed.Take(8))
            problems.Children.Add(new TextBlock
            {
                Text = "⚠  " + file + " — " + why, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x80)),
            });
        if (failed.Count == 0) away.Start();
    }

    /// <summary>A button under the summary (Undo): it stays a little longer, for the click.</summary>
    public void Offer(string label, Action run)
    {
        TextBlock button = new()
        {
            Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand, Margin = new Thickness(0, 8, 0, 0),
            Foreground = fill.Background is SolidColorBrush b ? b : Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
        };
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Hide();
            run();
        };
        problems.Children.Add(button);
        away.Stop();
        away.Interval = TimeSpan.FromSeconds(12);
        away.Start();
    }

    private void SetShare(double value, bool animate)
    {
        share = Math.Clamp(value, 0, 1);
        double width = Math.Max(0, track.ActualWidth * share);
        fill.BeginAnimation(WidthProperty, animate ? new DoubleAnimation(width, TimeSpan.FromMilliseconds(180)) : null);
        if (!animate) fill.Width = width;
    }

    private void Show()
    {
        Visibility = Visibility.Visible;
        TranslateTransform move = new(0, 16);
        RenderTransform = move;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void Hide()
    {
        away.Stop();
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) => { if (Opacity < 0.05) Visibility = Visibility.Collapsed; };
        BeginAnimation(OpacityProperty, fade);
    }
}
