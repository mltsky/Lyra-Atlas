using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// O menu principal do mini player: Tocando agora, Biblioteca, Fila, Buscar, Abrir o player principal, Configurações e Sair.
/// Segurar "voltar" aqui abre o player principal (a barra no rodapé enche enquanto você segura).
/// </summary>
public sealed class MiniMenuPage : MiniPage
{
    private sealed record Entry(string LabelKey, Action Run, Func<bool>? Visible = null);

    private readonly List<Entry> entries = new();
    private readonly List<(Border Row, TextBlock Label, TranslateTransform Shift)> rows = new();
    private readonly StackPanel list = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock nowTitle = new() { FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock nowArtist = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
    private readonly TextBlock hint = new() { FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private int selected;
    private TrackInfo? shownTrack;
    private readonly StackPanel now = new() { Margin = new Thickness(8, 4, 8, 10) };

    public override string TitleKey => "menu.title";

    public MiniMenuPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (AppMode.Movies)
        {
            // Media Center: no songs, no library of tracks: what's on, the app, its settings
            entries.Add(new Entry("mini.m_now_watching", () => Shell.GoHome()));
            entries.Add(new Entry("mini.m_open", () => Host.OpenMainFromMini()));
        }
        else
        {
            entries.Add(new Entry("menu.now_playing", () => Shell.GoHome()));
            entries.Add(new Entry("menu.library", () => Shell.Navigate(MiniPageId.Library)));
            entries.Add(new Entry("menu.lyrics", () => Shell.Navigate(MiniPageId.Lyrics)));
            if (Host is Desktop.IDesktopHost desk && Host.Config.MiniShowDesktop) entries.Add(new Entry("menu.desktop", desk.OpenDesktop));   // the window for the mouse
            // the videos (music videos, concerts, music DVDs) in the mini player too, when there are any
            entries.Add(new Entry("menu.videos", () => Shell.Navigate(MiniPageId.VideoLibrary), () => Host.MiniVideoLibrary is { Items.Count: > 0 }));
            entries.Add(new Entry("mini.menu_main", () => Host.OpenMainFromMini(), () => Host.Config.MiniShowMainEntry));
        }
        entries.Add(new Entry("menu.settings", () => Shell.Navigate(MiniPageId.Settings)));
        entries.Add(new Entry("menu.exit", () => Host.ExitApp()));

        // "Tocando agora" em miniatura no topo (Settings › Mini player: can be hidden)
        now.Children.Add(nowTitle);
        now.Children.Add(nowArtist);
        SetRow(now, 0);
        Children.Add(now);

        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            TranslateTransform shift = new();
            TextBlock label = new() { FontSize = AppMode.Movies ? 19 : 22, VerticalAlignment = VerticalAlignment.Center, RenderTransform = shift };
            Border row = new()
            {
                Child = label,
                Padding = AppMode.Movies ? new Thickness(16, 7, 16, 7) : new Thickness(16, 10, 16, 10),
                Margin = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
            };
            row.MouseEnter += (_, _) =>
            {
                if (selected == index) return;
                selected = index;
                Refresh(animate: true);
            };
            row.MouseLeftButtonUp += (_, _) =>
            {
                selected = index;
                entries[index].Run();
            };
            list.Children.Add(row);
            rows.Add((row, label, shift));
        }
        ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Content = list };
        SetRow(scroll, 1);
        Children.Add(scroll);

        SetRow(hint, 2);
        Children.Add(hint);
    }

    private bool EntryVisible(int i) => entries[i].Visible?.Invoke() ?? true;

    private void Step(int direction)
    {
        for (int n = 0; n < entries.Count; n++)
        {
            selected = (selected + direction + entries.Count) % entries.Count;
            if (EntryVisible(selected)) return;
        }
    }

    public override void OnEnter(object? argument)
    {
        selected = 0;
        shownTrack = null;
        Restyle();

        // As linhas entram em cascata
        for (int i = 0; i < rows.Count; i++)
        {
            int delay = Shell.Ms(40) * (i + 1);
            MiniMotion.Fade(rows[i].Row, 1, Shell.Ms(260), from: 0, delay: delay);
        }
        Refresh(animate: false);
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        nowTitle.FontFamily = style.TitleFont;
        nowTitle.Foreground = style.TextBrush;
        nowArtist.FontFamily = style.Font;
        nowArtist.Foreground = style.DimBrush;
        hint.FontFamily = style.Font;
        hint.Foreground = style.DimBrush;
        hint.Text = Host.Loc["mini.hold_hint"];
        hint.Visibility = Host.Config.MiniHoldBackForMain ? Visibility.Visible : Visibility.Collapsed;
        now.Visibility = Host.Config.MiniMenuShowsTrack ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].Label.FontFamily = style.TitleFont;
            rows[i].Label.Text = Host.MenuText(Host.Loc[entries[i].LabelKey]);
            rows[i].Row.Visibility = EntryVisible(i) ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!EntryVisible(selected)) Step(1);
        Refresh(animate: false);
    }

    public override void Tick()
    {
        if (AppMode.Movies)
        {
            BackgroundVideoState? video = Host.BackgroundVideo;
            nowTitle.Text = video?.Title ?? Host.Loc["mini.m_nothing"];
            nowArtist.Text = video == null ? "" : Host.Loc["mini.m_now_watching"];
            return;
        }
        TrackInfo? track = Host.CurrentTrack;
        if (ReferenceEquals(track, shownTrack)) return;
        shownTrack = track;
        nowTitle.Text = track == null ? Host.Loc["np.nothing"] : string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.Url) : track.Title;
        nowArtist.Text = track?.Artist ?? "";
    }

    private void Refresh(bool animate)
    {
        ScreenTheme style = Host.Style;
        for (int i = 0; i < rows.Count; i++)
        {
            bool on = i == selected;
            rows[i].Label.Foreground = on ? style.TextBrush : style.SecondaryBrush;
            style.Mark.Apply(rows[i].Row, null, on, true, HorizontalAlignment.Left, 18, style.Def.RowRadius);

            // o item selecionado se afasta um pouco da borda
            MiniMotion.Slide(rows[i].Shift, false, rows[i].Shift.X, on ? 10 : 0, animate ? Shell.Ms(170) : 0);
        }
        Tick();
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up:
                Step(-1);
                Refresh(animate: true);
                return true;
            case InputAction.Down:
                Step(1);
                Refresh(animate: true);
                return true;
            case InputAction.Accept:
                MiniMotion.Pop(rows[selected].Row, Shell.Ms(160), 1.04);
                entries[selected].Run();
                return true;
            case InputAction.Search:
                Shell.OpenSearch();
                return true;
            case InputAction.Back:
                Shell.GoHome();   // B: back to Now Playing (the window stays; its ✕ or the menu's Exit close it)
                return true;
        }
        return false;
    }
}
