using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// Menu principal (a tela inicial): Tocando agora, Biblioteca, Fila, Configurações e Sair. Cada entrada mostra o seu atalho
/// direto, e um cartão à direita mostra o que está tocando. Triângulo (Y) vai direto ao "Tocando agora".
/// O fundo pode ser o do player, fotos de artistas que se revezam ou um mosaico de capas gerado da biblioteca.
/// </summary>
/// <summary>A home screen with the "hold Back for the mini player" bar.</summary>
public interface IHoldBar
{
    void BeginHoldVisual(int ms);
    void EndHoldVisual();
}

public sealed partial class MainMenuScreen : ScreenPage, IHoldBar
{
    private sealed record Entry(string TitleKey, ScreenId? Target, InputAction? Shortcut, bool IsSearch = false, bool IsYoutube = false, string? Action = null);

    private readonly List<Entry> entries = AppMode.Movies
        ? new List<Entry>
        {
            // Media Center: a biblioteca de vídeos no lugar das telas de música
            new("menu.movies_library", ScreenId.Videos, InputAction.GoNowPlaying),
            new("menu.settings", ScreenId.Settings, InputAction.GoSettings),
            new("menu.exit", null, null),
        }
        : new List<Entry>
        {
            new("menu.now_playing", ScreenId.NowPlaying, InputAction.GoNowPlaying),
            new("menu.library", ScreenId.Library, InputAction.GoLibrary),
            new("menu.search", ScreenId.Library, InputAction.Search, IsSearch: true),
            new("menu.videos", ScreenId.Videos, null),
            new("menu.youtube", null, null, IsYoutube: true),
            // finding music (Soulseek and the other source add-ons) and the new music waiting for its review
            new("menu.find_music", null, null, Action: "find"),
            new("menu.review", null, null, Action: "review"),
            new("menu.queue", ScreenId.Queue, InputAction.GoQueue),
            new("menu.settings", ScreenId.Settings, InputAction.GoSettings),
            new("menu.exit", null, null),
        };

    private readonly PageBackdrop backdrop = new();
    private readonly DispatcherTimer backgroundTimer = new();
    private readonly Random random = new();
    private int backgroundVersion;
    private string? backgroundMode;
    private bool visible;

    private readonly List<Border> rows = new();
    private readonly List<TextBlock> labels = new();
    private readonly List<SolidColorBrush> labelBrushes = new();
    private readonly List<Border> bars = new();
    private readonly List<TranslateTransform> shifts = new();
    private readonly List<ContentControl> shortcuts = new();
    private readonly TextBlock header = new() { FontSize = 20 };
    private StackPanel listPanel = null!;
    // the list inside it: shrinks to fit when its items are taller than the screen (else the top one was cut)
    private Viewbox listHost = null!;
    private readonly List<Grid> rowGrids = new();
    private bool rightLayout;
    private HorizontalAlignment listSide = HorizontalAlignment.Left;   // orientação do texto do menu (para o degradê e a bolinha)

    // cartão "tocando agora"
    private readonly Border card = new() { Width = 340, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Background = Brushes.Transparent };
    private readonly Image cardImage = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock cardLabel = new() { FontSize = 14 };
    private readonly TextBlock cardTitle = CellHelperText(24, FontWeights.SemiBold);
    private readonly TextBlock cardArtist = CellHelperText(17, FontWeights.Light);
    private int selected;

    // barra de "segurar voltar para ir ao mini player"
    private readonly Border holdBar = new() { Height = 5, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch, IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Point(0, 0.5) };
    private readonly ScaleTransform holdScale = new(0, 1);

