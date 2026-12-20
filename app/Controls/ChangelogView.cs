using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls;

/// <summary>
/// "What's new": a card over everything with the notes of the versions since the last one used (or the latest ones,
/// from the settings). The changelog's Markdown drawn simply: sub-headings, bullets (nested), **bold**, *italic*, `code`.
/// Mouse and keyboard: the wheel, ↑ ↓ / Page Up/Down / Home / End, Esc or Enter (or a click outside) to close.
/// Controller (TV mode): HandleAction.
/// </summary>
public sealed class ChangelogView : Grid
{
    /// <summary>The colors and size it's drawn with (the TV mode's: bigger; the desktop mode's: its look).</summary>
    public sealed record Palette(Brush Card, Brush Text, Brush Secondary, Brush Dim, Brush Accent, Brush Divider, FontFamily Font, FontFamily TitleFont, double Scale, double Radius);

    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly StackPanel body = new();
    private readonly TextBlock title = new();
    private readonly TextBlock subtitle = new();
    private readonly TextBlock hint = new();
    private readonly Border closeButton = new() { Cursor = Cursors.Hand };
    private readonly TextBlock closeText = new();
    private Palette p = new(Brushes.Black, Brushes.White, Brushes.Gray, Brushes.Gray, Brushes.DodgerBlue, Brushes.Gray,
        new FontFamily("Segoe UI"), new FontFamily("Segoe UI"), 1, 16);

    public event Action? Closed;
    public bool IsOpen => Visibility == Visibility.Visible;

