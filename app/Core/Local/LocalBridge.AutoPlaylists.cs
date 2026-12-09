namespace HtpcPlayer.Core.Local;

// Two playlists kept up to date by themselves (Settings › Library › Automatic playlists): the songs added last, and
// the 25 played most. When the library has playlists with those names already (from MusicBee: "Recently Added",
// "Top 25 Most Played"), those are the ones kept up to date; otherwise they are made. Turned off: left as they are.
public sealed partial class LocalBridge
{
    private const string RecentId = "auto-recent", TopId = "auto-top25";
    private static readonly string[] RecentNames = { "Recently Added", "Recently added", "Adicionadas recentemente", "Añadidas recientemente" };
    private static readonly string[] TopNames = { "Top 25 Most Played", "Top 25 most played", "25 mais tocadas", "Las 25 más escuchadas" };
    private DateTime autoPlaylistsAt = DateTime.MinValue;
    private string autoPlaylistsSig = "";

    /// <summary>Every minute (from the engine's tick), and when the library changes: the two lists made again when
    /// what they hold would differ.</summary>
    private void AutoPlaylistsTick(bool now = false)
    {
        if (!config.AutoPlaylists || scanning) return;
        if (!now && DateTime.UtcNow - autoPlaylistsAt < TimeSpan.FromMinutes(1)) return;
        autoPlaylistsAt = DateTime.UtcNow;
        try
        {
            List<string> recent = store.Tracks.OrderByDescending(t => t.Added).Take(config.AutoRecentCount).Select(t => t.Path).ToList();
            List<string> top = store.Tracks.Where(t => t.PlayCount > 0 && !t.Ban).OrderByDescending(t => t.PlayCount).ThenByDescending(t => t.LastPlayed ?? DateTime.MinValue)
                                     .Take(25).Select(t => t.Path).ToList();
            string sig = string.Join("|", recent.Take(5)) + "#" + recent.Count + "#" + string.Join("|", top);
            if (sig == autoPlaylistsSig) return;
            autoPlaylistsSig = sig;
            bool changed = Keep(RecentId, RecentNames, recent) | Keep(TopId, TopNames, top);
            if (changed) PlaylistsChanged(null);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("playlists automáticas: " + ex.Message);
        }
    }

    /// <summary>The playlist with this id (or one of these names) holds these songs; made when missing.</summary>
    private bool Keep(string id, string[] names, List<string> files)
    {
        StoredPlaylist? list = store.Playlists.FirstOrDefault(p => p.Id == id)
                               ?? store.Playlists.FirstOrDefault(p => names.Contains(p.Name, StringComparer.OrdinalIgnoreCase));
        if (list == null)
        {
            if (files.Count == 0) return false;
            list = new StoredPlaylist { Id = id, Name = names[0] };
            store.Playlists.Add(list);
        }
        if (list.Files.SequenceEqual(files, StringComparer.OrdinalIgnoreCase)) return false;
        list.Files = files;
        return true;
    }
}