    private static TextBlock CellHelperText(double size, FontWeight weight) => new()
    {
        FontSize = size,
        FontWeight = weight,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public MainMenuScreen(IScreenHost host) : base(host)
    {
        Children.Add(backdrop);
        backgroundTimer.Tick += (_, _) => _ = ShowRandomArtistAsync(backgroundVersion);

        Grid root = new() { Margin = new Thickness(130, 80, 130, 100) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumnSpan(header, 2);
        root.Children.Add(header);

        StackPanel list = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 520 };
        listPanel = list;
        listHost = new Viewbox { Child = list, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetRow(listHost, 1);
        root.Children.Add(listHost);

        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;

            Border bar = new() { Width = 0, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 10) };
            SolidColorBrush brush = new(Colors.White);
            TextBlock label = new() { FontSize = 40, VerticalAlignment = VerticalAlignment.Center, Foreground = brush };
            TranslateTransform shift = new();
            label.RenderTransform = shift;
            ContentControl shortcut = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };

            Grid grid = new();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(bar);
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            Grid.SetColumn(shortcut, 2);
            grid.Children.Add(shortcut);

            Border row = new() { Height = 78, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = grid };
            row.MouseLeftButtonUp += (_, _) =>
            {
                selected = index;
                UpdateSelection();
                Activate();
            };
            row.MouseMove += (_, e) =>
            {
                if (selected == index || !MouseNav.Hover(e)) return;
                selected = index;
                UpdateSelection();
            };

            list.Children.Add(row);
            rowGrids.Add(grid);
            rows.Add(row);
            labels.Add(label);
            labelBrushes.Add(brush);
            bars.Add(bar);
            shifts.Add(shift);
            shortcuts.Add(shortcut);
        }

        // Cartão do que está tocando
        Border coverHost = new() { Width = 340, Height = 340, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Child = cardImage };
        StackPanel cardStack = new();
        cardStack.Children.Add(cardLabel);
        cardLabel.Margin = new Thickness(0, 0, 0, 10);
        cardStack.Children.Add(coverHost);
        cardTitle.Margin = new Thickness(0, 14, 0, 0);
        cardStack.Children.Add(cardTitle);
        cardStack.Children.Add(cardArtist);
        card.Child = cardStack;
        card.MouseLeftButtonUp += (_, _) => Host.Navigate(ScreenId.NowPlaying);
        Grid.SetColumn(card, 1);
        Grid.SetRow(card, 1);
        card.Margin = new Thickness(60, 0, 0, 0);
        root.Children.Add(card);

        Children.Add(root);
        BuildStyles(root);   // the hub and the top shelf (MainMenuScreen.Styles.cs)