    public ChangelogView()
    {
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0));
        Focusable = true;
        FocusVisualStyle = null;
        // the wheel scrolls the notes (the window's own wheel handling, the volume, never gets it while this is open)
        PreviewMouseWheel += (_, e) =>
        {
            ScrollBy(-e.Delta * 0.8);
            e.Handled = true;
        };

        Grid inside = new();
        inside.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        inside.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        StackPanel head = new();
        head.Children.Add(title);
        head.Children.Add(subtitle);
        inside.Children.Add(head);

        scroll.Content = body;
        // fades at the top and the bottom of the list
        LinearGradientBrush mask = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.04));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.93));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
        scroll.OpacityMask = mask;
        Grid.SetRow(scroll, 1);
        inside.Children.Add(scroll);

        DockPanel foot = new() { LastChildFill = false };
        closeButton.Child = closeText;
        closeButton.MouseLeftButtonUp += (_, e) => { Close(); e.Handled = true; };
        DockPanel.SetDock(closeButton, Dock.Right);
        foot.Children.Add(closeButton);
        hint.VerticalAlignment = VerticalAlignment.Center;
        foot.Children.Add(hint);
        Grid.SetRow(foot, 2);
        inside.Children.Add(foot);

        card.Child = inside;
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;   // (a click on the card doesn't close it)
        Children.Add(card);
        MouseLeftButtonUp += (_, _) => Close();                // a click outside does

        PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Up: ScrollBy(-60); break;
                case Key.Down: ScrollBy(60); break;
                case Key.PageUp: ScrollBy(-scroll.ViewportHeight * 0.85); break;
                case Key.PageDown or Key.Space: ScrollBy(scroll.ViewportHeight * 0.85); break;
                case Key.Home: scroll.ScrollToTop(); break;
                case Key.End: scroll.ScrollToBottom(); break;
                case Key.Escape or Key.Enter or Key.Back: Close(); break;
                default: return;
            }
            e.Handled = true;
        };
        SizeChanged += (_, _) => Fit();
    }

    /// <summary>Shows the notes. <paramref name="heading"/>: "What's new"; <paramref name="sub"/>: "Version 2.13.0".</summary>
    public void Open(IReadOnlyList<ChangelogRelease> releases, string heading, string sub, string hintText, string closeLabel, Palette palette)
    {
        p = palette;
        double s = p.Scale;
        card.Background = p.Card;
        card.CornerRadius = new CornerRadius(p.Radius);
        card.Padding = new Thickness(34 * s, 28 * s, 34 * s, 22 * s);
        card.BorderBrush = p.Divider;
        card.BorderThickness = new Thickness(1);

        title.Text = heading;
        title.FontSize = 28 * s;
        title.FontWeight = FontWeights.SemiBold;
        title.FontFamily = p.TitleFont;
        title.Foreground = p.Text;
        subtitle.Text = sub;
        subtitle.FontSize = 14 * s;
        subtitle.FontFamily = p.Font;
        subtitle.Foreground = p.Accent;
        subtitle.Margin = new Thickness(0, 2 * s, 0, 14 * s);

        hint.Text = hintText;
        hint.FontSize = 12.5 * s;
        hint.FontFamily = p.Font;
        hint.Foreground = p.Dim;
        closeText.Text = closeLabel;
        closeText.FontSize = 14 * s;
        closeText.FontFamily = p.Font;
        closeText.FontWeight = FontWeights.SemiBold;
        closeText.Foreground = Brushes.White;
        closeButton.Background = p.Accent;
        closeButton.CornerRadius = new CornerRadius(18 * s);
        closeButton.Padding = new Thickness(22 * s, 7 * s, 22 * s, 8 * s);
        closeButton.Margin = new Thickness(0, 14 * s, 0, 0);
        hint.Margin = new Thickness(0, 14 * s, 0, 0);

        body.Children.Clear();
        bool first = true;
        foreach (ChangelogRelease r in releases)
        {
            AddRelease(r, first);
            first = false;
        }
        if (releases.Count == 0)
            body.Children.Add(new TextBlock { Text = "—", FontSize = 15 * s, Foreground = p.Dim, FontFamily = p.Font });

        scroll.ScrollToTop();
        Fit();
        Visibility = Visibility.Visible;
        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
        TranslateTransform rise = new(0, 18);
        card.RenderTransform = rise;
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Dispatcher.BeginInvoke(() => { Focus(); Keyboard.Focus(this); });
    }

    public void Close()
    {
        if (!IsOpen) return;
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => { if (Opacity < 0.05) Visibility = Visibility.Collapsed; };
        BeginAnimation(OpacityProperty, fade);
        Closed?.Invoke();
    }

    /// <summary>The controller and the remote (TV mode). True = taken.</summary>
    public bool HandleAction(InputAction action)
    {
        if (!IsOpen) return false;
        switch (action)
        {
            case InputAction.Up or InputAction.LyricsScrollUp: ScrollBy(-90); break;
            case InputAction.Down or InputAction.LyricsScrollDown: ScrollBy(90); break;
            case InputAction.Left or InputAction.PrevTrack or InputAction.SeekBack: ScrollBy(-scroll.ViewportHeight * 0.85); break;
            case InputAction.Right or InputAction.NextTrack or InputAction.SeekForward: ScrollBy(scroll.ViewportHeight * 0.85); break;
            case InputAction.Back or InputAction.Accept or InputAction.Menu or InputAction.OpenMainMenu: Close(); break;
        }
        return true;   // (modal: nothing else reacts while it's open)
    }

    /// <summary>The wheel, from the window that holds the card (whatever is over it, the wheel scrolls the notes).</summary>
    public void Wheel(int delta) => ScrollBy(-delta * 0.8);

    private void ScrollBy(double dy) => scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + dy));

    private void Fit()
    {
        double w = ActualWidth > 0 ? ActualWidth : 1200, h = ActualHeight > 0 ? ActualHeight : 800;
        card.Width = Math.Min(860 * p.Scale, w * 0.9);
        card.Height = Math.Min(h * 0.84, Math.Max(360, h - 80));
    }

    // ================================================================ the Markdown

    private void AddRelease(ChangelogRelease r, bool first)
    {
        double s = p.Scale;
        if (!first) body.Children.Add(new Border { Height = 1, Background = p.Divider, Margin = new Thickness(0, 18 * s, 0, 18 * s) });
        string heading = Regex.Replace(r.Heading, @"\s*\(unreleased\)", "", RegexOptions.IgnoreCase);
        body.Children.Add(new TextBlock
        {
            Text = heading, FontSize = 20 * s, FontWeight = FontWeights.SemiBold, FontFamily = p.TitleFont, Foreground = p.Text,
            Margin = new Thickness(0, 0, 0, 6 * s),
        });

        foreach (string raw in r.Lines)
        {
            string line = raw.TrimEnd();
            if (line.Trim().Length == 0) continue;
            int indent = line.Length - line.TrimStart().Length;
            string t = line.Trim();

            if (t.StartsWith("#", StringComparison.Ordinal))
            {
                body.Children.Add(Para(t.TrimStart('#').Trim(), 16.5 * s, p.Text, FontWeights.SemiBold, new Thickness(0, 12 * s, 0, 3 * s)));
                continue;
            }
            if (t.StartsWith("- ", StringComparison.Ordinal) || t.StartsWith("* ", StringComparison.Ordinal))
            {
                int level = Math.Min(3, indent / 2);
                body.Children.Add(Bullet(t[2..], level));
                continue;
            }
            // a line ending with ":" introduces a group ("Desktop mode:", "Android remote 2.1.0:")
            if (t.EndsWith(':') && t.Length < 90)
            {
                body.Children.Add(Para(t.TrimEnd(':'), 15.5 * s, p.Accent, FontWeights.SemiBold, new Thickness(0, 10 * s, 0, 3 * s)));
                continue;
            }
            body.Children.Add(Para(t, 14.5 * s, p.Secondary, FontWeights.Normal, new Thickness(0, 4 * s, 0, 4 * s)));
        }
    }

    private FrameworkElement Bullet(string text, int level)
    {
        double s = p.Scale;
        Grid row = new() { Margin = new Thickness(level * 20 * s, 3 * s, 0, 3 * s) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18 * s) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Border dot = new()
        {
            Width = (level == 0 ? 6 : 5) * s, Height = (level == 0 ? 6 : 5) * s, CornerRadius = new CornerRadius(3 * s),
            Background = level == 0 ? p.Accent : p.Dim, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2 * s, 8.5 * s, 0, 0),
        };
        row.Children.Add(dot);
        TextBlock block = Para(text, (level == 0 ? 14.5 : 14) * s, level == 0 ? p.Text : p.Secondary, FontWeights.Normal, new Thickness(0));
        Grid.SetColumn(block, 1);
        row.Children.Add(block);
        return row;
    }

    private TextBlock Para(string text, double size, Brush brush, FontWeight weight, Thickness margin)
    {
        TextBlock block = new()
        {
            FontSize = size, FontFamily = p.Font, Foreground = brush, FontWeight = weight, TextWrapping = TextWrapping.Wrap,
            Margin = margin, LineHeight = size * 1.42,
        };
        foreach (Inline inline in Inlines(text, brush)) block.Inlines.Add(inline);
        return block;
    }

    /// <summary>**bold**, *italic*, `code` and [text](link) (shown as its text).</summary>
    private IEnumerable<Inline> Inlines(string text, Brush brush)
    {
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]+\)", "$1");
        foreach (Match m in Regex.Matches(text, @"\*\*(.+?)\*\*|`([^`]+)`|(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])|([^*`]+|[*`])"))
        {
            if (m.Groups[1].Success) yield return new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold, Foreground = p.Text };
            else if (m.Groups[2].Success) yield return new Run(m.Groups[2].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), Foreground = p.Accent };
            else if (m.Groups[3].Success) yield return new Run(m.Groups[3].Value) { FontStyle = FontStyles.Italic };
            else yield return new Run(m.Groups[4].Value);
        }
    }
}
