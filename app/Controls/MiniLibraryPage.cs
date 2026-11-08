using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// A biblioteca do mini player: abas Artistas · Álbuns · Faixas, entrar em um artista ou álbum, busca (com romanização) e opções da faixa.
/// Usa as mesmas linhas da biblioteca do player principal.
/// </summary>
public sealed class MiniLibraryPage : MiniPage
{
    private enum Kind { Artists, Albums, Tracks, ArtistAlbums, AlbumTracks }
    private enum CellType { None, Artist, Album, Track }
    private sealed record ViewState(Kind Kind, ArtistEntry? Artist = null, AlbumInfo? Album = null);

    private static readonly string[] TabKeys = { "library.artists", "library.albums", "library.tracks" };

    private readonly VirtualGrid grid = new() { SidePadding = 0, EdgePadding = 4 };
    private readonly Grid tabRow = new();
    private readonly TextBlock[] tabLabels = new TextBlock[3];
    private readonly Border[] tabBoxes = new Border[3];
    private readonly TextBlock subTitle = new() { FontSize = 18, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed, Margin = new Thickness(6, 4, 6, 8) };
    private readonly Border searchBox = new() { Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 8), Cursor = Cursors.Hand, BorderThickness = new Thickness(1.5) };
    private readonly TextBlock searchText = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock status = new() { FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0), IsHitTestVisible = false };

    private readonly Stack<(ViewState State, int Cursor)> trail = new();
    private ViewState view = new(Kind.Albums);
    private int tab = 1;
    private string query = "";
    private string[] tokens = Array.Empty<string>();
    private IReadOnlyList<ArtistEntry> artists = Array.Empty<ArtistEntry>();
    private IReadOnlyList<AlbumInfo> albums = Array.Empty<AlbumInfo>();
    private IReadOnlyList<LibTrack> tracks = Array.Empty<LibTrack>();
    private CellType cellType;

    private bool Searching => query.Length > 0;
    public override string TitleKey => "menu.library";

    public MiniLibraryPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // abas ou título
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // busca
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });   // lista

        // ---- abas
        for (int i = 0; i < 3; i++)
        {
            tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int index = i;
            tabLabels[i] = new TextBlock { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            tabBoxes[i] = new Border { Child = tabLabels[i], Padding = new Thickness(4, 6, 4, 8), BorderThickness = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            tabBoxes[i].MouseLeftButtonUp += (_, _) => SwitchTo(index);
            SetColumn(tabBoxes[i], i);
            tabRow.Children.Add(tabBoxes[i]);
        }
        Grid header = new() { Margin = new Thickness(0, 0, 0, 6) };
        header.Children.Add(tabRow);
        header.Children.Add(subTitle);
        SetRow(header, 0);
        Children.Add(header);

        // ---- busca
        searchBox.Child = searchText;
        searchBox.MouseLeftButtonUp += (_, _) => OpenSearch();
        SetRow(searchBox, 1);
        Children.Add(searchBox);

        // ---- lista
        SetRow(grid, 2);
        Children.Add(grid);
        SetRow(status, 2);
        Children.Add(status);
        EdgeFade.Attach(grid);

        grid.Activated += index =>
        {
            grid.SetCursor(index, scroll: false);
            Activate();
        };
        grid.PreviewMouseWheel += (_, e) =>
        {
            JumpBy(e.Delta > 0 ? -2 : 2);
            e.Handled = true;
        };

        host.Library.Changed += () =>
        {
            if (IsVisible) ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)));
        };
    }

    // ================================================================ entrada na página

    public override void OnEnter(object? argument)
    {
        if (argument is MiniLibraryRequest request)
        {
            if (request.Tab is int t)
            {
                tab = Math.Clamp(t, 0, 2);
                trail.Clear();
                view = RootFor(tab);
            }
            if (request.Query != null) SetQuery(request.Query, refresh: false);
            Restyle();
            ShowView(0);
            if (request.OpenSearch) Dispatcher.BeginInvoke(new Action(OpenSearch), System.Windows.Threading.DispatcherPriority.Background);
            return;
        }

        Restyle();
        ShowView(Math.Min(grid.CursorIndex, Math.Max(0, grid.Count - 1)));
    }

    public override void Tick()
    {
        // a faixa que toca mudou: atualiza o "tocando" das linhas
        grid.Refresh();
    }

    // ================================================================ aparência

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        for (int i = 0; i < 3; i++)
        {
            bool on = i == tab;
            tabLabels[i].Text = Host.MenuText(Host.Loc[TabKeys[i]]);
            tabLabels[i].FontFamily = style.TitleFont;
            tabLabels[i].Foreground = on ? style.TextBrush : style.DimBrush;
            tabBoxes[i].BorderBrush = on ? style.AccentBrush : Brushes.Transparent;
        }

        subTitle.FontFamily = style.TitleFont;
        subTitle.Foreground = style.TextBrush;
        searchText.FontFamily = style.Font;
        searchText.Text = "🔍  " + (Searching ? query : Host.Loc["mini.search"]);
        searchText.Foreground = Searching ? style.TextBrush : style.DimBrush;
        searchBox.CornerRadius = new CornerRadius(Math.Max(6, style.Def.RowRadius));
        searchBox.BorderBrush = Searching ? style.AccentBrush : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        searchBox.Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255));
        status.FontFamily = style.Font;
        status.Foreground = style.DimBrush;
    }

    // ================================================================ dados

    private static ViewState RootFor(int tabIndex) => new(tabIndex switch { 0 => Kind.Artists, 1 => Kind.Albums, _ => Kind.Tracks });

    private void EnsureCells(CellType type)
    {
        if (cellType == type) return;
        cellType = type;
        grid.ResetCells();
        grid.CreateCell = type switch
        {
            CellType.Artist => () => new ArtistRow(),
            CellType.Album => () => new AlbumRow(),
            _ => () => new TrackRow(),
        };
    }

    private void ShowView(int cursor, bool center = false)
    {
        bool drilled = trail.Count > 0;
        tabRow.Visibility = drilled ? Visibility.Collapsed : Visibility.Visible;
        subTitle.Visibility = drilled ? Visibility.Visible : Visibility.Collapsed;
        subTitle.Text = view.Kind switch
        {
            Kind.ArtistAlbums => view.Artist?.Name ?? "",
            Kind.AlbumTracks => view.Album == null ? "" : CellHelper.AlbumName(view.Album, Host.Loc),
            _ => "",
        };
        searchBox.Visibility = drilled ? Visibility.Collapsed : Visibility.Visible;

        LibraryService library = Host.Library;
        if (!library.Loaded)
        {
            grid.SetItems(0);
            status.Text = Host.Loc.Format("library.loading", library.LoadedCount, library.TotalCount);
            status.Visibility = Visibility.Visible;
            Host.EnsureLibrary();
            return;
        }

        AppConfig c = Host.Config;
        switch (view.Kind)
        {
            case Kind.Artists:
                artists = FilterArtists(library.GetArtists(c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc));
                ConfigureArtists(cursor, center);
                break;
            case Kind.Albums:
                albums = FilterAlbums(library.GetAlbums(c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc));
                ConfigureAlbums(cursor, center);
                break;
            case Kind.Tracks:
                tracks = FilterTracks(library.GetTracks(c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc));
                ConfigureTracks(cursor, center, albumPage: false);
                break;
            case Kind.ArtistAlbums:
                albums = view.Artist!.Albums;
                ConfigureAlbums(cursor, center);
                break;
            case Kind.AlbumTracks:
                tracks = view.Album!.Tracks;
                ConfigureTracks(cursor, center, albumPage: true);
                break;
        }

        status.Text = grid.Count == 0 && Searching ? Host.Loc.Format("search.no_results", query) : "";
        status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MiniMotion.Fade(grid, 1, Shell.Ms(220), from: 0.0);
    }

    private void ConfigureArtists(int cursor, bool center)
    {
        const double height = 56;
        EnsureCells(CellType.Artist);
        grid.MinCellWidth = 100000;
        grid.Gap = 3;
        grid.HeightForWidth = _ => height;
        IReadOnlyList<ArtistEntry> list = artists;
        grid.BindCell = (cell, i, isCursor) => ((ArtistRow)cell).Bind(list[i], isCursor, Host, height);
        grid.SetItems(list.Count, cursor, center);
    }

    private void ConfigureAlbums(int cursor, bool center)
    {
        const double height = 60;
        EnsureCells(CellType.Album);
        grid.MinCellWidth = 100000;
        grid.Gap = 3;
        grid.HeightForWidth = _ => height;
        IReadOnlyList<AlbumInfo> list = albums;
        grid.BindCell = (cell, i, isCursor) => ((AlbumRow)cell).Bind(list[i], isCursor, Host, height);
        grid.SetItems(list.Count, cursor, center);
    }

    private void ConfigureTracks(int cursor, bool center, bool albumPage)
    {
        double height = albumPage ? 46 : 54;
        EnsureCells(CellType.Track);
        grid.MinCellWidth = 100000;
        grid.Gap = 3;
        grid.HeightForWidth = _ => height;
        IReadOnlyList<LibTrack> list = tracks;
        grid.BindCell = (cell, i, isCursor) =>
        {
            LibTrack t = list[i];
            string? number = albumPage && t.TrackNo > 0 ? t.TrackNo.ToString() : null;
            ((TrackRow)cell).Bind(t, isCursor, t.Url == Host.CurrentTrack?.Url, number, Host, rowHeight: height, showCover: !albumPage, showAlbum: !albumPage);
        };
        grid.SetItems(list.Count, cursor, center);
    }

    // ================================================================ busca (também pela romanização que já se conhece)

    private string RomanKey(params string[] names)
    {
        StringBuilder sb = new();
        foreach (string name in names)
        {
            if (!Romanizer.NeedsRomanization(name)) continue;
            string? roman = Host.Romanizer.Peek(name);
            if (roman != null) sb.Append(' ').Append(SearchText.Normalize(roman));
        }
        return sb.ToString();
    }

    private bool Matches(string key, params string[] names) =>
        SearchText.Matches(key, tokens) || (Host.Config.RomanizeEnabled && SearchText.Matches(key + RomanKey(names), tokens));

    private IReadOnlyList<ArtistEntry> FilterArtists(IReadOnlyList<ArtistEntry> list)
    {
        if (Host.Config.ArtistFilter == "favorites") list = list.Where(a => ArtistMarks.Current.IsFavorite(a.Name)).ToList();
        return tokens.Length == 0 ? list : list.Where(a => Matches(a.SearchKey, a.Name)).ToList();
    }

    private IReadOnlyList<AlbumInfo> FilterAlbums(IReadOnlyList<AlbumInfo> list)
    {
        // filtro de álbuns favoritos/avaliados (só na lista de álbuns da raiz; nas páginas de artista a lista é completa)
        if (view.Kind == Kind.Albums)
        {
            AlbumMarks store = AlbumMarks.Current;
            string marks = Host.Config.AlbumFilter;
            if (marks == "favorites") list = list.Where(store.IsFavorite).ToList();
            else if (marks == "rated") list = list.Where(a => store.HalvesOf(a) > 0).ToList();
        }
        return tokens.Length == 0 ? list : list.Where(a => Matches(a.SearchKey, a.Title, a.Artist)).ToList();
    }

    private IReadOnlyList<LibTrack> FilterTracks(IReadOnlyList<LibTrack> list) =>
        tokens.Length == 0 ? list : list.Where(t => Matches(t.SearchKey, t.DisplayTitle, t.Artist, t.Album, t.AlbumArtist)).ToList();

    public void OpenSearch()
    {
        Host.EnsureLibrary();
        string before = query;
        Shell.Entry.Show(Host.Loc["search.title"], query, text => SetQuery(text),
            Host.Config.SearchLive ? text => SetQuery(text) : null,
            () => SetQuery(before));
    }

    private void SetQuery(string text, bool refresh = true)
    {
        string trimmed = text.Trim();
        if (trimmed == query) return;
        query = trimmed;
        tokens = SearchText.Tokens(query);

        // A busca vale para as listas principais: sai das páginas de artista e álbum
        if (trail.Count > 0)
        {
            trail.Clear();
            view = RootFor(tab);
        }
        if (!refresh) return;
        Restyle();
        ShowView(0);
    }

    // ================================================================ navegação

    private void SwitchTo(int index)
    {
        if (trail.Count > 0 || index == tab) return;
        tab = index;
        view = RootFor(tab);
        Restyle();
        ShowView(0);
        MiniMotion.Pop(tabBoxes[tab], Shell.Ms(160), 1.06);
    }

    private void Push(ViewState next)
    {
        trail.Push((view, grid.CursorIndex));
        view = next;
        ShowView(0);
    }

    private void Activate()
    {
        if (grid.Count == 0) return;
        int index = grid.CursorIndex;

        switch (view.Kind)
        {
            case Kind.Artists:
                if (index < artists.Count) Push(new ViewState(Kind.ArtistAlbums, Artist: artists[index]));
                break;
            case Kind.Albums:
            case Kind.ArtistAlbums:
                if (index < albums.Count) Push(new ViewState(Kind.AlbumTracks, Album: albums[index]));
                break;
            default:
                if (index < tracks.Count)
                {
                    // toca a partir da faixa escolhida (a fila fica com as faixas dali em diante)
                    Host.PlayTracks(tracks.Skip(index).Take(1000).Select(t => t.Url).ToList(), 0);
                }
                break;
        }
    }

    private LibTrack? SelectedTrack() =>
        view.Kind is Kind.Tracks or Kind.AlbumTracks && grid.Count > 0 && grid.CursorIndex < tracks.Count ? tracks[grid.CursorIndex] : null;

    private List<string> SelectedUrls()
    {
        int i = grid.CursorIndex;
        switch (view.Kind)
        {
            case Kind.Artists when i < artists.Count:
                return artists[i].Albums.SelectMany(a => a.Tracks).Select(t => t.Url).ToList();
            case Kind.Albums or Kind.ArtistAlbums when i < albums.Count:
                return albums[i].Tracks.Select(t => t.Url).ToList();
            case Kind.Tracks or Kind.AlbumTracks when i < tracks.Count:
                return new List<string> { tracks[i].Url };
        }
        return new List<string>();
    }

    private PopupItem AlbumFavoriteItem(AlbumInfo album)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = Host.Loc["library.album_favorite"],
            Kind = "favorite",
            Value = () => HeartStyle.Glyph(marks.IsFavorite(album)),
            KeepOpen = true,
            Change = _ => { marks.SetFavorite(album, !marks.IsFavorite(album)); grid.Refresh(); },
            Activate = () => { marks.SetFavorite(album, !marks.IsFavorite(album)); grid.Refresh(); },
        };
    }

    private PopupItem AlbumRatingItem(AlbumInfo album)
    {
        AlbumMarks marks = AlbumMarks.Current;
        return new PopupItem
        {
            Label = Host.Loc["library.album_rating"],
            Kind = "rating",
            ValueStars = () => marks.HalvesOf(album),
            KeepOpen = true,
            Change = d => { marks.SetHalves(album, Math.Clamp(marks.HalvesOf(album) + d, 0, 10)); grid.Refresh(); },
            Activate = () => { marks.SetHalves(album, (marks.HalvesOf(album) + 1) % 11); grid.Refresh(); },
        };
    }

    private void SetTrackHalves(LibTrack track, int halves)
    {
        track.Rating = halves / 2.0;
        Host.SetTrackRating(track.Url, halves);
        grid.Refresh();
    }

    private void OpenOptions()
    {
        List<PopupItem> trackOpts = new(), queue = new(), favorites = new();
        string title = Host.Loc["library.track_options"];

        string? artistName = null;
        AlbumInfo? album = null;
        if (grid.Count > 0)
        {
            if (SelectedTrack() is LibTrack track)
            {
                title = track.DisplayTitle;
                trackOpts.Add(new PopupItem { Label = Host.Loc["mini.play"], Activate = () => Host.PlayTracks(new[] { track.Url }, 0) });
                Action toggleFavorite = () =>
                {
                    track.Favorite = !track.Favorite;
                    if (track.Favorite) track.Banned = false;
                    Host.SetFavorite(track.Url, track.Favorite);
                    grid.Refresh();
                };
                favorites.Add(new PopupItem
                {
                    Label = Host.Loc["library.track_favorite"],
                    Kind = "favorite",
                    Value = () => HeartStyle.Glyph(track.Favorite),
                    KeepOpen = true,
                    Change = _ => toggleFavorite(),
                    Activate = toggleFavorite,
                });
                queue.Add(new PopupItem { Label = Host.Loc["mini.play_next"], Activate = () => Host.QueueWith(QueueMode.Next, new[] { track.Url }) });
                queue.Add(new PopupItem { Label = Host.Loc["mini.add_queue"], Activate = () => Host.QueueWith(QueueMode.Last, new[] { track.Url }) });
                favorites.Add(new PopupItem
                {
                    Label = Host.Loc["library.track_rating"],
                    Kind = "rating",
                    ValueStars = () => (int)Math.Round(track.Rating * 2),
                    KeepOpen = true,
                    Change = d => SetTrackHalves(track, Math.Clamp((int)Math.Round(track.Rating * 2) + d, 0, 10)),
                    Activate = () => SetTrackHalves(track, ((int)Math.Round(track.Rating * 2) + 1) % 11),
                });
                if (view.Kind == Kind.AlbumTracks) album = view.Album;   // favorito e nota do álbum só na página do álbum
            }
            else
            {
                List<string> urls = SelectedUrls();
                if (urls.Count > 0)
                {
                    queue.Add(new PopupItem { Label = Host.Loc["mini.play"], Activate = () => Host.PlayTracks(urls.Take(2000).ToList(), 0) });
                    queue.Add(new PopupItem { Label = Host.Loc["mini.shuffle"], Activate = () => Host.QueueWith(QueueMode.Shuffle, urls) });
                    queue.Add(new PopupItem { Label = Host.Loc["mini.play_next"], Activate = () => Host.QueueWith(QueueMode.Next, urls) });
                    queue.Add(new PopupItem { Label = Host.Loc["mini.add_queue"], Activate = () => Host.QueueWith(QueueMode.Last, urls) });
                }
                if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < albums.Count) album = albums[grid.CursorIndex];
                if (view.Kind == Kind.Artists && grid.CursorIndex < artists.Count) artistName = artists[grid.CursorIndex].Name;
                else if (view.Kind == Kind.ArtistAlbums && view.Artist != null) artistName = view.Artist.Name;
            }
        }

        if (album != null)
        {
            favorites.Add(AlbumFavoriteItem(album));
            favorites.Add(AlbumRatingItem(album));
        }
        if (!string.IsNullOrWhiteSpace(artistName))
        {
            string name = artistName;
            favorites.Add(new PopupItem
            {
                Label = Host.Loc["library.artist_favorite"],
                Kind = "favorite",
                Value = () => HeartStyle.Glyph(ArtistMarks.Current.IsFavorite(name)),
                KeepOpen = true,
                Change = _ => ArtistMarks.Current.Toggle(name),
                Activate = () => ArtistMarks.Current.Toggle(name),
            });
        }

        List<PopupItem> plugins = new();
        if (SelectedTrack() is LibTrack pluginTrack) plugins.AddRange(Host.PluginItems(PluginContext.FromTrack(pluginTrack)));
        else if (album != null) plugins.AddRange(Host.PluginItems(PluginContext.FromAlbum(album)));
        if (!string.IsNullOrWhiteSpace(artistName)) plugins.AddRange(Host.PluginItems(PluginContext.FromArtist(artistName)));

        if (Host.Config.MenuGroupRatings) favorites = favorites.OrderBy(i => i.Kind switch { "rating" => 0, "ban" => 2, _ => 1 }).ToList();
        bool optWord = Host.Config.MenuHeaderOptionsWord;
        string kindTitle = Host.Loc[view.Kind switch
        {
            Kind.Artists => optWord ? "hint.artist_options" : "menu.kind_artist",
            Kind.Albums or Kind.ArtistAlbums => optWord ? "hint.album_options" : "menu.kind_album",
            _ => optWord ? "hint.track_options" : "menu.kind_track",
        }];
        MenuGroups.Show((t, list) => Shell.ShowPopup(t, list), title, new (string, List<PopupItem>)[]
        {
            (Host.Loc["library.cat_track"], trackOpts),
            (Host.Loc["library.cat_queue"], queue),
            (Host.Loc["library.cat_favorites"], favorites),
            (Host.Loc["library.cat_plugins"], plugins),
        }, Host.Loc["hint.back"], Host.Config.MenuFlattenSingle, kindTitle, Host.Config.MenuHeader);
    }

    // ------------------------------------------------------------ opções de exibição (Select): ordenar, filtrar

    private static string Step(string[] options, string current, int delta)
    {
        int at = Math.Max(0, Array.IndexOf(options, current));
        return options[((at + delta) % options.Length + options.Length) % options.Length];
    }

    private (string First, bool FirstDesc, string Second, bool SecondDesc) SortOf()
    {
        AppConfig c = Host.Config;
        return view.Kind switch
        {
            Kind.Artists => (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc),
            Kind.Albums => (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc),
            _ => (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc),
        };
    }

    private void SetSort(string first, bool firstDesc, string second, bool secondDesc)
    {
        AppConfig c = Host.Config;
        switch (view.Kind)
        {
            case Kind.Artists: (c.SortArtists, c.SortArtistsDesc, c.SortArtists2, c.SortArtists2Desc) = (first, firstDesc, second, secondDesc); break;
            case Kind.Albums: (c.SortAlbums, c.SortAlbumsDesc, c.SortAlbums2, c.SortAlbums2Desc) = (first, firstDesc, second, secondDesc); break;
            default: (c.SortTracks, c.SortTracksDesc, c.SortTracks2, c.SortTracks2Desc) = (first, firstDesc, second, secondDesc); break;
        }
    }

    /// <summary>Opções de exibição: busca, ordenação e filtros da lista da raiz (o que vale para a lista, não para o item).</summary>
    private void OpenViewOptions()
    {
        if (!Host.Library.Loaded) return;
        bool atRoot = trail.Count == 0 && view.Kind is Kind.Artists or Kind.Albums or Kind.Tracks;
        List<PopupItem> items = new();
        items.Add(new PopupItem { Label = Host.Loc["search.title"], Activate = OpenSearch });

        if (atRoot)
        {
            string[] fields = view.Kind switch
            {
                Kind.Artists => LibraryService.ArtistSortFields,
                Kind.Albums => LibraryService.AlbumSortFields,
                _ => LibraryService.TrackSortFields,
            };
            string[] secondFields = new[] { "none" }.Concat(fields).ToArray();
            void Apply() => ShowView(0);

            items.Add(new PopupItem { Label = Host.Loc["sort.by"], Value = () => Host.Loc["sort.field." + SortOf().First], KeepOpen = true,
                Change = d => { var x = SortOf(); SetSort(Step(fields, x.First, d), x.FirstDesc, x.Second, x.SecondDesc); Apply(); } });
            items.Add(new PopupItem { Label = Host.Loc["sort.order"], Value = () => Host.Loc[SortOf().FirstDesc ? "sort.desc" : "sort.asc"], KeepOpen = true,
                Change = _ => { var x = SortOf(); SetSort(x.First, !x.FirstDesc, x.Second, x.SecondDesc); Apply(); } });
            items.Add(new PopupItem { Label = Host.Loc["sort.then"], Value = () => Host.Loc["sort.field." + SortOf().Second], KeepOpen = true,
                Change = d => { var x = SortOf(); SetSort(x.First, x.FirstDesc, Step(secondFields, x.Second, d), x.SecondDesc); Apply(); } });
            items.Add(new PopupItem { Label = Host.Loc["sort.then_order"], Value = () => Host.Loc[SortOf().SecondDesc ? "sort.desc" : "sort.asc"], KeepOpen = true,
                Change = _ => { var x = SortOf(); SetSort(x.First, x.FirstDesc, x.Second, !x.SecondDesc); Apply(); } });

            if (view.Kind == Kind.Artists)
            {
                items.Add(new PopupItem
                {
                    Label = Host.Loc["library.artist_filter"],
                    Value = () => Host.Loc["value.artistfilter_" + Host.Config.ArtistFilter],
                    KeepOpen = true,
                    Change = _ =>
                    {
                        Host.Config.ArtistFilter = Host.Config.ArtistFilter == "all" ? "favorites" : "all";
                        ShowView(0);
                    },
                });
            }
            if (view.Kind == Kind.Albums)
            {
                string[] filters = { "all", "favorites", "rated" };
                items.Add(new PopupItem
                {
                    Label = Host.Loc["library.album_filter"],
                    Value = () => Host.Loc["value.albumfilter_" + Host.Config.AlbumFilter],
                    KeepOpen = true,
                    Change = d =>
                    {
                        Host.Config.AlbumFilter = Step(filters, Host.Config.AlbumFilter, d);
                        ShowView(0);
                    },
                });
            }
        }

        Shell.ShowPopup(Host.Loc["library.options"], items);
    }

    private void ToggleBanSelected()
    {
        if (SelectedTrack() is not LibTrack track) return;
        track.Banned = !track.Banned;
        if (track.Banned) track.Favorite = false;
        Host.SetBan(track.Url, track.Banned);
        grid.Refresh();
        Host.ShowToast(Host.Loc[track.Banned ? "toast.banned" : "toast.unbanned"]);
    }

    /// <summary>R3: favorita a faixa, o álbum ou o artista selecionado.</summary>
    private void ToggleFavoriteSelected()
    {
        if (grid.Count == 0) return;
        if (SelectedTrack() is LibTrack track)
        {
            track.Favorite = !track.Favorite;
            if (track.Favorite) track.Banned = false;
            Host.SetFavorite(track.Url, track.Favorite);
            grid.Refresh();
            Host.ShowToast(Host.Loc[track.Favorite ? "toast.favorited" : "toast.unfavorited"]);
        }
        else if (view.Kind == Kind.Artists && grid.CursorIndex < artists.Count)
        {
            string name = artists[grid.CursorIndex].Name;
            ArtistMarks.Current.Toggle(name);
            grid.Refresh();
            Host.ShowToast(Host.Loc[ArtistMarks.Current.IsFavorite(name) ? "toast.artist_favorited" : "toast.artist_unfavorited"]);
        }
        else if (view.Kind is Kind.Albums or Kind.ArtistAlbums && grid.CursorIndex < albums.Count)
        {
            AlbumInfo album = albums[grid.CursorIndex];
            bool value = !AlbumMarks.Current.IsFavorite(album);
            AlbumMarks.Current.SetFavorite(album, value);
            grid.Refresh();
            Host.ShowToast(Host.Loc[value ? "toast.album_favorited" : "toast.album_unfavorited"]);
        }
    }

    /// <summary>Pula vários itens de uma vez (LT/RT e a roda do mouse), parando no começo e no fim da lista.</summary>
    private void JumpBy(int delta)
    {
        if (grid.Count == 0) return;
        grid.SetCursor(Math.Clamp(grid.CursorIndex + delta, 0, grid.Count - 1));
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up: grid.Move(0, -1); return true;
            case InputAction.Down: grid.Move(0, 1); return true;
            case InputAction.SeekBack: JumpBy(-8); return true;       // LT/RT: rolam mais rápido
            case InputAction.SeekForward: JumpBy(8); return true;
            case InputAction.Accept: Activate(); return true;
            case InputAction.TrackOptions: OpenOptions(); return true;   // opções do item selecionado (faixa, álbum, artista)
            case InputAction.Options: OpenViewOptions(); return true;    // Select: opções de exibição da lista
            case InputAction.ToggleFavorite: ToggleFavoriteSelected(); return true;
            case InputAction.ToggleBan: ToggleBanSelected(); return true;
            case InputAction.Search: OpenSearch(); return true;
            case InputAction.ToggleLyrics:   // triângulo / Y: volta ao "Tocando agora"
            case InputAction.RemoveItem:
                Shell.GoHome();
                return true;
            case InputAction.PrevTrack:   // LB/RB trocam de aba (como na biblioteca do player principal)
                SwitchTo((tab + 2) % 3);
                return true;
            case InputAction.NextTrack:
                SwitchTo((tab + 1) % 3);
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
                    SetQuery("");
                    return true;
                }
                Shell.GoBackOrHome();
                return true;
        }
        return false;
    }
}