        holdBar.RenderTransform = holdScale;
        Children.Add(holdBar);
        Restyle();
    }

    public override void OnShow()
    {
        visible = true;
        allAlbums.Clear();   // the shelves pick again (the library may have changed)
        Restyle();
        UpdateSelection(animate: false);
        StartBackground();
    }

    public override void OnHide()
    {
        visible = false;
        backgroundTimer.Stop();
        progressTimer.Stop();
        backgroundVersion++;
    }

    public override void PlayingChanged() => RefreshCard();

    public override void DataChanged()
    {
        RefreshCard();
        // the library loaded (or changed): the hub's and the top shelf's albums again
        if (HomeStyle != "list" && Host.Library.Loaded && allAlbums.Count == 0)
        {
            allAlbums = CollectAlbums();
            ApplyHomeStyle();
        }
        // A biblioteca terminou de carregar: o fundo que dependia dela pode começar
        if (visible && Host.Library.Loaded && Host.Config.MenuBackground != "default") StartBackground();
    }

    // ------------------------------------------------------------ fundo (artistas ou mosaico)

    private void StartBackground()
    {
        backgroundTimer.Stop();
        int version = ++backgroundVersion;
        string mode = Host.Config.MenuBackground;
        backgroundMode = mode;

        if (mode == "default")
        {
            backdrop.Clear();
            return;
        }

        Host.EnsureLibrary();
        if (!Host.Library.Loaded) return;   // quando carregar, DataChanged recomeça

        if (mode == "collage")
        {
            _ = ShowCollageAsync(version);
            return;
        }

        _ = ShowRandomArtistAsync(version);
        backgroundTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(Host.Config.ArtistRotateSeconds, 5, 120));
        backgroundTimer.Start();
    }

    private async Task ShowCollageAsync(int version)
    {
        try
        {
            BitmapSource? collage = await CollageBuilder.BuildAsync(Host.Library.Albums, Host.Covers);
            if (version != backgroundVersion || collage == null) return;
            backdrop.Dim = Host.BackdropDim(ImageTools.Analyze(collage).Luminance);
            backdrop.ShowImage(collage);
        }
        catch
        {
            // sem capas ainda: o fundo normal continua
        }
    }

    private async Task ShowRandomArtistAsync(int version)
    {
        try
        {
            IReadOnlyList<ArtistEntry> artists = Host.Library.Artists;
            if (artists.Count == 0) return;

            string language = Host.Config.Language == "auto" ? Host.Loc.Language : Host.Config.Language;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                ArtistEntry artist = artists[random.Next(artists.Count)];
                ArtistData? data = await Host.Artists.GetAsync(artist.Name, language, Host.Config.AudioDbKey);
                if (version != backgroundVersion) return;

                BitmapSource? image = data is { Fanart.Count: > 0 } ? data.Fanart[random.Next(data.Fanart.Count)] : data?.Thumb;
                if (image == null) continue;

                (BitmapSource blurred, double luminance) = await PageBackdrop.BlurAsync(image, 8);
                if (version != backgroundVersion) return;
                backdrop.Dim = Host.BackdropDim(luminance);
                backdrop.ShowImage(blurred);
                return;
            }
        }
        catch
        {
            // sem internet: mantém o fundo atual
        }
    }

    // ------------------------------------------------------------ cartão e textos

    private void RefreshCard()
    {
        ScreenTheme style = Host.Style;
        TrackInfo? track = Host.CurrentTrack;
        // a video playing (a DVD, a music video, a film): its own tags on the card — title, who it is by, year, episode
        HtpcVideo.VideoItem? video = Host.PlayingVideo;
        card.Visibility = (track == null && video == null) || !style.Def.MenuCard ? Visibility.Collapsed : Visibility.Visible;
        if (video != null)
        {
            cardLabel.Text = Host.MenuText(L("menu.now_playing"));
            cardLabel.Foreground = style.DimBrush;
            NameText.Set(cardTitle, Host.VideoTitle(video), RomanPlace.NowPlaying, Host, 0.6);
            cardTitle.Foreground = style.TextBrush;
            string line = video.Show ?? video.Artist ?? video.Director ?? "";
            if (video.Year is int vy) line = line.Length > 0 ? line + " · " + vy : vy.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (video.Season is int vs && video.Episode is int ve) line += (line.Length > 0 ? " · " : "") + $"S{vs:00}E{ve:00}";
            NameText.Set(cardArtist, line, RomanPlace.NowPlaying, Host, 0.8);
            cardArtist.Foreground = style.SecondaryBrush;
            cardImage.Source = Host.ThemeCover;
            RefreshStyledNowPlaying();
            return;
        }
        if (track == null)
        {
            RefreshStyledNowPlaying();   // (hub, top shelf: a video playing shows there)
            return;
        }

        cardLabel.Text = Host.MenuText(L("menu.now_playing"));
        cardLabel.Foreground = style.DimBrush;
        NameText.Set(cardTitle, string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.Url) : track.Title, RomanPlace.NowPlaying, Host, 0.6);
        cardTitle.Foreground = style.TextBrush;
        NameText.Set(cardArtist, track.Artist, RomanPlace.NowPlaying, Host, 0.8);
        cardArtist.Foreground = style.SecondaryBrush;
        cardImage.Source = Host.CurrentCover;
        RefreshStyledNowPlaying();
    }

    private string TitleText() => AppMode.Movies && Host.Config.MenuTitle != "hidden" ? AppMode.Name : Host.Config.MenuTitle switch
    {
        "music" => L("menu.title_music"),
        "musicbee" => L("menu.title_musicbee"),
        _ => L("menu.title"),
    };

    /// <summary>"Buscar" e "Fila" podem ser escondidos do menu (Configurações → Menu principal). Os atalhos continuam valendo.</summary>
    private bool EntryVisible(int i) =>
        !(entries[i].IsSearch && !Host.Config.MenuShowSearch) && !(entries[i].TitleKey == "menu.queue" && !Host.Config.MenuShowQueue)
        && !(entries[i].IsYoutube && (!Host.Config.MenuShowYoutube || !PluginService.FeatureOn("youtube")))
        && !(entries[i].Action == "find" && !PluginService.All.Any(p => p.Enabled && p.IsSource))
        && !(entries[i].Action == "review" && !Host.ReviewItems().Any());

    /// <summary>O próximo item visível, andando na direção dada (circular).</summary>
    private int Step(int from, int direction)
    {
        for (int k = 1; k <= entries.Count; k++)
        {
            int j = ((from + direction * k) % entries.Count + entries.Count) % entries.Count;
            if (EntryVisible(j)) return j;
        }
        return from;
    }

    /// <summary>Segurar "voltar": uma barra enche no rodapé até o tempo acabar.</summary>
    public void BeginHoldVisual(int ms)
    {
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        holdScale.ScaleX = 0;
        holdBar.BeginAnimation(OpacityProperty, null);
        holdBar.Opacity = 1;
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, Motion.TvMs(ms)));
    }

    public void EndHoldVisual()
    {
        holdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        holdScale.ScaleX = 0;
        holdBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Motion.TvMs(160)));
    }

    /// <summary>Textos, cores e os glifos de atalho (que mudam conforme o último dispositivo usado).</summary>
    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        header.Text = Host.MenuText(TitleText());
        header.Foreground = style.DimBrush;
        header.FontFamily = style.TitleFont;
        header.Visibility = Host.Config.MenuTitle == "hidden" ? Visibility.Collapsed : Visibility.Visible;

        // Aparência: do usuário ou do tema (alinhamento, tamanho, altura e cartão)
        string align = (Host.Config.MenuAlign ?? style.Def.MenuAlign).ToLowerInvariant();
        HorizontalAlignment horizontal = align switch
        {
            "center" => HorizontalAlignment.Center,
            "right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };
        listPanel.HorizontalAlignment = horizontal;
        listHost.HorizontalAlignment = horizontal;
        header.HorizontalAlignment = horizontal;
        listSide = horizontal;

        // Texto à direita: o menu vai para o canto direito da tela, com a barra de seleção na borda direita de cada linha
        // (o cartão do que está tocando passa para a esquerda)
        rightLayout = align == "right";
        Grid.SetColumn(listHost, rightLayout ? 1 : 0);
        Grid.SetColumn(card, rightLayout ? 0 : 1);
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.Margin = rightLayout ? new Thickness(0, 0, 60, 0) : new Thickness(60, 0, 0, 0);
        for (int i = 0; i < rowGrids.Count; i++)
        {
            ColumnDefinitionCollection cols = rowGrids[i].ColumnDefinitions;
            cols[0].Width = rightLayout ? GridLength.Auto : new GridLength(26);
            cols[2].Width = rightLayout ? new GridLength(26) : GridLength.Auto;
            Grid.SetColumn(bars[i], rightLayout ? 2 : 0);
            Grid.SetColumn(labels[i], 1);
            Grid.SetColumn(shortcuts[i], rightLayout ? 0 : 2);
            bars[i].HorizontalAlignment = rightLayout ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            shortcuts[i].HorizontalAlignment = rightLayout ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }
        card.Visibility = style.Def.MenuCard && Host.CurrentTrack != null ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < entries.Count; i++)
        {
            rows[i].Visibility = EntryVisible(i) ? Visibility.Visible : Visibility.Collapsed;
            rows[i].Height = style.Def.MenuItemHeight;
            rows[i].CornerRadius = new CornerRadius(style.Def.RowRadius * 2);
            labels[i].FontSize = style.Def.MenuItemSize;
            labels[i].FontFamily = style.TitleFont;
            labels[i].HorizontalAlignment = horizontal;
            labels[i].Text = Host.MenuText(L(entries[i].TitleKey));
            bars[i].Background = style.AccentBrush;

            shortcuts[i].Content = null;
            if (entries[i].Shortcut is InputAction action)
            {
                string? binding = Host.PadActive ? Host.Input.PrimaryPad(action) : Host.Input.PrimaryKey(action);
                if (binding != null)
                {
                    shortcuts[i].Content = Host.PadActive
                        ? ButtonGlyph.ForPad(binding, Host.ButtonStyle, 26 * Host.Config.GlyphScale)
                        : ButtonGlyph.ForKey(binding, 26 * Host.Config.GlyphScale);
                }
            }
        }
        holdBar.Background = style.AccentBrush;
        if (!EntryVisible(selected)) selected = Step(selected, 1);   // o item escolhido foi escondido
        RefreshCard();
        UpdateSelection(animate: false);
        ApplyHomeStyle();

        // Mudou o tipo de fundo nas configurações enquanto o menu estava aberto
        if (visible && backgroundMode != Host.Config.MenuBackground) StartBackground();
    }

    private void UpdateSelection(bool animate = true)
    {
        ScreenTheme style = Host.Style;
        int ms = animate ? 200 : 0;
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < entries.Count; i++)
        {
            bool on = i == selected;
            labelBrushes[i].BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(on ? style.Text : style.Dim, Motion.TvMs(ms)));
            shifts[i].BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(on ? (rightLayout ? -22 : 22) : 0, Motion.TvMs(ms)) { EasingFunction = ease });   // o texto se afasta da borda onde está a barra
            bars[i].BeginAnimation(WidthProperty,
                new DoubleAnimation(on && style.Mark.UsesBar ? 5 : 0, Motion.TvMs(ms)) { EasingFunction = ease });
            style.Mark.Apply(rows[i], null, on, side: listSide, lead: 26, radius: style.Def.RowRadius * 2, barByCaller: true);
            shortcuts[i].Opacity = on ? 1 : 0.55;
        }
    }

    private void Activate()
    {
        Entry entry = entries[selected];
        if (entry.IsSearch) Host.StartSearch();
        else if (entry.IsYoutube) Host.OpenYoutube();
        else if (entry.Action == "find") Host.OpenFindMusic();
        else if (entry.Action == "review") Host.OpenReviewScreen();
        else if (entry.Target is ScreenId target) Host.Navigate(target);
        else Host.ExitApp();
    }

    public override bool HandleAction(InputAction action)
    {
        if (HomeStyle != "list") return HandleStyledAction(action);
        switch (action)
        {
            case InputAction.Up:
                selected = Step(selected, -1);
                UpdateSelection();
                return true;
            case InputAction.Down:
                selected = Step(selected, 1);
                UpdateSelection();
                return true;
            case InputAction.Accept:
                Activate();
                return true;
            case InputAction.ToggleLyrics:    // triângulo / Y: atalho para o "Tocando agora" (no Media Center, para a biblioteca)
                Host.Navigate(AppMode.Movies ? ScreenId.Videos : ScreenId.NowPlaying);
                return true;
        }
        return false;
    }

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            List<(InputAction, string)> hints = new()
            {
                (InputAction.Accept, "hint.select"),
                (InputAction.ToggleLyrics, "hint.now_playing"),
                (InputAction.Back, "hint.back"),
            };
            if (Host.Config.MenuHoldForMini) hints.Add((InputAction.Back, "hint.hold_mini"));   // segurar o mesmo botão
            if (HomeStyle == "shelf") hints.Insert(0, (InputAction.PrevTrack, "hint.home_menu"));   // LB / RB: the menu across the top
            return hints;
        }
    }
}
