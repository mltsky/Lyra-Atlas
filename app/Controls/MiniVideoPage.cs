using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// The mini player as a small floating video: the window takes the video's shape and shows only the picture (the player's
/// own, lent here). The title, progress and buttons fade in over the picture while the mouse is on it, or for a moment after
/// a button on the controller or keyboard, and fade out again.
/// Drag the picture to move the window · click: pause · double click: full screen.
/// A / play: pause · ← → 10 s · ↑ ↓ volume · LB RB chapters · X (options): full screen · B: the mini player's menu.
/// </summary>
public sealed class MiniVideoPage : MiniPage
{
    private readonly Border videoBox = new() { Background = Brushes.Black, Cursor = Cursors.Hand };
    private readonly Grid overlay = new() { Opacity = 0, IsHitTestVisible = false };
    private readonly TextBlock titleText = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock subText = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
    private readonly Border progressTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border progressFill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
    private readonly Border progressHit = new() { Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock timeText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock emptyText = new() { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, Opacity = 0.7 };
    private readonly List<Border> buttons = new();
    private readonly DispatcherTimer hideTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
    private UiIcon playIcon = null!;
    private DateTime lastClick = DateTime.MinValue;
    private Point pressAt;
    private bool pressed, dragged, mouseInside, shown;

    public override string TitleKey => AppMode.Movies ? "mini.m_now_watching" : "mini.video_title";

    public MiniVideoPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        // the picture fills the whole window (the window has the video's shape)
        Children.Add(videoBox);
        Children.Add(emptyText);

        // drag the picture to move the window; a click pauses, a double click goes full screen
        videoBox.MouseLeftButtonDown += (_, e) =>
        {
            pressed = true;
            dragged = false;
            pressAt = e.GetPosition(this);
        };
        videoBox.MouseMove += (_, e) =>
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            Vector moved = e.GetPosition(this) - pressAt;
            if (Math.Abs(moved.X) < 5 && Math.Abs(moved.Y) < 5) return;
            dragged = true;
            pressed = false;
            Host.DragMiniWindow();
        };
        videoBox.MouseLeftButtonUp += (_, _) =>
        {
            if (!pressed || dragged) { pressed = false; return; }
            pressed = false;
            if ((DateTime.Now - lastClick).TotalMilliseconds < 400) Host.ShowVideoFull();
            else Host.VideoAction(InputAction.PlayPause);
            lastClick = DateTime.Now;
            Refresh();
        };

