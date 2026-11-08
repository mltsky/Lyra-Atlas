using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// Biblioteca com quatro abas (Artistas do álbum, Álbuns, Faixas, Playlists) e navegação em níveis:
/// Artistas → página do artista (álbuns, foto e biografia) → página do álbum (capa, faixas e discos);
/// Álbuns → página do álbum; Playlists → faixas da playlist. Voltar sobe um nível.
/// Cada lista pode ser grade, lista ou compacta e ter o tamanho ajustado; a ordenação tem dois níveis; o botão de opções
/// funciona em todos os níveis; as páginas do artista e do álbum podem ter fundo com a foto/capa.
/// </summary>
public sealed class LibraryScreen : ScreenPage
{
    private enum Kind { Artists, Albums, Tracks, Playlists, ArtistAlbums, AlbumTracks, PlaylistTracks }
    private enum CellType { None, ArtistTile, ArtistRow, AlbumTile, AlbumRow, TrackRow, AlbumList, PlaylistRow }

    private sealed record ViewState(Kind Kind, ArtistEntry? Artist = null, AlbumInfo? Album = null);
    private sealed record TabMemory(ViewState View, (ViewState State, int Cursor)[] Trail, int Cursor);

    private const int TabCount = 5;
    private static readonly string[] TabKeys = { "library.artists", "library.albums", "library.tracks", "library.playlists", "library.favorites" };

    private readonly PageBackdrop backdrop = new();
    private readonly Grid root = new();
    private readonly Border[] tabs = new Border[TabCount];
    private readonly TextBlock[] tabLabels = new TextBlock[TabCount];
    private readonly TextBlock subtitle = new() { FontSize = 18 };
    private readonly TextBlock countText = new() { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock statusText = new() { FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly VirtualGrid grid = new();
    private readonly TranslateTransform gridShift = new();
    private readonly Stack<(ViewState State, int Cursor)> trail = new();
    private readonly Dictionary<int, TabMemory> memory = new();

    // Painel lateral das páginas do artista e do álbum
    private readonly Grid content = new();
    private readonly ColumnDefinition detailColumn = new() { Width = new GridLength(0) };
    private readonly Border detail = new() { Width = 300, Margin = new Thickness(0, 14, 34, 0), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly ContentControl detailVisual = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock detailTitle = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock detailArtist = new() { FontSize = 17, FontWeight = FontWeights.Light, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock detailMeta = new() { FontSize = 14, FontWeight = FontWeights.Light, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock detailBio = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    private readonly ScrollViewer detailBioScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Image albumCover = new() { Stretch = Stretch.UniformToFill, Width = 300, Height = 300 };
    private readonly Border albumCoverHost = new() { Width = 300, Height = 300, ClipToBounds = false };
    private ShapedImage? artistPhoto;
    private string? detailCoverKey;
    private int detailVersion;
    private int backdropVersion;

    private int ActiveTabs => Host.Config.FavoritesTab ? TabCount : TabCount - 1;
    private bool OnFavoritesTab => tab == 4 && Host.Config.FavoritesTab;

    private ViewState view = new(Kind.Artists);
    private int tab;

    // Busca: filtra as listas principais (artistas, álbuns e faixas) pelo texto digitado
    private string query = "";
    private string[] queryTokens = Array.Empty<string>();
    private readonly int[] queryCounts = new int[3];
    private CellType cellType = CellType.None;
    private bool centerNext;

    // O que a grade mostra agora (a mesma lista usada para desenhar, abrir e adicionar à fila)
    private IReadOnlyList<ArtistEntry> shownArtists = Array.Empty<ArtistEntry>();
    private IReadOnlyList<AlbumInfo> shownAlbums = Array.Empty<AlbumInfo>();
    private IReadOnlyList<LibTrack> shownTracks = Array.Empty<LibTrack>();
    private List<object> albumItems = new();          // faixas e cabeçalhos de disco da página do álbum
    private List<int> itemTrackIndex = new();         // posição na lista de faixas (ou -1 para cabeçalho)

    // Playlists
    private List<PlaylistInfo> playlists = new();
    private List<LibTrack> playlistTracks = new();
    private PlaylistInfo? openPlaylist;
    private bool waitingPlaylist;

    private (string Artist, string? Album)? pendingJump;

    public LibraryScreen(IScreenHost host) : base(host)
    {
        Children.Add(backdrop);

        root.Margin = PageMargin;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        StackPanel tabBar = new() { Orientation = Orientation.Horizontal };
        for (int i = 0; i < TabCount; i++)
        {
            int index = i;
            TextBlock label = new() { FontSize = 34 };
            Border border = new()
            {
                Child = label,
                Padding = new Thickness(2, 0, 2, 6),
                Margin = new Thickness(0, 0, 36, 0),
                BorderThickness = new Thickness(0, 0, 0, 4),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            border.MouseLeftButtonUp += (_, _) => SwitchTab(index);
            tabs[i] = border;
            tabLabels[i] = label;
            tabBar.Children.Add(border);
        }
        root.Children.Add(tabBar);
        root.Children.Add(countText);

        Grid.SetRow(subtitle, 1);
        subtitle.Margin = new Thickness(0, 8, 0, 6);
        root.Children.Add(subtitle);

        // Área de conteúdo: painel lateral (opcional) + lista
        content.ColumnDefinitions.Add(detailColumn);
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        albumCoverHost.Child = albumCover;
        albumCoverHost.SizeChanged += (_, _) => CellHelper.RoundClip(albumCoverHost, Host.Style.Look.CoverRadius);
        detailBioScroll.Content = detailBio;
        StackPanel detailStack = new();
        detailStack.Children.Add(detailVisual);
        detailStack.Children.Add(detailTitle);
        detailStack.Children.Add(detailArtist);
        detailStack.Children.Add(detailMeta);
        detailStack.Children.Add(detailBioScroll);
        detail.Child = detailStack;
        content.Children.Add(detail);
        content.SizeChanged += (_, e) => detailBioScroll.MaxHeight = Math.Max(90, e.NewSize.Height - 360);

        grid.RenderTransform = gridShift;
        grid.Activated += index => Activate(index);
        grid.CursorChanged += OnCursorChanged;
        Grid.SetColumn(grid, 1);
        content.Children.Add(grid);
        EdgeFade.Attach(grid);   // esmaece o que as abas cortam em cima
        Grid.SetColumnSpan(statusText, 2);
        content.Children.Add(statusText);

        Grid.SetRow(content, 2);
        root.Children.Add(content);
        Children.Add(root);
    }

    // ------------------------------------------------------------ ciclo de vida

    public override void OnShow()
    {
        Host.EnsureLibrary();
        if (tab == 4 && !Host.Config.FavoritesTab)
        {
            tab = 0;
            trail.Clear();
            view = RootFor(0);
        }
        AlbumMarks.Current.Changed -= OnMarksChanged;
        AlbumMarks.Current.Changed += OnMarksChanged;
        ArtistMarks.Current.Changed -= OnMarksChanged;
        ArtistMarks.Current.Changed += OnMarksChanged;
        if (tab == 3) Host.Send(new { cmd = "get_playlists" });
        Restyle();
        if (!TryApplyJump()) ShowView(grid.CursorIndex, animate: false);
    }

    private void OnMarksChanged()
    {
        // favoritou ou deu nota: refaz os rótulos (e, na aba Favoritos, a própria lista)
        if (view.Kind == Kind.Artists && Host.Config.ArtistFilter == "favorites") ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
        else if (OnFavoritesTab && view.Kind == Kind.Albums) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
        else
        {
            UpdateDetail();
            grid.Refresh();
        }
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        root.Margin = PageMargin;
        subtitle.Foreground = style.SecondaryBrush;
        countText.Foreground = style.DimBrush;
        statusText.Foreground = style.SecondaryBrush;
        detailTitle.Foreground = style.TextBrush;
        detailArtist.Foreground = style.SecondaryBrush;
        detailMeta.Foreground = style.DimBrush;
        detailBio.Foreground = style.SecondaryBrush;
        CellHelper.RoundClip(albumCoverHost, style.Look.CoverRadius);
        UpdateHeader();
        grid.Refresh();
    }

    public override void DataChanged()
    {
        if (TryApplyJump()) return;
        RecountQuery();   // a biblioteca mudou (carregou, ou tags foram editadas): refaz as contagens da busca
        ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)), animate: false);
    }

    public override void PlayingChanged() => grid.Refresh();

    // ------------------------------------------------------------ abertura direta de uma aba (atalho de playlists)

    public void ShowTab(int index)
    {
        if (index == tab && trail.Count == 0) return;
        SwitchTab(index);
    }

    // ------------------------------------------------------------ playlists

    public void SetPlaylists(List<PlaylistInfo> list)
    {
        playlists = list;
        if (view.Kind == Kind.Playlists) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, list.Count - 1)), animate: false);
    }

