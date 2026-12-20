using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>The listening stats: what was played, for how long, the most played artists, songs and albums, and the months.</summary>
public static class StatsView
{
    private static string period = "30";   // 7, 30, 365 days or "all"
    private static System.Threading.CancellationTokenSource? importing;

    public static void Build(DesktopInfoPanel panel, StackPanel body, Func<LastFm> lastFm)
    {
        IDesktopHost host = panel.Host;
        DesktopLook look = panel.Look;
        Localizer loc = host.Loc;
        List<Listen> every = ListenLog.All();
        bool art = host.Config.StatsArtwork;
        void Again() => panel.Open(panel.Look, loc["stats.title"], b => Build(panel, b, lastFm));

        // the period at the left, the artwork switch at the right
        DockPanel bar = new() { Margin = new Thickness(0, 0, 0, 12) };
        Border artwork = panel.Button(loc[art ? "stats.artwork_on" : "stats.artwork_off"], () => { host.Config.StatsArtwork = !host.Config.StatsArtwork; host.SaveConfig(); Again(); });
        DockPanel.SetDock(artwork, Dock.Right);
        bar.Children.Add(artwork);
        WrapPanel chips = new();
        foreach ((string id, string key) in new[] { ("7", "stats.p7"), ("30", "stats.p30"), ("365", "stats.p365"), ("all", "stats.pall") })
        {
            string which = id;
            chips.Children.Add(panel.Button(loc[key], () => { period = which; Again(); }, main: period == id));
        }
        bar.Children.Add(chips);
        body.Children.Add(bar);

        long since = period == "all" ? 0 : DateTimeOffset.UtcNow.AddDays(-int.Parse(period)).ToUnixTimeSeconds();
        List<Listen> listens = every.Where(l => l.At >= since).ToList();
        if (listens.Count == 0)
        {
            body.Children.Add(panel.Text(loc["stats.none"], 13.5, look.DimBrush, new Thickness(0, 10, 0, 0)));
        }
        else
        {
            // what the covers are: the library's, by album (and artist); nothing is downloaded for this page
            Dictionary<string, string> albumCover = new(), artistCover = new();
            foreach (AlbumInfo a in host.Library.Albums)
            {
                if (a.CoverUrl.Length == 0) continue;
                albumCover.TryAdd((a.Title + "|" + a.Artist).ToLowerInvariant(), a.CoverUrl);
                albumCover.TryAdd(a.Title.ToLowerInvariant() + "|", a.CoverUrl);
                artistCover.TryAdd(a.Artist.ToLowerInvariant(), a.CoverUrl);
            }
            string CoverOfAlbum(string album, string artist) =>
                albumCover.TryGetValue((album + "|" + artist).ToLowerInvariant(), out string? u) ? u : albumCover.TryGetValue(album.ToLowerInvariant() + "|", out string? v) ? v : "";
            Border Picture(double size, double radius, string url, string letter)
            {
                Border pic = new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = look.HoverBrush, ClipToBounds = true, Margin = new Thickness(0, 0, 0, 0) };
                pic.Child = new TextBlock { Text = letter.Length > 0 ? letter[..1].ToUpperInvariant() : "", FontSize = size * 0.4, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (url.Length > 0)
                    host.Covers.Request(url, small =>
                    {
                        if (small == null) return;
                        pic.Child = null;
                        pic.Background = new ImageBrush(small) { Stretch = Stretch.UniformToFill };
                    });
                return pic;
            }
            Border Card(UIElement child, Thickness margin) => new() { Child = child, Padding = new Thickness(18, 14, 18, 16), Margin = margin, CornerRadius = new CornerRadius(DesktopLook.R(12)), Background = look.HoverBrush };
            TextBlock Title(string text) => new() { Text = text, FontSize = 14.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, Margin = new Thickness(0, 0, 0, 10) };

            // the four numbers
            TimeSpan time = TimeSpan.FromSeconds(listens.Sum(l => (long)l.Seconds));
            long span = period == "all" ? 0 : (long)int.Parse(period) * 86400;
            List<Listen> before = span == 0 ? new() : every.Where(l => l.At >= since - span && l.At < since).ToList();
            string vs = "";
            Brush vsBrush = look.DimBrush;
            if (before.Count > 0)
            {
                int pct = (int)Math.Round((listens.Count - before.Count) * 100.0 / before.Count);
                vs = loc.Format(pct >= 0 ? "stats.delta_up" : "stats.delta_down", Math.Abs(pct));
            }
            HashSet<string> artistsNow = listens.Where(l => l.Artist.Length > 0).Select(l => l.Artist.ToLowerInvariant()).ToHashSet();
            HashSet<string> artistsBefore = every.Where(l => l.At < since && l.Artist.Length > 0).Select(l => l.Artist.ToLowerInvariant()).ToHashSet();
            List<DateTime> days = listens.Select(l => DateTimeOffset.FromUnixTimeSeconds(l.At).LocalDateTime.Date).Distinct().OrderBy(d => d).ToList();
            int best = 0, run = 0;
            for (int i = 0; i < days.Count; i++) { run = i > 0 && (days[i] - days[i - 1]).TotalDays == 1 ? run + 1 : 1; best = Math.Max(best, run); }
            string daysText = span == 0 ? days.Count.ToString("N0") : loc.Format("stats.days_of", days.Count, (int)(span / 86400));
            UniformGrid tiles = new() { Columns = 4, Margin = new Thickness(0, 0, 0, 12) };
            void Tile(string label, string value, string sub)
            {
                StackPanel t = new();
                t.Children.Add(new TextBlock { Text = look.Tab(label), FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.DimBrush });
                t.Children.Add(new TextBlock { Text = value, FontSize = 30, FontWeight = FontWeights.Bold, FontFamily = look.TitleFont, Foreground = look.TextBrush, Margin = new Thickness(0, 4, 0, 2) });
                t.Children.Add(new TextBlock { Text = sub, FontSize = 12, FontFamily = look.Font, Foreground = vsBrush });
                tiles.Children.Add(Card(t, new Thickness(0, 0, 10, 0)));
            }
            Tile(loc["stats.listens"], listens.Count.ToString("N0"), vs);
            Tile(loc["stats.time"], time.TotalHours >= 1 ? loc.Format("stats.hours", (int)time.TotalHours, time.Minutes) : loc.Format("stats.minutes", (int)time.TotalMinutes), "");
            Tile(loc["stats.artists"], artistsNow.Count.ToString("N0"), span == 0 ? "" : loc.Format("stats.new_artists", artistsNow.Count(a => !artistsBefore.Contains(a))));
            Tile(loc["stats.days"], daysText, loc.Format("stats.streak", best));
            body.Children.Add(tiles);

            // top artists (left) and top albums (right)
            Grid two = new() { Margin = new Thickness(0, 0, 0, 12) };
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7, GridUnitType.Star) });
            StackPanel artistsBox = new();
            artistsBox.Children.Add(Title(loc["stats.top_artists"]));
            List<(string Name, int Count)> topArtists = listens.Where(l => (l.AlbumArtist.Length > 0 ? l.AlbumArtist : l.Artist).Length > 0).GroupBy(l => (l.AlbumArtist.Length > 0 ? l.AlbumArtist : l.Artist).ToLowerInvariant()).Select(g => (g.First().AlbumArtist.Length > 0 ? g.First().AlbumArtist : g.First().Artist, g.Count())).OrderByDescending(x => x.Item2).Take(7).ToList();
            int biggestArtist = Math.Max(1, topArtists.Count > 0 ? topArtists[0].Count : 1);
            int rank = 0;
            foreach ((string name, int count) in topArtists)
            {
                rank++;
                Grid row = new() { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                if (art) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int col = 0;
                row.Children.Add(new TextBlock { Text = rank.ToString(), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center });
                col++;
                if (art)
                {
                    Border pic = Picture(42, 21, artistCover.TryGetValue(name.ToLowerInvariant(), out string? cu) ? cu : "", name);
                    Grid.SetColumn(pic, col++);
                    row.Children.Add(pic);
                }
                StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center };
                DockPanel line = panel.Line(name, loc.Format("stats.plays", count.ToString("N0")));
                line.Margin = new Thickness(0);
                // (the name with its small romanization after it)
                if (line.Children.OfType<TextBlock>().FirstOrDefault(t => t.Text == name) is { } nameBlock) NameText.Set(nameBlock, name, RomanPlace.Artists, host, 0.8);
                text.Children.Add(line);
                Grid track = new() { Height = 5, Margin = new Thickness(0, 6, 0, 0) };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = look.AccentBrush, Opacity = 0.18 });
                Border fill = new() { CornerRadius = new CornerRadius(2.5), Background = look.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left };
                track.SizeChanged += (_, e) => fill.Width = Math.Max(3, e.NewSize.Width * count / biggestArtist);
                track.Children.Add(fill);
                text.Children.Add(track);
                Grid.SetColumn(text, col);
                row.Children.Add(text);
                artistsBox.Children.Add(row);
            }
            Border artistsCard = Card(artistsBox, new Thickness(0, 0, 6, 0));
            two.Children.Add(artistsCard);

            StackPanel albumsBox = new();
            albumsBox.Children.Add(Title(loc["stats.top_albums"]));
            WrapPanel albumsWrap = new();
            foreach (var g in listens.Where(l => l.Album.Length > 0).GroupBy(l => (l.Album + "|" + (l.AlbumArtist.Length > 0 ? l.AlbumArtist : l.Artist)).ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(8))
            {
                Listen first = g.First();
                string by = first.AlbumArtist.Length > 0 ? first.AlbumArtist : first.Artist;
                StackPanel item = new() { Width = 116, Margin = new Thickness(0, 0, 12, 10) };
                if (art)
                {
                    Grid frame = new() { Width = 116, Height = 116 };
                    frame.Children.Add(Picture(116, DesktopLook.R(8), CoverOfAlbum(first.Album, by), first.Album));
                    frame.Children.Add(new Border
                    {
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6), Padding = new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(9),
                        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0, 0, 0)),
                        Child = new TextBlock { Text = g.Count().ToString("N0"), FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = Brushes.White },
                    });
                    item.Children.Add(frame);
                }
                item.Children.Add(new TextBlock { Text = first.Album + (art ? "" : "  ·  " + g.Count().ToString("N0")), FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, art ? 6 : 0, 0, 0) });
                // (the album artist, with its romanization small after it when the name is in another script)
                TextBlock byLine = new() { FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis };
                NameText.Set(byLine, by, RomanPlace.Artists, host, 0.8);
                item.Children.Add(byLine);
                albumsWrap.Children.Add(item);
            }
            albumsBox.Children.Add(albumsWrap);
            Border albumsCard = Card(albumsBox, new Thickness(6, 0, 0, 0));
            Grid.SetColumn(albumsCard, 1);
            two.Children.Add(albumsCard);
            body.Children.Add(two);

            // the months (left) and when in the week (right)
            Grid three = new() { Margin = new Thickness(0, 0, 0, 12) };
            three.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7, GridUnitType.Star) });
            three.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
            StackPanel monthsBox = new();
            monthsBox.Children.Add(Title(loc["stats.months"]));
            DateTime now = DateTime.Now;
            List<(string Name, int Count)> months = new();
            for (int i = 11; i >= 0; i--)
            {
                DateTime m = new DateTime(now.Year, now.Month, 1).AddMonths(-i);
                int count = every.Count(l => { DateTime d = DateTimeOffset.FromUnixTimeSeconds(l.At).LocalDateTime; return d.Year == m.Year && d.Month == m.Month; });
                months.Add((m.ToString("MMM"), count));
            }
            int biggestMonth = Math.Max(1, months.Max(m => m.Count));
            Grid columns = new() { Height = 190 };
            for (int i = 0; i < months.Count; i++)
            {
                columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                StackPanel column = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3, 0, 3, 0) };
                column.Children.Add(new TextBlock { Text = months[i].Count.ToString(), FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Center });
                column.Children.Add(new Border
                {
                    Height = Math.Max(2, 140.0 * months[i].Count / biggestMonth), CornerRadius = new CornerRadius(5, 5, 2, 2), Background = look.AccentBrush, Opacity = i == months.Count - 1 ? 1 : 0.4, Margin = new Thickness(0, 4, 0, 4),
                });
                column.Children.Add(new TextBlock { Text = months[i].Name, FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Center });
                Grid.SetColumn(column, i);
                columns.Children.Add(column);
            }
            monthsBox.Children.Add(columns);
            three.Children.Add(Card(monthsBox, new Thickness(0, 0, 6, 0)));

            StackPanel whenBox = new();
            whenBox.Children.Add(Title(loc["stats.when"]));
            int[,] heat = new int[7, 12];
            foreach (Listen l in listens)
            {
                DateTime d = DateTimeOffset.FromUnixTimeSeconds(l.At).LocalDateTime;
                heat[((int)d.DayOfWeek + 6) % 7, d.Hour / 2]++;
            }
            int hottest = 0, hotDay = 0, hotBlock = 0;
            for (int r = 0; r < 7; r++) for (int c = 0; c < 12; c++) if (heat[r, c] > hottest) { hottest = heat[r, c]; hotDay = r; hotBlock = c; }
            string[] names = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;
            Grid grid = new() { HorizontalAlignment = HorizontalAlignment.Left };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            for (int c = 0; c < 12; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25) });
            for (int r = 0; r < 7; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });
                TextBlock day = new() { Text = names[(r + 1) % 7], FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(day, r);
                grid.Children.Add(day);
                for (int c = 0; c < 12; c++)
                {
                    Border cell = new() { Margin = new Thickness(2), CornerRadius = new CornerRadius(4), Background = look.AccentBrush, Opacity = hottest == 0 ? 0.06 : 0.07 + 0.93 * heat[r, c] / hottest };
                    cell.ToolTip = names[(r + 1) % 7] + "  " + (c * 2).ToString("00") + "–" + (c * 2 + 2).ToString("00") + "h  ·  " + heat[r, c];
                    Grid.SetRow(cell, r);
                    Grid.SetColumn(cell, c + 1);
                    grid.Children.Add(cell);
                }
            }
            whenBox.Children.Add(grid);
            if (hottest > 0)
                whenBox.Children.Add(panel.Text(loc.Format("stats.peak", names[(hotDay + 1) % 7], (hotBlock * 2).ToString("00") + "–" + (hotBlock * 2 + 2).ToString("00")), 12, look.DimBrush, new Thickness(0, 8, 0, 0)));
            Border whenCard = Card(whenBox, new Thickness(6, 0, 0, 0));
            Grid.SetColumn(whenCard, 1);
            three.Children.Add(whenCard);
            body.Children.Add(three);

            // the songs, two columns
            StackPanel songsBox = new();
            songsBox.Children.Add(Title(loc["stats.top_songs"]));
            UniformGrid songs = new() { Columns = 2 };
            rank = 0;
            foreach (var g in listens.Where(l => l.Title.Length > 0).GroupBy(l => (l.Title + "|" + l.Artist).ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(10))
            {
                rank++;
                Listen first = g.First();
                string cover = CoverOfAlbum(first.Album, first.AlbumArtist.Length > 0 ? first.AlbumArtist : first.Artist);
                if (cover.Length == 0 && first.Url.Length > 0) cover = first.Url;
                Grid row = new() { Margin = new Thickness(0, 4, 18, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                if (art) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock { Text = rank.ToString(), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center });
                int col = 1;
                if (art)
                {
                    Border pic = Picture(40, DesktopLook.R(5), cover, first.Title);
                    Grid.SetColumn(pic, col++);
                    row.Children.Add(pic);
                }
                StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center };
                DockPanel line = panel.Line(first.Title, loc.Format("stats.plays", g.Count().ToString("N0")));
                line.Margin = new Thickness(0);
                text.Children.Add(line);
                text.Children.Add(new TextBlock { Text = first.Artist, FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(text, col);
                row.Children.Add(text);
                songs.Children.Add(row);
            }
            songsBox.Children.Add(songs);
            body.Children.Add(Card(songsBox, new Thickness(0, 0, 0, 4)));
        }

        // Last.fm: the history brought in
        body.Children.Add(panel.Heading("Last.fm"));
        LastFm fm = lastFm();
        TextBlock note = panel.Text(loc.Format("stats.history_count", every.Count.ToString("N0")), 12.5, look.DimBrush, new Thickness(0, 0, 0, 6));
        body.Children.Add(note);
        WrapPanel actions = new();
        if (fm.Connected || host.LastFmClient.HasKey && host.Config.LastFmUser.Length > 0)
        {
            actions.Children.Add(panel.Button(loc["stats.import"], () =>
            {
                importing?.Cancel();
                importing = new System.Threading.CancellationTokenSource();
                System.Threading.CancellationTokenSource mine = importing;
                note.Text = loc["stats.importing"];
                SynchronizationContextTask(fm, mine, note, loc, panel, lastFm);
            }, main: true));
        }
        else actions.Children.Add(panel.Text(loc["stats.import_setup"], 12.5, look.DimBrush, new Thickness(0, 4, 0, 0)));
        if (every.Count > 0)
            actions.Children.Add(panel.Button(loc["stats.clear"], () =>
            {
                ListenLog.Clear();
                Again();
            }));
        body.Children.Add(actions);
    }

    private static void SynchronizationContextTask(LastFm fm, System.Threading.CancellationTokenSource mine, TextBlock note, Localizer loc, DesktopInfoPanel panel, Func<LastFm> lastFm)
    {
        System.Windows.Threading.Dispatcher ui = note.Dispatcher;
        _ = Task.Run(async () =>
        {
            int added = await fm.ImportAsync((page, pages) => ui.BeginInvoke(new Action(() => note.Text = loc.Format("stats.importing_page", page, pages))), mine.Token).ConfigureAwait(false);
            await ui.BeginInvoke(new Action(() =>
            {
                if (added < 0) { note.Text = loc.Format("stats.import_failed", fm.LastError); return; }
                panel.Open(panel.Look, loc["stats.title"], b => Build(panel, b, lastFm));
                panel.Host.ShowToast(loc.Format("stats.imported", added.ToString("N0")));
            }));
        });
    }
}