        // ---- over the picture: a dark fade at the top (back to the menu, close) and at the bottom (title, progress, buttons)
        Border topShade = new()
        {
            VerticalAlignment = VerticalAlignment.Top, Height = 64,
            Background = new LinearGradientBrush(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90),
            IsHitTestVisible = false,
        };
        overlay.Children.Add(topShade);
        StackPanel corner = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0) };
        corner.Children.Add(SmallButton("menu", "\uE700", 16, () => { if (AppMode.Movies) Shell.GoHome(); else Shell.Navigate(MiniPageId.Menu); }));
        corner.Children.Add(SmallButton("close", "\uE711", 15, Host.ExitMiniMode));
        StackPanel left = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 8, 0, 0) };
        left.Children.Add(SmallButton("fullscreen", "\uE740", 16, Host.ShowVideoFull));   // full screen
        // always on top (the same as the mini player's pin)
        pinButton = SmallButton("pin", "\uE718", 15, () => { Host.ToggleMiniTopmost(); PaintPin(); });
        left.Children.Add(pinButton);
        overlay.Children.Add(left);
        overlay.Children.Add(corner);

        Grid bottom = new() { VerticalAlignment = VerticalAlignment.Bottom };
        bottom.Children.Add(new Border
        {
            Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD0, 0, 0, 0), 90),
            IsHitTestVisible = false,
        });
        StackPanel info = new() { Margin = new Thickness(14, 30, 14, 8) };
        info.Children.Add(titleText);
        info.Children.Add(subText);

        Grid progressRow = new();
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid bar = new();
        bar.Children.Add(progressTrack);
        bar.Children.Add(progressFill);
        bar.Children.Add(chapterMarks);   // (the chapters' starts, small marks on the bar)
        progressHit.Child = bar;
        progressHit.MouseLeftButtonUp += (_, e) =>
        {
            double width = progressTrack.ActualWidth;
            if (width <= 0 || Host.BackgroundVideo is not { DurationMs: > 0 } v) return;
            Host.VideoSeek(Math.Clamp(e.GetPosition(progressTrack).X / width, 0, 1) * v.DurationMs);
        };
        progressRow.Children.Add(progressHit);
        Grid.SetColumn(timeText, 1);
        progressRow.Children.Add(timeText);
        info.Children.Add(progressRow);

        StackPanel row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        row.Children.Add(SmallButton("prev", "\uE892", 20, () => Host.VideoAction(InputAction.PrevTrack), 40));
        playIcon = new UiIcon("play", 26) { Foreground = Brushes.White };
        row.Children.Add(SmallButton("play", "\uE768", 26, () => Host.VideoAction(InputAction.PlayPause), 48, playIcon));
        row.Children.Add(SmallButton("next", "\uE893", 20, () => Host.VideoAction(InputAction.NextTrack), 40));
        // the chapters, to pick one (when the video has them)
        chaptersButton = SmallButton("chapters", "\uE8FD", 17, OpenChapters, 40);
        row.Children.Add(chaptersButton);
        info.Children.Add(row);
        bottom.Children.Add(info);
        overlay.Children.Add(bottom);
        Children.Add(overlay);

        MouseEnter += (_, _) => { mouseInside = true; ShowOverlay(); };
        MouseLeave += (_, _) => { mouseInside = false; hideTimer.Stop(); hideTimer.Start(); };
        MouseMove += (_, _) => { if (!shown) ShowOverlay(); };
        hideTimer.Tick += (_, _) =>
        {
            hideTimer.Stop();
            if (mouseInside && IsMouseOverButtons()) { hideTimer.Start(); return; }
            HideOverlay();
        };
    }

    /// <summary>A round button over the picture: the theme's icon (or a Segoe glyph when its icon pack has none).</summary>
    private Border SmallButton(string kind, string glyph, double size, Action action, double box = 34, UiIcon? given = null)
    {
        UiIcon icon = given ?? new UiIcon(kind, size) { Foreground = Brushes.White };
        FrameworkElement child = icon.Content != null ? icon
            : new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size * 0.8, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Border button = new()
        {
            Child = child, Width = box, Height = box, CornerRadius = new CornerRadius(box / 2), Margin = new Thickness(2),
            Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromArgb(0x26, 0, 0, 0)),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
        };
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;   // not a drag of the window
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            MiniMotion.Pop(button, Shell.Ms(200));
            action();
            Refresh();
        };
        button.MouseEnter += (_, _) =>
        {
            button.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
            MiniMotion.ScaleTo(button, 1.1, Shell.Ms(120));
        };
        button.MouseLeave += (_, _) =>
        {
            button.Background = new SolidColorBrush(Color.FromArgb(0x26, 0, 0, 0));
            MiniMotion.ScaleTo(button, 1.0, Shell.Ms(160));
        };
        buttons.Add(button);
        return button;
    }

    private readonly Canvas chapterMarks = new() { IsHitTestVisible = false, Height = 4, VerticalAlignment = VerticalAlignment.Center };
    private string shownMarks = "";
    private Border pinButton = null!, chaptersButton = null!;

    private Desktop.IDesktopHost? Videos => Host as Desktop.IDesktopHost;

    private void PaintPin()
    {
        pinButton.Opacity = Host.MiniTopmost ? 1 : 0.55;
        // (filled while it stays on top, outlined when not)
        if (pinButton is Border { Child: TextBlock glyph }) glyph.Text = Host.MiniTopmost ? "\uE841" : "\uE718";
    }

    /// <summary>The chapters as a menu: a click (A) goes to one.</summary>
    private void OpenChapters()
    {
        if (Videos is not Desktop.IDesktopHost h || !h.VideoHasChapters) return;
        (IReadOnlyList<(string Name, string Time, bool Renamed)> list, int current) = h.VideoChapters();
        List<PopupItem> items = new();
        for (int i = 0; i < list.Count; i++)
        {
            int at = i;
            items.Add(new PopupItem { Label = (i == current ? "▶  " : "") + list[i].Name, Value = () => list[at].Time, Activate = () => h.VideoGoToChapter(at) });
        }
        Shell.ShowPopup(Host.Loc["desktop.chapters"], items);
    }

    /// <summary>The marks on the bar where chapters start (drawn again only when they change).</summary>
    private void PaintChapterMarks()
    {
        IReadOnlyList<double> marks = Videos?.VideoChapterMarks() ?? Array.Empty<double>();
        double width = progressTrack.ActualWidth;
        string key = width.ToString("0") + ":" + string.Join(",", marks.Select(m => m.ToString("0.0000")));
        chaptersButton.Visibility = Videos?.VideoHasChapters == true ? Visibility.Visible : Visibility.Collapsed;
        if (key == shownMarks) return;
        shownMarks = key;
        chapterMarks.Children.Clear();
        chapterMarks.Width = width;
        foreach (double m in marks)
        {
            Border tick = new() { Width = 2, Height = 8, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(Color.FromArgb(0xE0, 255, 255, 255)) };
            Canvas.SetLeft(tick, Math.Clamp(m * width - 1, 0, Math.Max(0, width - 2)));
            Canvas.SetTop(tick, -2);
            chapterMarks.Children.Add(tick);
        }
    }

    private bool IsMouseOverButtons() => buttons.Any(b => b.IsMouseOver) || progressHit.IsMouseOver;

    private void ShowOverlay()
    {
        hideTimer.Stop();
        if (!mouseInside) hideTimer.Start();
        if (shown) return;
        shown = true;
        overlay.IsHitTestVisible = true;
        MiniMotion.Fade(overlay, 1, Shell.Ms(160));
    }

    private void HideOverlay()
    {
        if (!shown) return;
        shown = false;
        overlay.IsHitTestVisible = false;
        MiniMotion.Fade(overlay, 0, Shell.Ms(260));
    }

    /// <summary>The background video's picture (null: none).</summary>
    public void SetVideo(FrameworkElement? picture)
    {
        videoBox.Child = picture;
        emptyText.Visibility = picture == null ? Visibility.Visible : Visibility.Collapsed;
    }

    public override void OnEnter(object? argument)
    {
        Refresh();
        ShowOverlay();   // a moment to see what it is
    }

    public override void OnLeave()
    {
        hideTimer.Stop();
        shown = false;
        overlay.Opacity = 0;
        overlay.IsHitTestVisible = false;
    }

    public override bool HandleAction(InputAction action)
    {
        ShowOverlay();
        switch (action)
        {
            case InputAction.Accept:
            case InputAction.PlayPause:
                Host.VideoAction(InputAction.PlayPause);
                Refresh();
                return true;
            case InputAction.Left:
            case InputAction.SeekBack:
                Host.VideoAction(InputAction.SeekBack);
                return true;
            case InputAction.Right:
            case InputAction.SeekForward:
                Host.VideoAction(InputAction.SeekForward);
                return true;
            case InputAction.Up: Host.VideoAction(InputAction.VolumeUp); return true;
            case InputAction.Down: Host.VideoAction(InputAction.VolumeDown); return true;
            case InputAction.PrevTrack:
            case InputAction.NextTrack:
            case InputAction.VolumeUp:
            case InputAction.VolumeDown:
            case InputAction.ToggleMute:
                Host.VideoAction(action);
                return true;
            case InputAction.TrackOptions:
            case InputAction.Options:
            case InputAction.ToggleLyrics:   // Y / triangle: the video full screen (it's the "now playing")
                Host.ShowVideoFull();
                return true;
            case InputAction.Back:
                if (AppMode.Movies) Shell.GoHome();   // Media Center: back to its "Now watching" card
                else Shell.Navigate(MiniPageId.Menu);   // the mini player's menu (the window becomes the normal card again)
                return true;
        }
        return false;
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        // over a video the text is white (like the player's), with the theme's fonts and accent
        titleText.FontFamily = style.TitleFont;
        titleText.Foreground = Brushes.White;
        subText.FontFamily = style.Font;
        subText.Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255));
        timeText.FontFamily = style.Font;
        timeText.Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255));
        emptyText.FontFamily = style.Font;
        bool round = Host.Config.RoundBars ?? false;
        progressTrack.CornerRadius = progressFill.CornerRadius = new CornerRadius(round ? 2 : 0);
        progressTrack.Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255));
        progressFill.Background = style.AccentBrush;
        Refresh();
    }

    public override void Tick() => Refresh();

    private void Refresh()
    {
        if (Host.BackgroundVideo is not BackgroundVideoState v)
        {
            emptyText.Text = Host.Loc["mini.no_video"];
            titleText.Text = Host.Loc["mini.no_video"];
            subText.Text = "";
            timeText.Text = "";
            progressFill.Width = 0;
            return;
        }
        emptyText.Text = v.Title;   // sound only: the title in the black window
        titleText.Text = v.Title;
        subText.Text = v.Sub;
        subText.Visibility = string.IsNullOrEmpty(v.Sub) ? Visibility.Collapsed : Visibility.Visible;
        playIcon.SetKind(v.Playing ? "pause" : "play");
        double width = progressTrack.ActualWidth;
        progressFill.BeginAnimation(FrameworkElement.WidthProperty, null);
        progressFill.Width = v.DurationMs > 0 && width > 0 ? width * Math.Clamp(v.PositionMs / v.DurationMs, 0, 1) : 0;
        timeText.Text = Format(v.PositionMs) + " / " + Format(v.DurationMs);
        PaintChapterMarks();
        PaintPin();
    }

    private static string Format(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}