    public void SetPlaylistTracks(string url, List<LibTrack> list)
    {
        if (openPlaylist == null || openPlaylist.Url != url) return;
        playlistTracks = list;
        waitingPlaylist = false;
        if (view.Kind == Kind.PlaylistTracks) ShowView(0, animate: false);
    }

    // ------------------------------------------------------------ ordenação (principal + segunda)

    private (string First, bool FirstDesc, string Second, bool SecondDesc) SortOf(int tabIndex)
    {
        AppConfig c = Host.Config;
        return tabIndex switch
        {
            0 => (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc),
            1 or 4 => (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc),
            _ => (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc),
        };
    }

    private void SetSort(int tabIndex, string first, bool firstDesc, string second, bool secondDesc)
    {
        AppConfig c = Host.Config;
        switch (tabIndex)
        {
            case 0: (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc) = (first, firstDesc, second, secondDesc); break;
            case 1:
            case 4: (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc) = (first, firstDesc, second, secondDesc); break;
            default: (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc) = (first, firstDesc, second, secondDesc); break;
        }
    }

    private static string[] FieldsOf(int tabIndex) => tabIndex switch
    {
        0 => LibraryService.ArtistSortFields,
        1 or 4 => LibraryService.AlbumSortFields,
        _ => LibraryService.TrackSortFields,
    };

    private static string Step(string[] options, string current, int delta)
    {
        int at = Math.Max(0, Array.IndexOf(options, current));
        return options[((at + delta) % options.Length + options.Length) % options.Length];
    }

    private IEnumerable<PopupItem> SortItems()
    {
        int t = tab;
        string[] fields = FieldsOf(t);
        string[] secondFields = new[] { "none" }.Concat(fields).ToArray();

        void Apply() => ShowView(0, animate: false);

        yield return new PopupItem
        {
            Label = L("sort.by"),
            Value = () => L("sort.field." + SortOf(t).First),
            KeepOpen = true,
            Change = d => { var s = SortOf(t); SetSort(t, Step(fields, s.First, d), s.FirstDesc, s.Second, s.SecondDesc); Apply(); },
        };
        yield return new PopupItem
        {
            Label = L("sort.order"),
            Value = () => L(SortOf(t).FirstDesc ? "sort.desc" : "sort.asc"),
            KeepOpen = true,
            Change = _ => { var s = SortOf(t); SetSort(t, s.First, !s.FirstDesc, s.Second, s.SecondDesc); Apply(); },
        };
        yield return new PopupItem
        {
            Label = L("sort.then"),
            Value = () => L("sort.field." + SortOf(t).Second),
            KeepOpen = true,
            Change = d => { var s = SortOf(t); SetSort(t, s.First, s.FirstDesc, Step(secondFields, s.Second, d), s.SecondDesc); Apply(); },
        };
        yield return new PopupItem
        {
            Label = L("sort.then_order"),
            Value = () => L(SortOf(t).SecondDesc ? "sort.desc" : "sort.asc"),
            KeepOpen = true,
            Change = _ => { var s = SortOf(t); SetSort(t, s.First, s.FirstDesc, s.Second, !s.SecondDesc); Apply(); },
        };
    }

    // ------------------------------------------------------------ aparência (modo e tamanho)

    private void Relayout()
    {
        int cursor = grid.CursorIndex;
        Host.RefreshStyle();
        ShowView(cursor, animate: false);
    }

    private PopupItem ModeItem(string[] modes, Func<string> get, Action<string> set) => new()
    {
        Label = L("library.view"),
        Value = () => L("library.mode." + get()),
        KeepOpen = true,
        Change = d => { set(Step(modes, get(), d)); Relayout(); },
    };

    private PopupItem SizeItem(Func<int> get, Action<int> set) => new()
    {
        Label = L("library.size"),
        Value = () => get() + "%",
        KeepOpen = true,
        Change = d => { set(Math.Clamp(get() + d * 10, 50, 200)); Relayout(); },
    };

    private IEnumerable<PopupItem> AppearanceItems()
    {
        AppConfig c = Host.Config;

        switch (view.Kind)
        {
            case Kind.Artists:
                yield return ModeItem(new[] { "grid", "list" }, () => Host.Style.Look.ArtistsView, v => c.ArtistsView = v);
                yield return SizeItem(() => Host.Style.Look.ArtistsScale, v => c.ArtistsScale = v);
                break;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                yield return ModeItem(new[] { "grid", "list" }, () => Host.Style.Look.AlbumsView, v => c.AlbumsView = v);
                yield return SizeItem(() => Host.Style.Look.AlbumsScale, v => c.AlbumsScale = v);
                break;
            case Kind.Tracks:
            case Kind.PlaylistTracks:
                yield return ModeItem(new[] { "list", "compact" }, () => Host.Style.Look.TracksView, v => c.TracksView = v);
                yield return SizeItem(() => Host.Style.Look.TracksScale, v => c.TracksScale = v);
                yield return new PopupItem
                {
                    Label = L("library.row_covers"),
                    Value = () => L(Host.Style.Look.TracksCovers ? "value.on" : "value.off"),
                    KeepOpen = true,
                    Change = _ => { c.TracksCovers = !Host.Style.Look.TracksCovers; Relayout(); },
                };
                break;
            case Kind.AlbumTracks:
                yield return SizeItem(() => Host.Style.Look.AlbumTracksScale, v => c.AlbumTracksScale = v);
                yield return new PopupItem
                {
                    Label = L("library.row_covers"),
                    Value = () => L(Host.Style.Look.AlbumTrackCovers ? "value.on" : "value.off"),
                    KeepOpen = true,
                    Change = _ => { c.AlbumTrackCovers = !Host.Style.Look.AlbumTrackCovers; Relayout(); },
                };
                break;
        }
    }

    private IEnumerable<LibTrack> ContextTracks() => view.Kind switch
    {
        Kind.ArtistAlbums => view.Artist!.Albums.SelectMany(a => a.Tracks),
        Kind.AlbumTracks => view.Album!.Tracks,
        Kind.PlaylistTracks => playlistTracks,
        _ => Enumerable.Empty<LibTrack>(),
    };

    private string? ContextArtistName() => view.Kind switch
    {
        Kind.ArtistAlbums => view.Artist?.Name,
        Kind.Artists when shownArtists.Count > 0 && grid.CursorIndex < shownArtists.Count => shownArtists[grid.CursorIndex].Name,
        _ => null,
    };

    /// <summary>Opções da tela em qualquer nível: ordenar (nas listas principais), aparência, tocar tudo, foto do artista e ir para a fila.</summary>
    /// <summary>
    /// OPÇÕES (selecionar/voltar, tecla O): o que muda a APARÊNCIA da lista: ordenação (nas listas principais), modo e tamanho,
    /// foto/fundo do artista e ir para a fila. As ações da faixa/álbum selecionado ficam nas "Opções da faixa" (quadrado/X).
    /// </summary>
    private void OpenOptions()
    {
        if (view.Kind == Kind.Playlists) return;   // a lista de playlists não tem opções de exibição (só depois de abrir uma)
        bool isPlaylistView = view.Kind is Kind.PlaylistTracks;
        if (!isPlaylistView && !Host.Library.Loaded) return;

        List<PopupItem> items = new();
        bool atRoot = trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks;
        if (atRoot) items.Add(new PopupItem { Label = L("search.title"), Activate = OpenSearch });
        if (atRoot) items.AddRange(SortItems());
        if (atRoot && view.Kind == Kind.Artists)
        {
            items.Add(new PopupItem
            {
                Label = L("library.artist_filter"),
                Value = () => L("value.artistfilter_" + Host.Config.ArtistFilter),
                KeepOpen = true,
                Change = d =>
                {
                    Host.Config.ArtistFilter = Host.Config.ArtistFilter == "all" ? "favorites" : "all";
                    ShowView(0, animate: false);
                },
            });
        }
        if (atRoot && view.Kind == Kind.Albums && !OnFavoritesTab)
        {
            string[] filters = { "all", "favorites", "rated" };
            items.Add(new PopupItem
            {
                Label = L("library.album_filter"),
                Value = () => L("value.albumfilter_" + Host.Config.AlbumFilter),
                KeepOpen = true,
                Change = d =>
                {
                    Host.Config.AlbumFilter = Step(filters, Host.Config.AlbumFilter, d);
                    RecountQuery();
                    ShowView(0, animate: false);
                },
            });
        }
        items.AddRange(AppearanceItems());

        items.Add(new PopupItem { Label = L("library.go_queue"), Activate = () => Host.Navigate(ScreenId.Queue) });

        Host.ShowPopup(L("library.options"), items);   // sempre "Opções de exibição", em qualquer página
    }

