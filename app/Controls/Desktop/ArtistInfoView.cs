using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// What the artist panel holds: the heart, the biography, country and years, the credits (what they wrote, led or are featured
/// on), their most played songs and albums here, and the covers of their songs. Each section is a setting that can be turned off.
/// </summary>
public static class ArtistInfoView
{
    private static readonly Regex Split = new(@"\s*(?:,|;|/|&|\bfeat\.?|\bft\.?|\bfeaturing\b|\bwith\b|\band\b)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Whether a tag's text (one name, or several: "A feat. B", "A & B") has this name.</summary>
    public static bool Has(string? field, string name) =>
        !string.IsNullOrWhiteSpace(field) && (field.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)
            || Split.Split(field).Any(p => p.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)));

    private static bool IsFirst(string? field, string name) =>
        !string.IsNullOrWhiteSpace(field) && Split.Split(field).FirstOrDefault()?.Trim().Equals(name, StringComparison.OrdinalIgnoreCase) == true;

    public static void Build(DesktopInfoPanel panel, StackPanel body, string artist)
    {
        IDesktopHost host = panel.Host;
        DesktopLook look = panel.Look;
        AppConfig c = host.Config;
        Localizer loc = host.Loc;
        List<LibTrack> songs = host.Library.AllTracks.Where(t => Has(t.Artist, artist) || Has(t.AlbumArtist, artist) || Has(t.Composer, artist)
            || Has(t.Conductor, artist) || Has(t.Orchestra, artist) || Has(t.Soloists, artist) || Has(t.Choir, artist)).ToList();

        // the heart (their name, as the artist list shows it)
        if (c.ArtistPanelHeart)
        {
            StackPanel heart = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            Border toggle = panel.Button("", () => { });
            void Paint() => ((TextBlock)toggle.Child).Text = HeartStyle.Glyph(ArtistMarks.Current.IsFavorite(artist)) + "  " + loc[ArtistMarks.Current.IsFavorite(artist) ? "artistinfo.loved" : "artistinfo.love"];
            toggle.MouseLeftButtonUp += (_, _) =>
            {
                ArtistMarks.Current.SetFavorite(artist, !ArtistMarks.Current.IsFavorite(artist));
                Paint();
            };
            Paint();
            heart.Children.Add(toggle);
            heart.Children.Add(panel.Text(loc.Format("artistinfo.songs_here", songs.Count), 12.5, look.DimBrush, new Thickness(4, 0, 0, 0)));
            ((TextBlock)heart.Children[1]).VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(heart);
        }

        // country and years
        if (c.ArtistPanelFacts)
        {
            TextBlock facts = panel.Text("", 13, look.TextBrush, new Thickness(0, 4, 0, 0));
            facts.Visibility = Visibility.Collapsed;
            body.Children.Add(facts);
            _ = ArtistFacts.GetAsync(artist, c.AudioDbKey).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result is not ArtistFact f) return;
                List<string> parts = new();
                if (f.Country.Length > 0) parts.Add(f.Country);
                if (f.Formed.Length > 0)
                    parts.Add(f.Person ? "★ " + f.Formed + (f.Ended.Length > 0 ? " – † " + f.Ended : "") : f.Formed + " – " + (f.Ended.Length > 0 ? f.Ended : loc["artistinfo.today"]));
                if (f.Genre.Length > 0) parts.Add(f.Genre);
                if (parts.Count == 0) return;
                facts.Text = string.Join("   ·   ", parts);
                facts.Visibility = Visibility.Visible;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // the biography (Wikipedia or TheAudioDB: the same one Now Playing shows)
        if (c.ArtistPanelBio)
        {
            body.Children.Add(panel.Heading(loc["artistinfo.bio"]));
            TextBlock bio = panel.Text(loc["artistinfo.loading"], 13, look.TextBrush, new Thickness(0));
            bio.LineHeight = 20;
            body.Children.Add(bio);
            _ = host.ArtistBioAsync(artist).ContinueWith(t =>
            {
                string? text = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                if (string.IsNullOrWhiteSpace(text)) { bio.Text = loc["desktop.artist_bio_none"]; bio.Foreground = look.DimBrush; return; }
                text = text.Trim();
                if (text.Length > 1600)
                {
                    int cut = text.LastIndexOf(". ", 1600, StringComparison.Ordinal);
                    text = cut > 400 ? text[..(cut + 1)] : text[..1600].TrimEnd() + "…";
                }
                bio.Text = text;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // credits: what they wrote, led or are featured on (not what they sing as the main artist)
        if (c.ArtistPanelCredits)
        {
            List<(string Title, string With, string Url)> wrote = songs.Where(t => Has(t.Composer, artist) && !IsFirst(t.Artist, artist)).Select(t => (t.Title, t.Artist, t.Url)).DistinctBy(x => (x.Title, x.Artist)).ToList();
            List<(string Title, string With, string Url)> led = songs.Where(t => (Has(t.Conductor, artist) || Has(t.Orchestra, artist) || Has(t.Soloists, artist) || Has(t.Choir, artist)) && !Has(t.Composer, artist))
                .Select(t => (t.Work.Length > 0 ? t.Work : t.Title, t.Composer, t.Url)).DistinctBy(x => (x.Item1, x.Composer)).ToList();
            List<(string Title, string With, string Url)> featured = songs.Where(t => Has(t.Artist, artist) && !IsFirst(t.Artist, artist) && !Has(t.AlbumArtist, artist)).Select(t => (t.Title, t.Artist, t.Url)).DistinctBy(x => (x.Title, x.Artist)).ToList();
            if (wrote.Count + led.Count + featured.Count > 0)
            {
                body.Children.Add(panel.Heading(loc["artistinfo.credits"]));
                void Group(string nameKey, List<(string Title, string With, string Url)> list)
                {
                    if (list.Count == 0) return;
                    body.Children.Add(panel.Text(loc[nameKey], 12.5, look.DimBrush, new Thickness(0, 4, 0, 2)));
                    // (a click plays the song; the menu has the queue)
                    foreach ((string title, string with, string url) in list.Take(8))
                    {
                        DockPanel row = panel.Line(title, with);
                        row.Cursor = Cursors.Hand;
                        row.Background = Brushes.Transparent;
                        string file = url;
                        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; host.Send(new { cmd = "play_now", url = file }); };
                        row.MouseRightButtonUp += (_, e) =>
                        {
                            e.Handled = true;
                            DeskMenu.Show(row, look, new List<DeskMenu.Item>
                            {
                                new(loc["desktop.play"], () => host.Send(new { cmd = "play_now", url = file }), "play"),
                                new(loc["desktop.play_next"], () => host.QueueWith(QueueMode.Next, new[] { file }), "queue_next"),
                                new(loc["desktop.add_queue"], () => host.QueueWith(QueueMode.Last, new[] { file }), "queue_add"),
                            });
                        };
                        body.Children.Add(row);
                    }
                    if (list.Count > 8) body.Children.Add(panel.Text(loc.Format("artistinfo.more", list.Count - 8), 12, look.DimBrush, new Thickness(0, 2, 0, 0)));
                }
                Group("artistinfo.wrote", wrote);
                Group("artistinfo.led", led);
                Group("artistinfo.featured", featured);
            }
        }

        // covers, remixes and other versions of their songs, by other artists
        if (c.ArtistPanelCredits)
        {
            static string Plain(string t) => System.Text.RegularExpressions.Regex.Replace(t.ToLowerInvariant(), @"[\(\[].*?[\)\]]|\W+", " ").Trim();
            HashSet<string> theirs = songs.Where(t => IsFirst(t.Artist, artist)).Select(t => Plain(t.Title)).Where(t => t.Length > 0).ToHashSet();
            if (theirs.Count > 0)
            {
                List<(string Title, string With, string Url)> others = host.Library.AllTracks
                    .Where(t => !Has(t.Artist, artist) && !Has(t.AlbumArtist, artist) && !VersionExclusions.Has(artist, t.Url))
                    .Where(t => t.VersionOf.Length > 0 ? theirs.Contains(Plain(t.VersionOf)) : t.VersionKind.Length > 0 && theirs.Contains(Plain(t.Title)))
                    .Select(t => (t.Title, (t.Artist.Length > 0 ? t.Artist : t.AlbumArtist) + (t.VersionKind.Length > 0 ? "  ·  " + EditionTags.Title(t.VersionKind) : ""), t.Url)).DistinctBy(x => x.Url).ToList();
                if (others.Count > 0)
                {
                    body.Children.Add(panel.Heading(loc["artistinfo.versions"] + "  (" + others.Count + ")"));
                    foreach ((string title, string with, string url) in others.Take(12))
                    {
                        DockPanel row = panel.Line(title, with);
                        row.Cursor = Cursors.Hand;
                        row.Background = Brushes.Transparent;
                        string file = url;
                        row.ToolTip = loc["artistinfo.versions_hint"];
                        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; host.Send(new { cmd = "play_now", url = file }); };
                        row.MouseRightButtonUp += (_, e) =>
                        {
                            e.Handled = true;
                            DeskMenu.Show(row, look, new List<DeskMenu.Item>
                            {
                                new(loc["desktop.play"], () => host.Send(new { cmd = "play_now", url = file }), "play"),
                                new(loc["artistinfo.versions_remove"], () => { VersionExclusions.Add(artist, file); host.ShowArtistInfo(artist); }, "clear"),
                            });
                        };
                        body.Children.Add(row);
                    }
                    if (others.Count > 12) body.Children.Add(panel.Text(loc.Format("artistinfo.more", others.Count - 12), 12, look.DimBrush, new Thickness(0, 2, 0, 0)));
                }
            }
        }

        // their most played songs and albums here (the listening history)
        if (c.ArtistPanelTop)
        {
            List<Listen> heard = ListenLog.All().Where(l => Has(l.Artist, artist) || Has(l.AlbumArtist, artist)).ToList();
            body.Children.Add(panel.Heading(loc["artistinfo.top"]));
            if (heard.Count == 0) body.Children.Add(panel.Text(loc["artistinfo.top_none"], 12.5, look.DimBrush, new Thickness(0)));
            else
            {
                body.Children.Add(panel.Text(loc["artistinfo.top_songs"], 12.5, look.DimBrush, new Thickness(0, 0, 0, 2)));
                foreach (IGrouping<string, Listen> g in heard.GroupBy(l => l.Title.ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(8))
                    body.Children.Add(panel.Line(g.First().Title, loc.Format("artistinfo.plays", g.Count())));
                body.Children.Add(panel.Text(loc["artistinfo.top_albums"], 12.5, look.DimBrush, new Thickness(0, 8, 0, 2)));
                foreach (IGrouping<string, Listen> g in heard.Where(l => l.Album.Length > 0).GroupBy(l => l.Album.ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(5))
                    body.Children.Add(panel.Line(g.First().Album, loc.Format("artistinfo.plays", g.Count())));
            }
        }

        // the covers of their songs (a click opens the album)
        if (c.ArtistPanelCovers)
        {
            List<AlbumInfo> albums = host.Library.Albums.Where(a => a.Tracks.Any(t => songs.Contains(t))).Where(a => a.CoverUrl.Length > 0).Take(18).ToList();
            if (albums.Count > 0)
            {
                body.Children.Add(panel.Heading(loc["artistinfo.covers"]));
                WrapPanel strip = new();
                foreach (AlbumInfo album in albums)
                {
                    Border thumb = new()
                    {
                        Width = 72, Height = 72, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = look.HoverBrush, Cursor = Cursors.Hand,
                    };
                    host.Covers.Request(album.CoverUrl, small =>
                    {
                        if (small != null) thumb.Background = new ImageBrush(small) { Stretch = Stretch.UniformToFill };
                    });
                    AlbumInfo shown = album;
                    thumb.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        LibTrack first = shown.Tracks[0];
                        panel.Close();
                        host.OpenAlbumInLibrary(shown.Artist, shown.Title, first.Category, first.Url);
                    };
                    strip.Children.Add(thumb);
                }
                body.Children.Add(strip);
            }
        }
    }
}
