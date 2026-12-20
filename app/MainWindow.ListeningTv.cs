using HtpcPlayer.Controls;
using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Listening;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The TV mode's counterparts: the listening stats and the artist panel as lists (what the desktop shows on cards).
public partial class MainWindow
{
    private string statsPeriodTv = "30";

    private void ShowStatsTv()
    {
        long since = statsPeriodTv == "all" ? 0 : DateTimeOffset.UtcNow.AddDays(-int.Parse(statsPeriodTv)).ToUnixTimeSeconds();
        List<Listen> listens = ListenLog.All().Where(l => l.At >= since).ToList();
        List<PopupItem> items = new();
        string[] ids = { "7", "30", "365", "all" };
        items.Add(new PopupItem
        {
            Label = loc["stats.p" + statsPeriodTv], Value = () => "◂ ▸", KeepOpen = true,
            Activate = () => { statsPeriodTv = ids[(Array.IndexOf(ids, statsPeriodTv) + 1) % ids.Length]; ShowStatsTv(); },
        });
        if (listens.Count == 0) items.Add(new PopupItem { Label = loc["stats.none"], IsGroup = true });
        else
        {
            TimeSpan time = TimeSpan.FromSeconds(listens.Sum(l => (long)l.Seconds));
            items.Add(new PopupItem { Label = loc["stats.listens"], Value = () => listens.Count.ToString("N0"), KeepOpen = true });
            items.Add(new PopupItem { Label = loc["stats.time"], Value = () => time.TotalHours >= 1 ? loc.Format("stats.hours", (int)time.TotalHours, time.Minutes) : loc.Format("stats.minutes", (int)time.TotalMinutes), KeepOpen = true });
            void Top(string heading, IEnumerable<(string Name, int Count)> rows)
            {
                List<(string Name, int Count)> top = rows.OrderByDescending(r => r.Count).Take(6).ToList();
                if (top.Count == 0) return;
                items.Add(new PopupItem { Label = heading, IsGroup = true });
                foreach ((string name, int count) in top) items.Add(new PopupItem { Label = name, Value = () => count.ToString("N0"), KeepOpen = true });
            }
            Top(loc["stats.top_artists"], listens.Where(l => l.Artist.Length > 0).GroupBy(l => l.Artist.ToLowerInvariant()).Select(g => (g.First().Artist, g.Count())));
            Top(loc["stats.top_songs"], listens.Where(l => l.Title.Length > 0).GroupBy(l => (l.Title + "|" + l.Artist).ToLowerInvariant()).Select(g => (g.First().Title, g.Count())));
            Top(loc["stats.top_albums"], listens.Where(l => l.Album.Length > 0).GroupBy(l => (l.Album + "|" + l.Artist).ToLowerInvariant()).Select(g => (g.First().Album, g.Count())));
        }
        menuPopup.Show(loc["stats.title"], items);
    }

    private async void ShowArtistInfoTv(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return;
        List<PopupItem> items = new();
        List<LibTrack> songs = library.AllTracks.Where(t => ArtistInfoView.Has(t.Artist, artist) || ArtistInfoView.Has(t.AlbumArtist, artist)
            || ArtistInfoView.Has(t.Composer, artist) || ArtistInfoView.Has(t.Conductor, artist)).ToList();
        if (config.ArtistPanelHeart) items.Add(ArtistFavItem(artist));
        if (config.ArtistPanelFacts && await ArtistFacts.GetAsync(artist, config.AudioDbKey) is ArtistFact f)
        {
            string line = string.Join("  ·  ", new[] { f.Country, f.Formed.Length > 0 ? f.Formed + (f.Ended.Length > 0 ? " – " + f.Ended : "") : "", f.Genre }.Where(x => x.Length > 0));
            if (line.Length > 0) items.Add(new PopupItem { Label = line, IsGroup = true });
        }
        if (config.ArtistPanelCredits)
        {
            int wrote = songs.Count(t => ArtistInfoView.Has(t.Composer, artist));
            int led = songs.Count(t => ArtistInfoView.Has(t.Conductor, artist) || ArtistInfoView.Has(t.Orchestra, artist));
            int featured = songs.Count(t => ArtistInfoView.Has(t.Artist, artist) && !ArtistInfoView.Has(t.AlbumArtist, artist));
            if (wrote > 0) items.Add(new PopupItem { Label = loc["artistinfo.wrote"], Value = () => wrote.ToString(), KeepOpen = true });
            if (led > 0) items.Add(new PopupItem { Label = loc["artistinfo.led"], Value = () => led.ToString(), KeepOpen = true });
            if (featured > 0) items.Add(new PopupItem { Label = loc["artistinfo.featured"], Value = () => featured.ToString(), KeepOpen = true });
        }
        if (config.ArtistPanelTop)
        {
            List<Listen> heard = ListenLog.All().Where(l => ArtistInfoView.Has(l.Artist, artist) || ArtistInfoView.Has(l.AlbumArtist, artist)).ToList();
            if (heard.Count > 0)
            {
                items.Add(new PopupItem { Label = loc["artistinfo.top"], IsGroup = true });
                foreach (IGrouping<string, Listen> g in heard.GroupBy(l => l.Title.ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(6))
                {
                    int n = g.Count();
                    items.Add(new PopupItem { Label = g.First().Title, Value = () => loc.Format("artistinfo.plays", n), KeepOpen = true });
                }
            }
        }
        if (config.ArtistPanelBio)
        {
            string? bio = await ((IDesktopHost)this).ArtistBioAsync(artist);
            if (!string.IsNullOrWhiteSpace(bio))
            {
                bio = bio.Trim();
                if (bio.Length > 400) bio = bio[..400].TrimEnd() + "…";
                items.Add(new PopupItem { Label = bio, IsGroup = true });
            }
        }
        if (items.Count == 0) items.Add(new PopupItem { Label = loc["desktop.artist_bio_none"], IsGroup = true });
        menuPopup.Show(artist, items);
    }
}
