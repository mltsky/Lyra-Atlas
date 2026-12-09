using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>A biografia do artista que está tocando (→ no "Tocando agora"): foto, nome e texto, que rola com ↑↓.</summary>
public sealed class MiniBioPage : MiniPage
{
    private readonly ShapedImage picture;
    private readonly TextBlock nameText = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock sourceText = new() { FontSize = 12, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock body = new() { FontSize = 14.5, TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 14, 0, 0) };

    private string? shownArtist;
    private int version;

    public override string TitleKey => "bio.title";

    public MiniBioPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        picture = new ShapedImage(92, host.Style.ArtistShape) { Margin = new Thickness(0, 0, 16, 0) };
        Grid top = new();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.Children.Add(picture);
        StackPanel names = new() { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(nameText);
        names.Children.Add(sourceText);
        SetColumn(names, 1);
        top.Children.Add(names);
        SetRow(top, 0);
        Children.Add(top);

        scroll.Content = body;
        SetRow(scroll, 1);
        Children.Add(scroll);
        EdgeFade.Attach(scroll);
        scroll.PreviewMouseWheel += (_, e) =>
        {
            SmoothScroll.By(scroll, -e.Delta * 0.8, 200);
            e.Handled = true;
        };
    }

    public override void OnEnter(object? argument)
    {
        Restyle();
        shownArtist = null;   // sempre confere (o artista pode ter mudado desde a última vez)
        Load();
    }

    public override void Tick()
    {
        // a faixa mudou com a biografia aberta: mostra a do novo artista
        string artist = Host.CurrentTrack?.Artist ?? "";
        if (artist != shownArtist) Load();
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        nameText.FontFamily = style.TitleFont;
        nameText.Foreground = style.TextBrush;
        sourceText.FontFamily = style.Font;
        sourceText.Foreground = style.DimBrush;
        body.FontFamily = style.Font;
        body.Foreground = style.SecondaryBrush;
        picture.SetShape(style.ArtistShape);
    }

    private async void Load()
    {
        string artist = Host.CurrentTrack?.Artist ?? "";
        if (artist == shownArtist) return;
        shownArtist = artist;
        int mine = ++version;

        nameText.Text = string.IsNullOrWhiteSpace(artist) ? Host.Loc["np.unknown_artist"] : artist;
        sourceText.Text = "";
        body.Text = Host.Loc["bio.loading"];
        picture.Source = Host.CurrentCover;   // a capa, até a foto do artista chegar
        SmoothScroll.Reset(scroll);
        MiniMotion.Fade(nameText, 1, Shell.Ms(280), from: 0);

        if (artist.Length == 0)
        {
            body.Text = Host.Loc["bio.none"];
            return;
        }

        try
        {
            string language = Host.Config.Language == "auto" ? Host.Loc.Language : Host.Config.Language;
            ArtistData? data = await Host.Artists.GetAsync(ArtistService.BioName(artist), language, Host.Config.AudioDbKey);
            if (mine != version) return;

            body.Text = string.IsNullOrWhiteSpace(data?.Bio) ? Host.Loc["bio.none"] : data!.Bio!;
            sourceText.Text = Host.Config.ShowBioSource && !string.IsNullOrWhiteSpace(data?.BioSource) ? data!.BioSource : "";
            if (data?.Thumb != null) picture.Source = data.Thumb;
            MiniMotion.Fade(body, 1, Shell.Ms(300), from: 0);
        }
        catch (Exception ex)
        {
            CrashLog.Write("mini player: biografia", ex);
            if (mine == version) body.Text = Host.Loc["bio.none"];
        }
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up:
            case InputAction.LyricsScrollUp:
                SmoothScroll.By(scroll, -90);
                return true;
            case InputAction.Down:
            case InputAction.LyricsScrollDown:
                SmoothScroll.By(scroll, 90);
                return true;
            case InputAction.Left:    // → abriu a biografia; ← ou → de novo fecham
            case InputAction.Right:
            case InputAction.Back:
                Shell.GoBackOrHome();
                return true;
        }
        return false;
    }
}