    /// <summary>
    /// OPÇÕES DA FAIXA (quadrado/X, tecla T): ações sobre o que está selecionado: a faixa (tocar só ela, fila, favoritar, banir),
    /// o disco, o álbum ou o artista (tocar, embaralhar, adicionar à fila). Nas páginas do álbum/artista/playlist também há "tocar tudo".
    /// </summary>
    /// <summary>Favoritar e dar nota ao álbum (guardados no HTPC Player).</summary>
    private PopupItem AlbumFavoriteItem(AlbumInfo album)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = L("library.album_favorite"),
            Kind = "favorite",
            Value = () => HeartStyle.Glyph(marks.IsFavorite(album)),
            KeepOpen = true,
            Change = _ => marks.SetFavorite(album, !marks.IsFavorite(album)),
            Activate = () => marks.SetFavorite(album, !marks.IsFavorite(album)),
        };
    }

    private PopupItem AlbumRatingItem(AlbumInfo album)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = L("library.album_rating"),
            Kind = "rating",
            ValueStars = () => marks.HalvesOf(album),
            KeepOpen = true,
            Change = d => marks.SetHalves(album, Math.Clamp(marks.HalvesOf(album) + d, 0, 10)),
            Activate = () => marks.SetHalves(album, (marks.HalvesOf(album) + 1) % 11),
        };
    }

    /// <summary>Favoritar o artista (guardado no HTPC Player).</summary>
    private static PopupItem ArtistFavoriteItem(string name, Localizer loc) => new()
    {
        Label = loc["library.artist_favorite"],
        Kind = "favorite",
        Value = () => HeartStyle.Glyph(ArtistMarks.Current.IsFavorite(name)),
        KeepOpen = true,
        Change = _ => ArtistMarks.Current.Toggle(name),
        Activate = () => ArtistMarks.Current.Toggle(name),
    };

    /// <summary>O álbum do item selecionado: o tile do álbum, o álbum aberto ou o álbum da faixa selecionada.</summary>
    private AlbumInfo? ContextAlbum()
    {
        if (view.Kind == Kind.AlbumTracks && view.Album != null) return view.Album;
        if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < shownAlbums.Count) return shownAlbums[grid.CursorIndex];
        if (SelectedTrack() is LibTrack track) return Host.Library.AlbumOf(track.Url);
        return null;
    }

    private void ToggleFavoriteAlbumSelected()
    {
        AlbumInfo? album = ContextAlbum();
        if (album == null)
        {
            Host.ShowToast(L("toast.album_not_found"));
            return;
        }
        bool value = !AlbumMarks.Current.IsFavorite(album);
        AlbumMarks.Current.SetFavorite(album, value);
        Host.ShowToast(L(value ? "toast.album_favorited" : "toast.album_unfavorited"));
    }

    /// <summary>Nota da faixa (estrelas, meio ponto) no menu: muda a nota no MusicBee.</summary>
    private PopupItem TrackRatingItem(LibTrack track) => new()
    {
        Label = L("library.track_rating"),
        Kind = "rating",
        ValueStars = () => (int)Math.Round(track.Rating * 2),
        KeepOpen = true,
        Change = d => SetTrackHalves(track, Math.Clamp((int)Math.Round(track.Rating * 2) + d, 0, 10)),
        Activate = () => SetTrackHalves(track, ((int)Math.Round(track.Rating * 2) + 1) % 11),
    };

    private void SetTrackHalves(LibTrack track, int halves)
    {
        track.Rating = halves / 2.0;
        Host.SetTrackRating(track.Url, halves);
        grid.Refresh();
    }

    /// <summary>Opção "agrupar notas": notas juntas, depois os favoritos e, por último, banir.</summary>
    private static List<PopupItem> OrderRatings(List<PopupItem> items) =>
        items.OrderBy(i => i.Kind switch { "rating" => 0, "ban" => 2, _ => 1 }).ToList();

    private void OpenTrackOptions()
    {
        if (grid.Count == 0) return;
        List<PopupItem> queue = new(), trackOpts = new(), favorites = new(), tagging = new(), artistOpts = new();
        string title = L("library.track_options");
        AlbumInfo? album = null;       // álbum com favorito/nota: o tile do álbum, ou a página do álbum
        string? artistName = null;     // artista: o tile do artista, ou a página do artista

        if (SelectedTrack() is LibTrack track)
        {
            title = track.DisplayTitle;
            trackOpts.Add(new PopupItem { Label = L("library.opt_play_only"), Activate = () => Host.PlayTracks(new[] { track.Url }, 0) });
            trackOpts.Add(new PopupItem
            {
                Label = L("library.play_mode"),
                Value = () => L("value.playmode_" + Host.Config.TrackPlayMode),
                KeepOpen = true,
                Change = _ => Host.Config.TrackPlayMode = Host.Config.TrackPlayMode == "only_track" ? "from_here" : "only_track",
            });
            favorites.Add(new PopupItem
            {
                Label = L("library.track_favorite"),
                Kind = "favorite",
                Value = () => HeartStyle.Glyph(track.Favorite),
                KeepOpen = true,
                Change = _ => ToggleFavoriteSelected(),
                Activate = ToggleFavoriteSelected,
            });
            favorites.Add(new PopupItem
            {
                Label = L("library.track_ban"),
                Kind = "ban",
                Value = () => track.Banned ? "⊘" : "○",
                KeepOpen = true,
                Change = _ => ToggleBanSelected(),
                Activate = ToggleBanSelected,
            });
            favorites.Add(TrackRatingItem(track));
            queue.Add(new PopupItem { Label = L("library.opt_queue_this"), Activate = () => Host.AddToQueue(new[] { track.Url }) });
            queue.Add(new PopupItem { Label = L("library.opt_play_next"), Activate = () => Host.QueueWith(QueueMode.Next, new[] { track.Url }) });
            tagging.Add(new PopupItem { Label = L("tags.edit_track"), Activate = () => Host.EditTags(new[] { track }, false, track.DisplayTitle) });

            // só na página do álbum: favorito e nota do álbum também
            if (view.Kind == Kind.AlbumTracks && view.Album != null) album = view.Album;
        }
        else
        {
            List<string> urls = SelectedUrls();
            if (urls.Count == 0) return;

            string kindKey = view.Kind switch
            {
                Kind.Artists => "artist",
                Kind.AlbumTracks => "disc",   // cabeçalho de disco
                _ => "album",
            };
            title = view.Kind switch
            {
                Kind.Artists when grid.CursorIndex < shownArtists.Count => shownArtists[grid.CursorIndex].Name,
                Kind.Albums or Kind.ArtistAlbums when grid.CursorIndex < shownAlbums.Count => CellHelper.AlbumName(shownAlbums[grid.CursorIndex], Host.Loc),
                _ => title,
            };
            queue.Add(new PopupItem { Label = L("library.opt_play_" + kindKey), Activate = () => Host.PlayTracks(urls.Take(2000).ToList(), 0) });
            if (kindKey != "disc")
                queue.Add(new PopupItem { Label = L("library.opt_shuffle_" + kindKey), Activate = () => Host.QueueWith(QueueMode.Shuffle, urls) });
            queue.Add(new PopupItem { Label = L("library.opt_queue_" + kindKey), Activate = () => Host.AddToQueue(urls) });
            queue.Add(new PopupItem { Label = L("library.opt_next_" + kindKey), Activate = () => Host.QueueWith(QueueMode.Next, urls) });

            if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < shownAlbums.Count) album = shownAlbums[grid.CursorIndex];
            artistName = ContextArtistName();   // tile do artista ou página do artista
        }

        if (album != null)
        {
            favorites.Add(AlbumFavoriteItem(album));
            favorites.Add(AlbumRatingItem(album));
            AlbumInfo pickedAlbum = album;
            tagging.Add(new PopupItem { Label = L("tags.edit_album"), Activate = () => Host.EditTags(pickedAlbum.Tracks, true, CellHelper.AlbumName(pickedAlbum, Host.Loc)) });
        }

        List<PopupItem> plugins = new();
        if (SelectedTrack() is LibTrack pluginTrack) plugins.AddRange(Host.PluginItems(PluginContext.FromTrack(pluginTrack)));
        else if (album != null) plugins.AddRange(Host.PluginItems(PluginContext.FromAlbum(album)));
        if (!string.IsNullOrWhiteSpace(artistName)) plugins.AddRange(Host.PluginItems(PluginContext.FromArtist(artistName)));

        if (!string.IsNullOrWhiteSpace(artistName))
        {
            string pickedArtist = artistName;
            favorites.Add(ArtistFavoriteItem(pickedArtist, Host.Loc));
            artistOpts.Add(new PopupItem { Label = L("library.choose_picture"), Activate = () => Host.ChooseArtistPicture(pickedArtist) });
            artistOpts.Add(new PopupItem { Label = L("library.choose_background"), Activate = () => Host.ChooseArtistBackground(pickedArtist) });
        }

        // Editar a romanização dos nomes do item selecionado (título, artista, álbum)
        List<string> romanNames = SelectedNames();
        if (romanNames.Any(Romanizer.NeedsRomanization))
            tagging.Add(new PopupItem { Label = L("roman.edit"), Activate = () => Host.EditRomanization(romanNames) });

        // Páginas do artista, do álbum e da playlist: o conjunto todo
        if (view.Kind is Kind.ArtistAlbums or Kind.AlbumTracks or Kind.PlaylistTracks)
        {
            List<string> all = ContextTracks().Select(t => t.Url).ToList();
            if (all.Count > 0)
            {
                queue.Add(new PopupItem { Label = L("library.play_all"), Activate = () => Host.PlayTracks(all.Take(2000).ToList(), 0) });
                queue.Add(new PopupItem { Label = L("library.shuffle_all"), Activate = () => Host.QueueWith(QueueMode.Shuffle, all) });
                queue.Add(new PopupItem { Label = L("library.add_all"), Activate = () => Host.AddToQueue(all) });
            }
        }

        if (Host.Config.MenuGroupRatings) favorites = OrderRatings(favorites);
        bool optWord = Host.Config.MenuHeaderOptionsWord;
        string kindTitle = L(view.Kind switch
        {
            Kind.Artists => optWord ? "hint.artist_options" : "menu.kind_artist",
            Kind.Albums or Kind.ArtistAlbums => optWord ? "hint.album_options" : "menu.kind_album",
            _ => optWord ? "hint.track_options" : "menu.kind_track",
        });
        MenuGroups.Show((t, list) => Host.ShowPopup(t, list), title, new (string, List<PopupItem>)[]
        {
            (L("library.cat_track"), trackOpts),
            (L("library.cat_queue"), queue),
            (L("library.cat_favorites"), favorites),
            (L("library.cat_tagging"), tagging),
            (L("library.cat_artist"), artistOpts),
            (L("library.cat_plugins"), plugins),
        }, L("hint.back"), Host.Config.MenuFlattenSingle, kindTitle, Host.Config.MenuHeader);
    }

    // ------------------------------------------------------------ busca por letra (gatilhos LT/RT)

    private string? KeyAt(int i)
    {
        AppConfig c = Host.Config;
        switch (view.Kind)
        {
            case Kind.Artists:
                return i < shownArtists.Count ? shownArtists[i].Name : null;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                if (i >= shownAlbums.Count) return null;
                return view.Kind == Kind.Albums && c.SortAlbums == "artist" ? shownAlbums[i].Artist : shownAlbums[i].Title;
            case Kind.Tracks:
                if (i >= shownTracks.Count) return null;
                return c.SortTracks switch { "artist" => shownTracks[i].Artist, "album" => shownTracks[i].Album, _ => shownTracks[i].DisplayTitle };
            case Kind.PlaylistTracks:
                return i < playlistTracks.Count ? playlistTracks[i].DisplayTitle : null;
            case Kind.Playlists:
                return i < playlists.Count ? playlists[i].Name : null;
            default:
                return null;   // páginas de álbum: poucas faixas, a busca não faz sentido
        }
    }

    private static char LetterOf(string? text)
    {
        string t = (text ?? "").TrimStart();
        char c = t.Length > 0 ? char.ToUpperInvariant(t[0]) : '#';
        return char.IsLetter(c) ? c : '#';
    }

    /// <summary>Pula para o começo do próximo (ou do anterior) grupo de itens com a mesma letra inicial.</summary>
    private void JumpLetter(int direction)
    {
        if (grid.Count == 0 || KeyAt(grid.CursorIndex) == null) return;
        int index = grid.CursorIndex;
        char current = LetterOf(KeyAt(index));

        if (direction > 0)
        {
            for (int i = index + 1; i < grid.Count; i++)
            {
                if (LetterOf(KeyAt(i)) == current) continue;
                grid.SetCursor(i);
                return;
            }
            return;
        }

        // Para trás: sai do grupo atual (se já está no começo dele) e vai até o começo do grupo anterior
        int at = index;
        while (at > 0 && LetterOf(KeyAt(at - 1)) == current) at--;
        if (at < index) { grid.SetCursor(at); return; }   // estava no meio do grupo: vai ao começo dele
        if (at == 0) return;

        char previous = LetterOf(KeyAt(at - 1));
        int start = at - 1;
        while (start > 0 && LetterOf(KeyAt(start - 1)) == previous) start--;
        grid.SetCursor(start);
    }

    // ------------------------------------------------------------ durações na aba Faixas (pedidas aos poucos)

    private readonly HashSet<string> lengthRequested = new();
    private readonly List<string> lengthPending = new();
    private System.Windows.Threading.DispatcherTimer? lengthTimer;

    /// <summary>Uma linha de faixa apareceu sem duração: anota para pedir ao MusicBee junto com as vizinhas (sem pedir 20 mil de uma vez).</summary>
    private void NoteLength(LibTrack track)
    {
        if (track.Length.Length > 0 || !lengthRequested.Add(track.Url)) return;
        lengthPending.Add(track.Url);

        lengthTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        lengthTimer.Tick -= FlushLengths;
        lengthTimer.Tick += FlushLengths;
        lengthTimer.Stop();
        lengthTimer.Start();   // espera a rolagem sossegar
    }

    private void FlushLengths(object? sender, EventArgs e)
    {
        lengthTimer?.Stop();
        if (lengthPending.Count == 0) return;
        List<string> batch = lengthPending.TakeLast(120).ToList();   // as mais recentes são as que estão na tela
        lengthPending.Clear();
        Host.RequestTrackLengths(batch);
    }

    // ------------------------------------------------------------ cabeçalho e painel lateral

    private void UpdateHeader()
    {
        ScreenTheme style = Host.Style;
        string tabStyle = (Host.Config.TabStyle ?? style.Ui.TabStyle).ToLowerInvariant();
        for (int i = 0; i < TabCount; i++)
        {
            bool on = i == tab;
            tabs[i].Visibility = i == 4 && !Host.Config.FavoritesTab ? Visibility.Collapsed : Visibility.Visible;
            string text = Host.TabText(L(TabKeys[i]));
            if (Searching && i < 3) text += "  " + queryCounts[i];   // quantos resultados a busca achou em cada aba
            tabLabels[i].FontSize = style.Def.TitleSize;
            tabLabels[i].FontFamily = style.TitleFont;
            tabLabels[i].Text = text;
            tabLabels[i].Foreground = on ? style.TextBrush : style.DimBrush;
            ApplyTabStyle(tabs[i], tabLabels[i], on, tabStyle, style);
        }

        // Nas páginas do artista e do álbum o painel ao lado já mostra o nome; as playlists mostram o título; com busca ativa, o texto buscado
        subtitle.Text = view.Kind == Kind.PlaylistTracks ? openPlaylist?.Name ?? ""
            : Searching && trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks ? "🔍  " + query : "";

        // O contador fica alinhado com o CENTRO VERTICAL do texto das abas (e não com a base da borda delas)
        double tabTextHeight = style.Def.TitleSize * 1.36;
        double countHeight = countText.FontSize * 1.36;
        countText.Margin = new Thickness(0, Math.Max(0, (tabTextHeight - countHeight) / 2), 0, 0);
        subtitle.Visibility = subtitle.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Aparência das abas: sublinhado (padrão), pílula ou só o texto.</summary>
    private static void ApplyTabStyle(Border border, TextBlock label, bool on, string tabStyle, ScreenTheme style)
    {
        switch (tabStyle)
        {
            case "pill":
                border.BorderThickness = new Thickness(0);
                border.CornerRadius = new CornerRadius(999);
                border.Padding = new Thickness(18, 3, 18, 5);
                border.Margin = new Thickness(0, 0, 10, 0);
                border.Background = on ? CellHelper.Brush(Color.FromArgb(0x48, style.Accent.R, style.Accent.G, style.Accent.B)) : Brushes.Transparent;
                border.BorderBrush = Brushes.Transparent;
                label.FontWeight = FontWeights.Normal;
                break;
            case "plain":
                border.BorderThickness = new Thickness(0);
                border.CornerRadius = new CornerRadius(0);
                border.Padding = new Thickness(2, 0, 2, 6);
                border.Margin = new Thickness(0, 0, 36, 0);
                border.Background = Brushes.Transparent;
                border.BorderBrush = Brushes.Transparent;
                label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Light;
                break;
            default:
                border.BorderThickness = new Thickness(0, 0, 0, 4);
                border.CornerRadius = new CornerRadius(0);
                border.Padding = new Thickness(2, 0, 2, 6);
                border.Margin = new Thickness(0, 0, 36, 0);
                border.Background = Brushes.Transparent;
                border.BorderBrush = on ? style.AccentBrush : Brushes.Transparent;
                label.FontWeight = FontWeights.Normal;
                break;
        }
    }

    private string LangCode() => Host.Config.Language == "auto" ? Host.Loc.Language : Host.Config.Language;

    private void UpdateDetail()
    {
        int version = ++detailVersion;
        bool show = view.Kind is Kind.ArtistAlbums or Kind.AlbumTracks;
        detail.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        detailColumn.Width = show ? GridLength.Auto : new GridLength(0);
        detailBioScroll.Visibility = Visibility.Collapsed;
        if (!show) return;

        ScreenTheme style = Host.Style;
        if (view.Kind == Kind.ArtistAlbums && view.Artist is ArtistEntry artist)
        {
            artistPhoto = new ShapedImage(200, style.ArtistShape);
            detailVisual.Content = artistPhoto;
            detailTitle.Text = artist.Name;
            detailArtist.Text = Host.Loc.Format("library.artist_counts", artist.Albums.Count, artist.TrackCount);
            detailMeta.Text = "";
            detailBio.Text = "";
            detailBioScroll.Visibility = Visibility.Visible;
            SmoothScroll.Reset(detailBioScroll);

            ShapedImage target = artistPhoto;
            Host.Covers.Request(artist.CoverUrl, bitmap =>
            {
                if (version == detailVersion && bitmap != null && target.Source == null) target.Source = bitmap;
            });
            _ = LoadArtistDetailAsync(artist.Name, target, version);
        }
        else if (view.Album is AlbumInfo album)
        {
            detailVisual.Content = albumCoverHost;
            detailTitle.Text = CellHelper.AlbumName(album, Host.Loc);
            detailArtist.Text = album.Artist;

            string meta = CellHelper.AlbumMeta(album, Host.Loc);
            string count = Host.Loc.Format("library.count_tracks", album.Tracks.Count);
            detailMeta.Text = meta.Length > 0 ? meta + " · " + count : count;

            detailCoverKey = null;
            albumCover.Source = null;
            ShowDetailCover(album.CoverUrl, version);
        }
    }

    /// <summary>Mostra a capa na página do álbum (discos diferentes podem ter capas diferentes).</summary>
    private void ShowDetailCover(string key, int version)
    {
        if (detailCoverKey == key) return;
        detailCoverKey = key;
        Host.Covers.Request(key, bitmap =>
        {
            if (version != detailVersion || detailCoverKey != key || bitmap == null) return;
            albumCover.Source = bitmap;
            CellHelper.FadeIn(albumCover, 200);
        });
    }

    /// <summary>Na página do álbum, a capa do painel acompanha o disco da faixa selecionada.</summary>
    private void OnCursorChanged(int index)
    {
        if (view.Kind != Kind.AlbumTracks || index < 0 || index >= albumItems.Count) return;

        LibTrack? track = albumItems[index] as LibTrack;
        if (track == null && albumItems[index] is DiscHeader header)
            track = view.Album!.Tracks.FirstOrDefault(t => t.DiscNo == header.Disc);
        if (track != null && track.CoverUrl.Length > 0) ShowDetailCover(track.CoverUrl, detailVersion);
    }

    private async Task LoadArtistDetailAsync(string name, ShapedImage target, int version)
    {
        ArtistData? data = await Host.Artists.GetAsync(name, LangCode(), Host.Config.AudioDbKey);
        if (version != detailVersion) return;

        if (data?.Thumb != null) target.Source = data.Thumb;

        string text = data?.Bio ?? L("bio.none");
        if (data != null && data.Bio != null && Host.Config.ShowBioSource && !string.IsNullOrEmpty(data.BioSource)) text += "\n\n— " + data.BioSource;
        detailBio.Text = text;
    }

    // ------------------------------------------------------------ fundo da página (foto do artista, capa ou cores do álbum)

    private void UpdateBackdrop()
    {
        int version = ++backdropVersion;
        AppConfig c = Host.Config;

        if (view.Kind == Kind.ArtistAlbums && c.ArtistPageBackground == "photo" && view.Artist != null)
            _ = ArtistBackdropAsync(view.Artist, version);
        else if (view.Kind == Kind.AlbumTracks && c.AlbumPageBackground != "off" && view.Album != null)
            AlbumBackdrop(view.Album, version, c.AlbumPageBackground);
        else
            backdrop.Clear();
    }

    private async Task ArtistBackdropAsync(ArtistEntry artist, int version)
    {
        try
        {
            ArtistData? data = await Host.Artists.GetAsync(artist.Name, LangCode(), Host.Config.AudioDbKey);
            if (version != backdropVersion) return;

            BitmapSource? image = data?.Background ?? data?.Fanart.FirstOrDefault() ?? data?.Thumb;   // 1º o fundo escolhido
            if (image == null)
            {
                // Sem foto do artista: usa a capa do primeiro álbum
                Host.Covers.Request(artist.CoverUrl, bitmap =>
                {
                    if (version != backdropVersion || bitmap == null) return;
                    _ = ShowBlurredAsync(bitmap, 40, version);
                });
                return;
            }
            await ShowBlurredAsync(image, 16, version);
        }
        catch
        {
            // sem internet: o fundo simplesmente não aparece
        }
    }

    private async Task ShowBlurredAsync(BitmapSource source, double strength, int version)
    {
        (BitmapSource blurred, double luminance) = await PageBackdrop.BlurAsync(source, strength);
        if (version != backdropVersion) return;
        backdrop.Dim = Host.BackdropDim(luminance);   // o mesmo escurecimento adaptativo do resto do aplicativo
        backdrop.ShowImage(blurred);
    }

    private void AlbumBackdrop(AlbumInfo album, int version, string mode)
    {
        Host.Covers.Request(album.CoverUrl, bitmap =>
        {
            if (version != backdropVersion || bitmap == null) return;
            if (mode == "colors")
            {
                ImageStats stats = ImageTools.Analyze(bitmap);
                backdrop.Dim = Host.BackdropDim(stats.Luminance * 0.6);   // o degradê já é escurecido: conta menos que uma foto
                backdrop.ShowBrush(PageBackdrop.GradientFrom(stats.Palette));
            }
            else
            {
                _ = ShowBlurredAsync(bitmap, 42, version);
            }
        });
    }

    // ------------------------------------------------------------ montagem da vista atual

    private void EnsureCells(CellType type)
    {
        if (cellType == type) return;
        cellType = type;
        grid.ResetCells();
        grid.CreateCell = type switch
        {
            CellType.ArtistTile => () => new ArtistCell(),
            CellType.ArtistRow => () => new ArtistRow(),
            CellType.AlbumTile => () => new AlbumCell(),
            CellType.AlbumRow => () => new AlbumRow(),
            CellType.AlbumList => () => new AlbumListRow(),
            CellType.PlaylistRow => () => new ListRow(),
            _ => () => new TrackRow(),
        };
    }

    /// <param name="center">Centraliza o item selecionado (ao voltar de uma página) em vez de só deixá-lo visível.</param>
    private void ShowView(int cursor, bool animate = true, bool center = false)
    {
        UpdateHeader();
        LibraryService library = Host.Library;
        centerNext = center;

        bool isPlaylistView = view.Kind is Kind.Playlists or Kind.PlaylistTracks;
        if (!isPlaylistView && !library.Loaded)
        {
            grid.ResetCells();
            cellType = CellType.None;
            grid.SetItems(0);
            countText.Text = "";
            detail.Visibility = Visibility.Collapsed;
            detailColumn.Width = new GridLength(0);
            backdrop.Clear();
            statusText.Text = library.Loading
                ? Host.Loc.Format("library.loading", library.LoadedCount, library.TotalCount)
                : L("library.not_loaded");
            statusText.Visibility = Visibility.Visible;
            return;
        }

        statusText.Visibility = Visibility.Collapsed;
        if (!isPlaylistView && library.Tracks.Count == 0)
        {
            statusText.Text = L("library.empty");
            statusText.Visibility = Visibility.Visible;
        }

        UpdateDetail();
        UpdateBackdrop();
        AppConfig c = Host.Config;

        switch (view.Kind)
        {
            case Kind.Artists:
                shownArtists = FilterArtists(library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc));
                ConfigureArtists(shownArtists, cursor);
                break;
            case Kind.Albums:
                shownAlbums = FilterAlbums(library.GetAlbums(c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc), OnFavoritesTab ? "favorites" : c.AlbumFilter);
                ConfigureAlbums(shownAlbums, cursor);
                break;
            case Kind.ArtistAlbums:
                shownAlbums = view.Artist!.Albums;
                ConfigureAlbums(shownAlbums, cursor);
                break;
            case Kind.Tracks:
                shownTracks = FilterTracks(library.GetTracks(c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc));
                ConfigureTracks(shownTracks, cursor);
                break;
            case Kind.AlbumTracks:
                BuildAlbumItems(view.Album!);
                ConfigureAlbumList(view.Album!, cursor);

                // As durações não vêm com a biblioteca inteira (pesaria); pedimos só as deste álbum
                List<string> withoutLength = view.Album!.Tracks.Where(t => t.Length.Length == 0).Select(t => t.Url).ToList();
                if (withoutLength.Count > 0) Host.RequestTrackLengths(withoutLength);
                break;
            case Kind.Playlists:
                ConfigurePlaylists(cursor);
                break;
            case Kind.PlaylistTracks:
                shownTracks = playlistTracks;
                ConfigureTracks(shownTracks, cursor);
                if (waitingPlaylist)
                {
                    statusText.Text = L("playlists.loading");
                    statusText.Visibility = Visibility.Visible;
                }
                break;
        }

        if (OnFavoritesTab && view.Kind == Kind.Albums && grid.Count == 0 && !Searching)
        {
            statusText.Text = L("library.no_favorites");
            statusText.Visibility = Visibility.Visible;
        }

        if (Searching && trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks && grid.Count == 0)
        {
            statusText.Text = Host.Loc.Format("search.no_results", query);
            statusText.Visibility = Visibility.Visible;
        }

        if (animate) SlideIn();
        Host.RefreshHints();
    }

    private void SlideIn()
    {
        grid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        gridShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void ConfigureArtists(IReadOnlyList<ArtistEntry> artists, int cursor)
    {
        LibraryLook look = Host.Style.Look;
        double scale = look.ArtistsScale / 100.0;

        if (look.ArtistsAsList)
        {
            double height = Math.Round(Math.Max(34, 60 * scale));
            EnsureCells(CellType.ArtistRow);
            grid.MinCellWidth = 100000;
            grid.Gap = 4;
            grid.HeightForWidth = _ => height;
            grid.BindCell = (cell, i, isCursor) => ((ArtistRow)cell).Bind(artists[i], isCursor, Host, height);
        }
        else
        {
            EnsureCells(CellType.ArtistTile);
            grid.MinCellWidth = 230 * scale;
            grid.Gap = 18;
            grid.HeightForWidth = width => ArtistCell.PhotoSizeFor(width) + ArtistCell.Extra + 12;
            grid.BindCell = (cell, i, isCursor) => ((ArtistCell)cell).Bind(artists[i], isCursor, Host, grid.CellWidth);
        }
        grid.SetItems(artists.Count, cursor, centerNext);
        countText.Text = Host.Loc.Format("library.count_artists", artists.Count);
    }

    private void ConfigureAlbums(IReadOnlyList<AlbumInfo> albums, int cursor)
    {
        LibraryLook look = Host.Style.Look;
        double scale = look.AlbumsScale / 100.0;

        if (look.AlbumsAsList)
        {
            double height = Math.Round(Math.Max(36, 64 * scale));
            EnsureCells(CellType.AlbumRow);
            grid.MinCellWidth = 100000;
            grid.Gap = 4;
            grid.HeightForWidth = _ => height;
            grid.BindCell = (cell, i, isCursor) => ((AlbumRow)cell).Bind(albums[i], isCursor, Host, height);
        }
        else
        {
            EnsureCells(CellType.AlbumTile);
            grid.MinCellWidth = 200 * scale;
            grid.Gap = 20;
            grid.HeightForWidth = width => width + (look.CaptionOverlay ? 0 : AlbumCell.CaptionHeight(look));
            grid.BindCell = (cell, i, isCursor) => ((AlbumCell)cell).Bind(albums[i], isCursor, Host);
        }
        grid.SetItems(albums.Count, cursor, centerNext);
        countText.Text = Host.Loc.Format("library.count_albums", albums.Count);
    }

    private void ConfigureTracks(IReadOnlyList<LibTrack> tracks, int cursor)
    {
        LibraryLook look = Host.Style.Look;
        double height = Math.Round(Math.Max(28, (look.TracksCompact ? 40 : 58) * look.TracksScale / 100.0));
        bool covers = !look.TracksCompact && look.TracksCovers;

        EnsureCells(CellType.TrackRow);
        grid.MinCellWidth = 100000;      // uma coluna só
        grid.Gap = 4;
        grid.HeightForWidth = _ => height;
        grid.BindCell = (cell, i, isCursor) =>
        {
            LibTrack t = tracks[i];
            NoteLength(t);
            ((TrackRow)cell).Bind(t, isCursor, t.Url == Host.CurrentTrack?.Url, null, Host, rowHeight: height, showCover: covers);
        };
        grid.SetItems(tracks.Count, cursor, centerNext);
        countText.Text = Host.Loc.Format("library.count_tracks", tracks.Count);
    }

    private void ConfigurePlaylists(int cursor)
    {
        EnsureCells(CellType.PlaylistRow);
        grid.MinCellWidth = 100000;
        grid.Gap = 4;
        grid.HeightForWidth = _ => ListRow.Height_;
        grid.BindCell = (cell, i, isCursor) => ((ListRow)cell).Bind(playlists[i].Name, null, isCursor, Host);
        grid.SetItems(playlists.Count, cursor, centerNext);
        countText.Text = "";
        if (playlists.Count == 0)
        {
            statusText.Text = L("playlists.empty");
            statusText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Faixas do álbum, com um cabeçalho antes de cada disco quando há mais de um.</summary>
    private void BuildAlbumItems(AlbumInfo album)
    {
        albumItems = new List<object>();
        itemTrackIndex = new List<int>();
        shownTracks = album.Tracks;

        bool multiDisc = album.DiscCount > 1 || album.Tracks.Select(t => t.DiscNo).Where(d => d > 0).Distinct().Count() > 1;
        int lastDisc = int.MinValue;
        for (int i = 0; i < album.Tracks.Count; i++)
        {
            LibTrack t = album.Tracks[i];
            if (multiDisc && t.DiscNo != lastDisc)
            {
                album.DiscNames.TryGetValue(t.DiscNo, out string? name);
                albumItems.Add(new DiscHeader(t.DiscNo, name));
                itemTrackIndex.Add(-1);
                lastDisc = t.DiscNo;
            }
            albumItems.Add(t);
            itemTrackIndex.Add(i);
        }
    }

    private void ConfigureAlbumList(AlbumInfo album, int cursor)
    {
        LibraryLook look = Host.Style.Look;
        double height = Math.Round(Math.Max(34, 54 * look.AlbumTracksScale / 100.0));
        bool covers = look.AlbumTrackCovers;

        EnsureCells(CellType.AlbumList);
        grid.MinCellWidth = 100000;
        grid.Gap = 4;
        grid.HeightForWidth = _ => height;
        grid.BindCell = (cell, i, isCursor) =>
        {
            object item = albumItems[i];
            string? number = null;
            bool playing = false;
            if (item is LibTrack t)
            {
                number = t.TrackNo > 0 ? t.TrackNo.ToString() : (itemTrackIndex[i] + 1).ToString();
                playing = t.Url == Host.CurrentTrack?.Url;
            }
            ((AlbumListRow)cell).Bind(item, isCursor, playing, number, Host, height, covers);
        };

        int start = Math.Clamp(cursor, 0, Math.Max(0, albumItems.Count - 1));
        if (albumItems.Count > start && albumItems[start] is DiscHeader) start = Math.Min(albumItems.Count - 1, start + 1);   // não começa num cabeçalho
        grid.SetItems(albumItems.Count, start, centerNext);
        countText.Text = Host.Loc.Format("library.count_tracks", album.Tracks.Count);
        OnCursorChanged(grid.CursorIndex);
    }

    private bool IsHeader(int index) => view.Kind == Kind.AlbumTracks && index >= 0 && index < albumItems.Count && albumItems[index] is DiscHeader;

    /// <summary>Cima/baixo: pula os cabeçalhos de disco.</summary>
    private void MoveVertical(int dy)
    {
        int before = grid.CursorIndex;
        if (!grid.Move(0, dy)) return;

        while (IsHeader(grid.CursorIndex))
        {
            if (!grid.Move(0, dy))
            {
                grid.SetCursor(before);   // só há cabeçalho daqui para a frente: fica onde estava
                return;
            }
        }
    }

    // ------------------------------------------------------------ pular direto para um artista ou álbum

    /// <summary>Pede para abrir um artista (ou um álbum dele). Aplica quando a tela abrir e a biblioteca estiver carregada.</summary>
    public void RequestJump(string artist, string? album)
    {
        pendingJump = (artist, album);
    }

    private static ArtistEntry? FindArtist(LibraryService library, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        ArtistEntry? exact = library.Artists.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        // O artista da faixa pode ser diferente do "artista do álbum" (participações, coletâneas)
        return library.Artists.FirstOrDefault(a => a.Albums.Any(al => al.Tracks.Any(t => t.Artist.Equals(name, StringComparison.OrdinalIgnoreCase))));
    }

    private bool TryApplyJump()
    {
        if (pendingJump == null || !Host.Library.Loaded) return false;

        (string artistName, string? albumTitle) = pendingJump.Value;
        pendingJump = null;
        if (Searching) { query = ""; queryTokens = Array.Empty<string>(); RecountQuery(); }   // a busca não pode esconder o artista procurado

        ArtistEntry? artist = FindArtist(Host.Library, artistName);
        if (artist == null)
        {
            Host.ShowToast(Host.Loc.Format("toast.not_in_library", artistName));
            return false;
        }

        AppConfig c = Host.Config;
        tab = 0;
        trail.Clear();
        IReadOnlyList<ArtistEntry> artists = Host.Library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc);
        int artistIndex = 0;
        for (int i = 0; i < artists.Count; i++)
        {
            if (!ReferenceEquals(artists[i], artist)) continue;
            artistIndex = i;
            break;
        }

        // Voltar leva de volta ao artista (e, no caso do álbum, à lista de álbuns dele)
        trail.Push((new ViewState(Kind.Artists), artistIndex));
        if (albumTitle == null)
        {
            view = new ViewState(Kind.ArtistAlbums, artist);
            ShowView(0);
            return true;
        }

        int albumIndex = artist.Albums.FindIndex(a => a.Title.Equals(albumTitle, StringComparison.OrdinalIgnoreCase));
        if (albumIndex < 0)
        {
            // O álbum não está na biblioteca com esse nome: abre o artista
            view = new ViewState(Kind.ArtistAlbums, artist);
            ShowView(0);
            return true;
        }

        trail.Push((new ViewState(Kind.ArtistAlbums, artist), albumIndex));
        view = new ViewState(Kind.AlbumTracks, artist, artist.Albums[albumIndex]);
        ShowView(0);
        return true;
    }

    // ------------------------------------------------------------ navegação

    // ------------------------------------------------------------ busca

    private bool Searching => query.Length > 0;

    /// <summary>A romanização já conhecida de cada nome, em texto de busca (sem consultas online): digitar "wang fei" acha 王菲.</summary>
    private string RomanKey(params string[] names)
    {
        System.Text.StringBuilder sb = new();
        foreach (string name in names)
        {
            if (!Romanizer.NeedsRomanization(name)) continue;
            string? roman = Host.Romanizer.Peek(name);
            if (roman != null) sb.Append(' ').Append(SearchText.Normalize(roman));
        }
        return sb.ToString();
    }

    private bool Matches(string key, params string[] names) =>
        SearchText.Matches(key, queryTokens) || (Host.Config.RomanizeEnabled && SearchText.Matches(key + RomanKey(names), queryTokens));

    private IReadOnlyList<ArtistEntry> FilterArtists(IReadOnlyList<ArtistEntry> list)
    {
        if (Host.Config.ArtistFilter == "favorites") list = list.Where(ArtistMarks.Current.IsFavorite).ToList();
        return queryTokens.Length == 0 ? list : list.Where(a => Matches(a.SearchKey, a.Name)).ToList();
    }

    /// <param name="marks">all | favorites | rated: filtro por favoritos e notas (vale também para os resultados da busca).</param>
    private IReadOnlyList<AlbumInfo> FilterAlbums(IReadOnlyList<AlbumInfo> list, string marks = "all")
    {
        AlbumMarks store = AlbumMarks.Current;
        if (marks == "favorites") list = list.Where(store.IsFavorite).ToList();
        else if (marks == "rated") list = list.Where(a => store.HalvesOf(a) > 0).ToList();
        return queryTokens.Length == 0 ? list : list.Where(a => Matches(a.SearchKey, a.Title, a.Artist)).ToList();
    }

    private IReadOnlyList<LibTrack> FilterTracks(IReadOnlyList<LibTrack> list) =>
        queryTokens.Length == 0 ? list : list.Where(t => Matches(t.SearchKey, t.DisplayTitle, t.Artist, t.Album, t.AlbumArtist)).ToList();

    /// <summary>Pede o texto da busca. Com a busca ao vivo, a lista filtra a cada letra; cancelar volta ao que estava.</summary>
    public void OpenSearch()
    {
        Host.EnsureLibrary();
        string before = query;
        Host.ShowTextEntry(L("search.title"), query, text => SetQuery(text),
            Host.Config.SearchLive ? text => SetQuery(text) : null,
            () => SetQuery(before));
    }

    private void SetQuery(string text)
    {
        string trimmed = text.Trim();
        if (trimmed == query) return;
        query = trimmed;
        queryTokens = SearchText.Tokens(query);
        memory.Clear();   // as posições lembradas de cada aba não valem mais para a lista filtrada

        // A busca vale para as listas principais: sai das páginas de artista/álbum/playlist
        if (trail.Count > 0 || view.Kind is not (Kind.Artists or Kind.Albums or Kind.Tracks))
        {
            trail.Clear();
            if (tab > 2) tab = 2;
            view = RootFor(tab);
        }

        RecountQuery();
        if (Host.Library.Loaded) ShowView(0, animate: false);
        else UpdateHeader();
    }

    /// <summary>Quantos resultados cada aba (artistas, álbuns, faixas) tem para o texto buscado.</summary>
    private void RecountQuery()
    {
        Array.Clear(queryCounts);
        LibraryService library = Host.Library;
        if (!Searching || !library.Loaded) return;

        AppConfig c = Host.Config;
        queryCounts[0] = FilterArtists(library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc)).Count;
        queryCounts[1] = FilterAlbums(library.GetAlbums(c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc), c.AlbumFilter).Count;
        queryCounts[2] = FilterTracks(library.GetTracks(c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc)).Count;
    }

    private static ViewState RootFor(int tabIndex) => new(tabIndex switch
    {
        0 => Kind.Artists,
        1 => Kind.Albums,
        2 => Kind.Tracks,
        4 => Kind.Albums,   // a aba Favoritos usa a lista de álbuns, filtrada
        _ => Kind.Playlists,
    });

    private void SwitchTab(int newTab)
    {
        int active = ActiveTabs;
        newTab = (newTab % active + active) % active;
        if (newTab == tab && trail.Count == 0) return;

        // Guarda onde o usuário estava nesta aba (artista/álbum aberto) para voltar a ela depois
        if (Host.Config.RememberTabSelection)
            memory[tab] = new TabMemory(view, trail.ToArray(), grid.CursorIndex);

        tab = newTab;
        trail.Clear();
        if (tab == 3) Host.Send(new { cmd = "get_playlists" });

        if (Host.Config.RememberTabSelection && memory.TryGetValue(newTab, out TabMemory? saved))
        {
            view = saved.View;
            for (int i = saved.Trail.Length - 1; i >= 0; i--) trail.Push(saved.Trail[i]);   // a pilha é lida do topo para a base
            ShowView(saved.Cursor, center: true);
            return;
        }

        view = RootFor(tab);
        ShowView(0);
    }

    private void Push(ViewState next)
    {
        trail.Push((view, grid.CursorIndex));
        view = next;
        ShowView(0);
    }

    private void Activate(int index)
    {
        bool isPlaylistView = view.Kind is Kind.Playlists or Kind.PlaylistTracks;
        if ((!isPlaylistView && !Host.Library.Loaded) || grid.Count == 0) return;

        switch (view.Kind)
        {
            case Kind.Artists:
                Push(new ViewState(Kind.ArtistAlbums, shownArtists[index]));
                break;
            case Kind.Albums:
                Push(new ViewState(Kind.AlbumTracks, null, shownAlbums[index]));
                break;
            case Kind.ArtistAlbums:
                Push(new ViewState(Kind.AlbumTracks, view.Artist, shownAlbums[index]));
                break;
            case Kind.Tracks:
                PlayTrack(shownTracks, index);
                break;
            case Kind.Playlists:
                openPlaylist = playlists[index];
                waitingPlaylist = true;
                playlistTracks = new List<LibTrack>();
                Host.Send(new { cmd = "get_playlist_tracks", url = openPlaylist.Url, offset = 0, limit = 2000 });
                Push(new ViewState(Kind.PlaylistTracks));
                break;
            case Kind.PlaylistTracks:
                if (!waitingPlaylist) PlayTrack(playlistTracks, index);
                break;
            case Kind.AlbumTracks:
                {
                    int trackIndex = itemTrackIndex[index];
                    if (trackIndex < 0)
                    {
                        // cabeçalho de disco: toca a partir da primeira faixa dele
                        while (index < itemTrackIndex.Count && itemTrackIndex[index] < 0) index++;
                        trackIndex = index < itemTrackIndex.Count ? itemTrackIndex[index] : 0;
                    }
                    PlayTrack(shownTracks, trackIndex);
                    break;
                }
        }
    }

    /// <summary>A numa faixa: toca dali em diante ou só ela, conforme a opção.</summary>
    private void PlayTrack(IReadOnlyList<LibTrack> list, int index)
    {
        if (Host.Config.TrackPlayMode == "only_track") Host.PlayTracks(new[] { list[index].Url }, 0);
        else PlayFrom(list, index);
    }

    /// <summary>Toca a partir da faixa escolhida (a fila fica com as faixas dali em diante, até 2000).</summary>
    private void PlayFrom(IReadOnlyList<LibTrack> list, int index)
    {
        List<string> urls = list.Skip(index).Take(2000).Select(t => t.Url).ToList();
        Host.PlayTracks(urls, 0);
    }

    /// <summary>A faixa selecionada, se a vista atual é uma lista de faixas.</summary>
    private LibTrack? SelectedTrack()
    {
        if (grid.Count == 0) return null;
        int i = grid.CursorIndex;
        return view.Kind switch
        {
            Kind.Tracks => i < shownTracks.Count ? shownTracks[i] : null,
            Kind.PlaylistTracks => i < playlistTracks.Count ? playlistTracks[i] : null,
            Kind.AlbumTracks => i < albumItems.Count ? albumItems[i] as LibTrack : null,
            _ => null,
        };
    }

    /// <summary>As músicas do item selecionado (artista = todas as dele, álbum = as do álbum, faixa = ela, disco = as dele).</summary>
    private List<string> SelectedUrls()
    {
        if (grid.Count == 0) return new List<string>();
        int i = grid.CursorIndex;

        IEnumerable<LibTrack> tracks;
        switch (view.Kind)
        {
            case Kind.Artists:
                tracks = shownArtists[i].Albums.SelectMany(a => a.Tracks);
                break;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                tracks = shownAlbums[i].Tracks;
                break;
            case Kind.AlbumTracks:
                if (albumItems[i] is DiscHeader header)
                    tracks = view.Album!.Tracks.Where(t => t.DiscNo == header.Disc);
                else
                    tracks = new[] { (LibTrack)albumItems[i] };
                break;
            case Kind.Playlists:
                return new List<string>();
            default:
                if (SelectedTrack() is LibTrack t) tracks = new[] { t };
                else return new List<string>();
                break;
        }
        return tracks.Select(t => t.Url).ToList();
    }

    private void ToggleFavoriteSelected()
    {
        // fora de uma faixa: favorita o artista ou o álbum selecionado
        if (SelectedTrack() is not LibTrack track)
        {
            if (view.Kind == Kind.Artists && grid.CursorIndex < shownArtists.Count)
            {
                ArtistMarks.Current.Toggle(shownArtists[grid.CursorIndex].Name);
                Host.ShowToast(L(ArtistMarks.Current.IsFavorite(shownArtists[grid.CursorIndex].Name) ? "toast.artist_favorited" : "toast.artist_unfavorited"));
            }
            else if (view.Kind is Kind.Albums or Kind.ArtistAlbums) ToggleFavoriteAlbumSelected();
            return;
        }
        track.Favorite = !track.Favorite;
        if (track.Favorite) track.Banned = false;
        Host.SetFavorite(track.Url, track.Favorite);
        grid.RefreshItem(grid.CursorIndex);
    }

    private void ToggleBanSelected()
    {
        if (SelectedTrack() is not LibTrack track) return;
        track.Banned = !track.Banned;
        if (track.Banned) track.Favorite = false;
        Host.SetBan(track.Url, track.Banned);
        grid.RefreshItem(grid.CursorIndex);
    }

    /// <summary>Os nomes (título, artista, álbum) do item selecionado, para editar a romanização.</summary>
    private List<string> SelectedNames()
    {
        List<string> names = new();
        if (SelectedTrack() is LibTrack track)
        {
            names.Add(track.DisplayTitle);
            names.Add(track.Artist);
            names.Add(track.Album);
        }
        else if (view.Kind == Kind.Artists && grid.CursorIndex < shownArtists.Count)
        {
            names.Add(shownArtists[grid.CursorIndex].Name);
        }
        else if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < shownAlbums.Count)
        {
            AlbumInfo album = shownAlbums[grid.CursorIndex];
            names.Add(album.Title);
            names.Add(album.Artist);
        }
        return names;
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up: MoveVertical(-1); return true;
            case InputAction.Down: MoveVertical(1); return true;
            case InputAction.Left: grid.Move(-1, 0); return true;
            case InputAction.Right: grid.Move(1, 0); return true;
            case InputAction.LyricsScrollUp:
                if (view.Kind == Kind.ArtistAlbums) SmoothScroll.By(detailBioScroll, -70);   // o direcional direito rola a biografia
                else grid.PageBy(-3);
                return true;
            case InputAction.LyricsScrollDown:
                if (view.Kind == Kind.ArtistAlbums) SmoothScroll.By(detailBioScroll, 70);
                else grid.PageBy(3);
                return true;
            case InputAction.PrevTrack: SwitchTab(tab - 1); return true;
            case InputAction.NextTrack: SwitchTab(tab + 1); return true;
            case InputAction.Accept: Activate(grid.CursorIndex); return true;
            case InputAction.TrackOptions: OpenTrackOptions(); return true;
            case InputAction.Search: OpenSearch(); return true;
            case InputAction.SeekBack: JumpLetter(-1); return true;
            case InputAction.SeekForward: JumpLetter(1); return true;
            case InputAction.ToggleFavorite: ToggleFavoriteSelected(); return true;
            case InputAction.ToggleFavoriteAlbum: ToggleFavoriteAlbumSelected(); return true;
            case InputAction.ToggleBan: ToggleBanSelected(); return true;
            case InputAction.QueueAdd:
                {
                    List<string> urls = SelectedUrls();
                    if (urls.Count > 0) Host.AddToQueue(urls);
                    return true;
                }
            case InputAction.PlayNext:
                {
                    List<string> urls = SelectedUrls();
                    if (urls.Count > 0) Host.QueueWith(QueueMode.Next, urls);
                    return true;
                }
            case InputAction.Options:
                OpenOptions();
                return true;
            case InputAction.ToggleLyrics:    // triângulo / Y: atalho para o "Tocando agora"
            case InputAction.RemoveItem:
                Host.Navigate(ScreenId.NowPlaying);
                return true;
            case InputAction.Back:
                if (trail.Count > 0)
                {
                    (ViewState state, int cursor) = trail.Pop();
                    view = state;
                    ShowView(cursor, center: true);
                    return true;
                }
                if (Searching)
                {
                    SetQuery("");   // o primeiro voltar limpa a busca; o segundo sai da tela
                    return true;
                }
                return false;
        }
        return false;
    }

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            bool tracks = view.Kind is Kind.Tracks or Kind.AlbumTracks or Kind.PlaylistTracks;
            List<(InputAction, string)> hints = new()
            {
                (InputAction.Accept, tracks ? "hint.play" : "hint.open"),
            };
            if (view.Kind != Kind.Playlists)   // a lista de playlists não tem menus de opções
            {
                hints.Add((InputAction.TrackOptions, view.Kind switch
                {
                    Kind.Artists => "hint.artist_options",
                    Kind.Albums or Kind.ArtistAlbums => "hint.album_options",
                    _ => "hint.track_options",
                }));
                hints.Add((InputAction.Options, "hint.view_options"));
                if (trail.Count == 0) hints.Add((InputAction.Search, "hint.search"));
            }
            if (trail.Count == 0)
            {
                hints.Add((InputAction.PrevTrack, "hint.prev_tab"));
                hints.Add((InputAction.NextTrack, "hint.next_tab"));
            }
            if (KeyAt(grid.CursorIndex) != null) hints.Add((InputAction.SeekForward, "hint.letter_jump"));
            hints.Add((InputAction.ToggleLyrics, "hint.now_playing"));
            hints.Add((InputAction.Back, "hint.back"));
            return hints;
        }
    }
}
