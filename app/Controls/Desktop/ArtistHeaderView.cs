using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The card over the albums when one artist is picked on the left: their heart, country and years, how much of them there is,
/// their short biography, their most played songs and their credits. The sections are the ones of the artist panel
/// (Settings › Listening), and "More" opens that panel. Built once for the artist; what takes a look-up fills in later.
/// </summary>
public static class ArtistHeaderView
{
    public static Border Build(IDesktopHost host, DesktopLook look, string artist, IReadOnlyList<AlbumInfo> albums)
    {
        AppConfig c = host.Config;
        Localizer loc = host.Loc;
        List<LibTrack> songs = albums.SelectMany(a => a.Tracks).ToList();
        StackPanel body = new();

        TextBlock Line(string text, double size, Brush brush, double top = 0) => new()
        {
            Text = text, FontSize = size, FontFamily = look.Font, Foreground = brush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0),
        };

        // the first line: the heart, how much there is, country and years
        DockPanel first = new();
        if (c.ArtistPanelHeart)
        {
            TextBlock heart = new() { FontSize = 20, FontFamily = look.Font, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ToolTip = loc["artistinfo.love"] };
            void Paint()
            {
                bool on = ArtistMarks.Current.IsFavorite(artist);
                heart.Text = HeartStyle.Glyph(on);
                heart.Foreground = on ? look.AccentBrush : look.SecondaryBrush;
            }
            heart.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ArtistMarks.Current.SetFavorite(artist, !ArtistMarks.Current.IsFavorite(artist));
                Paint();
            };
            Paint();
            DockPanel.SetDock(heart, Dock.Left);
            first.Children.Add(heart);
        }
        TextBlock facts = Line(host.Loc.Format("artistinfo.header_counts", albums.Count, songs.Count), 13, look.SecondaryBrush);
        facts.VerticalAlignment = VerticalAlignment.Center;
        first.Children.Add(facts);
        body.Children.Add(first);
        if (c.ArtistPanelFacts)
            _ = ArtistFacts.GetAsync(artist, c.AudioDbKey).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result is not ArtistFact f) return;
                List<string> parts = new() { facts.Text };
                if (f.Country.Length > 0) parts.Add(f.Country);
                if (f.Formed.Length > 0)
                    parts.Add(f.Person ? "★ " + f.Formed + (f.Ended.Length > 0 ? " – † " + f.Ended : "") : f.Formed + " – " + (f.Ended.Length > 0 ? f.Ended : loc["artistinfo.today"]));
                if (f.Genre.Length > 0) parts.Add(f.Genre);
                facts.Text = string.Join("   ·   ", parts);
            }, TaskScheduler.FromCurrentSynchronizationContext());

        // the biography's first lines
        if (c.ArtistPanelBio)
        {
            TextBlock bio = Line("", 13, look.TextBrush, 8);
            bio.MaxHeight = 58;
            bio.TextTrimming = TextTrimming.CharacterEllipsis;
            bio.Visibility = Visibility.Collapsed;
            body.Children.Add(bio);
            _ = host.ArtistBioAsync(artist).ContinueWith(t =>
            {
                string? text = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                if (string.IsNullOrWhiteSpace(text)) return;
                bio.Text = text.Trim().Length > 420 ? text.Trim()[..420].TrimEnd() + "…" : text.Trim();
                bio.Visibility = Visibility.Visible;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // their most played songs here
        if (c.ArtistPanelTop)
        {
            List<string> top = ListenLog.All().Where(l => ArtistInfoView.Has(l.Artist, artist) || ArtistInfoView.Has(l.AlbumArtist, artist))
                .GroupBy(l => l.Title.ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(3)
                .Select(g => g.First().Title).ToList();
            if (top.Count > 0)
            {
                body.Children.Add(Line(loc["artistinfo.top"], 11.5, look.DimBrush, 10));
                foreach (string title in top)
                {
                    TextBlock row = Line(title, 13, look.TextBrush, 3);
                    row.TextTrimming = TextTrimming.CharacterEllipsis;
                    row.TextWrapping = TextWrapping.NoWrap;
                    body.Children.Add(row);
                }
            }
        }

        // their credits: what they wrote, led or are featured on
        if (c.ArtistPanelCredits)
        {
            int wrote = songs.Count(t => ArtistInfoView.Has(t.Composer, artist) && !ArtistInfoView.Has(t.Artist, artist));
            int led = songs.Count(t => ArtistInfoView.Has(t.Conductor, artist) || ArtistInfoView.Has(t.Orchestra, artist) || ArtistInfoView.Has(t.Soloists, artist));
            int featured = host.Library.AllTracks.Count(t => ArtistInfoView.Has(t.Artist, artist) && !ArtistInfoView.Has(t.AlbumArtist, artist) && !songs.Contains(t));
            List<string> credits = new();
            if (wrote > 0) credits.Add(loc["artistinfo.wrote"] + " " + wrote);
            if (led > 0) credits.Add(loc["artistinfo.led"] + " " + led);
            if (featured > 0) credits.Add(loc["artistinfo.featured"] + " " + featured);
            if (credits.Count > 0) body.Children.Add(Line(loc["artistinfo.credits"] + ":  " + string.Join("   ·   ", credits), 12.5, look.DimBrush, 4));
        }

        TextBlock more = Line(loc["artistinfo.more_link"] + "  ›", 12.5, look.AccentBrush);
        more.Cursor = Cursors.Hand;
        more.VerticalAlignment = VerticalAlignment.Center;
        more.TextWrapping = TextWrapping.NoWrap;
        more.Margin = new Thickness(16, 0, 0, 0);
        more.MouseLeftButtonUp += (_, e) => { e.Handled = true; host.ShowArtistInfo(artist); };
        DockPanel.SetDock(more, Dock.Right);
        first.Children.Insert(0, more);

        // no card: a line under it that stops short of both edges
        body.Children.Add(new Border { Height = 1, Margin = new Thickness(36, 14, 36, 0), Background = look.DividerBrush });
        return new Border
        {
            Child = body, Padding = new Thickness(6, 8, 6, 6), Margin = new Thickness(26, 2, 20, 10),
        };
    }
}
