using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcVideo;
using HtpcVideo.Ui;

namespace HtpcPlayer.Controls;

/// <summary>
/// Media Center' mini mode, its main page: a 16:9 card in the look of its home screen. The film's backdrop fills the card;
/// over it, what is playing ("Now watching", with its progress) or what to watch next ("Continue watching", "Recently
/// added"), the title, its details, and three buttons: Now watching (the floating video, the window taking the video's
/// shape; with nothing playing it starts the film shown, right here), Settings and Exit.
/// ← → other films · A the chosen button · hold B: Media Center' main window (a tap does nothing: the window stays).
/// </summary>
public sealed class MiniMoviesPage : MiniPage
{
    private readonly TextBlock kicker = new() { FontSize = 12, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock title = new() { FontSize = 30, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 76, LineHeight = 36, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock meta = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Grid progress = new() { Height = 4, Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Border progressFill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock progressText = new() { FontSize = 12, Margin = new Thickness(0, 5, 0, 0) };
    private readonly StackPanel info = new() { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel buttonsRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock holdHint = new() { FontSize = 11.5, Margin = new Thickness(2, 8, 0, 0) };
    private readonly StackPanel dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 2, 6) };
    private readonly TextBlock empty = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Border shade = new() { IsHitTestVisible = false, Margin = new Thickness(-18, -6, -18, -18) };
    private readonly List<(Border Pill, TextBlock Text)> pills = new();
    private readonly List<(string Key, Action Run)> buttons = new();

    private IReadOnlyList<VideoItem> items = Array.Empty<VideoItem>();
    private int index;
    private int button;
    private int loadVersion;

    public override string TitleKey => "mini.m_now_watching";

    public MiniMoviesPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        // the backdrop (the panel's, behind the whole card) darkens to the left and the bottom, under the text
        shade.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0xE6, 0, 0, 0), 0), new(Color.FromArgb(0x90, 0, 0, 0), 0.45), new(Color.FromArgb(0x00, 0, 0, 0), 0.85),
        }, new Point(0, 0.6), new Point(1, 0.4));
        Children.Add(shade);

        progress.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)) });
        progress.Children.Add(progressFill);

        info.Children.Add(kicker);
        info.Children.Add(title);
        info.Children.Add(meta);
        info.Children.Add(progress);
        info.Children.Add(progressText);
        info.Children.Add(buttonsRow);
        info.Children.Add(holdHint);
        Children.Add(info);
        Children.Add(dots);
        Children.Add(empty);

        buttons.Add(("mini.m_now_watching", NowWatching));
        buttons.Add(("mini.m_library", () => Shell.Navigate(MiniPageId.VideoLibrary)));
        buttons.Add(("menu.settings", () => Shell.Navigate(MiniPageId.Settings)));
        buttons.Add(("menu.exit", () => Host.ExitApp()));
        foreach ((string key, Action run) in buttons)
        {
            int at = pills.Count;
            TextBlock text = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            Border pill = new()
            {
                Child = text, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 6, 16, 7), Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand,
            };
            pill.MouseEnter += (_, _) => { button = at; Refresh(); };
            pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; button = at; run(); };
            pills.Add((pill, text));
            buttonsRow.Children.Add(pill);
        }

        // the mouse wheel and a click on the picture move through the films
        MouseWheel += (_, e) => Step(e.Delta < 0 ? 1 : -1);
        Background = Brushes.Transparent;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) NowWatching();
            else if (!MouseNav.IsWithin(e.OriginalSource as DependencyObject, buttonsRow) && e.ButtonState == MouseButtonState.Pressed) Host.DragMiniWindow();
        };
    }

    public override void OnEnter(object? argument)
    {
        // what is playing comes first
        List<VideoItem> list = Host.MiniVideoSuggestions().ToList();
        if (Host.PlayingVideo is VideoItem playing)
        {
            list.RemoveAll(i => i.Id == playing.Id);
            list.Insert(0, playing);
            index = 0;
        }
        items = list;
        index = Math.Clamp(index, 0, Math.Max(0, items.Count - 1));
        button = 0;
        Restyle();
        ShowCurrent(animate: false);
    }

    public override void OnLeave() => Shell.SetMovieBackdrop(null);

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        kicker.FontFamily = style.Font;
        kicker.Foreground = style.AccentBrush;
        title.FontFamily = style.TitleFont;
        title.Foreground = Brushes.White;
        meta.FontFamily = style.Font;
        meta.Foreground = new SolidColorBrush(Color.FromArgb(0xD0, 255, 255, 255));
        progressText.FontFamily = style.Font;
        progressText.Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255));
        progressFill.Background = style.AccentBrush;
        empty.FontFamily = style.Font;
        holdHint.FontFamily = style.Font;
        holdHint.Foreground = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255));
        holdHint.Text = Host.Config.MiniHoldBackForMain ? Host.Loc["mini.m_hold_hint"] : "";
        empty.Foreground = style.DimBrush;
        for (int i = 0; i < pills.Count; i++)
        {
            pills[i].Text.FontFamily = style.Font;
            pills[i].Text.Text = Host.MenuText(Host.Loc[buttons[i].Key]);
        }
        Refresh();
    }

    private void ShowCurrent(bool animate)
    {
        bool any = items.Count > 0;
        info.Visibility = dots.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        empty.Text = Host.Loc["mini.m_empty"];
        BuildDots();
        if (!any)
        {
            Shell.SetMovieBackdrop(null);
            return;
        }

        VideoItem item = items[index];
        bool playing = IsPlaying(item);
        kicker.Text = (playing ? Host.Loc["mini.m_now_watching"] : item.InProgress ? Host.Loc["mini.m_continue"] : Host.Loc["mini.m_recent"]).ToUpper(CultureInfo.CurrentCulture);
        title.Text = Host.VideoTitle(item);
        List<string> parts = new();
        if (item.IsSeries && item.Season is int s && item.Episode is int e) parts.Add($"S{s:00}E{e:00}" + (string.IsNullOrWhiteSpace(item.EpisodeTitle) ? "" : "  " + item.EpisodeTitle));
        if (item.Year is int year) parts.Add(year.ToString(CultureInfo.InvariantCulture));
        if (item.RuntimeMin is int min && min > 0) parts.Add(min >= 60 ? $"{min / 60} h {min % 60:00} min" : $"{min} min");
        if (item.Rating is double r && r > 0) parts.Add("★ " + r.ToString("0.0", CultureInfo.CurrentCulture));
        if (item.Genres.Count > 0) parts.Add(string.Join(", ", item.Genres.Take(2)));
        meta.Text = string.Join("   ·   ", parts);

        ShowProgress(item);

        if (animate) MiniMotion.Fade(info, 1, Shell.Ms(260), from: 0.2);

        // the backdrop (or the poster, blurred, when there is no backdrop)
        string? picture = Host.VideoBackdrop(item);
        int version = ++loadVersion;
        ImageLoader.LoadAsync(picture, 960, this, bitmap =>
        {
            if (version != loadVersion || !IsVisible && Opacity <= 0) return;
            Shell.SetMovieBackdrop(bitmap);
        });
    }

    private bool IsPlaying(VideoItem item) => Host.PlayingVideo is VideoItem p && p.Id == item.Id && Host.BackgroundVideo != null;

    /// <summary>Where the film is: live for the one playing, where you stopped for the others.</summary>
    private void ShowProgress(VideoItem item)
    {
        if (IsPlaying(item) && Host.BackgroundVideo is { DurationMs: > 0 } v)
        {
            progress.Visibility = progressText.Visibility = Visibility.Visible;
            progressFill.Width = progress.Width * Math.Clamp(v.PositionMs / v.DurationMs, 0, 1);
            progressText.Text = VideoEngine.FormatTime((long)v.PositionMs) + " / " + VideoEngine.FormatTime((long)v.DurationMs) + (v.Playing ? "" : "   ❚❚");
            return;
        }
        bool going = item.InProgress && item.RuntimeMin is > 0;
        progress.Visibility = progressText.Visibility = item.InProgress ? Visibility.Visible : Visibility.Collapsed;
        double fraction = going ? Math.Clamp(item.ResumeMs / (item.RuntimeMin!.Value * 60_000.0), 0.02, 1) : 0.3;
        progressFill.Width = progress.Width * fraction;
        progressText.Text = VideoText.F("vid.stopped_at", "Stopped at {0}", VideoEngine.FormatTime(item.ResumeMs));
    }

    public override void Tick()
    {
        if (items.Count > 0 && index < items.Count && IsPlaying(items[index])) ShowProgress(items[index]);
    }

    private void BuildDots()
    {
        dots.Children.Clear();
        if (items.Count < 2) return;
        for (int i = 0; i < items.Count; i++)
        {
            bool on = i == index;
            dots.Children.Add(new Border
            {
                Width = on ? 16 : 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(3, 0, 0, 0),
                Background = on ? Host.Style.AccentBrush : new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)),
            });
        }
    }

    private void Refresh()
    {
        Color accent = Host.Style.Accent;
        for (int i = 0; i < pills.Count; i++)
        {
            bool on = i == button;
            pills[i].Pill.Background = on ? new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B)) : new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255));
            pills[i].Pill.BorderBrush = on ? new SolidColorBrush(Color.FromArgb(0xE0, accent.R, accent.G, accent.B)) : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
            pills[i].Text.Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromArgb(0xC8, 255, 255, 255));
            pills[i].Text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void Step(int d)
    {
        if (items.Count < 2) return;
        index = (index + d + items.Count) % items.Count;
        ShowCurrent(animate: true);
    }

    /// <summary>The floating video: the one playing, or the film shown, started right here.</summary>
    private void NowWatching()
    {
        if (Host.VideoInBackground)
        {
            Shell.Navigate(MiniPageId.Video);
            return;
        }
        if (items.Count == 0) return;
        Host.PlayVideoInMini(items[index]);
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Left:
                if (button > 0) { button--; Refresh(); }
                else Step(-1);
                return true;
            case InputAction.Right:
                if (button < pills.Count - 1) { button++; Refresh(); }
                else Step(1);
                return true;
            case InputAction.PrevTrack:
                Step(-1);
                return true;
            case InputAction.NextTrack:
                Step(1);
                return true;
            case InputAction.Up:
            case InputAction.Down:
                return true;
            case InputAction.Accept:
                if (button < buttons.Count) buttons[button].Run();
                return true;
            case InputAction.PlayPause:
                if (Host.VideoInBackground) Host.VideoAction(InputAction.PlayPause);
                else NowWatching();
                return true;
            case InputAction.Back:
                return true;   // a tap does nothing (holding it opens the main window); the window stays
        }
        return false;
    }
}
