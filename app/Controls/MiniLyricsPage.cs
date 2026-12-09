using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Lyrics;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// The lyrics on a page of their own (Menu › Lyrics, as on the phone): the song at the top, then the lines, large, the one
/// sung in the accent and in the middle, the others fading with distance and at the page's edges.
/// </summary>
public sealed class MiniLyricsPage : MiniPage
{
    private readonly TextBlock title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
    private readonly TextBlock artist = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
    private readonly MiniLyricsView view = new() { LineSize = 21, Margin = new Thickness(0, 8, 0, 0) };
    private TrackInfo? shownTrack;
    private readonly Brush fadeMask;
    private readonly TranslateTransform shift = new();

    public override string TitleKey => "menu.lyrics";

    public MiniLyricsPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        StackPanel top = new() { Margin = new Thickness(12, 0, 12, 0) };
        top.Children.Add(title);
        top.Children.Add(artist);
        SetRow(top, 0);
        Children.Add(top);

        // the lines fade out at the top and bottom of the page
        LinearGradientBrush mask = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.16));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.84));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        mask.Freeze();
        fadeMask = mask;
        view.OpacityMask = mask;
        // the lines take the whole page (under the song's name), moved so the one sung is in the middle of the window
        view.RenderTransform = shift;
        SetRow(view, 0);
        SetRowSpan(view, 2);
        Children.Insert(0, view);
        Background = Brushes.Transparent;
        MouseRightButtonUp += (_, e) =>
        {
            ToggleThree();
            e.Handled = true;
        };
    }

    /// <summary>Accept (Enter, A) or a right click: only three lines, or all of them (also in Settings › Mini player).</summary>
    public override bool HandleAction(InputAction action)
    {
        if (action != InputAction.Accept) return false;
        ToggleThree();
        return true;
    }

    private void ToggleThree()
    {
        Host.Config.MiniLyricsThree = !Host.Config.MiniLyricsThree;
        Host.Config.Save();
        Shell.ShowMessage(Host.Loc[Host.Config.MiniLyricsThree ? "mini.lyrics_three_on" : "mini.lyrics_three_off"]);
        Tick();
    }

    public override void OnEnter(object? argument)
    {
        shownTrack = null;
        Restyle();
        view.Reset();
        Tick();
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        title.FontFamily = style.TitleFont;
        title.Foreground = style.TextBrush;
        artist.FontFamily = style.Font;
        artist.Foreground = style.DimBrush;
        view.Highlight = style.AccentBrush;
        view.Restyle(style);
    }

    public override void Tick()
    {
        TrackInfo? track = Host.CurrentTrack;
        if (!ReferenceEquals(track, shownTrack))
        {
            shownTrack = track;
            title.Text = track == null ? Host.Loc["np.nothing"]
                : string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.Url) : track.Title;
            artist.Text = track?.Artist ?? "";
        }
        view.Italic = Host.Config.MiniLyricsItalic;
        // three lines (Settings › Mini player › Now playing): no fade at the edges, only the three lines
        bool three = Host.Config.MiniLyricsThree;
        view.ThreeLines = three;
        view.OpacityMask = three ? null : fadeMask;
        view.EnsureTheme(Host.Style);
        LyricsDoc? doc = Host.CurrentLyrics;
        view.Update(doc, Host.PositionMs, Host.DurationMs, Host.Loc, Shell.Ms(1) > 0);
        CenterOnWindow();
    }

    /// <summary>The view centers the line sung in itself; this moves it so that's the window's middle (not the page's,
    /// which starts under the mini player's top bar).</summary>
    private void CenterOnWindow()
    {
        if (Window.GetWindow(this) is not Window w || !IsVisible || ActualHeight < 1) return;
        try
        {
            double top = TranslatePoint(new Point(0, 0), w).Y;
            double content = w.Content is FrameworkElement c ? c.ActualHeight : w.ActualHeight;
            double want = content / 2 - top;                 // the window's middle, in the page
            double y = Math.Round(want - ActualHeight / 2);  // the view's middle is the page's middle
            if (Math.Abs(shift.Y - y) > 0.5) shift.Y = y;
        }
        catch
        {
            // (not in a window yet)
        }
    }

    public override string DebugInfo() => view.DebugInfo(this);
}
